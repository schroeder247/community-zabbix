// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Community.Zabbix.Storage;
using Community.Zabbix.Listening;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix;

/// <summary>
/// One row of a trapper frame, as upstream reads every row of <c>sender data</c> and <c>agent data</c> alike
/// (<c>proxy.c</c> <c>parse_history_data_row_value</c>): <c>clock</c>/<c>ns</c> are optional and default to arrival,
/// <c>state</c> 1 makes <c>value</c> the not-supported reason, and <c>id</c> is an agent's value id in its session. A
/// sender names the item by <c>host</c> and <c>key</c>; an agent of 4.4 or later by <c>itemid</c>, its host at the
/// frame. <c>host</c>, <c>key</c> and <c>value</c> are read as upstream reads them: any scalar's text
/// (<see cref="ZabbixScalarTextConverter"/>).
/// </summary>
/// <param name="Host">The host, for a row named by host and key.</param>
/// <param name="Key">The item key, for a row named by host and key.</param>
/// <param name="Value">The value, or the not-supported reason; <see langword="null"/> when the row carries none.</param>
/// <param name="Clock">Unix seconds, 0 to 2^31-1 as upstream reads them (a row outside fails); arrival when absent.</param>
/// <param name="Ns">Nanoseconds within the second.</param>
/// <param name="ItemId">The item, for an agent's row named by id.</param>
/// <param name="Id">The agent's value id in its session, which the receiver de-duplicates on.</param>
/// <param name="State">1 when the item is not supported.</param>
internal sealed record ZabbixTrapperItem(
    [property: JsonPropertyName("host"), JsonConverter(typeof(ZabbixScalarTextConverter))] string? Host,
    [property: JsonPropertyName("key"), JsonConverter(typeof(ZabbixScalarTextConverter))] string? Key,
    [property: JsonPropertyName("value"), JsonConverter(typeof(ZabbixScalarTextConverter))] string? Value,
    [property: JsonPropertyName("clock")] long? Clock,
    [property: JsonPropertyName("ns")] int? Ns,
    [property: JsonPropertyName("itemid")] ulong? ItemId = null,
    [property: JsonPropertyName("id")] long? Id = null,
    [property: JsonPropertyName("state")] int? State = null)
{
    // What a log item's row says beside its value, read as upstream reads it: a number that isn't one is none.
    [JsonPropertyName("timestamp"), JsonInclude, JsonConverter(typeof(ZabbixScalarTextConverter))]
    internal string? Timestamp { get; init; }

    [JsonPropertyName("source"), JsonInclude, JsonConverter(typeof(ZabbixScalarTextConverter))]
    internal string? Source { get; init; }

    [JsonPropertyName("severity"), JsonInclude, JsonConverter(typeof(ZabbixScalarTextConverter))]
    internal string? Severity { get; init; }

    [JsonPropertyName("eventid"), JsonInclude, JsonConverter(typeof(ZabbixScalarTextConverter))]
    internal string? EventId { get; init; }

    [JsonPropertyName("lastlogsize"), JsonInclude, JsonConverter(typeof(ZabbixScalarTextConverter))]
    internal string? LastLogSize { get; init; }

    [JsonPropertyName("mtime"), JsonInclude, JsonConverter(typeof(ZabbixScalarTextConverter))]
    internal string? ModifiedTime { get; init; }

    /// <summary>
    /// The row's log details, or <see langword="null"/> when it has none. Zeros and empty texts are none, as upstream writes
    /// neither; and a not-supported row's position is ignored (<c>parse_history_data_row_value</c>).
    /// </summary>
    internal ZabbixLogDetails? ReadLog()
    {
        if (Timestamp is null && Source is null && Severity is null && EventId is null && LastLogSize is null) return null;
        long? position = State == 1 ? null : Number(LastLogSize);
        return ZabbixLogDetails.OrNone(new ZabbixLogDetails
        {
            Timestamp = Number(Timestamp) is > 0 and <= int.MaxValue and var seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null,
            Source = Source is { Length: > 0 } ? Source : null,
            Severity = Number(Severity) is > 0 and <= int.MaxValue and var severity ? (int)severity : null,
            EventId = Number(EventId) is > 0 and var id ? id : null,
            LastLogSize = position,
            ModifiedTime = position is null ? null : DateTimeOffset.FromUnixTimeSeconds(Number(ModifiedTime) is > 0 and <= int.MaxValue and var modified ? modified : 0),
        });
    }

    private static long? Number(string? text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number : null;
}

/// <summary>
/// The frame a sender or an active agent sends: <c>{"request":"sender data","data":[…]}</c>, or an agent's
/// <c>{"request":"agent data","session":…,"host":…,"version":…,"data":[…]}</c>.
/// </summary>
/// <param name="Request">The request kind.</param>
/// <param name="Data">The rows.</param>
/// <param name="Clock">The sender's clock, seconds.</param>
/// <param name="Ns">The sender's clock, nanoseconds.</param>
/// <param name="Host">An agent's host (4.4 and later); its rows are by item id.</param>
/// <param name="Session">An agent's session token: 32 characters, the scope its value ids are unique in.</param>
/// <param name="Version">An agent's version; absent is read as 4.2, whose rows are by host and key.</param>
internal sealed record ZabbixTrapperRequest(
    [property: JsonPropertyName("request")] string? Request,
    [property: JsonPropertyName("data")] IReadOnlyList<ZabbixTrapperItem>? Data,
    [property: JsonPropertyName("clock")] long? Clock,
    [property: JsonPropertyName("ns")] int? Ns,
    [property: JsonPropertyName("host"), JsonConverter(typeof(ZabbixScalarTextConverter))] string? Host = null,
    [property: JsonPropertyName("session"), JsonConverter(typeof(ZabbixScalarTextConverter))] string? Session = null,
    [property: JsonPropertyName("version"), JsonConverter(typeof(ZabbixScalarTextConverter))] string? Version = null);

/// <summary>The trapper's answer, in the server's own words.</summary>
internal sealed record ZabbixTrapperResponse(
    [property: JsonPropertyName("response")] string Response,
    [property: JsonPropertyName("info")] string Info);

/// <summary>The trapper's JSON context.</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(ZabbixTrapperRequest))]
[JsonSerializable(typeof(ZabbixTrapperResponse))]
internal sealed partial class ZabbixTrapperJson : JsonSerializerContext
{
}

/// <summary>
/// Receives <c>sender data</c> and <c>agent data</c> frames as a listener's handler and writes their values into a
/// writer (a store, a channel), answering as the server does: <c>processed: N; failed: M; total: T; seconds spent: S</c>.
/// </summary>
/// <remarks>
/// A value the writer does not keep (refused or shed by a store's policy, full, completed) or throws on (a store's
/// backend fault, logged once per frame) counts as failed, so the sender knows. For <c>sender data</c> that count is the
/// whole answer, as it is the server's: <c>zabbix_sender</c> reads it. An agent reads only <c>response</c>, and drops
/// the values it sent on <c>success</c>, so <c>agent data</c> with a value that was not stored (no room, which is a full store under <c>Wait</c> and under
/// <c>DropWrite</c> alike, since the agent still holds what that mode turns away; a completed
/// writer, a backend fault; not one a rule refused, which sending again would not change) is answered <c>failed</c>,
/// and the agent sends the frame again: nothing after the first such value is written, and an agent's session moves
/// only over the values before it, which the next frame's copies are then dropped against as duplicates. A durable
/// store that commits a frame in part can keep a value after one it failed on, and that value is stored again when the
/// agent re-sends; and an agent that names no session (before 4.4, or over a trapper without a proxy's configuration)
/// has every value of the frame taken again. A store says which values it kept; any
/// other writer is offered each value without waiting, and its <see cref="ChannelWriter{T}.TryWrite"/> answer is taken as
/// it is, so a channel in a drop mode (whose <c>TryWrite</c> answers <see langword="true"/> for a value it drops) must
/// not be handed to a trapper: give it a channel in <see cref="BoundedChannelFullMode.Wait"/> mode. A
/// <see cref="ChannelWriter{T}"/> does not expose its full mode, so the trapper cannot refuse one in a drop mode. The counts are the
/// <see cref="ZabbixTelemetryNames.Instruments.ListenerTrapperValues"/> counter (by <see cref="ZabbixTelemetryNames.Tags.ListenerTrapperOutcome"/>);
/// <see cref="ReceivedCount"/>/<see cref="FailedCount"/> read the same totals atomically.
/// <para>A row's <c>state</c> 1 is a not-supported value (<see cref="ZabbixValue.IsSupported"/>); a row without a value
/// is processed but writes nothing, as <see cref="ZabbixValue"/> has no value-less form (a proxy keeps the log position it
/// carries). What a log item's row says beside its value is the value's <see cref="ZabbixValue.Log"/>. A 4.4 or later agent names its
/// items by id, which only a receiver holding the configuration resolves (<see cref="Proxy.ZabbixProxyAdmission"/>); this
/// trapper alone reads rows by host and key.</para>
/// </remarks>
public sealed class ZabbixTrapper
{
    private static readonly ReadOnlyMemory<byte> s_notATrapperRequest = """{"response":"failed","info":"the request is not sender data"}"""u8.ToArray();

    private readonly ChannelWriter<ZabbixValue> _values;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Meter? _meter;                                                     // the host's, from its factory: not disposed here
    private readonly Counter<long>? _counted;
    private readonly IZabbixAgentItems? _agentItems;
    private long _received;
    private long _failed;

    /// <summary>A trapper writing into <paramref name="values"/>, on the system clock, silent and uncounted.</summary>
    /// <param name="values">Where the values go: a store's writer face, a channel's writer.</param>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is <see langword="null"/>.</exception>
    public ZabbixTrapper(ChannelWriter<ZabbixValue> values)
        : this(values, null, null, null)
    {
    }

    /// <summary>A trapper writing into <paramref name="values"/>, with the application's logging, clock and meters.</summary>
    /// <param name="values">Where the values go: a store's writer face, a channel's writer.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>. The caller keeps owning it.</param>
    /// <param name="time">The clock a value without its own is stamped by; the system's when <see langword="null"/>.</param>
    /// <param name="meters">Where to count (the <see cref="ZabbixTelemetryNames.Listener"/> meter); uncounted when <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is <see langword="null"/>.</exception>
    public ZabbixTrapper(ChannelWriter<ZabbixValue> values, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
    {
        ArgumentNullException.ThrowIfNull(values);
        _values = values;
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)loggers?.CreateLogger<ZabbixTrapper>() ?? NullLogger<ZabbixTrapper>.Instance;
        _meter = meters?.Create(ZabbixListenerTelemetry.Scope);                            // the listener's own meter, version and all
        _counted = _meter?.CreateCounter<long>(ZabbixTelemetryNames.Instruments.ListenerTrapperValues, unit: "{value}", description: "Values a Zabbix trapper took (processed) or refused (failed).");
    }

    /// <summary>A trapper that also resolves <c>agent data</c> by item id, through <paramref name="agentItems"/> (a proxy's configuration and sessions).</summary>
    internal ZabbixTrapper(ChannelWriter<ZabbixValue> values, IZabbixAgentItems agentItems, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : this(values, loggers, time, meters)
        => _agentItems = agentItems;

    /// <summary>The handler a <see cref="ZabbixListener"/> takes.</summary>
    public ZabbixRequestCallback Handler => HandleAsync;

    /// <summary>Values received since start; an atomic read of the counter's processed total.</summary>
    public long ReceivedCount => Interlocked.Read(ref _received);

    /// <summary>Values refused since start (unnamed, or not taken by the writer); an atomic read of the failed total.</summary>
    public long FailedCount => Interlocked.Read(ref _failed);

    private const int NotSupported = 1;                                                 // ITEM_STATE_NOTSUPPORTED
    private const int SessionTokenLength = 32;                                          // ZBX_SESSION_TOKEN_SIZE
    private static readonly ZabbixComponentVersion s_byItemId = new(4, 4);                // agent data by item id, host at the frame

    /// <summary>What <see cref="TakeAsync"/> makes of one row: <see langword="false"/> refuses it (failed); <see langword="true"/> with a value writes it, with none processes it and writes nothing.</summary>
    private delegate bool RowReader(int index, ZabbixTrapperItem? row, out ZabbixValue? value);

    /// <summary>A frame's counts; of the failed, how many were not stored though no rule refused them; and the index of the first such row, -1 when there is none.</summary>
    private readonly record struct Taken(int Processed, int Failed, int NotStored, int FirstNotStored);

    /// <summary>One write's end: what the writer made of the value, and the fault it threw instead, if it threw.</summary>
    private readonly record struct Written(ZabbixDurableWrite Outcome, Exception? Fault = null);

    private async ValueTask<ReadOnlyMemory<byte>> HandleAsync(ZabbixRequest request, CancellationToken cancellationToken)
    {
        long started = _time.GetTimestamp();
        ZabbixTrapperRequest? frame;
        try
        {
            frame = JsonSerializer.Deserialize(ZabbixFrameText.Repair(request.Payload).Span, ZabbixTrapperJson.Default.ZabbixTrapperRequest);
        }
        catch (JsonException failure)
        {
            ListenerLog.TrapperFrameRejected(_logger, request.Peer?.ToString() ?? ListenerLog.UnknownPeer, failure.Message);
            return s_notATrapperRequest;
        }
        if (frame is { Request: "agent data" } && _agentItems is not null && IsByItemId(frame.Version))
            return await AgentDataAsync(request, frame, _agentItems, started, cancellationToken).ConfigureAwait(false);
        if (frame?.Request is not ("sender data" or "agent data") || frame.Data is null)
        {
            ListenerLog.TrapperFrameRejected(_logger, request.Peer?.ToString() ?? ListenerLog.UnknownPeer, frame?.Request ?? "no request");
            return s_notATrapperRequest;
        }

        // A proxy group's host: its sender is told by the first row's (peek_hostkey_host).
        if (_agentItems is not null && frame.Data is [{ Host: { Length: > 0 } first }, ..] && _agentItems.Redirect(first) is { IsEmpty: false } elsewhere) return elsewhere;
        var clocks = new FrameClocks(_time.GetUtcNow());
        bool fromAgent = frame.Request == "agent data";
        Taken taken = await TakeAsync(frame.Data, request, (int _, ZabbixTrapperItem? row, out ZabbixValue? value) =>
        {
            value = null;
            return row is not null                                                        // "data":[null]: upstream cannot open the row either
                   && row.Host is { Length: > 0 } host && row.Key is { Length: > 0 } key && ZabbixItemKey.TryParse(key, out ZabbixItemKey parsed)
                   && TryRead(row, host, parsed, clocks, out value, out ZabbixClock _);
        }, stopWhenNotStored: fromAgent, cancellationToken).ConfigureAwait(false);
        return fromAgent && taken.FirstNotStored >= 0 ? NotStored(request, taken, started) : Answer("success", taken.Processed, taken.Failed, started);
    }

    /// <summary>A 4.4 or later agent: <c>zbx_process_agent_history_data</c> reads <c>version</c>, and an absent or unreadable one as 4.2.</summary>
    private static bool IsByItemId(string? version)
        => ZabbixComponentVersion.TryParse(version, CultureInfo.InvariantCulture, out ZabbixComponentVersion parsed) && parsed.WithoutPatch >= s_byItemId;

    /// <summary>
    /// <c>agent data</c> as <c>proxy.c</c> <c>zbx_process_agent_history_data</c> and <c>process_history_data_by_itemids</c>
    /// take it (7.0, 7.4 and 8.0 alike): the session token must be 32 characters (else <c>failed</c>), the frame must name
    /// its host (else <c>failed</c>), an unknown host is answered <c>success</c> so the agent does not re-send what no one
    /// will take; each row names its item by id, a row whose <c>id</c> the session already took (at or below its
    /// <c>last_id</c>) is a duplicate and fails, and the session's <c>last_id</c> then becomes the last row's id. The item
    /// need not be the frame host's (upstream does not check); the writer applies the rest of the rule (an active item,
    /// enabled, of a monitored host).
    /// <para>Upstream's history cache takes every value it validated, or blocks until it can. A writer here can be full or
    /// fail, and an agent drops what it sent on <c>success</c>, so a frame with a value that was not stored is answered
    /// <c>failed</c> and the session's <c>last_id</c> moves only to the last row before that value: the agent sends the
    /// frame again, the rows before it are duplicates, and the rest are taken then.</para>
    /// </summary>
    private async ValueTask<ReadOnlyMemory<byte>> AgentDataAsync(ZabbixRequest request, ZabbixTrapperRequest frame, IZabbixAgentItems items, long started, CancellationToken cancellationToken)
    {
        if (frame.Data is null) return Answer("success", 0, 0, started);                      // no "data": upstream answers success
        if (frame.Session is { } token && token.Length != SessionTokenLength) return Refuse(request, string.Create(CultureInfo.InvariantCulture, $"invalid session token length {token.Length}"));
        if (frame.Host is not { } host) return Refuse(request, "the agent data names no host");
        if (items.Redirect(host) is { IsEmpty: false } elsewhere) return elsewhere;
        if (!items.TryGetHost(host, out ulong hostId))
            return JsonSerializer.SerializeToUtf8Bytes(new ZabbixTrapperResponse("success", $"unknown host '{host}'"), ZabbixTrapperJson.Default.ZabbixTrapperResponse);

        ZabbixAgentSession? session = frame.Session is { } open ? items.Session(hostId, open) : null;
        long delivered = session?.LastId ?? 0;                                               // last_id moves once, after the frame
        long[] ids = new long[frame.Data.Count];                                             // each parsed row's value id, 0 when it carries none; -1 for a row not parsed
        Array.Fill(ids, -1);
        var logs = new (ZabbixLogDetails? Log, ZabbixClock Clock, bool Alone)[frame.Data.Count];
        var clocks = new FrameClocks(_time.GetUtcNow());
        Taken taken = await TakeAsync(frame.Data, request, (int index, ZabbixTrapperItem? row, out ZabbixValue? value) =>
        {
            value = null;
            if (row?.ItemId is not { } itemId || row.Ns is < 0 or >= 1_000_000_000) return false;   // not parsed: no item id, a bad ns
            long id = ids[index] = row.Id is > 0 and var given ? given : 0;
            if (!items.TryGetItem(itemId, out string? itemHost, out ZabbixItemKey key)) return false;
            if (session is not null && id != 0 && id <= delivered) return false;             // a value this session already delivered
            if (!TryRead(row, itemHost, key, clocks, out value, out ZabbixClock clock)) return false;
            logs[index] = (value is null ? row.ReadLog() : value.Log, clock, value is null);
            return true;
        }, stopWhenNotStored: true, cancellationToken).ConfigureAwait(false);

        // The last parsed row's id, as upstream's last_valueid, but only over the rows before the first that was not
        // stored: the agent sends that one and those after it again, and they must not be met as duplicates.
        int through = taken.FirstNotStored >= 0 ? taken.FirstNotStored : ids.Length;
        for (int i = 0; i < through; i++)
            if (logs[i].Log is { LastLogSize: not null } log && frame.Data[i].ItemId is { } read) items.LogRead(read, log, logs[i].Clock, logs[i].Alone);
        long last = 0;
        for (int i = through - 1; i >= 0; i--)
        {
            if (ids[i] < 0) continue;
            last = ids[i];
            break;
        }
        if (session is not null && last != 0 && !session.TryAdvance(last, out long held)) ListenerLog.TrapperAgentIdBehind(_logger, host, last, held);
        return taken.FirstNotStored >= 0 ? NotStored(request, taken, started) : Answer("success", taken.Processed, taken.Failed, started);
    }

    /// <summary>
    /// The answer to <c>agent data</c> with a value that was not stored: <c>failed</c>, on which an agent keeps what it
    /// sent and sends it again (<c>active_checks.c</c> <c>check_response</c>; the SDK's own agent likewise), where
    /// <c>success</c> would have it drop values no one holds.
    /// </summary>
    private ReadOnlyMemory<byte> NotStored(ZabbixRequest request, Taken taken, long started)
    {
        ListenerLog.TrapperValuesNotStored(_logger, request.Peer?.ToString() ?? ListenerLog.UnknownPeer, taken.NotStored);
        return Answer("failed", taken.Processed, taken.Failed, started);
    }

    /// <summary>The value half of a row: its clock (its own in the frame, <see cref="FrameClocks"/>), its state, and its text; a not-supported row must carry its reason.</summary>
    private static bool TryRead(ZabbixTrapperItem row, string host, ZabbixItemKey key, FrameClocks clocks, out ZabbixValue? value, out ZabbixClock clock)
    {
        value = null;
        clock = default;
        if (row.Ns is < 0 or >= 1_000_000_000) return false;
        // A clock upstream's row parser takes as a uint31 (0 to 2^31-1 seconds) or fails the row: one outside it the server
        // refuses anyway, and a store could not keep it (nanoseconds since 1970 overflow past 2262).
        if (row.Clock is < 0 or > int.MaxValue) return false;
        bool supported = row.State != NotSupported;
        clock = row.Clock is { } unix ? new ZabbixClock(unix, row.Ns ?? clocks.Shift()) : clocks.Arrival();
        if (row.Value is not { } text) return supported;                                     // no value: processed, nothing to write; a not-supported row without a reason is failed (upstream's THIS_SHOULD_NEVER_HAPPEN)
        value = new ZabbixValue(host, key, text, clock) { IsSupported = supported, Log = row.ReadLog() };
        return true;
    }

    /// <summary>
    /// The clocks a frame's rows take when they carry none of their own, so two values of one item in one frame never share
    /// a timestamp, which the server's history keys by (itemid, clock, ns) and would keep only one of: a row with no
    /// <c>clock</c> takes the frame's arrival, a nanosecond later than the row before it (<c>zbx_timespec</c> gives each
    /// call its own), and a row with a <c>clock</c> and no <c>ns</c> takes the frame's next shift as its nanoseconds
    /// (upstream's <c>unique_shift</c>).
    /// </summary>
    private sealed class FrameClocks(ZabbixClock arrived)
    {
        private long _arrivals;
        private int _shift;

        public ZabbixClock Arrival()
        {
            long nanoseconds = arrived.Nanoseconds + _arrivals++;
            return new ZabbixClock(arrived.Seconds + nanoseconds / 1_000_000_000, (int)(nanoseconds % 1_000_000_000));
        }

        public int Shift() => _shift < 999_999_999 ? _shift++ : _shift;
    }

    /// <summary>
    /// Reads every row through <paramref name="read"/> and writes what it yields; the counts, the fault log and the
    /// instruments are one place for both requests. A store (or a writer in front of one) is written durably: a value
    /// counts as processed once it is committed, so the answer never says "processed" for a value a durable store lost.
    /// The first value is awaited alone (it opens the store if this is its first use); the rest are handed over in row
    /// order and awaited together, so one frame is one commit. With <paramref name="stopWhenNotStored"/> (an agent's
    /// frame, which is sent again whole) nothing is written after the first value the writer is seen not to store, and
    /// the rows after it count as failed: a value written past it would be stored twice when the frame comes again.
    /// </summary>
    private async ValueTask<Taken> TakeAsync(IReadOnlyList<ZabbixTrapperItem> rows, ZabbixRequest request, RowReader read, bool stopWhenNotStored, CancellationToken cancellationToken)
    {
        int processed = 0;
        int failed = 0;
        int faulted = 0;
        int notStored = 0;
        int firstNotStored = -1;
        Exception? fault = null;
        var durable = _values as IZabbixDurableWriter<ZabbixValue>;
        List<(int Row, Task<Written> Write)>? writes = null;
        for (int i = 0; i < rows.Count; i++)
        {
            if (!read(i, rows[i], out ZabbixValue? value))
            {
                failed++;
                continue;
            }
            if (value is null)
            {
                processed++;
                continue;
            }
            bool stored;
            if (durable is null)
            {
                stored = Count(i, Synchronously(value));
            }
            else if (writes is null)
            {
                stored = Count(i, await Durably(durable, value, cancellationToken).ConfigureAwait(false));
                writes = [];
            }
            else
            {
                // A memory store answers at once, and is counted at once, so a full one stops the frame here; a durable
                // store answers at its commit, awaited with the rest below.
                ValueTask<Written> write = Durably(durable, value, cancellationToken);
                if (!write.IsCompleted)
                {
                    writes.Add((i, write.AsTask()));
                    continue;
                }
                stored = Count(i, await write.ConfigureAwait(false));                    // already ended: no wait
            }
            if (!stored && stopWhenNotStored)
            {
                failed += rows.Count - i - 1;                                             // not offered: the agent sends them again with this one
                notStored += rows.Count - i - 1;
                break;
            }
        }
        // Counted here, one write after another on this flow, whichever thread each commit ended on.
        foreach ((int row, Task<Written> write) in writes ?? []) Count(row, await write.ConfigureAwait(false));
        if (fault is not null) ListenerLog.TrapperWriteFaulted(_logger, request.Peer?.ToString() ?? ListenerLog.UnknownPeer, faulted, fault);
        Interlocked.Add(ref _received, processed);
        Interlocked.Add(ref _failed, failed);
        if (processed > 0) _counted?.Add(processed, new KeyValuePair<string, object?>(ZabbixTelemetryNames.Tags.ListenerTrapperOutcome, "processed"));
        if (failed > 0) _counted?.Add(failed, new KeyValuePair<string, object?>(ZabbixTelemetryNames.Tags.ListenerTrapperOutcome, "failed"));
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            string peer = request.Peer?.ToString() ?? ListenerLog.UnknownPeer;
            ListenerLog.TrapperFrameReceived(_logger, peer, processed, failed);
        }
        return new Taken(processed, failed, notStored, firstNotStored);

        // Whether the row's value is stored, or was refused for good: false only for one worth sending again.
        bool Count(int row, Written written)
        {
            if (written.Fault is { } failure)
            {
                fault ??= failure;
                faulted++;
            }
            if (written.Outcome == ZabbixDurableWrite.Kept)
            {
                processed++;
                return true;
            }
            failed++;
            if (written.Outcome == ZabbixDurableWrite.Refused) return true;
            notStored++;
            if (firstNotStored < 0 || row < firstNotStored) firstNotStored = row;
            return false;
        }

        // A backend fault mid-frame (a full disk, a refused row): the values before it are kept, so the answer must say
        // so, or the sender re-sends them. Counted failed and logged once per frame. A writer that is not a store says
        // only whether it took the value, and "no" is read as no room.
        Written Synchronously(ZabbixValue value)
        {
            try
            {
                return new Written(_values.TryWrite(value) ? ZabbixDurableWrite.Kept : ZabbixDurableWrite.NotKept);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return new Written(ZabbixDurableWrite.NotKept, failure);
            }
        }

        // The fault travels in the result: several of a frame's commits can end at once, each on its own thread, and
        // none of them touches the frame's counts.
        static async ValueTask<Written> Durably(IZabbixDurableWriter<ZabbixValue> writer, ZabbixValue value, CancellationToken cancellation)
        {
            try
            {
                return new Written(await writer.TryWriteDurablyAsync(value, cancellation).ConfigureAwait(false));
            }
            catch (Exception failure) when (!(failure is OperationCanceledException && cancellation.IsCancellationRequested))
            {
                return new Written(ZabbixDurableWrite.NotKept, failure);
            }
        }
    }

    private ReadOnlyMemory<byte> Answer(string response, int processed, int failed, long started)
    {
        double seconds = _time.GetElapsedTime(started).TotalSeconds;
        var answer = new ZabbixTrapperResponse(response,
            $"processed: {processed}; failed: {failed}; total: {processed + failed}; seconds spent: {seconds.ToString("F6", CultureInfo.InvariantCulture)}");
        return JsonSerializer.SerializeToUtf8Bytes(answer, ZabbixTrapperJson.Default.ZabbixTrapperResponse);
    }

    /// <summary>A frame upstream answers <c>failed</c> and logs as invalid agent history data.</summary>
    private ReadOnlyMemory<byte> Refuse(ZabbixRequest request, string info)
    {
        ListenerLog.TrapperFrameRejected(_logger, request.Peer?.ToString() ?? ListenerLog.UnknownPeer, info);
        return JsonSerializer.SerializeToUtf8Bytes(new ZabbixTrapperResponse("failed", info), ZabbixTrapperJson.Default.ZabbixTrapperResponse);
    }
}
