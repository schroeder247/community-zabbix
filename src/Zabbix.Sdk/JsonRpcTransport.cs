// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Community.Zabbix.Diagnostics;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;

namespace Community.Zabbix;

/// <summary>
/// The JSON-RPC 2.0 transport of one named client, over the named <see cref="HttpClient"/> the factory mints. One
/// request id per transport, echoed back and checked; the envelope written straight to UTF-8 with the caller's type
/// info; the reply read once, its <c>error</c> object thrown as <see cref="ZabbixApiException"/>, its <c>result</c>
/// deserialized. A call is one <see cref="ZabbixApiTelemetry"/> operation from the first byte out to the result in hand,
/// so a reply the model cannot read is a failure on the span, the duration and the log alike.
/// </summary>
/// <remarks>
/// StreamJsonRpc, including its <c>HttpClientMessageHandler</c>, is not used. It is a JSON-RPC peer with its own request-id bookkeeping and error mapping (a server error surfaces as its
/// <c>RemoteInvocationException</c>), so the Zabbix error family would become a translation of a translation, and it adds
/// a package for what is left here once the platform's HTTP pipeline owns resilience, deadlines and the socket pool: a
/// four-member envelope and an id check.
/// </remarks>
internal sealed partial class JsonRpcTransport(
    string name,
    Uri endpoint,
    IHttpClientFactory clients,
    ZabbixCredential credential,
    IReadOnlyDictionary<string, TimeSpan> timeouts,
    TimeSpan writeTimeout,
    ILogger logger,
    ZabbixApiTelemetry telemetry,
    TimeProvider time,
    ZabbixClientActivity activity,
    ZabbixBatchOptions? batch = null) : IZabbixTransport
{
    private static readonly MediaTypeHeaderValue s_jsonRpc = new("application/json-rpc") { CharSet = "utf-8" };
    private readonly FrozenDictionary<string, TimeSpan> _timeouts = timeouts.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    private long _lastId;

    // A method's own deadline: the one ZabbixClientOptions.Timeouts names, else WriteTimeout for a method that isn't safe to
    // send twice (one the table doesn't know included). The server may commit a write after the caller stopped waiting, and
    // the gate never sends it again, so it doesn't share a retried read's short attempt.
    private bool TryGetDeadline(string method, out TimeSpan deadline)
    {
        if (_timeouts.TryGetValue(method, out deadline)) return true;
        if (ZabbixApiMethods.IsIdempotent(ZabbixApiMethod.FromWire(method))) return false;
        deadline = writeTimeout;
        return true;
    }

    /// <inheritdoc/>
    public ZabbixBatchOptions? Batch { get; } = batch;

    /// <inheritdoc/>
    public Task<TResult> SendAsync<TParameters, TResult>(
        string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, JsonTypeInfo<TResult> resultInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resultInfo);
        return ExchangeAsync(method, parameters, parametersInfo, Typed, resultInfo, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<JsonElement> SendAsync<TParameters>(
        string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, CancellationToken cancellationToken = default)
        => ExchangeAsync(method, parameters, parametersInfo, Raw, (object?)null, cancellationToken);

    /// <summary>Reads the reply's <c>result</c>, the reader on its first token.</summary>
    private delegate T ResultReader<in TState, out T>(ref Utf8JsonReader result, TState state, string method);

    // A result read by the caller's type information, which never reads a null where a value was asked for.
    private static TResult Typed<TResult>(ref Utf8JsonReader result, JsonTypeInfo<TResult> info, string method)
        => JsonSerializer.Deserialize(ref result, info) ?? throw new JsonException($"The {method} reply carries a null result where {typeof(TResult).Name} was expected.");

    // A result as the server sent it, for the raw door.
    private static JsonElement Raw(ref Utf8JsonReader result, object? state, string method) => JsonElement.ParseValue(ref result);

    private async Task<T> ExchangeAsync<TParameters, T, TState>(
        string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, ResultReader<TState, T> read, TState state, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(parametersInfo);

        long id = Interlocked.Increment(ref _lastId);
        // Written once, before the call starts: a request that cannot be written is the caller's argument, not a failed
        // call, and a renewed session sends the same bytes again (the token travels in a header).
        ReadOnlyMemory<byte> envelope = ZabbixRequestJson.Envelope(method, parameters, parametersInfo, id);
        ZabbixOperation operation = telemetry.Start(method, endpoint, id);
        ApiLog.Requesting(logger, method, id);
        bool asking = false;                                                    // waiting on the credential for a token
        bool credentialed = !ZabbixHttp.IsAnonymous(method);                    // the call carries the client's credential
        try
        {
            T result;
            // A session the server refused before running the method is renewed once: the credential forgets it, the
            // request goes again with the next token, and a second refusal is the caller's (ZabbixCredential.Invalidate).
            // Never for user.logout: logging in again only to log the new session out would end a session nobody asked for,
            // so the credential forgets the session the server says is over and the refusal is the caller's.
            for (int attempt = 0; ; attempt++)
            {
                asking = true;
                string? token = !credentialed
                    ? null
                    : await credential.GetTokenAsync(new ZabbixTokenRequestContext(this, method, time), cancellationToken).ConfigureAwait(false);
                asking = false;
                try
                {
                    result = await SendOnceAsync(method, envelope, read, state, id, token, cancellationToken).ConfigureAwait(false);
                    break;
                }
                catch (ZabbixApiException refusal) when (attempt == 0 && token is { Length: > 0 } && credential.Invalidate(token, refusal) && !IsLogout(method))
                {
                    ApiLog.SessionRenewing(logger, method, id, refusal.Kind);
                    ZabbixLayerTelemetry.Event(operation, "zabbix.api.session.renew");
                }
            }
            telemetry.Finish(operation);
            activity.Answered(time.GetTimestamp(), credentialed);
            if (logger.IsEnabled(LogLevel.Debug))
            {
                double elapsed = time.GetElapsedTime(operation.StartTimestamp).TotalMilliseconds;
                ApiLog.Replied(logger, method, id, elapsed);
            }
            return result;
        }
        catch (Exception unissued) when (asking && !(unissued is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // The credential gave no token, so nothing of this call was sent: a refused login was logged and traced once,
            // by the login's own exchange, and this call ends as the credential's failure, never as an answer it got.
            string errorType = ZabbixApiTelemetry.CredentialErrorType(unissued);
            ApiLog.Failed(logger, method, id, errorType, unissued);
            telemetry.Finish(operation, unissued, errorType);
            activity.Failed(time.GetTimestamp(), unissued);        // a refused login or second factor is the credential's refusal
            throw;
        }
        catch (ZabbixApiException refusal)
        {
            ApiLog.ApiError(logger, method, id, refusal.Code, refusal.Kind, refusal.ServerMessage ?? refusal.Message, refusal.Detail ?? "");
            telemetry.Finish(operation, refusal);
            activity.Answered(time.GetTimestamp(), credentialed, refusal);        // a refusal is the server answering
            throw;
        }
        catch (OperationCanceledException cancelled) when (cancellationToken.IsCancellationRequested)
        {
            telemetry.Finish(operation, cancelled);        // the caller stopped asking: not an error
            throw;
        }
        catch (Exception failure)
        {
            string errorType = ErrorTypeOf(failure);
            Exception surfaced = Translate(failure, $"The {method} call");
            ApiLog.Failed(logger, method, id, errorType, surfaced);
            telemetry.Finish(operation, surfaced, errorType);
            // A reply the client refused to hold or couldn't read is still the server's: the call failed, and the server is
            // there. Nothing is said of the credential, whose answer wasn't read.
            if (ZabbixClientActivity.IsAnswer(failure)) activity.Answered(time.GetTimestamp(), credentialed: false);
            else activity.Failed(time.GetTimestamp(), surfaced);
            if (ReferenceEquals(surfaced, failure)) throw;
            throw surfaced;
        }
    }

    // The error.type of a failure that isn't the server's answer: the pipeline's rejections by what they mean, a reply the
    // SDK can't read as invalid_response.
    private static string ErrorTypeOf(Exception failure) => failure switch
    {
        TimeoutRejectedException => "timeout",
        BrokenCircuitException => "circuit_open",
        RateLimiterRejectedException => "rate_limited",
        InvalidDataException => "invalid_response",
        _ => ZabbixErrorType.Of(failure),
    };

    // The resilience pipeline's own rejections are Polly's types, which derive from Exception alone: a deadline is not a
    // TimeoutException and an open circuit is not an HttpRequestException. Each is surfaced as the standard type that
    // carries its meaning, with Polly's exception inside, so the API plane throws what the framed wire throws. The subject
    // names what was sent: "The host.get call", or a batch.
    private static Exception Translate(Exception failure, string subject) => failure switch
    {
        TimeoutRejectedException timeout => new TimeoutException($"{subject} passed its deadline of {timeout.Timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} s.", timeout),
        BrokenCircuitException open => new HttpRequestException(HttpRequestError.Unknown, $"{subject} was not sent: the circuit to the server is open after repeated failures.", open),
        RateLimiterRejectedException limited => new HttpRequestException(HttpRequestError.Unknown, $"{subject} was not sent: the pipeline's concurrency limit was reached.", limited),
        _ => failure,
    };

    private async Task<T> SendOnceAsync<T, TState>(
        string method, ReadOnlyMemory<byte> envelope, ResultReader<TState, T> read, TState state,
        long id, string? token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new ReadOnlyMemoryContent(envelope) { Headers = { ContentType = s_jsonRpc } },
        };
        request.Options.Set(ZabbixHttp.Method, ZabbixApiMethod.FromWire(method));
        if (TryGetDeadline(method, out TimeSpan deadline)) request.Options.Set(ZabbixHttp.Deadline, deadline);
        if (token is { Length: > 0 }) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // The body is already in memory: the innermost handler buffered it inside the pipeline's deadlines.
        using HttpResponseMessage response = await clients.CreateClient(ZabbixHttp.GetClientName(name))
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

        // The API answers its own failures in the envelope, as 200 (a frontend that fails a call with 500 still writes its
        // error object). A failed status stands, as the HttpRequestException that carries it, unless the body is JSON and
        // this call's envelope: a gateway's 429 or 503 keeps its status whatever JSON of its own it carries.
        bool json = response.Content.Headers.ContentType?.MediaType is "application/json" or "application/json-rpc";
        ReadOnlySequence<byte> body = Unprefixed(response.Content is ZabbixBufferedContent buffered
            ? buffered.Body
            : new(await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)));   // a pipeline without the buffering handler
        if (!response.IsSuccessStatusCode && (!json || !IsTheEnvelope(body, method, id)))
        {
            // A frontend whose PHP stops on its memory_limit or max_execution_time answers 500 with nothing at all: the
            // bare status would name neither the cause nor the remedy.
            if (response.StatusCode == HttpStatusCode.InternalServerError && body.IsEmpty)
            {
                throw new HttpRequestException(HttpRequestError.Unknown,
                    $"The {method} call got HTTP 500 with no body: the frontend's PHP most often stopped on its memory_limit or max_execution_time. "
                    + "Narrow the request (its output, a limit or a filter) or raise the limit.", inner: null, HttpStatusCode.InternalServerError);
            }
            if (Redirected(response, $"The {method} call") is { } redirected) throw redirected;
            response.EnsureSuccessStatusCode();
        }
        if (!OpensAnObject(body)) throw NotTheApi($"{method} #{id.ToString(CultureInfo.InvariantCulture)}", response.Content.Headers.ContentType?.MediaType);
        return Read(body, method, id, read, state);
    }

    /// <summary>
    /// The reply past what may come before its JSON: a proxy's UTF-8 byte order mark, which the reader does not skip, and
    /// JSON's insignificant whitespace (RFC 8259, section 2). The transport and the retry gate's peek
    /// (<see cref="ZabbixTransientReply"/>) both read a reply from here, so a reply one of them reads, the other reads the same.
    /// </summary>
    /// <param name="body">The reply as it arrived.</param>
    /// <returns>The reply from its first JSON token.</returns>
    internal static ReadOnlySequence<byte> Unprefixed(ReadOnlySequence<byte> body)
    {
        var reader = new SequenceReader<byte>(body);
        reader.IsNext("\uFEFF"u8, advancePast: true);
        reader.AdvancePastAny((byte)' ', (byte)'\t', (byte)'\r', (byte)'\n');
        return reader.UnreadSequence;
    }

    // The API answers every call with a JSON object. A body that opens with anything else is not the API's: an endpoint
    // that names another of the frontend's scripts (index.php, zabbix.php) reaches its pages, which answer 200 with HTML,
    // and the reader's "'<' is an invalid start of a value" would name neither the endpoint nor the cause. (A folder is
    // the frontend's address, and ZabbixClientOptions.GetApiEndpoint has already made it api_jsonrpc.php.)
    private static bool OpensAnObject(ReadOnlySequence<byte> body) => new SequenceReader<byte>(body).TryPeek(out byte first) && first == (byte)'{';

    // Whether a reply whose status failed still speaks for this call: an object that carries the request's id, or a null id
    // with an error. Any other body, JSON or not, is the HTTP failure the status says.
    private static bool IsLogout(string method) => string.Equals(method, "user.logout", StringComparison.Ordinal);

    private static bool IsTheEnvelope(ReadOnlySequence<byte> body, string method, long id)
    {
        if (!OpensAnObject(body)) return false;
        try
        {
            return Scan(body, method, id).Answers(id);
        }
        catch (Exception unread) when (unread is InvalidDataException or JsonException)
        {
            return false;
        }
    }

    // A redirect is never followed (a followed 301 or 302 turns the POST into a GET without its body), so the status alone
    // would leave the caller to find where the frontend moved: the message names the target, without its query or user
    // info, which may carry a secret, and Data["Location"] holds the same address. Null for any other status.
    private HttpRequestException? Redirected(HttpResponseMessage response, string subject)
    {
        if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)) return null;
        if (response.Headers.Location is not { } location) return null;
        Uri target = location.IsAbsoluteUri ? location : new Uri(endpoint, location);
        string address = target.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        string status = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
        var redirected = new HttpRequestException(HttpRequestError.Unknown,
            $"{subject} got HTTP {status} ({response.StatusCode}), a redirect to {address}. "
            + "The client doesn't follow redirects: set the endpoint to the address the frontend answers at.", inner: null, response.StatusCode);
        redirected.Data["Location"] = address;
        return redirected;
    }

    // The message shows the endpoint without its query, and suggests the api_jsonrpc.php in the script's folder. The
    // subject is what was sent: "host.get #12", or a batch.
    private InvalidDataException NotTheApi(string subject, string? mediaType)
    {
        string path = endpoint.AbsolutePath;
        string address = endpoint.GetLeftPart(UriPartial.Path);
        string cause = path.EndsWith("/" + ZabbixClientOptions.ApiScript, StringComparison.OrdinalIgnoreCase)
            ? "the endpoint names api_jsonrpc.php, so something other than the frontend's API answered it"
            : $"the API is the frontend's api_jsonrpc.php, such as {new UriBuilder(address) { Path = path[..(path.LastIndexOf('/') + 1)] + ZabbixClientOptions.ApiScript }.Uri}";
        return new(string.Create(CultureInfo.InvariantCulture, $"The reply to {subject} from {address} is not JSON-RPC ({mediaType ?? "no content type"}): {cause}."));
    }

    // One pass over the buffered bytes, no document: the envelope's members are found and skipped over (Scan), then the
    // id is checked first (an error that answers another request is not this call's), then the error, then the result is
    // read in place by the caller's type info. Every member is checked for its JSON kind before it is read, so a reply of
    // the wrong shape is InvalidDataException (error.type invalid_response), never a JsonElement accessor's
    // InvalidOperationException; a reply that opens an object and then is not JSON is the reader's JsonException.
    private static T Read<T, TState>(ReadOnlySequence<byte> body, string method, long id, ResultReader<TState, T> read, TState state)
    {
        Reply reply = Scan(body, method, id);
        if (!reply.Answers(id)) throw NotTheReply(method, id, "does not carry its id");
        if (reply.HasError) throw Refusal(ref reply.Error, method, id);
        if (!reply.HasResult) throw NotTheReply(method, id, "carries neither a result nor an error");
        try
        {
            return read(ref reply.Result, state, method);
        }
        catch (JsonException unread)
        {
            // The envelope is this call's and carries a result: the server answered, and the model couldn't read it.
            ZabbixClientActivity.MarkAnswer(unread);
            throw;
        }
    }

    /// <summary>The envelope's members, found in one pass: the readers sit on the result's and the error's first tokens.</summary>
    private ref struct Reply
    {
        public Utf8JsonReader Result;
        public Utf8JsonReader Error;
        public bool HasResult;
        public bool HasError;
        public JsonTokenType EchoedKind;
        public long Echoed;

        // JSON-RPC 2.0 §5: the id is the request's; only an error may carry null, when the server could not read the request's.
        public readonly bool Answers(long id) => (EchoedKind == JsonTokenType.Number && Echoed == id) || (HasError && EchoedKind == JsonTokenType.Null);
    }

    private static Reply Scan(ReadOnlySequence<byte> body, string method, long id)
    {
        var reader = new Utf8JsonReader(body);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw NotTheReply(method, id, "is not a JSON object");

        Reply reply = default;
        bool hasId = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            // A member written twice leaves the reply's meaning to whichever a reader keeps (RFC 8259 4: names SHOULD be
            // unique); this reply is not the frontend's, which writes each once (CJsonRpc.php).
            if (reader.ValueTextEquals("result"u8))
            {
                if (reply.HasResult) throw NotTheReply(method, id, "repeats its result");
                reader.Read();
                reply.Result = reader;
                reply.HasResult = true;
            }
            else if (reader.ValueTextEquals("error"u8))
            {
                if (reply.HasError) throw NotTheReply(method, id, "repeats its error");
                reader.Read();
                reply.Error = reader;
                reply.HasError = true;
            }
            else if (reader.ValueTextEquals("id"u8))
            {
                if (hasId) throw NotTheReply(method, id, "repeats its id");
                hasId = true;
                reader.Read();
                reply.EchoedKind = reader.TokenType;
                if (reply.EchoedKind == JsonTokenType.Number && !reader.TryGetInt64(out reply.Echoed)) reply.EchoedKind = JsonTokenType.None;
            }
            else
            {
                reader.Read();
            }
            reader.Skip();
        }
        if (reader.Read()) throw NotTheReply(method, id, "has more after its envelope");       // the reader throws first on most trailing bytes
        return reply;
    }

    private static ZabbixApiException Refusal(ref Utf8JsonReader error, string method, long id)
    {
        if (error.TokenType != JsonTokenType.StartObject) throw NotTheReply(method, id, "carries an error that is not an object");
        using JsonDocument document = JsonDocument.ParseValue(ref error);
        JsonElement refusal = document.RootElement;
        int code = refusal.TryGetProperty("code", out JsonElement c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out int value) ? value : 0;
        string message = !refusal.TryGetProperty("message", out JsonElement m) || m.ValueKind == JsonValueKind.Null ? "Zabbix API error"
            : m.ValueKind == JsonValueKind.String ? m.GetString() ?? string.Empty : throw NotTheReply(method, id, "carries an error message that is not text");
        string? detail = refusal.TryGetProperty("data", out JsonElement d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
        // The error object as sent, cloned out of the document this method disposes: a data that isn't text, and the
        // debug member a frontend in debug mode adds, are kept there.
        return new ZabbixApiException(code, message, detail, method, refusal.Clone(), null);
    }

    private static InvalidDataException NotTheReply(string method, long id, string why)
        => new(string.Create(CultureInfo.InvariantCulture, $"The reply to {method} #{id} {why}."));
}
