// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Represents one collected value as the agent buffers it and <c>agent data</c> carries it (upstream's
/// <c>active_buffer_element_t</c>). The <see cref="Id"/> is assigned once, when the value is first sent, so a retry
/// re-sends the same id and the server's per-session <c>last_id</c> drops a duplicate. <see cref="State"/> 1 is not
/// supported, and then <see cref="Value"/> is the reason: the state travels with the value, not beside it.
/// </summary>
/// <param name="ItemId">The item it belongs to.</param>
/// <param name="Value">The value, or the not-supported reason.</param>
/// <param name="Clock">When it was collected, Unix seconds.</param>
/// <param name="Ns">The nanoseconds of <paramref name="Clock"/>.</param>
/// <param name="State">1 when the item is not supported; absent otherwise.</param>
internal sealed record ZabbixAgentDataItem(
    [property: JsonPropertyName("itemid")] ulong ItemId,
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("clock")] long Clock,
    [property: JsonPropertyName("ns")] int Ns,
    [property: JsonPropertyName("state")] int? State)
{
    // A record's header, its fields and its place in a queue, with its value's header, length and terminator, on a 64-bit runtime.
    private const long FixedSize = 136;

    /// <summary>
    /// The value's id in the agent's session, ascending from 1 in the order values are sent; 0 until it's first sent. It isn't
    /// stored: a value a durable store kept is sent in the next process's session, which counts its own.
    /// </summary>
    [JsonPropertyName("id"), JsonPropertyOrder(-1)]
    public long Id { get; set; }

    /// <summary>What the value takes in memory while a store holds it, estimated.</summary>
    public static long SizeOf(ZabbixAgentDataItem item) => FixedSize + (2L * item.Value.Length);
}
