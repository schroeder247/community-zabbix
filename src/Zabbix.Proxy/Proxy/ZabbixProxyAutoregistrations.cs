// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;

namespace Community.Zabbix.Proxy;

/// <summary>
/// The rows an unknown active agent's <c>active checks</c> offers the server's autoregistration, as upstream's proxy writes
/// them (<c>get_hostid_by_host_or_autoregister</c>, <c>zbx_db_proxy_register_host</c>): one when a host is first seen,
/// another when what it announced changes (its metadata, its address, its port), and otherwise one each autoregistration
/// heartbeat, 120 seconds for a server and a proxy alike (the manual's <i>Active agent autoregistration</i>). An agent asks
/// every few seconds, so the rest are not written.
/// </summary>
internal sealed class ZabbixProxyAutoregistrations(TimeProvider time)
{
    /// <summary>Upstream's autoregistration heartbeat.</summary>
    internal static TimeSpan Heartbeat { get; } = TimeSpan.FromSeconds(120);

    // The hosts remembered at most: past it, a host's row is still written, and the hosts past their heartbeat are forgotten.
    private const int Capacity = 16_384;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (string? Metadata, IPAddress Address, int? Port, long Written)> _written = new(StringComparer.Ordinal);

    /// <summary>Writes a row for an unknown host to <paramref name="store"/> unless one went for it in the heartbeat.</summary>
    /// <param name="host">The host name the agent announced.</param>
    /// <param name="metadata">Its <c>host_metadata</c>, when it sent one.</param>
    /// <param name="address">The address it registers at: the one it named, or the connection's.</param>
    /// <param name="port">Its agent port, when it named one; the server takes 10050 otherwise.</param>
    /// <param name="store">The proxy's autoregistration store.</param>
    public void Offer(string host, string? metadata, IPAddress address, int? port, ZabbixStore<ZabbixProxyAutoregistrationItem> store)
    {
        long now = time.GetTimestamp();
        lock (_gate)
        {
            if (_written.TryGetValue(host, out var last) && last.Metadata == metadata && last.Address.Equals(address) && last.Port == port
                && time.GetElapsedTime(last.Written, now) < Heartbeat)
                return;
            if (_written.Count >= Capacity && !_written.ContainsKey(host))
                foreach (string stale in _written.Where(entry => time.GetElapsedTime(entry.Value.Written, now) >= Heartbeat).Select(entry => entry.Key).ToList())
                    _written.Remove(stale);
            if (_written.Count < Capacity || _written.ContainsKey(host)) _written[host] = (metadata, address, port, now);
        }
        _ = store.TryWrite(new ZabbixProxyAutoregistrationItem(time.GetUtcNow(), host, address, dns: null, port, metadata));   // a full store counts its drop
    }
}
