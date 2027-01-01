// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Threading.Channels;

namespace Community.Zabbix;

/// <summary>
/// Represents a host network discovery found: an address with the services a rule's checks saw on it, written to a proxy's
/// discovery store as the rows the server reads (<see cref="ToRows"/>; the verb is
/// <see cref="ZabbixProxyDiscovery.WriteAsync(ChannelWriter{ZabbixProxyDiscoveryItem}, ZabbixProxyDiscoveredHost, CancellationToken)"/>).
/// </summary>
public sealed record ZabbixProxyDiscoveredHost
{
    /// <summary>Initializes a host whose address the rule did not resolve to a name.</summary>
    /// <param name="networkDiscoveryRuleId">The discovery rule (<c>druleid</c>); not 0.</param>
    /// <param name="ip">The address.</param>
    /// <param name="clock">When the checks ran; the rows carry it in whole seconds.</param>
    /// <param name="services">The services found; empty when none answered, which makes the host down.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="networkDiscoveryRuleId"/> is 0.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="ip"/> or <paramref name="services"/> is <see langword="null"/>.</exception>
    public ZabbixProxyDiscoveredHost(ZabbixNetworkDiscoveryRuleId networkDiscoveryRuleId, IPAddress ip, DateTimeOffset clock, IReadOnlyList<ZabbixProxyDiscoveredService> services)
        : this(networkDiscoveryRuleId, ip, clock, services, dns: null)
    {
    }

    /// <summary>Initializes a host with its address's name.</summary>
    /// <param name="networkDiscoveryRuleId">The discovery rule (<c>druleid</c>); not 0.</param>
    /// <param name="ip">The address.</param>
    /// <param name="clock">When the checks ran; the rows carry it in whole seconds.</param>
    /// <param name="services">The services found; empty when none answered, which makes the host down.</param>
    /// <param name="dns">The address's name, when the rule resolved one.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="networkDiscoveryRuleId"/> is 0.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="ip"/> or <paramref name="services"/> is <see langword="null"/>.</exception>
    public ZabbixProxyDiscoveredHost(ZabbixNetworkDiscoveryRuleId networkDiscoveryRuleId, IPAddress ip, DateTimeOffset clock, IReadOnlyList<ZabbixProxyDiscoveredService> services, string? dns)
    {
        NetworkDiscoveryRuleId = networkDiscoveryRuleId != 0 ? networkDiscoveryRuleId : throw new ArgumentOutOfRangeException(nameof(networkDiscoveryRuleId), networkDiscoveryRuleId, "A discovery rule id is not 0.");
        IP = ip ?? throw new ArgumentNullException(nameof(ip));
        Clock = clock;
        Services = services ?? throw new ArgumentNullException(nameof(services));
        Dns = dns;
    }

    /// <summary>Gets the discovery rule; positive.</summary>
    public ZabbixNetworkDiscoveryRuleId NetworkDiscoveryRuleId { get; init; }

    /// <summary>Gets the address.</summary>
    public IPAddress IP { get; init; }

    /// <summary>Gets when the checks ran; the rows carry it in whole seconds.</summary>
    public DateTimeOffset Clock { get; init; }

    /// <summary>Gets the services found; empty when none answered.</summary>
    public IReadOnlyList<ZabbixProxyDiscoveredService> Services { get; init; }

    /// <summary>Gets the address's name, when the rule resolved one.</summary>
    public string? Dns { get; init; }

    /// <summary>Whether <paramref name="other"/> is the same host, its services element by element in order.</summary>
    /// <param name="other">The other host.</param>
    /// <returns><see langword="true"/> when the two hosts are equal.</returns>
    public bool Equals(ZabbixProxyDiscoveredHost? other)
        => other is not null && NetworkDiscoveryRuleId == other.NetworkDiscoveryRuleId && Equals(IP, other.IP) && Clock == other.Clock
            && ZabbixValueEquality.ListEqual(Services, other.Services) && string.Equals(Dns, other.Dns, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(NetworkDiscoveryRuleId);
        hash.Add(IP);
        hash.Add(Clock);
        ZabbixValueEquality.AddList(ref hash, Services);
        return hash.ToHashCode();
    }

    /// <summary>
    /// The rows upstream's proxy writes for this host (<c>discoverer.c</c> <c>process_services</c>, then
    /// <c>zbx_discovery_update_interface_proxy</c> → <c>zbx_pb_discovery_write_host</c>): one row per service, then the row
    /// with <c>dcheck</c> 0, port 0 and value "" that closes the host — up when any service is up, down otherwise. The
    /// server (<c>proxy.c</c> <c>process_services</c>) processes an address's services only when that closing row arrives;
    /// until then it parks them in <c>proxy_dhistory</c>.
    /// </summary>
    /// <returns>The rows, in the order they are to be written.</returns>
    public IReadOnlyList<ZabbixProxyDiscoveryItem> ToRows()
    {
        const int Up = 0, Down = 1;                                                        // DOBJECT_STATUS_UP, DOBJECT_STATUS_DOWN
        DateTimeOffset clock = DateTimeOffset.FromUnixTimeSeconds(Clock.ToUnixTimeSeconds()); // the rows carry whole seconds
        string dns = Dns ?? string.Empty;
        var rows = new ZabbixProxyDiscoveryItem[Services.Count + 1];
        bool anyUp = false;
        for (int i = 0; i < Services.Count; i++)
        {
            ZabbixProxyDiscoveredService service = Services[i];
            anyUp |= service.IsUp;
            rows[i] = new ZabbixProxyDiscoveryItem(clock, NetworkDiscoveryRuleId, service.NetworkDiscoveryCheckId, IP, dns, service.Port, service.Value ?? string.Empty, service.IsUp ? Up : Down);
        }
        rows[^1] = new ZabbixProxyDiscoveryItem(clock, NetworkDiscoveryRuleId, networkDiscoveryCheckId: 0UL, IP, dns, port: 0, value: string.Empty, anyUp ? Up : Down);
        return rows;
    }
}
