// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// One value as <c>proxy data</c> carries it: by item id, with its id — the store's sequence, which the server
/// de-duplicates on — and its state (<c>pb_history.c</c> <c>zbx_pb_history_get_rows</c>).
/// </summary>
/// <remarks>
/// A proxy sends a row with its <see cref="Sequence"/> while that rises above every id the proxy's session has sent, and
/// with the next id otherwise: the server drops a row whose id is not above the last one it took in the session, so a
/// provider's ids never lose a value, whatever they are.
/// </remarks>
public sealed record ZabbixProxyHistoryItem
{
    /// <summary>Initializes a supported value.</summary>
    /// <param name="sequence">The store's sequence, the row's <c>id</c> on the wire.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="clock">When the value was taken, to 100 ns (the wire's <c>clock</c> and <c>ns</c>).</param>
    /// <param name="value">The value; absent (a row that carries no value, <c>ZBX_PROXY_HISTORY_FLAG_NOVALUE</c>) when
    /// <see langword="null"/>.</param>
    public ZabbixProxyHistoryItem(long sequence, ZabbixItemId itemId, DateTimeOffset clock, string? value)
        : this(sequence, itemId, clock, value, state: null)
    {
    }

    /// <summary>Initializes a value with its state.</summary>
    /// <param name="sequence">The store's sequence, the row's <c>id</c> on the wire.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="clock">When the value was taken, to 100 ns (the wire's <c>clock</c> and <c>ns</c>).</param>
    /// <param name="value">The value, or the not-supported reason when <paramref name="state"/> is
    /// <see cref="ZabbixItemState.NotSupported"/>; absent (a row that carries no value, <c>ZBX_PROXY_HISTORY_FLAG_NOVALUE</c>)
    /// when <see langword="null"/>.</param>
    /// <param name="state"><see cref="ZabbixItemState.NotSupported"/> when the item is not supported; <see langword="null"/> for
    /// a supported value, as upstream writes it only when it is not <c>ITEM_STATE_NORMAL</c>.</param>
    public ZabbixProxyHistoryItem(long sequence, ZabbixItemId itemId, DateTimeOffset clock, string? value, ZabbixItemState? state)
        : this(sequence, itemId, ZabbixClock.FromDateTimeOffset(clock), value, state)
    {
    }

    [JsonConstructor]
    internal ZabbixProxyHistoryItem(long sequence, ZabbixItemId itemId, string? value, ZabbixItemState? state)
        : this(sequence, itemId, default(ZabbixClock), value, state)
    {
    }

    internal ZabbixProxyHistoryItem(long sequence, ZabbixItemId itemId, ZabbixClock clock, string? value, ZabbixItemState? state = null)
    {
        Sequence = sequence;
        ItemId = itemId;
        Exact = clock;
        Value = value;
        State = state;
    }

    /// <summary>Gets the store's sequence, the row's <c>id</c> on the wire.</summary>
    [JsonPropertyName("id")]
    public long Sequence { get; init; }

    /// <summary>Gets the item.</summary>
    [JsonPropertyName("itemid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixItemId>))]
    public ZabbixItemId ItemId { get; init; }

    /// <summary>Gets when the value was taken, to 100 ns.</summary>
    [JsonIgnore]
    public DateTimeOffset Clock { get => Exact.ToDateTimeOffset(); init => Exact = ZabbixClock.FromDateTimeOffset(value); }

    /// <summary>Gets the value, or the not-supported reason when <see cref="State"/> is <see cref="ZabbixItemState.NotSupported"/>; <see langword="null"/> for a row that carries no value.</summary>
    [JsonPropertyName("value")]
    public string? Value { get; init; }

    /// <summary>Gets <see cref="ZabbixItemState.NotSupported"/> when the item is not supported; <see langword="null"/> for a supported value.</summary>
    [JsonPropertyName("state")]
    public ZabbixItemState? State { get; init; }

    internal ZabbixClock Exact { get; init; }

    [JsonInclude]
    [JsonPropertyName("clock")]
    internal long ClockSeconds { get => Exact.Seconds; init => Exact = ZabbixClockFields.WithSeconds(Exact, value); }

    [JsonInclude]
    [JsonPropertyName("ns")]
    internal int ClockNanoseconds { get => Exact.Nanoseconds; init => Exact = ZabbixClockFields.WithNanoseconds(Exact, value, "ns"); }
}
