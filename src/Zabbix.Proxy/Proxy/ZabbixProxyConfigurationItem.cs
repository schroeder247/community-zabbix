// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>An item the proxy monitors, as the server's <c>items</c> table sends it: what admission needs.</summary>
public sealed record ZabbixProxyConfigurationItem
{
    /// <summary>Initializes an item that no agent checks: no update interval and no timeout of its own.</summary>
    /// <param name="itemId">The item's id: what <c>proxy data</c> carries.</param>
    /// <param name="hostId">Its host.</param>
    /// <param name="key">The key, verbatim: Zabbix matches a sender's key literally.</param>
    /// <param name="type">The item type.</param>
    /// <param name="status">Whether it is collected.</param>
    /// <param name="trapperHosts">The hosts that may send traps, macros unresolved; empty when the item names none.</param>
    /// <param name="allowTraps">For an HTTP agent item: whether it also takes traps.</param>
    public ZabbixProxyConfigurationItem(ZabbixItemId itemId, ZabbixHostId hostId, string key, ZabbixItemType type, ZabbixItemStatus status, IReadOnlyList<ZabbixPeer> trapperHosts, bool allowTraps)
        : this(itemId, hostId, key, type, status, trapperHosts, allowTraps, delay: default, timeout: null)
    {
    }

    /// <summary>Initializes an item with its update interval and its own check timeout.</summary>
    /// <param name="itemId">The item's id: what <c>proxy data</c> carries.</param>
    /// <param name="hostId">Its host.</param>
    /// <param name="key">The key, verbatim: Zabbix matches a sender's key literally.</param>
    /// <param name="type">The item type.</param>
    /// <param name="status">Whether it is collected.</param>
    /// <param name="trapperHosts">The hosts that may send traps, macros unresolved; empty when the item names none.</param>
    /// <param name="allowTraps">For an HTTP agent item: whether it also takes traps.</param>
    /// <param name="delay">The update interval, macros unresolved; what <c>active checks</c> answers with.</param>
    /// <param name="timeout">The item's own check timeout, macros unresolved; <see langword="null"/> when the item has none.</param>
    public ZabbixProxyConfigurationItem(ZabbixItemId itemId, ZabbixHostId hostId, string key, ZabbixItemType type, ZabbixItemStatus status, IReadOnlyList<ZabbixPeer> trapperHosts, bool allowTraps,
        ZabbixInterval delay, ZabbixDuration? timeout)
    {
        ItemId = itemId;
        HostId = hostId;
        Key = key;
        Type = type;
        Status = status;
        TrapperHosts = trapperHosts;
        AllowTraps = allowTraps;
        Delay = delay;
        Timeout = timeout;
    }

    /// <summary>Gets the item's id: what <c>proxy data</c> carries.</summary>
    public ZabbixItemId ItemId { get; init; }

    /// <summary>Gets its host.</summary>
    public ZabbixHostId HostId { get; init; }

    /// <summary>Gets the key, verbatim: Zabbix matches a sender's key literally.</summary>
    public string Key { get; init; }

    /// <summary>Gets the item type.</summary>
    public ZabbixItemType Type { get; init; }

    /// <summary>Gets whether it is collected.</summary>
    public ZabbixItemStatus Status { get; init; }

    /// <summary>Gets the hosts that may send traps, macros unresolved; empty when the item names none.</summary>
    public IReadOnlyList<ZabbixPeer> TrapperHosts { get; init; }

    /// <summary>Gets, for an HTTP agent item, whether it also takes traps.</summary>
    public bool AllowTraps { get; init; }

    /// <summary>Gets the update interval, macros unresolved; what <c>active checks</c> answers with.</summary>
    public ZabbixInterval Delay { get; init; }

    /// <summary>Gets the item's own check timeout, macros unresolved; <see langword="null"/> when the item has none.</summary>
    public ZabbixDuration? Timeout { get; init; }

    /// <summary>How far into its log the item had been read when the server sent it, and when that log was last modified (<c>item_rtdata</c>).</summary>
    internal (long LastLogSize, long ModifiedTime) LogPosition { get; init; }

    /// <summary>Whether <paramref name="other"/> is the same item: every member equal, the trapper hosts in the same order.</summary>
    /// <param name="other">The item to compare with this one; <see langword="null"/> is never equal.</param>
    /// <returns><see langword="true"/> when every member holds the same value; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixProxyConfigurationItem? other)
        => other is not null && ItemId == other.ItemId && HostId == other.HostId && string.Equals(Key, other.Key, StringComparison.Ordinal)
            && Type == other.Type && Status == other.Status && ZabbixValueEquality.ListEqual(TrapperHosts, other.TrapperHosts)
            && AllowTraps == other.AllowTraps && Delay == other.Delay && Timeout == other.Timeout && LogPosition == other.LogPosition;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ItemId);
        hash.Add(HostId);
        hash.Add(Key, StringComparer.Ordinal);
        hash.Add(Type);
        hash.Add(Status);
        ZabbixValueEquality.AddList(ref hash, TrapperHosts);
        hash.Add(AllowTraps);
        hash.Add(Delay);
        hash.Add(Timeout);
        return hash.ToHashCode();
    }
}
