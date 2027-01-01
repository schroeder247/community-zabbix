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
/// another when what it announced changes (its metadata, its address, its port, how its connection is protected), and otherwise one each autoregistration
/// heartbeat, 120 seconds for a server and a proxy alike (the manual's <i>Active agent autoregistration</i>). An agent asks
/// every few seconds, so the rest are not written.
/// </summary>
/// <param name="time">The clock.</param>
/// <param name="names">Looks up the agent's name, and the address of a name it gave; <see langword="null"/> looks nothing up.</param>
internal sealed class ZabbixProxyAutoregistrations(TimeProvider time, ZabbixProxyNameLookup? names = null)
{
    /// <summary>Upstream's autoregistration heartbeat.</summary>
    internal static TimeSpan Heartbeat { get; } = TimeSpan.FromSeconds(120);

    // The hosts remembered at most: past it, a host's row is still written, and the hosts past their heartbeat are forgotten.
    private const int Capacity = 16_384;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (string? Metadata, string? Interface, IPAddress Address, int? Port, ZabbixTlsConnectMode Accepted, long Written)> _written = new(StringComparer.Ordinal);

    /// <summary>Writes a row for an unknown host to <paramref name="store"/> unless one went for it in the heartbeat.</summary>
    /// <param name="host">The host name the agent announced.</param>
    /// <param name="metadata">Its <c>host_metadata</c>, when it sent one.</param>
    /// <param name="address">The address it registers at: the one it named, or the connection's.</param>
    /// <param name="port">Its agent port, when it named one; the server takes 10050 otherwise.</param>
    /// <param name="reach">Its <c>HostInterface</c>, when it sent one: the address or the DNS name the server is to reach it by.</param>
    /// <param name="accepted">How the connection it asked on was protected: the row's <c>tls_accepted</c>, which the server reads as unencrypted when absent.</param>
    /// <param name="store">The proxy's autoregistration store.</param>
    /// <param name="cancellationToken">Cancels the name lookups.</param>
    public async ValueTask OfferAsync(string host, string? metadata, IPAddress address, int? port, string? reach, ZabbixTlsConnectMode accepted, ZabbixStore<ZabbixProxyAutoregistrationItem> store,
        CancellationToken cancellationToken)
    {
        long now = time.GetTimestamp();
        lock (_gate)
        {
            if (_written.TryGetValue(host, out var last) && last.Metadata == metadata && last.Interface == reach && last.Address.Equals(address) && last.Port == port && last.Accepted == accepted
                && time.GetElapsedTime(last.Written, now) < Heartbeat)
                return;
            if (_written.Count >= Capacity && !_written.ContainsKey(host))
                foreach (string stale in _written.Where(entry => time.GetElapsedTime(entry.Value.Written, now) >= Heartbeat).Select(entry => entry.Key).ToList())
                    _written.Remove(stale);
            if (_written.Count < Capacity || _written.ContainsKey(host)) _written[host] = (metadata, reach, address, port, accepted, now);
        }
        // As upstream's db_register_host: an agent that names an address is reached at it, one that names a DNS name by it,
        // and any other at the address it was seen at, with the name that address has.
        ZabbixProxyAutoregistrationConnection? connection = null;
        IPAddress? ip = address;
        string? dns = null;
        if (reach is { Length: > 0 } && !IPAddress.TryParse(reach, out ip))
        {
            connection = ZabbixProxyAutoregistrationConnection.Dns;
            dns = reach;
            ip = names is null ? null : await names.AddressOfAsync(reach, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (reach is { Length: > 0 }) connection = ZabbixProxyAutoregistrationConnection.IP;
            dns = names is null ? null : await names.NameOfAsync(ip!, cancellationToken).ConfigureAwait(false);
        }
        _ = store.TryWrite(new ZabbixProxyAutoregistrationItem(time.GetUtcNow(), host, ip, dns, port, metadata, connection, accepted));   // a full store counts its drop
    }
}
