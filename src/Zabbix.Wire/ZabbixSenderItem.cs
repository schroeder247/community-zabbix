// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// One value as the trapper's <c>sender data</c> request carries it — a projection of <see cref="ZabbixValue"/>, never
/// authored by hand: its instant goes on the wire as <c>clock</c>, Unix seconds, and <c>ns</c>, the nanoseconds within
/// that second.
/// </summary>
/// <param name="Host">The host.</param>
/// <param name="Key">The item key, as text.</param>
/// <param name="Value">The value.</param>
/// <param name="Clock">When the value was taken, to the nanosecond.</param>
/// <param name="State">1 when the item is not supported and <paramref name="Value"/> is the reason; absent otherwise. The
/// trapper reads a <c>sender data</c> row's <c>state</c> as it reads an agent's (<c>proxy.c</c>
/// <c>parse_history_data_row_value</c> serves both).</param>
internal sealed record ZabbixSenderItem(
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value")] string Value,
    DateTimeOffset Clock,
    [property: JsonPropertyName("state"), JsonPropertyOrder(1)] int? State = null)
{
    internal ZabbixSenderItem(string host, string key, string value, ZabbixClock clock, int? state = null)
        : this(host, key, value, default(DateTimeOffset), state)
    {
        Exact = clock;
    }

    /// <summary>When the value was taken, to 100 ns.</summary>
    [JsonIgnore]
    public DateTimeOffset Clock { get => Exact.ToDateTimeOffset(); init => Exact = ZabbixClock.FromDateTimeOffset(value); }

    internal ZabbixClock Exact { get; init; } = ZabbixClock.FromDateTimeOffset(Clock);

    [JsonInclude]
    [JsonPropertyName("clock")]
    internal long ClockSeconds { get => Exact.Seconds; init => Exact = ZabbixClockFields.WithSeconds(Exact, value); }

    [JsonInclude]
    [JsonPropertyName("ns")]
    internal int ClockNanoseconds { get => Exact.Nanoseconds; init => Exact = ZabbixClockFields.WithNanoseconds(Exact, value, "ns"); }

    /// <summary>What a log value says beside its text, in the row's own members; the trapper reads them as it reads an agent's.</summary>
    [JsonIgnore]
    public ZabbixLogDetails? Log { get; init; }

    [JsonPropertyName("timestamp"), JsonPropertyOrder(2), JsonInclude, JsonConverter(typeof(ZabbixUnixTimeConverter))]
    internal DateTimeOffset? LogTimestamp => Log?.Timestamp;

    [JsonPropertyName("source"), JsonPropertyOrder(2), JsonInclude]
    internal string? LogSource => Log?.Source;

    [JsonPropertyName("severity"), JsonPropertyOrder(2), JsonInclude]
    internal int? LogSeverity => Log?.Severity;

    [JsonPropertyName("eventid"), JsonPropertyOrder(2), JsonInclude]
    internal long? LogEventId => Log?.EventId;

    /// <summary>
    /// The value this item carries, for a caller to send again. Its key is <see cref="Key"/>'s text as it is, not read again
    /// with the key grammar: a key kept from a server's reply, or the default key, went on the wire as text and comes
    /// back the same, so an incomplete send hands back what it was given.
    /// </summary>
    /// <returns>The value.</returns>
    public ZabbixValue ToValue() => new(Host, ZabbixItemKey.FromReply(Key), Value, Exact) { IsSupported = State is null, Log = Log };

    /// <summary>The wire form of a sample.</summary>
    /// <param name="value">The sample.</param>
    /// <returns>The wire item for the sample: its host, key, value and clock.</returns>
    public static ZabbixSenderItem From(ZabbixValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new ZabbixSenderItem(value.HostName, value.Key.ToString(), value.Value, value.Instant, value.IsSupported ? null : 1) { Log = value.Log };
    }
}
