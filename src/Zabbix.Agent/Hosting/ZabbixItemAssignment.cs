// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Hosting;

/// <summary>
/// One item the server assigns: its id, its key and delay as the server resolved them, its timeout, and where a log item
/// left off. <c>lastlogsize</c> and <c>mtime</c> are always sent (<c>active.c</c>: "The agent expects ALWAYS to have
/// lastlogsize and mtime tags"): a C agent skips an item without <c>lastlogsize</c> and Agent 2 refuses the whole list
/// without either (<c>active_checks.c</c> 7.0:577-582, <c>serverconnector.go</c> 8.0:278-290). The key, the delay and the
/// timeout are each kept as the server wrote it, a key the grammar doesn't read among them: the agent reads each when it
/// schedules the item, so one it can't read is that item's "not supported", as upstream's agent answers it, and never a
/// refusal of the whole list.
/// </summary>
public sealed record ZabbixItemAssignment
{
    /// <summary>Creates the assignment of an item that is not a log item: nothing read yet.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="key">The key, macros resolved.</param>
    /// <param name="delay">The update interval, macros resolved.</param>
    /// <param name="timeout">The check timeout; <see langword="null"/> leaves the agent's own <c>Timeout</c>.</param>
    public ZabbixItemAssignment(ZabbixItemId itemId, ZabbixItemKey key, ZabbixInterval delay, ZabbixDuration? timeout)
        : this(itemId, key, delay, timeout, lastLogSize: 0, modifiedTime: DateTimeOffset.UnixEpoch)
    {
    }

    /// <summary>Creates the assignment of an item with where its log has been read to.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="key">The key, macros resolved.</param>
    /// <param name="delay">The update interval, macros resolved.</param>
    /// <param name="timeout">The check timeout; <see langword="null"/> leaves the agent's own <c>Timeout</c>.</param>
    /// <param name="lastLogSize">How far into its log a log item has read; 0 otherwise.</param>
    /// <param name="modifiedTime">When the log file a log item has read to was last modified (<c>mtime</c>); the Unix epoch otherwise.</param>
    [JsonConstructor]
    public ZabbixItemAssignment(ZabbixItemId itemId, ZabbixItemKey key, ZabbixInterval delay, ZabbixDuration? timeout, long lastLogSize, DateTimeOffset modifiedTime)
    {
        ItemId = itemId;
        Key = key;
        Delay = delay;
        Timeout = timeout;
        LastLogSize = lastLogSize;
        ModifiedTime = modifiedTime;
    }

    /// <summary>The item.</summary>
    [JsonPropertyName("itemid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixItemId>))]
    public ZabbixItemId ItemId { get; init; }

    /// <summary>The key, macros resolved, as the server wrote it.</summary>
    [JsonPropertyName("key")]
    public ZabbixItemKey Key { get; init; }

    /// <summary>The update interval, macros resolved.</summary>
    [JsonPropertyName("delay")]
    public ZabbixInterval Delay { get; init; }

    /// <summary>The check timeout; absent leaves the agent's own <c>Timeout</c>.</summary>
    [JsonPropertyName("timeout")]
    public ZabbixDuration? Timeout { get; init; }

    /// <summary>How far into its log a log item has read; 0 otherwise.</summary>
    [JsonPropertyName("lastlogsize")]
    public long LastLogSize { get; init; }

    /// <summary>
    /// When the log file a log item has read to was last modified, to the second, as the server keeps it (<c>mtime</c>);
    /// the Unix epoch otherwise.
    /// </summary>
    [JsonPropertyName("mtime")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset ModifiedTime { get; init; }
}
