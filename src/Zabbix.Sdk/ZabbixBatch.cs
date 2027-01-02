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
/// A batch is sent once. Until then it holds each call's request, and a registration on the call's cancellation token, so
/// dispose it, as <c>await using</c> does: a batch disposed before it was sent sends nothing, and its calls end as
/// cancelled. A client whose transport isn't the SDK's, such as a subclass that replaces it in a test, gives a batch whose
/// calls run on the client itself, at once.
/// </para>
/// <para>
/// A batch is thread-safe: several threads may add calls to it, until one sends it.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using ZabbixBatch batch = zabbix.CreateBatch();
/// var groups = batch.Add(z =&gt; z.HostGroups.Where(g =&gt; g.Name == "Linux servers").ToListAsync());
/// var templates = batch.Add(z =&gt; z.Templates
///     .Where(t =&gt; t.HostName == "Linux by Zabbix agent")
///     .ToListAsync());
/// await batch.SendAsync();
///
/// ZabbixHostId hostId = await zabbix.Hosts.CreateAsync(
///     "web-03",
///     [groups.Value[0].GroupId!.Value],
///     h =&gt; h.Templates = [templates.Value[0].TemplateId!.Value]);
/// </code>
/// </example>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public class ZabbixBatch : IDisposable, IAsyncDisposable
{
    // The token a request of a batch disposed before it was sent ends with.
    private static readonly CancellationToken s_dropped = new(canceled: true);

    private readonly ZabbixClient? _client;
    private readonly JsonRpcTransport? _transport;                      // null: the client can't send a batch, so each call runs on it
    private readonly Lock _gate = new();
    private readonly List<ZabbixBatchCall> _calls = [];
    private readonly List<JsonRpcTransport.BatchRequest> _held = [];
    private ZabbixBatchCall[]? _listed;                                  // what Calls last gave, until a call is added
    private ZabbixClient? _batched;                                      // the client the calls are made on, made at the first
    private TaskCompletionSource<Version>? _version;                    // the version calls wait for, when the client hasn't read it
    private CancellationToken _sending;
    private State _state;
    private bool _disposed;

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
            lock (_gate) return $"batch of {_calls.Count} calls, {(_state != State.Open ? "sent" : _disposed ? "disposed" : "not sent")}";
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
    /// <exception cref="ObjectDisposedException">The client or the batch was disposed.</exception>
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
    /// <param name="apiCall">Makes the call: <c>z =&gt; z.Hosts.Where(h =&gt; h.HostName == "web-01").ToListAsync()</c>. Make it on the client it's given, not on another.</param>
    /// <returns>The call, which has its result or its error once the batch was sent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="apiCall"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The batch was sent, or the lambda returned no task.</exception>
    /// <exception cref="ObjectDisposedException">The client or the batch was disposed.</exception>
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

    /// <summary>Gets the calls added to the batch, in the order they were added, so their outcomes can be read in one loop.</summary>
    /// <value>The calls as they are now: one added afterwards isn't in the list.</value>
    /// <example>
    /// <code language="csharp">
    /// await batch.SendAsync();
    /// foreach (ZabbixBatchCall call in batch.Calls)
    ///     if (call.Exception is { } failure)
    ///         Console.WriteLine(failure.Message);
    /// </code>
    /// </example>
    public virtual IReadOnlyList<ZabbixBatchCall> Calls
    {
        get
        {
            lock (_gate) return _listed ??= [.. _calls];
        }
    }

    /// <summary>
    /// Sends the requests the calls made, as one JSON-RPC batch in one request, and returns when every call has its outcome.
    /// When a call waits on the server's version and the client hasn't read it yet, the version is read first.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request and every call still waiting on it, and the requests the calls make on their own after it.</param>
    /// <returns>A task that completes when every call has its outcome.</returns>
    /// <exception cref="InvalidOperationException">The batch was sent already: a batch is sent once.</exception>
    /// <exception cref="ObjectDisposedException">The client or the batch was disposed.</exception>
    /// <exception cref="HttpRequestException">The batch, or the read of the server's version before it, could not be sent, or the server answered it with an HTTP failure status. Every call fails with it.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the batch's deadline, the sum of its calls' deadlines, since Zabbix runs them one after another, up to 300 seconds or the longest deadline one of its calls has. Every call fails with it.</exception>
    /// <exception cref="InvalidDataException">The reply is not the answer to the batch, or it's empty because the frontend stopped while it ran the calls. Every call fails with it.</exception>
    /// <exception cref="ZabbixApiException">The server refused the batch as a whole: every call fails with its error, and this is the first call's.</exception>
    /// <remarks>
    /// <para>
    /// A call's own error doesn't make this throw: each call's <see cref="ZabbixBatchCall{TResult}.Value"/> throws its own.
    /// A batch with nothing to send sends nothing.
    /// </para>
    /// <para>
    /// A read of the version that fails fails the batch as a whole: nothing more is sent, every call fails with what the
    /// read threw, and so does this.
    /// </para>
    /// </remarks>
    public virtual Task SendAsync(CancellationToken cancellationToken = default)
    {
        ZabbixClient client = _client ?? throw Mocked();
        client.ThrowIfDisposed();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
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
        // A read of the version that failed is the batch's failure as a whole: the calls waiting on it fail with it, and the
        // others aren't sent to a server that just didn't answer.
        Exception? unread = version is null ? null : await ReadVersionAsync(client, version, cancellationToken).ConfigureAwait(false);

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
        Task sending = unread is not null ? Task.FromException(unread)
            : held.Length > 0 && _transport is not null ? _transport.SendBatchAsync(held, cancellationToken)
            : Task.CompletedTask;
        // A call that asked for the version after it was read, as the batch was being sealed, gets the client's own read,
        // and sends its request on its own.
        if (version is { Task.IsCompleted: false }) _ = await ReadVersionAsync(client, version, cancellationToken).ConfigureAwait(false);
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
    // their continuations inline, here, before the batch is sealed. Answers what the read failed with, unless the batch's
    // own token stopped it, which then stops the batch's request too.
    private static async Task<Exception?> ReadVersionAsync(ZabbixClient client, TaskCompletionSource<Version> version, CancellationToken cancellationToken)
    {
        Task<Version> read = AskAsync(client, cancellationToken);
        await ((Task)read).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        version.TrySetFromTask(read);
        return read.IsCompletedSuccessfully || cancellationToken.IsCancellationRequested ? null : read.Exception?.InnerException ?? new TaskCanceledException(read);

        // What the client throws before it returns its task is the read's failure too.
        static async Task<Version> AskAsync(ZabbixClient client, CancellationToken cancellationToken)
            => await client.GetApiVersionAsync(cancellationToken).ConfigureAwait(false);
    }

    // The client a call is made on: this batch's, over the transport that holds its requests, or the client itself when it
    // can't send a batch.
    private ZabbixClient Target()
    {
        ZabbixClient client = _client ?? throw Mocked();
        client.ThrowIfDisposed();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state != State.Open) throw new InvalidOperationException("The batch was sent already: add calls to another, from CreateBatch.");
            if (_transport is null) return client;
            return _batched ??= new BatchedClient(client, new Holder(this, _transport), VersionAsync);
        }
    }

    private TCall Keep<TCall>(TCall call) where TCall : ZabbixBatchCall
    {
        lock (_gate)
        {
            _calls.Add(call);
            _listed = null;
        }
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

    // Holds the request, unless the batch was sealed since Holds said it would. A batch disposed before it was sent takes
    // nothing more, and sends nothing: the request ends as cancelled.
    private bool Hold(JsonRpcTransport.BatchRequest request)
    {
        lock (_gate)
        {
            if (_state == State.Sent) return false;
            if (!Dropped)
            {
                _held.Add(request);
                return true;
            }
        }
        request.Cancel(CancellationToken.None);
        return true;
    }

    // A request that isn't held is sent on its own, under the batch's token once the batch is being sent, and its own; a
    // batch disposed before it was sent sends nothing more.
    private Task<T> PassAsync<T>(Func<CancellationToken, Task<T>> send, CancellationToken own)
    {
        CancellationToken sending;
        lock (_gate)
        {
            if (Dropped) return Task.FromCanceled<T>(s_dropped);
            sending = _state == State.Open ? CancellationToken.None : _sending;
        }
        if (!sending.CanBeCanceled) return send(own);
        return own.CanBeCanceled ? SendLinkedAsync(send, own, sending) : send(sending);
    }

    private static async Task<T> SendLinkedAsync<T>(Func<CancellationToken, Task<T>> send, CancellationToken own, CancellationToken sending)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(own, sending);
        return await send(either.Token).ConfigureAwait(false);
    }

    // Disposed before it was sent: read under the gate.
    private bool Dropped => _disposed && _state == State.Open;

    /// <summary>
    /// Releases the batch. A batch that wasn't sent sends nothing: each call it holds ends as cancelled and lets go of its
    /// cancellation token, so a long-lived token, such as a worker's <c>stoppingToken</c>, keeps nothing of it; a call ends
    /// on the thread pool, just after this returns. Once <see cref="SendAsync"/> was called, it gives every call its
    /// outcome, and this changes nothing.
    /// </summary>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the batch as <see cref="Dispose()"/> does, and returns once every call has its outcome, so after
    /// <c>await using</c> each call's <see cref="ZabbixBatchCall.IsCompleted"/> is <see langword="true"/>.
    /// </summary>
    /// <returns>When every call has its outcome.</returns>
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the batch holds; see <see cref="Dispose()"/>.</summary>
    /// <param name="disposing">Whether this is <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing) Release();
    }

    /// <summary>Releases what the batch holds and waits for every call's outcome; see <see cref="DisposeAsync"/>.</summary>
    /// <returns>When every call has its outcome.</returns>
    protected virtual ValueTask DisposeAsyncCore() => ReleaseAsync();

    private async ValueTask ReleaseAsync()
    {
        Release();
        ZabbixBatchCall[] calls;
        lock (_gate) calls = [.. _calls];
        foreach (ZabbixBatchCall call in calls) await (call.Completion ?? Task.CompletedTask).ConfigureAwait(false);
    }

    // Marks the batch disposed. One not sent yet sends nothing: each request it holds ends as cancelled and lets go of its
    // token, and a call waiting on the version stops waiting.
    private void Release()
    {
        JsonRpcTransport.BatchRequest[] held;
        TaskCompletionSource<Version>? version;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_state != State.Open) return;                            // being sent, or sent: SendAsync ends every call
            held = [.. _held];
            _held.Clear();
            version = _version;
        }
        // Holding no lock: a call waiting on the version goes on here, as when SendAsync reads it, and ends cancelled.
        foreach (JsonRpcTransport.BatchRequest request in held) request.Cancel(CancellationToken.None);
        version?.TrySetCanceled();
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
