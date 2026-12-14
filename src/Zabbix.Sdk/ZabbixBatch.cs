// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix;

/// <summary>
/// Represents calls of a <see cref="ZabbixClient"/> sent to the server together, as one JSON-RPC batch in one request:
/// <see cref="ZabbixClient.CreateBatch"/> starts one, <see cref="Add{TResult}(Func{ZabbixClient, Task{TResult}})"/> adds a
/// call, and <see cref="SendAsync"/> sends them. Each call then has the outcome it would have had sent on its own.
/// </summary>
/// <remarks>
/// <para>
/// A batch saves round trips; it isn't a transaction. Zabbix runs the calls one after another, each in a database
/// transaction of its own, so a call that fails rolls back only itself and the calls after it still run. The server may
/// answer them in any order (Zabbix 8.0 answers those it refuses first), and each answer is matched to its call by its id.
/// </para>
/// <para>
/// A batch is sent once, and holds nothing to dispose. A client whose transport isn't the SDK's, such as a subclass that
/// replaces it in a test, gives a batch whose calls run on the client itself, at once.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// ZabbixBatch batch = zabbix.CreateBatch();
/// var groups = batch.Add(z =&gt; z.HostGroups.GetAsync(q =&gt; q.Filter.Name = ["Linux servers"]));
/// var templates = batch.Add(z =&gt; z.Templates.GetAsync(q =&gt; q.Filter.HostName = ["Linux by Zabbix agent"]));
/// await batch.SendAsync();
///
/// ulong hostId = await zabbix.Hosts.CreateAsync("web-03", [groups.Value[0].GroupId!.Value], h =&gt; h.Templates = [templates.Value[0].TemplateId!.Value]);
/// </code>
/// </example>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public class ZabbixBatch
{
    private readonly ZabbixClient? _client;
    private readonly JsonRpcTransport? _transport;                      // null: the client can't send a batch, so each call runs on it
    private readonly Lock _gate = new();
    private readonly List<ZabbixBatchCall> _calls = [];
    private readonly List<JsonRpcTransport.BatchRequest> _held = [];
    private ZabbixClient? _batched;                                      // the client the calls are made on, made at the first
    private TaskCompletionSource<Version>? _version;                    // the version calls wait for, when the client hasn't read it
    private CancellationToken _sending;
    private State _state;

    private enum State
    {
        Open,
        Sending,                                                         // reading the version: the calls waiting on it still join
        Sent,
    }

    private string DebuggerDisplay
    {
        get
        {
            lock (_gate) return $"batch of {_calls.Count} calls, {(_state == State.Open ? "not sent" : "sent")}";
        }
    }

    /// <summary>Initializes a batch for mocking; every member of a batch built this way is to be overridden.</summary>
    protected ZabbixBatch()
    {
    }

    /// <summary>A batch of <paramref name="client"/>'s calls.</summary>
    /// <param name="client">The client that sends the batch.</param>
    /// <param name="transport">The client's JSON-RPC transport, or <see langword="null"/> when its transport isn't the SDK's.</param>
    internal ZabbixBatch(ZabbixClient client, JsonRpcTransport? transport)
    {
        _client = client;
        _transport = transport;
    }

    /// <summary>
    /// Adds the call <paramref name="apiCall"/> makes on the client it's given, for a call with no result. The lambda runs at
    /// once; the request it makes is held for the batch, and its outcome is read when the batch is sent.
    /// </summary>
    /// <param name="apiCall">Makes the call: <c>z =&gt; z.Hosts.DeleteAsync(hostId)</c>. Make it on the client it's given, not on another.</param>
    /// <returns>The call, which has its outcome once the batch was sent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="apiCall"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The batch was sent, or the lambda returned no task.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    /// <remarks>What the lambda throws before it returns its task, Add throws; a failure inside the task is the call's outcome.</remarks>
    public virtual ZabbixBatchCall Add(Func<ZabbixClient, Task> apiCall)
    {
        ArgumentNullException.ThrowIfNull(apiCall);
        Task made = apiCall(Target()) ?? throw NoTask();
        return Keep(new ZabbixBatchCall(made));
    }

    /// <summary>
    /// Adds the call <paramref name="apiCall"/> makes on the client it's given. The lambda runs at once: the call's arguments
    /// are checked then, as when it's sent alone, and the request it makes is held for the batch. A call that depends on the
    /// server's version waits for it, which <see cref="SendAsync"/> reads first when the client hasn't. Its result or its
    /// error is read when the batch is sent.
    /// </summary>
    /// <typeparam name="TResult">The call's result, as the client's method returns it.</typeparam>
    /// <param name="apiCall">Makes the call: <c>z =&gt; z.Hosts.GetAsync(q =&gt; q.Filter.HostName = ["web-01"])</c>. Make it on the client it's given, not on another.</param>
    /// <returns>The call, which has its result or its error once the batch was sent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="apiCall"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The batch was sent, or the lambda returned no task.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    /// <remarks>
    /// <para>What the lambda throws before it returns its task, Add throws; a failure inside the task is the call's outcome.</para>
    /// <para>
    /// A method sent without a credential (<c>apiinfo.version</c>, <c>user.login</c>, <c>user.checkAuthentication</c>) is
    /// sent on its own, at once: the batch carries one <c>Authorization</c> header, and Zabbix 7.0 and 7.4 refuse one on
    /// those methods. A request the call makes after the batch was sent, such as the next step of a method the SDK emulates
    /// on the server's version, is sent on its own too.
    /// </para>
    /// </remarks>
    public virtual ZabbixBatchCall<TResult> Add<TResult>(Func<ZabbixClient, Task<TResult>> apiCall)
    {
        ArgumentNullException.ThrowIfNull(apiCall);
        Task<TResult> made = apiCall(Target()) ?? throw NoTask();
        return Keep(new ZabbixBatchCall<TResult>(made));
    }

    /// <summary>
    /// Sends the requests the calls made, as one JSON-RPC batch in one request, and returns when every call has its outcome.
    /// When a call waits on the server's version and the client hasn't read it yet, the version is read first.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request and every call still waiting on it, and the requests the calls make on their own after it.</param>
    /// <returns>A task that completes when every call has its outcome.</returns>
    /// <exception cref="InvalidOperationException">The batch was sent already: a batch is sent once.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    /// <exception cref="HttpRequestException">The batch could not be sent, or the server answered it with an HTTP failure status. Every call fails with it.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the batch's deadline, the longest of its calls'. Every call fails with it.</exception>
    /// <exception cref="InvalidDataException">The reply is not the answer to the batch, or it's empty because the frontend stopped while it ran the calls. Every call fails with it.</exception>
    /// <exception cref="ZabbixApiException">The server refused the batch as a whole: every call fails with its error, and this is the first call's.</exception>
    /// <remarks>
    /// A call's own error doesn't make this throw: each call's <see cref="ZabbixBatchCall{TResult}.Value"/> throws its own.
    /// A batch with nothing to send sends nothing.
    /// </remarks>
    public virtual Task SendAsync(CancellationToken cancellationToken = default)
    {
        ZabbixClient client = _client ?? throw Mocked();
        client.ThrowIfDisposed();
        lock (_gate)
        {
            if (_state != State.Open) throw new InvalidOperationException("The batch was sent already: a batch is sent once, so create another with CreateBatch.");
            _state = State.Sending;
            _sending = cancellationToken;
        }
        return SendCoreAsync(client, cancellationToken);
    }

    private async Task SendCoreAsync(ZabbixClient client, CancellationToken cancellationToken)
    {
        TaskCompletionSource<Version>? version;
        lock (_gate) version = _version;
        if (version is not null) await ReadVersionAsync(client, version, cancellationToken).ConfigureAwait(false);

        JsonRpcTransport.BatchRequest[] held;
        ZabbixBatchCall[] calls;
        lock (_gate)
        {
            _state = State.Sent;
            held = [.. _held];
            _held.Clear();
            calls = [.. _calls];
            version = _version;
        }
        Task sending = held.Length > 0 && _transport is not null ? _transport.SendBatchAsync(held, cancellationToken) : Task.CompletedTask;
        // A call that asked for the version after it was read, as the batch was being sealed, gets the client's own read,
        // and sends its request on its own.
        if (version is { Task.IsCompleted: false }) await ReadVersionAsync(client, version, cancellationToken).ConfigureAwait(false);
        await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        // The exchange ends every call it sent; were it to fail before it could, no call may be left waiting for ever.
        if (!sending.IsCompletedSuccessfully)
        {
            foreach (JsonRpcTransport.BatchRequest request in held.Where(request => !request.IsCompleted))
            {
                if (sending.Exception?.InnerException is not { } failure)
                {
                    request.Cancel(cancellationToken);
                    continue;
                }
                request.Fail(failure);
                request.Complete();
            }
        }
        // Every call has its outcome before this returns: the batch's answers, and the requests the calls send on their own
        // after it (an emulated method's next step).
        foreach (ZabbixBatchCall call in calls) await (call.Completion ?? Task.CompletedTask).ConfigureAwait(false);
        await sending.ConfigureAwait(false);                             // the batch's failure as a whole, when it had one
    }

    // The calls that wait on the server's version write their requests into the batch when it arrives: the source runs
    // their continuations inline, here, before the batch is sealed.
    private static async Task ReadVersionAsync(ZabbixClient client, TaskCompletionSource<Version> version, CancellationToken cancellationToken)
    {
        Task<Version> read = client.GetApiVersionAsync(cancellationToken);
        await ((Task)read).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        version.TrySetFromTask(read);
    }

    // The client a call is made on: this batch's, over the transport that holds its requests, or the client itself when it
    // can't send a batch.
    private ZabbixClient Target()
    {
        ZabbixClient client = _client ?? throw Mocked();
        client.ThrowIfDisposed();
        lock (_gate)
        {
            if (_state != State.Open) throw new InvalidOperationException("The batch was sent already: add calls to another, from CreateBatch.");
            if (_transport is null) return client;
            return _batched ??= new BatchedClient(client, new Holder(this, _transport), VersionAsync);
        }
    }

    private TCall Keep<TCall>(TCall call) where TCall : ZabbixBatchCall
    {
        lock (_gate) _calls.Add(call);
        return call;
    }

    // The server's version, as a call gated on it asks: the client's own once it has read it, so the call writes its request
    // at once; else the batch's, which SendAsync reads before the batch is sealed.
    private Task<Version> VersionAsync(CancellationToken cancellationToken)
    {
        ZabbixClient client = _client ?? throw Mocked();
        if (client.ReadApiVersion is { } known) return Task.FromResult(known);
        lock (_gate)
        {
            // A call made after the batch was sent waits on the client's own read, as a call sent alone does.
            if (_state == State.Sent) return client.GetApiVersionAsync(cancellationToken);
            // Completed inline, not asynchronously: the calls waiting on it must write their requests before the batch is
            // sealed, and SendAsync completes it holding no lock.
            return (_version ??= new TaskCompletionSource<Version>(TaskCreationOptions.None)).Task;
        }
    }

    // Whether a request for the method is held for the batch: one that needs the credential, until the batch is sealed.
    private bool Holds(string method)
    {
        if (ZabbixHttp.IsAnonymous(method)) return false;
        lock (_gate) return _state != State.Sent;
    }

    // Holds the request, unless the batch was sealed since Holds said it would.
    private bool Hold(JsonRpcTransport.BatchRequest request)
    {
        lock (_gate)
        {
            if (_state == State.Sent) return false;
            _held.Add(request);
            return true;
        }
    }

    // A request that isn't held is sent on its own, under the batch's token once the batch is being sent, and its own.
    private Task<T> PassAsync<T>(Func<CancellationToken, Task<T>> send, CancellationToken own)
    {
        CancellationToken sending;
        lock (_gate) sending = _state == State.Open ? CancellationToken.None : _sending;
        if (!sending.CanBeCanceled) return send(own);
        return own.CanBeCanceled ? SendLinkedAsync(send, own, sending) : send(sending);
    }

    private static async Task<T> SendLinkedAsync<T>(Func<CancellationToken, Task<T>> send, CancellationToken own, CancellationToken sending)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(own, sending);
        return await send(either.Token).ConfigureAwait(false);
    }

    private static InvalidOperationException Mocked() => new("The batch was built for mocking, and this member is not overridden.");

    private static InvalidOperationException NoTask() => new("The lambda returned no task, so the call has no outcome.");

    /// <summary>The transport the batch's client calls through: it holds each request for the batch, or sends it on its own.</summary>
    private sealed class Holder(ZabbixBatch batch, JsonRpcTransport transport) : IZabbixTransport
    {
        public Task<TResult> SendAsync<TParameters, TResult>(
            string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, JsonTypeInfo<TResult> resultInfo, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(resultInfo);
            if (batch.Holds(method))
            {
                JsonRpcTransport.BatchRequest<TResult> request = transport.Hold(method, parameters, parametersInfo, resultInfo, cancellationToken);
                if (request.IsCompleted || batch.Hold(request)) return request.Task;
                request.Abandon();                                   // the batch was sealed as it was written
            }
            return batch.PassAsync(token => transport.SendAsync(method, parameters, parametersInfo, resultInfo, token), cancellationToken);
        }

        public Task<JsonElement> SendAsync<TParameters>(
            string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, CancellationToken cancellationToken = default)
        {
            if (batch.Holds(method))
            {
                JsonRpcTransport.BatchRequest<JsonElement> request = transport.Hold(method, parameters, parametersInfo, cancellationToken);
                if (request.IsCompleted || batch.Hold(request)) return request.Task;
                request.Abandon();                                   // the batch was sealed as it was written
            }
            return batch.PassAsync(token => transport.SendAsync(method, parameters, parametersInfo, token), cancellationToken);
        }
    }

    /// <summary>
    /// The client a batch's calls are made on: the batch's client, with its endpoint, credential and version, over the
    /// transport that holds their requests.
    /// </summary>
    private sealed class BatchedClient : ZabbixClient
    {
        private readonly Func<CancellationToken, Task<Version>> _apiVersion;

        public BatchedClient(ZabbixClient client, IZabbixTransport transport, Func<CancellationToken, Task<Version>> apiVersion)
            : base(client, transport, apiVersion)
        {
            _apiVersion = apiVersion;
        }

        public override Task<Version> GetApiVersionAsync(CancellationToken cancellationToken = default) => _apiVersion(cancellationToken);
    }
}
