// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>
/// How far each log item's agent has read, as the agent last said it. An agent that starts again asks for its items and reads
/// on from the position the answer carries, so the proxy answers with the latest it heard. A position that came with a value
/// goes to the server with that value; one that came alone (the agent read lines that didn't match) waits here, and goes as a
/// row without a value once every value before it has gone, so the server's position never passes a value it doesn't have.
/// </summary>
internal sealed class ZabbixProxyLogPositions
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ZabbixItemId, Position> _positions = [];

    // The key it was read under: an item whose key changed reads another log, from its start.
    private readonly record struct Position(string Key, long LastLogSize, DateTimeOffset ModifiedTime, ZabbixClock Clock, bool Waiting);

    /// <summary>An agent said how far it had read.</summary>
    /// <param name="item">The item.</param>
    /// <param name="log">What the row carried; one without a position says nothing.</param>
    /// <param name="clock">The row's time.</param>
    /// <param name="alone">Whether the row carried no value.</param>
    public void Read(ZabbixProxyConfigurationItem item, ZabbixLogDetails? log, ZabbixClock clock, bool alone)
    {
        if (log?.LastLogSize is not { } size) return;
        lock (_gate) _positions[item.ItemId] = new Position(item.Key, size, log.ModifiedTime ?? DateTimeOffset.UnixEpoch, clock, alone);
    }

    /// <summary>The position an agent asking for an item is answered: the latest it said, or what the server's configuration held.</summary>
    public (long LastLogSize, DateTimeOffset ModifiedTime) Of(ZabbixProxyConfigurationItem item)
    {
        lock (_gate)
            return _positions.TryGetValue(item.ItemId, out Position held) && string.Equals(held.Key, item.Key, StringComparison.Ordinal)
                ? (held.LastLogSize, held.ModifiedTime)
                : (item.LogPosition.LastLogSize, DateTimeOffset.FromUnixTimeSeconds(item.LogPosition.ModifiedTime));
    }

    /// <summary>Forgets the items a configuration no longer has, or has under another key.</summary>
    public void Keep(ZabbixProxyConfiguration config)
    {
        lock (_gate)
            foreach (ZabbixItemId gone in _positions.Where(held => !config.Items.TryGetValue(held.Key, out ZabbixProxyConfigurationItem? item) || !string.Equals(item.Key, held.Value.Key, StringComparison.Ordinal))
                .Select(static held => held.Key).ToList())
                _ = _positions.Remove(gone);
    }

    /// <summary>The positions that wait to go on their own, as rows without a value.</summary>
    /// <param name="most">How many at most.</param>
    public List<ZabbixProxyHistoryItem> Waiting(int most)
    {
        lock (_gate)
            return [.. _positions.Where(static held => held.Value.Waiting).Take(Math.Max(0, most)).Select(static held => new ZabbixProxyHistoryItem(0, held.Key, held.Value.Clock, null)
            {
                Log = new ZabbixLogDetails { LastLogSize = held.Value.LastLogSize, ModifiedTime = held.Value.ModifiedTime },
            })];
    }

    /// <summary>The server took these rows: a position that moved on since still waits.</summary>
    public void Taken(IReadOnlyList<ZabbixProxyHistoryItem> rows)
    {
        lock (_gate)
            foreach (ZabbixProxyHistoryItem row in rows)
                if (_positions.TryGetValue(row.ItemId, out Position held) && held.Waiting && held.Clock == row.Exact && held.LastLogSize == row.Log?.LastLogSize)
                    _positions[row.ItemId] = held with { Waiting = false };
    }
}
