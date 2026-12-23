// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Community.Zabbix.Hosting;
using Community.Zabbix.Listening;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix;

/// <summary>The passive agent's JSON context.</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(ZabbixPassiveCheckRequest))]
[JsonSerializable(typeof(ZabbixPassiveCheckResponse))]
internal sealed partial class ZabbixPassiveAgentJson : JsonSerializerContext
{
}

/// <summary>The refusal's JSON context: internal, as the refusal is.</summary>
[JsonSerializable(typeof(ZabbixPassiveCheckRefusal))]
internal sealed partial class ZabbixPassiveAgentRefusalJson : JsonSerializerContext
{
}

/// <summary>
/// Answers item keys as a listener's handler: the passive agent. Speaks both forms the server uses — the 7.x JSON
/// <c>passive checks</c> request (several keys, each with its timeout), which <see cref="ZabbixWireClient"/> sends, and the
/// classic one key per connection answered with the value or <c>ZBX_NOTSUPPORTED\0reason</c>. A supported key without a
/// value is <c>"value":null</c> in JSON, as Zabbix's agent answers it, and not supported in the classic form, which can't
/// say it.
/// </summary>
public sealed class ZabbixPassiveCheckResponder
{
    private static ReadOnlySpan<byte> NotSupported => "ZBX_NOTSUPPORTED\0"u8;

    // The classic form's reason for a supported key without a value: it has no "no value", and an empty reply is a network
    // error to the server (agent_get.c zbx_agent_handle_response), as it is from Zabbix's own agent.
    private const string NoValueYet = "The key has no value yet.";

    // Zabbix's agent's own Timeout, which a request that names none takes.
    private static readonly TimeSpan s_defaultCheckTimeout = TimeSpan.FromSeconds(3);

    // What a key's answer has, past its own timeout, to be written back: the connection's deadline is lengthened to the key's
    // timeout and this.
    private static readonly TimeSpan s_replyMargin = TimeSpan.FromSeconds(1);

    private readonly ZabbixItemDictionary _handlers;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>
    /// A passive agent answering with <paramref name="items"/>: a key may take Zabbix's 3 seconds when the request doesn't
    /// say, on the table's clock, and nothing is logged.
    /// </summary>
    /// <param name="items">The keys it answers.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    public ZabbixPassiveCheckResponder(ZabbixItemDictionary items)
        : this(items, options: null, loggers: null, time: null)
    {
    }

    /// <summary>A passive agent answering with <paramref name="items"/> as <paramref name="options"/> says, with the application's logging and clock.</summary>
    /// <param name="items">The keys it answers.</param>
    /// <param name="options">
    /// The agent's options: their <see cref="ZabbixPassiveAgentOptions.CheckTimeout"/> is how long one key may take when the
    /// request doesn't say. Zabbix's 3 seconds when <see langword="null"/>.
    /// </param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock deadlines run on; the table's when <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    public ZabbixPassiveCheckResponder(ZabbixItemDictionary items, ZabbixPassiveAgentOptions? options, ILoggerFactory? loggers, TimeProvider? time)
    {
        ArgumentNullException.ThrowIfNull(items);
        _handlers = items;
        CheckTimeout = options?.CheckTimeout ?? s_defaultCheckTimeout;
        _time = time ?? items.Time;
        _logger = (ILogger?)loggers?.CreateLogger<ZabbixPassiveCheckResponder>() ?? NullLogger<ZabbixPassiveCheckResponder>.Instance;
    }

    /// <summary>How long one key may take when the request does not say; Zabbix's agent default.</summary>
    public TimeSpan CheckTimeout { get; }

    /// <summary>
    /// The handler a <see cref="ZabbixListener"/> takes. A listener answers it within its own
    /// <see cref="ZabbixListenerOptions.Timeout"/>, so a key whose timeout is longer than what is left of it is cut off with
    /// the connection; <see cref="Conversation"/> gives each key its own.
    /// </summary>
    public ZabbixRequestCallback Handler => (request, cancellationToken) => HandleAsync(request, lengthen: null, cancellationToken);

    /// <summary>
    /// The conversation a <see cref="ZabbixListener"/> takes: the handler's answer, with the connection's deadline
    /// lengthened before each key to that key's timeout (1 to 600 seconds, or <see cref="CheckTimeout"/>) and a moment to
    /// write the reply, as Zabbix's agent gives each passive check its own timeout. It lengthens only after the peer is
    /// allowed and its request read, and only by what the request's keys may take; the listener's own deadline holds when
    /// it is later. A passive agent answers through it.
    /// </summary>
    public ZabbixConversationCallback Conversation => async (conversation, cancellationToken) =>
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ReadOnlyMemory<byte> reply = await HandleAsync(conversation.Request, conversation.ExtendDeadline, cancellationToken).ConfigureAwait(false);
        if (reply.Length > 0) await conversation.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
    };

    // The reply to a request; `lengthen` gives the connection at least that much more time, before each key.
    private async ValueTask<ReadOnlyMemory<byte>> HandleAsync(ZabbixRequest request, Action<TimeSpan>? lengthen, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> payload = request.Payload;
        if (payload.Length > 0 && payload.Span[0] == (byte)'{' && IsJson(payload.Span))
        {
            // listener.c process_passive_checks_json (8.0:54-144): JSON that is not a readable request is answered in JSON
            // with the reason; JSON that does not parse at all falls to the classic form below, as upstream reads it as a key.
            ZabbixPassiveCheckRequest? frame;
            try { frame = JsonSerializer.Deserialize(payload.Span, ZabbixPassiveAgentJson.Default.ZabbixPassiveCheckRequest); }
            catch (JsonException unreadable) { return ErrorReply($"cannot read the passive checks request: {unreadable.Message}"); }
            if (frame?.Request is not { } kind) return ErrorReply("The request has no \"request\" field.");
            if (kind != "passive checks") return ErrorReply($"The request \"{kind}\" is not one this agent answers.");
            if (frame.Data is null) return ErrorReply("The request has no \"data\" array.");
            if (frame.Data.Count == 0) return ErrorReply("The request's \"data\" array is empty.");
            var results = new List<ZabbixPassiveCheckResult>(frame.Data.Count);
            foreach (ZabbixPassiveCheckItem item in frame.Data)
            {
                if (item.Timeout is < 1 or > 600)
                {
                    results.Add(new ZabbixPassiveCheckResult(null, "The timeout is not from 1 to 600 seconds."));   // zbx_validate_item_timeout
                    continue;
                }
                TimeSpan timeout = item.Timeout is { } seconds ? TimeSpan.FromSeconds(seconds) : CheckTimeout;
                lengthen?.Invoke(timeout + s_replyMargin);                                      // each key has its own timeout, past the listener's
                ZabbixAgentAnswer answer = await AnswerAsync(item.Key, timeout, classic: false, cancellationToken).ConfigureAwait(false);
                results.Add(new ZabbixPassiveCheckResult(answer.Value, answer.Error));
            }
            return JsonSerializer.SerializeToUtf8Bytes(new ZabbixPassiveCheckResponse(ZabbixWire.AgentVersion, ZabbixWire.AgentVariant, results), ZabbixPassiveAgentJson.Default.ZabbixPassiveCheckResponse);
        }

        // The classic form: one key, the value back, or ZBX_NOTSUPPORTED followed by a NUL and the reason.
        string text = Encoding.UTF8.GetString(payload.Span).TrimEnd('\r', '\n');
        lengthen?.Invoke(CheckTimeout + s_replyMargin);
        ZabbixAgentAnswer one = await AnswerAsync(text, CheckTimeout, classic: true, cancellationToken).ConfigureAwait(false);
        return one is { Error: null, Value: { } value } ? Encoding.UTF8.GetBytes(value) : NotSupportedReply(one.Error ?? NoValueYet);
    }

    // The key's answer as the request's form sends it, logged so: the classic form answers a key without a value not supported.
    private async ValueTask<ZabbixAgentAnswer> AnswerAsync(string? text, TimeSpan timeout, bool classic, CancellationToken cancellationToken)
    {
        if (!ZabbixItemKey.TryParse(text, out ZabbixItemKey key)) return ZabbixAgentAnswer.NotSupported(default, "The item key cannot be parsed.");
        ZabbixAgentAnswer answer = await _handlers.AnswerLoggedAsync(key, timeout, _time, _logger, cancellationToken).ConfigureAwait(false);
        if (classic && answer is { IsSupported: true, Value: null }) answer = ZabbixAgentAnswer.NotSupported(key, NoValueYet);
        ListenerLog.PassiveCheckAnswered(_logger, key, !answer.IsSupported ? "not supported" : answer.Value is null ? "no value" : "a value");
        return answer;
    }

    private static ReadOnlyMemory<byte> ErrorReply(string error)
        => JsonSerializer.SerializeToUtf8Bytes(new ZabbixPassiveCheckRefusal(ZabbixWire.AgentVersion, ZabbixWire.AgentVariant, error), ZabbixPassiveAgentRefusalJson.Default.ZabbixPassiveCheckRefusal);

    private static bool IsJson(ReadOnlySpan<byte> payload)
    {
        var reader = new Utf8JsonReader(payload);
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
            reader.Skip();
            return !reader.Read();                                                          // one object, nothing after it
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static ReadOnlyMemory<byte> NotSupportedReply(string reason)
    {
        ReadOnlySpan<byte> prefix = NotSupported;
        byte[] text = Encoding.UTF8.GetBytes(reason);
        byte[] reply = new byte[prefix.Length + text.Length];
        prefix.CopyTo(reply);
        text.CopyTo(reply.AsSpan(prefix.Length));
        return reply;
    }
}
