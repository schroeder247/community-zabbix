// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Community.Zabbix.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// The JSON-RPC batch a <see cref="ZabbixBatch"/> sends: the requests of several calls as one array in one HTTP request,
/// each answer matched to its call by its id (Zabbix 8.0 answers the calls it refuses first, <c>CJsonRpc.php</c>), and each
/// call ending as it would have alone: its span, its duration sample, its log events and its outcome.
/// </summary>
internal sealed partial class JsonRpcTransport
{
    /// <summary>
    /// A request of <paramref name="method"/> held for a batch, written now with this transport's next id, as a call sent
    /// alone writes its request; its <c>result</c> is read with <paramref name="resultInfo"/> when the batch is answered.
    /// </summary>
    internal BatchRequest<TResult> Hold<TParameters, TResult>(
        string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, JsonTypeInfo<TResult> resultInfo, CancellationToken cancellationToken)
        => Write(new TypedRequest<TResult>(method, Interlocked.Increment(ref _lastId), resultInfo), parameters, parametersInfo, cancellationToken);

    /// <summary>A request of <paramref name="method"/> held for a batch, whose <c>result</c> is kept as the server sent it.</summary>
    internal BatchRequest<JsonElement> Hold<TParameters>(string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, CancellationToken cancellationToken)
        => Write(new RawRequest(method, Interlocked.Increment(ref _lastId)), parameters, parametersInfo, cancellationToken);

    // A request that can't be written is its caller's argument, as when it's sent alone: the call's outcome at once, and
    // nothing of it is sent.
    private static BatchRequest<T> Write<T, TParameters>(BatchRequest<T> request, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, CancellationToken cancellationToken)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(request.Method, "method");
            ArgumentNullException.ThrowIfNull(parametersInfo);
            request.Envelope = ZabbixRequestJson.Envelope(request.Method, parameters, parametersInfo, request.Id);
        }
        catch (Exception unwritable) when (unwritable is not OutOfMemoryException)
        {
            request.Fail(unwritable);
            request.Complete();
            return request;
        }
        request.Watch(cancellationToken);
        return request;
    }

    /// <summary>
    /// Sends <paramref name="held"/> as one JSON-RPC batch and ends each call with its answer, or every call with the batch's
    /// failure, which it then throws; when the server refused the array as a whole, each call ends with that error, and the
    /// first call's is thrown. A request its caller cancelled before the batch left isn't sent.
    /// </summary>
    /// <param name="held">The requests, in the order the calls made them; each needs the client's credential.</param>
    /// <param name="cancellationToken">Cancels the request and every call still waiting on it.</param>
    internal async Task SendBatchAsync(IReadOnlyList<BatchRequest> held, CancellationToken cancellationToken)
    {
        BatchRequest[] calls = [.. held.Where(request => !request.IsCompleted)];
        if (calls.Length == 0) return;

        // A span and a duration sample for each call, as when it's sent alone: siblings under the caller's span, as the HTTP
        // request is too. A call's duration is the whole batch's, so its span says how many calls the request carried; the
        // duration sample doesn't, so a batch adds no series.
        Activity? caller = Activity.Current;
        var operations = new ZabbixOperation[calls.Length];
        for (int i = 0; i < calls.Length; i++)
        {
            operations[i] = telemetry.Start(calls[i].Method, endpoint, calls[i].Id);
            operations[i].Activity?.SetTag(ZabbixTelemetryNames.Tags.ApiBatchSize, calls.Length);
            Activity.Current = caller;
            ApiLog.Requesting(logger, calls[i].Method, calls[i].Id);
        }
        ReadOnlyMemory<byte> body = Joined(calls);
        IReadOnlyList<ZabbixApiMethod> methods = Array.AsReadOnly(Array.ConvertAll(calls, call => ZabbixApiMethod.FromWire(call.Method)));

        Exception? whole = null;                                       // the batch's failure as a whole, every call's
        string? wholeType = null;
        bool refused = false;                                          // the server refused the array: each call holds its error
        bool asking = false;                                           // waiting on the credential for a token
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                asking = true;
                string? token = await credential.GetTokenAsync(new ZabbixTokenRequestContext(this, calls[0].Method, time), cancellationToken).ConfigureAwait(false);
                asking = false;
                refused = await SendBatchOnceAsync(calls, methods, body, token, cancellationToken).ConfigureAwait(false);
                // Every call refused for its session: none of them ran (8.0 authenticates the batch once, 7.x each call before
                // its method), so a credential that can renews the session once, as for a call sent alone; and as for one,
                // never when the batch holds user.logout, whose new session it would end: the session is forgotten, and each
                // call ends with its refusal.
                if (attempt == 0 && token is { Length: > 0 } && SessionRefusal(calls) is { } refusal && credential.Invalidate(token, refusal)
                    && !Array.Exists(calls, call => IsLogout(call.Method)))
                {
                    for (int i = 0; i < calls.Length; i++)
                    {
                        ApiLog.SessionRenewing(logger, calls[i].Method, calls[i].Id, refusal.Kind);
                        ZabbixLayerTelemetry.Event(operations[i], "zabbix.api.session.renew");
                    }
                    continue;
                }
                break;
            }
        }
        catch (Exception unissued) when (asking && !(unissued is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // The credential gave no token, so nothing of the batch was sent: each call ends as the credential's failure.
            whole = unissued;
            wholeType = ZabbixApiTelemetry.CredentialErrorType(unissued);
        }
        catch (OperationCanceledException cancelled) when (cancellationToken.IsCancellationRequested)
        {
            whole = cancelled;                                           // the caller stopped asking: not an error
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            wholeType = ErrorTypeOf(failure);
            whole = Translate(failure, $"The batch of {Calls(calls.Length)}");
        }

        bool stopped = whole is OperationCanceledException && cancellationToken.IsCancellationRequested;
        long now = time.GetTimestamp();
        for (int i = 0; i < calls.Length; i++)
        {
            if (whole is not null) calls[i].Fail(whole);
            Finish(operations[i], calls[i], stopped, wholeType, now);
        }
        foreach (BatchRequest call in calls)
        {
            if (stopped) call.Cancel(cancellationToken);
            else call.Complete();
        }
        if (whole is not null) ExceptionDispatchInfo.Throw(whole);
        if (refused && calls[0].Failure is { } first) ExceptionDispatchInfo.Throw(first);
    }

    // One call's end, as ExchangeAsync ends a call sent alone: its span and duration sample, its log event, and the outcome
    // the client's health check reads.
    private void Finish(in ZabbixOperation operation, BatchRequest call, bool stopped, string? wholeType, long now)
    {
        if (stopped || call.IsCompleted)
        {
            // The caller stopped waiting, for the batch or for this call alone: not an error.
            telemetry.Finish(operation, call.Failure as OperationCanceledException ?? new OperationCanceledException("The call's own token ended its wait."));
            return;
        }
        switch (call.Failure)
        {
            case null:
                telemetry.Finish(operation);
                activity.Answered(now, credentialed: true);
                if (logger.IsEnabled(LogLevel.Debug))
                {
                    double elapsed = time.GetElapsedTime(operation.StartTimestamp).TotalMilliseconds;
                    ApiLog.Replied(logger, call.Method, call.Id, elapsed);
                }
                break;
            case ZabbixApiException refusal when wholeType is null:
                if (logger.IsEnabled(LogLevel.Warning)) ApiLog.ApiError(logger, call.Method, call.Id, refusal.Code, refusal.Kind, refusal.ServerMessage ?? refusal.Message, refusal.Detail ?? "");
                telemetry.Finish(operation, refusal);
                activity.Answered(now, credentialed: true, refusal);                // a refusal is the server answering
                break;
            case Exception failure:
                string errorType = wholeType ?? ErrorTypeOf(failure);
                ApiLog.Failed(logger, call.Method, call.Id, errorType, failure);
                telemetry.Finish(operation, failure, errorType);
                // As for a call sent alone: a reply too large to hold, or an answer of the batch's array the model
                // couldn't read, is still the server answering.
                if (ZabbixClientActivity.IsAnswer(failure) || (wholeType is null && failure is JsonException)) activity.Answered(now, credentialed: false);
                else activity.Failed(now, failure);
                break;
        }
    }

    // One attempt: the batch's request and its reply, each call's answer read into it. Answers whether the server refused the
    // array as a whole, each call then holding its error; throws when the batch failed as a whole.
    private async Task<bool> SendBatchOnceAsync(
        BatchRequest[] calls, IReadOnlyList<ZabbixApiMethod> methods, ReadOnlyMemory<byte> body, string? token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new ReadOnlyMemoryContent(body) { Headers = { ContentType = s_jsonRpc } },
        };
        // The retry gate reads one method: a write's when the batch holds one, so a batch that holds a write is never sent
        // again once it may have reached the server, and a batch of reads is retried as a read is. A handler reads them all.
        BatchRequest decisive = Array.Find(calls, call => !ZabbixApiMethods.IsIdempotent(ZabbixApiMethod.FromWire(call.Method))) ?? calls[0];
        request.Options.Set(ZabbixHttp.Method, ZabbixApiMethod.FromWire(decisive.Method));
        request.Options.Set(ZabbixHttp.BatchMethods, methods);
        SetDeadline(request, calls);
        if (token is { Length: > 0 }) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // The body is already in memory: the innermost handler buffered it inside the pipeline's deadlines.
        using HttpResponseMessage response = await clients.CreateClient(ZabbixHttp.GetClientName(name))
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

        // As for one call: a failed status stands, unless its body is JSON and answers the batch.
        bool json = response.Content.Headers.ContentType?.MediaType is "application/json" or "application/json-rpc";
        ReadOnlySequence<byte> reply = Unprefixed(response.Content is ZabbixBufferedContent buffered
            ? buffered.Body
            : new(await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)));
        if (!response.IsSuccessStatusCode && (!json || !AnswersABatch(reply)))
        {
            // The whole batch runs in one PHP request, under one memory_limit and one max_execution_time.
            if (response.StatusCode == HttpStatusCode.InternalServerError && reply.IsEmpty)
            {
                throw new HttpRequestException(HttpRequestError.Unknown,
                    $"The batch of {Calls(calls.Length)} got HTTP 500 with no body: the frontend's PHP most often stopped on its memory_limit or max_execution_time, which bound the whole batch. "
                    + "Send fewer or narrower calls in a batch, or raise the limit.", inner: null, HttpStatusCode.InternalServerError);
            }
            if (Redirected(response, $"The batch of {Calls(calls.Length)}") is { } redirected) throw redirected;
            response.EnsureSuccessStatusCode();
        }
        return ReadBatch(reply, calls, response.Content.Headers.ContentType?.MediaType);
    }

    // The reply is read whole before a call's answer is taken from it: an array of answers matched by id, or one error for the
    // array as a whole. Anything else isn't the batch's answer, and every call fails with that.
    private bool ReadBatch(ReadOnlySequence<byte> reply, BatchRequest[] calls, string? mediaType)
    {
        foreach (BatchRequest call in calls) call.Reset();
        string batch = $"the batch of {Calls(calls.Length)}";
        if (reply.IsEmpty)
        {
            // api_jsonrpc.php answers an exception no method caught with -32603 only for a request with an id at its top,
            // which an array hasn't: the frontend stopped while it ran the calls, after those before had committed.
            throw new InvalidDataException($"The reply to {batch} is empty: the frontend stopped while it ran the calls, so those before the failure may have run. The frontend's log names the failure.");
        }
        new SequenceReader<byte>(reply).TryPeek(out byte first);
        if (first == (byte)'{')
        {
            // One answer for an array is the server's refusal of the array itself, with a null id (JSON-RPC 2.0, section 6).
            if (!IsRefusal(reply)) throw new InvalidDataException($"The reply to {batch} is one answer, not an array of them.");
            foreach (BatchRequest call in calls) call.Read(reply);
            return true;
        }
        if (first != (byte)'[') throw NotTheApi(batch, mediaType);

        Dictionary<long, BatchRequest> sent = calls.ToDictionary(call => call.Id);
        HashSet<long> answered = [];
        ReadOnlySequence<byte> unread = default;                        // an error with a null id: a request the server couldn't read
        int unreadCount = 0;
        var reader = new Utf8JsonReader(reply);
        reader.Read();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) throw new InvalidDataException($"The reply to {batch} holds an answer that is not an object.");
            long start = reader.TokenStartIndex;
            reader.Skip();
            ReadOnlySequence<byte> answer = reply.Slice(start, reader.BytesConsumed - start);
            (JsonTokenType kind, long id, bool error) = IdOf(answer);
            if (kind == JsonTokenType.Number && sent.TryGetValue(id, out BatchRequest? call))
            {
                if (!answered.Add(id)) throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The reply to {batch} answers #{id} twice."));
                call.Read(answer);
            }
            else if (kind == JsonTokenType.Null && error)
            {
                unread = answer;
                unreadCount++;
            }
            else
            {
                throw new InvalidDataException($"The reply to {batch} answers a request the batch didn't send.");
            }
        }
        BatchRequest[] unanswered = [.. calls.Where(call => !call.Answered)];
        foreach (BatchRequest call in unanswered)
        {
            // An error with a null id answers the one request the server couldn't read, when one call has no other answer.
            if (unanswered.Length == 1 && unreadCount == 1) call.Read(unread);
            else call.Fail(new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The reply to {batch} carries no answer to {call.Method} #{call.Id}.")));
        }
        return false;
    }

    // A failed status's body that speaks for the batch: an array of answers, or the server's refusal of the array.
    private static bool AnswersABatch(ReadOnlySequence<byte> reply)
        => new SequenceReader<byte>(reply).TryPeek(out byte first) && (first == (byte)'[' || (first == (byte)'{' && IsRefusal(reply)));

    private static bool IsRefusal(ReadOnlySequence<byte> reply)
    {
        try
        {
            (JsonTokenType kind, _, bool error) = IdOf(reply);
            return error && kind == JsonTokenType.Null;
        }
        catch (JsonException)
        {
            return false;                                                // not JSON: the status, or the reader, says what it is
        }
    }

    // The id an answer carries, and whether it's an error, without reading the rest: the call it answers reads it whole, as a
    // reply to a call sent alone is read.
    private static (JsonTokenType Kind, long Id, bool Error) IdOf(ReadOnlySequence<byte> answer)
    {
        var reader = new Utf8JsonReader(answer);
        reader.Read();
        JsonTokenType kind = JsonTokenType.None;
        long id = 0;
        bool error = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool isId = reader.ValueTextEquals("id"u8);
            error |= reader.ValueTextEquals("error"u8);
            reader.Read();
            if (isId)
            {
                kind = reader.TokenType;
                if (kind == JsonTokenType.Number && !reader.TryGetInt64(out id)) kind = JsonTokenType.None;
            }
            reader.Skip();
        }
        return (kind, id, error);
    }

    // The refusal every call met when the server refused the batch's session before running any of them, else null: a call
    // that ran, or met anything else, makes sending the batch again unsafe.
    private static ZabbixApiException? SessionRefusal(BatchRequest[] calls)
        => calls[0].Failure is ZabbixApiException first
           && Array.TrueForAll(calls, call => call.Failure is ZabbixApiException { Kind: ZabbixApiErrorKind.NotAuthorized or ZabbixApiErrorKind.SessionTerminated })
            ? first
            : null;

    // Zabbix runs a batch's calls one after another in its one request (CJsonRpc::execute, 7.0 to 8.0), so the batch may
    // take what they would take one after another: the sum of their deadlines. That one request is also what PHP's
    // max_execution_time ends as a whole, so the sum stops at ZabbixHttp.BatchCeiling, or at the longest deadline one of
    // the calls has when that is longer: 200 host.create wait 300 seconds and not 20 000. A method
    // ZabbixClientOptions.Timeouts names and a write bring their own (TryGetDeadline); each other call brings the
    // configured attempt and total timeouts, which only the pipeline knows, so the request carries their count and the
    // pipeline adds them.
    private void SetDeadline(HttpRequestMessage request, BatchRequest[] calls)
    {
        TimeSpan named = TimeSpan.Zero;
        TimeSpan longest = TimeSpan.Zero;
        int unnamed = 0;
        foreach (BatchRequest call in calls)
        {
            if (!TryGetDeadline(call.Method, out TimeSpan deadline))
            {
                unnamed++;
                continue;
            }
            named = ZabbixHttp.Plus(named, deadline, 1);
            if (deadline > longest) longest = deadline;
        }
        if (unnamed == 0) request.Options.Set(ZabbixHttp.Deadline, ZabbixHttp.BatchDeadlineOf(named, longest, TimeSpan.Zero, 0));
        else request.Options.Set(ZabbixHttp.BatchDeadline, (named, longest, unnamed));
    }

    // The array the requests make: each envelope as it was written, in the order the calls made them.
    private static ReadOnlyMemory<byte> Joined(BatchRequest[] calls)
    {
        int length = calls.Length + 1;                                  // the brackets and the commas between the requests
        foreach (BatchRequest call in calls) length += call.Envelope.Length;
        byte[] body = new byte[length];
        int at = 0;
        body[at++] = (byte)'[';
        for (int i = 0; i < calls.Length; i++)
        {
            if (i > 0) body[at++] = (byte)',';
            calls[i].Envelope.Span.CopyTo(body.AsSpan(at));
            at += calls[i].Envelope.Length;
        }
        body[at] = (byte)']';
        return body;
    }

    private static string Calls(int count) => count == 1 ? "1 call" : string.Create(CultureInfo.InvariantCulture, $"{count} calls");

    /// <summary>
    /// One request held for a batch: its method, its id and its envelope, and the outcome its answer gives the call, kept
    /// until the batch is done with it (a renewed session sends the batch again) and then given to the call.
    /// </summary>
    /// <param name="method">The method, as the call wrote it.</param>
    /// <param name="id">Its id, this transport's next.</param>
    internal abstract class BatchRequest(string method, long id)
    {
        public string Method { get; } = method;

        public long Id { get; } = id;

        /// <summary>The request as it goes in the array.</summary>
        public ReadOnlyMemory<byte> Envelope { get; set; }

        /// <summary>What the call failed with, read from its answer or the batch's failure; null once a result was read.</summary>
        public Exception? Failure { get; private protected set; }

        /// <summary>Whether the reply answered the call, or the batch ended it.</summary>
        public bool Answered { get; private protected set; }

        /// <summary>Whether the call has its outcome already: its request couldn't be written, or its own token ended its wait.</summary>
        public abstract bool IsCompleted { get; }

        /// <summary>Reads the call's answer, a result or an error, into its outcome; never throws.</summary>
        public abstract void Read(ReadOnlySequence<byte> answer);

        /// <summary>Gives the call a failure that isn't its answer: the batch's, or none at all.</summary>
        public void Fail(Exception failure)
        {
            Failure = failure;
            Answered = true;
        }

        /// <summary>Forgets an outcome read from an answer the batch sends again.</summary>
        public void Reset()
        {
            Failure = null;
            Answered = false;
        }

        /// <summary>Gives the call its outcome.</summary>
        public abstract void Complete();

        /// <summary>Ends the call as cancelled by the batch's token.</summary>
        public abstract void Cancel(CancellationToken cancellationToken);
    }

    /// <summary>A held request whose call returns a <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The result's type, as the call reads it.</typeparam>
    /// <param name="method">The method, as the call wrote it.</param>
    /// <param name="id">Its id, this transport's next.</param>
    internal abstract class BatchRequest<T>(string method, long id) : BatchRequest(method, id)
    {
        private readonly TaskCompletionSource<T> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenRegistration _watch;
        private Task<T>? _result;                                     // the result read from the answer, once read

        /// <summary>The call's outcome, as the transport's <c>SendAsync</c> returns it for a call sent alone.</summary>
        public Task<T> Task => _outcome.Task;

        public override bool IsCompleted => _outcome.Task.IsCompleted;

        public override void Read(ReadOnlySequence<byte> answer)
        {
            try
            {
                _result = System.Threading.Tasks.Task.FromResult(ReadResult(answer));
                Failure = null;
            }
            catch (Exception unread) when (unread is not OutOfMemoryException)
            {
                Failure = unread;                                        // its error object, or an answer it can't read: this call's alone
            }
            Answered = true;
        }

        public override void Complete()
        {
            _watch.Dispose();
            if (Failure is null && _result is not null) _outcome.TrySetFromTask(_result);
            else _outcome.TrySetException(Failure ?? new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The batch carried no answer to {Method} #{Id}.")));
        }

        public override void Cancel(CancellationToken cancellationToken)
        {
            _watch.Dispose();
            _outcome.TrySetCanceled(cancellationToken);
        }

        /// <summary>
        /// The call's own token ends its wait at once; the batch's request goes on for the others, so the server may still run
        /// it. A token cancelled already ends it here, and the request isn't sent.
        /// </summary>
        public void Watch(CancellationToken cancellationToken)
        {
            if (cancellationToken.CanBeCanceled)
                _watch = cancellationToken.UnsafeRegister(static (state, token) => (state as BatchRequest<T>)?._outcome.TrySetCanceled(token), this);
        }

        /// <summary>Lets go of a request the batch didn't take: the batch was sent as it was written, so the call sends it on its own.</summary>
        public void Abandon() => _watch.Dispose();

        /// <summary>Reads the call's answer as a reply to a call sent alone is read: its id, then its error or its result.</summary>
        protected abstract T ReadResult(ReadOnlySequence<byte> answer);
    }

    private sealed class TypedRequest<T>(string method, long id, JsonTypeInfo<T> info) : BatchRequest<T>(method, id)
    {
        protected override T ReadResult(ReadOnlySequence<byte> answer) => JsonRpcTransport.Read(answer, Method, Id, Typed, info);
    }

    private sealed class RawRequest(string method, long id) : BatchRequest<JsonElement>(method, id)
    {
        protected override JsonElement ReadResult(ReadOnlySequence<byte> answer) => JsonRpcTransport.Read(answer, Method, Id, Raw, (object?)null);
    }
}
