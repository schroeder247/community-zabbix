// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;

namespace Community.Zabbix.Proxy;

/// <summary>
/// The host map of a proxy group (Zabbix 7.0 and later), as the server sends it to each proxy of the group: the group's
/// proxies with the address agents reach each at, and which of them monitors each host (<c>proxy_group.c</c>). A proxy that is
/// in no group holds <see cref="None"/>.
/// </summary>
/// <param name="FailoverDelay">The group's failover period: how long a proxy may be out of the server's reach before the group takes it as offline.</param>
/// <param name="Proxies">The group's proxies, by id.</param>
/// <param name="Hosts">The map's rows, by the row's id, which a delta deletes by.</param>
internal sealed record ZabbixProxyGroupMap(TimeSpan FailoverDelay, FrozenDictionary<ulong, ZabbixProxyGroupMap.Member> Proxies, FrozenDictionary<ulong, ZabbixProxyGroupMap.Assignment> Hosts)
{
    /// <summary>No group.</summary>
    public static ZabbixProxyGroupMap None { get; } = new(TimeSpan.Zero, FrozenDictionary<ulong, Member>.Empty, FrozenDictionary<ulong, Assignment>.Empty);

    private readonly Lazy<FrozenDictionary<string, Assignment>> _byHost = new(() => Hosts.Values
        .GroupBy(static row => row.Host.HostName, StringComparer.Ordinal)
        .ToFrozenDictionary(static rows => rows.Key, static rows => rows.Aggregate(static (latest, row) => row.Revision > latest.Revision ? row : latest), StringComparer.Ordinal));

    /// <summary>One proxy of the group.</summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Address">Its address for active agents (<c>local_address</c>).</param>
    /// <param name="Port">Its port for active agents (<c>local_port</c>), which may be a user macro.</param>
    public sealed record Member(string Name, string Address, string Port);

    /// <summary>One host of the group.</summary>
    /// <param name="ProxyId">The proxy that monitors it.</param>
    /// <param name="Revision">The assignment's revision, which a redirect carries.</param>
    /// <param name="Host">The host's name and the connections it accepts: a redirect tells where a host is monitored, so only the host's own agent is told.</param>
    public sealed record Assignment(ulong ProxyId, long Revision, ZabbixProxyConfigurationHost Host);

    /// <summary>The pre-shared keys of the group's hosts, which connect here before they're sent on.</summary>
    public IEnumerable<ZabbixProxyConfigurationHost> HostsWithPsks => Hosts.Values.Select(static row => row.Host);

    /// <summary>Where a host is monitored, or <see langword="null"/> when the map doesn't say.</summary>
    public Assignment? Find(string host) => _byHost.Value.GetValueOrDefault(host);
}
