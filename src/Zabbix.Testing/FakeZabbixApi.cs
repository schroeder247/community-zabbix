// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.Testing;

/// <summary>
/// Represents a Zabbix API that answers the API client by method, with the results and errors a test gives it, and
/// records every call. <c>UseFakeApi</c> on the client's builder puts it where the client's connection would be.
/// </summary>
/// <remarks>
/// <para>
/// The fake answers at the HTTP layer, so the client's own serialization, version gate, retries and telemetry run as they
/// do against a server. A result is written with <see cref="ZabbixJson.Options"/>, the contract the client reads the API
/// with, so a record such as <see cref="ZabbixHost"/> arrives as <c>host.get</c> would send it.
/// </para>
/// <para>
/// <c>apiinfo.version</c> answers the version the fake was made with, unless the test gives it another answer. A method
/// the test gave no answer is answered as the server answers a method it doesn't have: error <c>-32601</c>.
/// </para>
/// <para>
/// A batch (<see cref="ZabbixBatch"/>), an array of requests, is answered with an array, as the version the fake was made
/// with answers one: 7.0 and 7.4 in the order of the requests; 8.0 the calls it has no answer for first, then the calls
/// that need a session, then those that don't. A status set with <see cref="ReplyStatus"/> for one of its methods is the
/// whole batch's, and <see cref="Calls"/> still records each of its calls.
/// </para>
/// <para>
/// The fake is thread-safe: a test may set answers and read <see cref="Calls"/> while clients call it.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// var api = new FakeZabbixApi().Reply(
///     ZabbixApiMethod.HostGet,
///     new[] { new ZabbixHost { HostName = "web-01" } });
/// await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();
/// IReadOnlyList&lt;ZabbixHost&gt; hosts = await zabbix.Hosts
///     .Where(h =&gt; h.HostName == "web-01")
///     .ToListAsync();
/// </code>
/// </example>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public sealed class FakeZabbixApi
{
    private string DebuggerDisplay
    {
        get
        {
            lock (_gate) return $"FakeZabbixApi: {_replies.Count} replies, {_calls.Count} calls";
        }
    }

    private const int MethodNotFound = -32601;

    private static readonly ZabbixApiMethod s_version = new("apiinfo.version");

    private readonly Version _version;
    private readonly Lock _gate = new();
    private readonly Dictionary<ZabbixApiMethod, Func<JsonElement, string>> _replies = [];
    private readonly Dictionary<ZabbixApiMethod, HttpStatusCode> _statuses = [];
    private readonly List<ZabbixApiCall> _calls = [];

    /// <summary>Initializes a fake of the newest Zabbix version the SDK describes.</summary>
    public FakeZabbixApi()
        : this(Newest())
    {
    }

    /// <summary>Initializes a fake of a Zabbix version.</summary>
    /// <param name="version">The version <c>apiinfo.version</c> answers, such as <c>new Version(7, 0, 32)</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="version"/> is <see langword="null"/>.</exception>
    public FakeZabbixApi(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        _version = version;
        string text = string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}");
        _replies[s_version] = _ => Result(text, Writer(typeof(string)));
    }

    /// <summary>Gets every call the fake was sent, in order: its method and its parameters.</summary>
    /// <value>A copy, taken when it's read.</value>
    public IReadOnlyList<ZabbixApiCall> Calls
    {
        get
        {
            lock (_gate) return [.. _calls];
        }
    }

    /// <summary>Answers <paramref name="method"/> with <paramref name="result"/>, from now on.</summary>
    /// <typeparam name="TResult">The result's type: a type of the API model, such as <c>ZabbixHost[]</c>, or a <see cref="JsonElement"/>.</typeparam>
    /// <param name="method">The API method.</param>
    /// <param name="result">The result, written as the API client reads it.</param>
    /// <returns>The fake.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="TResult"/> isn't a type <see cref="ZabbixJson.Options"/> can write.</exception>
    public FakeZabbixApi Reply<TResult>(ZabbixApiMethod method, TResult result)
    {
        ThrowIfDefault(method);
        string written = Result(result, Writer(typeof(TResult)));
        return Set(method, _ => written);
    }

    /// <summary>Answers <paramref name="method"/> with what <paramref name="result"/> makes of each call's parameters, from now on.</summary>
    /// <typeparam name="TResult">The result's type: a type of the API model, such as <c>ZabbixHost[]</c>, or a <see cref="JsonElement"/>.</typeparam>
    /// <param name="method">The API method.</param>
    /// <param name="result">Makes the result from the call's <c>params</c>, once for each call.</param>
    /// <returns>The fake.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="TResult"/> isn't a type <see cref="ZabbixJson.Options"/> can write.</exception>
    public FakeZabbixApi Reply<TResult>(ZabbixApiMethod method, Func<JsonElement, TResult> result)
    {
        ThrowIfDefault(method);
        ArgumentNullException.ThrowIfNull(result);
        Action<Utf8JsonWriter, object?> writer = Writer(typeof(TResult));
        return Set(method, parameters => Result(result(parameters), writer));
    }

    /// <summary>Answers <paramref name="method"/> with an error, as the server writes one, from now on.</summary>
    /// <param name="method">The API method.</param>
    /// <param name="code">The error's code, such as <c>-32500</c> for an application error.</param>
    /// <param name="message">The error's message, such as <c>Application error.</c>.</param>
    /// <returns>The fake.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public FakeZabbixApi ReplyError(ZabbixApiMethod method, int code, string message)
        => ReplyError(method, code, message, null);

    /// <summary>Answers <paramref name="method"/> with an error, as the server writes one, from now on.</summary>
    /// <param name="method">The API method.</param>
    /// <param name="code">The error's code, such as <c>-32500</c> for an application error.</param>
    /// <param name="message">The error's message, such as <c>Application error.</c>.</param>
    /// <param name="data">The error's detail, such as <c>No permissions to referred object or it does not exist!</c>; none when <see langword="null"/>.</param>
    /// <returns>The fake.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public FakeZabbixApi ReplyError(ZabbixApiMethod method, int code, string message, string? data)
    {
        ThrowIfDefault(method);
        ArgumentNullException.ThrowIfNull(message);
        string written = Error(code, message, data);
        return Set(method, _ => written);
    }

    /// <summary>
    /// Answers <paramref name="method"/> with the error the server writes for <paramref name="kind"/>, from now on: its code,
    /// message and data, as <see cref="ZabbixApiException.Kind"/> reads them, so a test names the kind and not the server's text.
    /// </summary>
    /// <param name="method">The API method.</param>
    /// <param name="kind">What the error means, such as <see cref="ZabbixApiErrorKind.TokenExpired"/>.</param>
    /// <returns>The fake.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is <see cref="ZabbixApiErrorKind.Unknown"/>, which no server writes on purpose, or not a kind.</exception>
    /// <example>
    /// <code language="csharp">
    /// var api = new FakeZabbixApi().ReplyError(ZabbixApiMethod.HostGet, ZabbixApiErrorKind.TokenExpired);
    /// </code>
    /// </example>
    public FakeZabbixApi ReplyError(ZabbixApiMethod method, ZabbixApiErrorKind kind)
    {
        ThrowIfDefault(method);
        (int code, string message, string data) = ErrorOf(method, kind);
        return ReplyError(method, code, message, data);
    }

    /// <summary>
    /// Answers <paramref name="method"/> with an HTTP status and no body, from now on, as a proxy in front of the frontend or
    /// a frontend that cannot serve does: <c>503</c> is retried for a read, as the client's pipeline retries a transient
    /// failure, and a write is sent once.
    /// </summary>
    /// <param name="method">The API method.</param>
    /// <param name="status">The status, such as <see cref="HttpStatusCode.ServiceUnavailable"/>.</param>
    /// <returns>The fake.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="status"/> is a success (2xx), which carries a reply: use <see cref="Reply{TResult}(ZabbixApiMethod, TResult)"/>.</exception>
    public FakeZabbixApi ReplyStatus(ZabbixApiMethod method, HttpStatusCode status)
    {
        ThrowIfDefault(method);
        if ((int)status is >= 200 and < 300) throw new ArgumentOutOfRangeException(nameof(status), status, "A success carries a reply: use Reply.");
        lock (_gate) _statuses[method] = status;
        return this;
    }

    /// <summary>Answers one JSON-RPC request body, and records it.</summary>
    internal string Answer(string body) => AnswerWithStatus(body).Body;

    /// <summary>Answers one JSON-RPC request body, a request or a batch of them, with its HTTP status, and records each call.</summary>
    internal (HttpStatusCode Status, string Body) AnswerWithStatus(string body)
    {
        using JsonDocument request = JsonDocument.Parse(body);
        JsonElement root = request.RootElement;
        if (root.ValueKind == JsonValueKind.Array) return AnswerBatch(root);
        Received one = Receive(root);
        return one.Status == HttpStatusCode.OK ? (HttpStatusCode.OK, Respond(one).Reply) : (one.Status, string.Empty);
    }

    // An array is answered as the version the fake answers for does (CJsonRpc.php's execute): 7.0 and 7.4 answer each call in
    // turn; 8.0 answers the calls it refuses first, then those that need a session, then those that don't. A call without an
    // id runs and gets no answer, and an array with no answer to give is answered with nothing. Every call is recorded before
    // any is answered, since the fake was sent them all: a status set for one's method is then the whole array's answer.
    private (HttpStatusCode Status, string Body) AnswerBatch(JsonElement calls)
    {
        List<Received> received = [.. calls.EnumerateArray().Select(Receive)];
        if (received.Find(call => call.Status != HttpStatusCode.OK) is { } refused) return (refused.Status, string.Empty);
        var answers = new List<(string Reply, int Turn)>();
        foreach (Received call in received)
        {
            Answered one = Respond(call);
            if (one.Notification) continue;
            answers.Add((one.Reply, _version.Major < 8 ? 0 : one.Refused ? 0 : one.Anonymous ? 2 : 1));
        }
        return answers.Count == 0
            ? (HttpStatusCode.OK, string.Empty)
            : (HttpStatusCode.OK, "[" + string.Join(",", answers.OrderBy(answer => answer.Turn).Select(answer => answer.Reply)) + "]");
    }

    // One request, read and recorded: a call of a method the fake knows is recorded, with its answer and the status set for its method.
    private Received Receive(JsonElement request)
    {
        bool isObject = request.ValueKind == JsonValueKind.Object;
        string name = isObject && request.TryGetProperty("method", out JsonElement method) && method.ValueKind == JsonValueKind.String ? method.GetString() ?? string.Empty : string.Empty;
        JsonElement identifier = default;
        bool notification = !isObject || !request.TryGetProperty("id", out identifier);
        string id = notification ? "null" : identifier.GetRawText();
        JsonElement parameters = isObject && request.TryGetProperty("params", out JsonElement given) ? given.Clone() : default;
        if (!ZabbixApiMethod.TryParse(name, out ZabbixApiMethod called)) return new Received(name, null, id, parameters, notification, null, HttpStatusCode.OK);
        lock (_gate)
        {
            _calls.Add(new ZabbixApiCall { Method = called, Parameters = parameters });
            return new Received(name, called, id, parameters, notification, _replies.GetValueOrDefault(called), _statuses.GetValueOrDefault(called, HttpStatusCode.OK));
        }
    }

    // One recorded request's answer, and what decides its turn in a batch's.
    private static Answered Respond(Received call)
    {
        bool refused = call.Reply is null;
        bool anonymous = call.Method is { } method && !ZabbixApiMethods.RequiresAuthentication(method);
        string member = call.Reply is { } reply ? reply(call.Parameters) : NotFound(call.Name);
        return new Answered("{\"jsonrpc\":\"2.0\"," + member + ",\"id\":" + call.Id + "}", refused, anonymous, call.Notification);
    }

    /// <summary>One request as the fake read it.</summary>
    /// <param name="Name">The method's name, as sent.</param>
    /// <param name="Method">The method, when the name is one.</param>
    /// <param name="Id">The id's JSON, <c>null</c> for a notification.</param>
    /// <param name="Parameters">Its <c>params</c>.</param>
    /// <param name="Notification">Whether it carries no id, and so gets no answer in a batch.</param>
    /// <param name="Reply">The answer the test gave its method; none when it gave none.</param>
    /// <param name="Status">The HTTP status a status set for its method gives the whole request.</param>
    private sealed record Received(string Name, ZabbixApiMethod? Method, string Id, JsonElement Parameters, bool Notification, Func<JsonElement, string>? Reply, HttpStatusCode Status);

    /// <summary>One request's answer, and what decides its turn in a batch's.</summary>
    /// <param name="Reply">The response object.</param>
    /// <param name="Refused">Whether the fake has no answer for its method, which 8.0 answers first.</param>
    /// <param name="Anonymous">Whether its method needs no session, which 8.0 answers last.</param>
    /// <param name="Notification">Whether it carries no id, and so gets no answer in a batch.</param>
    private sealed record Answered(string Reply, bool Refused, bool Anonymous, bool Notification);

    private FakeZabbixApi Set(ZabbixApiMethod method, Func<JsonElement, string> reply)
    {
        lock (_gate) _replies[method] = reply;
        return this;
    }

    private static string Result(object? result, Action<Utf8JsonWriter, object?> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) write(writer, result);
        return "\"result\":" + Encoding.UTF8.GetString(buffer.ToArray());
    }

    // How a result of the type is written: by the contract's own metadata, or, for an array the contract has no entry for
    // (it lists the API's records and its lists, not every array of them), element by element with the element's. Anything
    // else fails with the serializer's own exception.
    private static Action<Utf8JsonWriter, object?> Writer(Type type)
    {
        if (ZabbixJson.Options.TryGetTypeInfo(type, out JsonTypeInfo? info)) return (writer, value) => JsonSerializer.Serialize(writer, value, info);
        if (type.IsSZArray && type.GetElementType() is { } element && ZabbixJson.Options.TryGetTypeInfo(element, out JsonTypeInfo? item))
        {
            return (writer, value) =>
            {
                if (value is not Array array) { writer.WriteNullValue(); return; }
                writer.WriteStartArray();
                foreach (object? one in array) JsonSerializer.Serialize(writer, one, item);
                writer.WriteEndArray();
            };
        }

        JsonTypeInfo unknown = ZabbixJson.Options.GetTypeInfo(type);                     // throws NotSupportedException
        return (writer, value) => JsonSerializer.Serialize(writer, value, unknown);
    }

    // The server's own error for a method its router doesn't know (CApiServiceFactory, "Incorrect method").
    private static string NotFound(string method) => Error(MethodNotFound, "Method not found.", $"Incorrect method \"{method}\".");

    private static string Error(int code, string message, string? data)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("code", code);
            writer.WriteString("message", message);
            if (data is not null) writer.WriteString("data", data);
            writer.WriteEndObject();
        }

        return "\"error\":" + Encoding.UTF8.GetString(buffer.ToArray());
    }

    // What the server writes for each kind (CApiService and CJsonRpc, the texts ZabbixApiException.Kind starts from).
    private static (int Code, string Message, string Data) ErrorOf(ZabbixApiMethod method, ZabbixApiErrorKind kind) => kind switch
    {
        ZabbixApiErrorKind.Validation => (-32602, "Invalid params.", "Invalid parameter \"/1\": unexpected parameter \"probe\"."),
        ZabbixApiErrorKind.NotAuthorized => (-32602, "Invalid params.", "Not authorized."),
        ZabbixApiErrorKind.SessionTerminated => (-32602, "Invalid params.", "Session terminated, re-login, please."),
        ZabbixApiErrorKind.TokenExpired => (-32500, "Application error.", "API token expired."),
        ZabbixApiErrorKind.LoginFailed => (-32500, "Application error.", "Incorrect user name or password or account is temporarily blocked."),
        ZabbixApiErrorKind.Permission => (-32500, "Application error.", $"No permissions to call \"{method.Name}\"."),
        ZabbixApiErrorKind.PermissionOrNotFound => (-32500, "Application error.", "No permissions to referred object or it does not exist!"),
        ZabbixApiErrorKind.MethodNotFound => (MethodNotFound, "Method not found.", $"Incorrect method \"{method.Name}\"."),
        ZabbixApiErrorKind.AuthorizationHeaderRefused => (-32602, "Invalid params.", $"The \"{method.Name}\" method must be called without authorization header."),
        ZabbixApiErrorKind.Transient => (-32603, "Internal error.", "The frontend could not serve the request."),
        ZabbixApiErrorKind.Database => (-32500, "Application error.", "Database error occurred."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A kind the server writes: every ZabbixApiErrorKind but Unknown."),
    };

    private static void ThrowIfDefault(ZabbixApiMethod method)
    {
        if (method.Name.Length == 0) throw new ArgumentException("The method is the default value, which names no method.", nameof(method));
    }

    // The newest version a method of the SDK's table appears in: the newest the SDK describes.
    private static Version Newest()
    {
        Version? newest = ZabbixApiMethods.All.Values.Select(method => method.Since).Max();
        return newest is null ? new Version(7, 0, 0) : new Version(newest.Major, newest.Minor, 0);
    }

    /// <summary>The handler <c>UseFakeApi</c> gives the client: every request is answered here, and nothing reaches a network.</summary>
    internal sealed class Handler(FakeZabbixApi api) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            (HttpStatusCode status, string answer) = api.AnswerWithStatus(body);
            return new HttpResponseMessage(status)
            {
                RequestMessage = request,
                Content = status == HttpStatusCode.OK ? new StringContent(answer, Encoding.UTF8, "application/json") : new ByteArrayContent([]),
            };
        }
    }
}
