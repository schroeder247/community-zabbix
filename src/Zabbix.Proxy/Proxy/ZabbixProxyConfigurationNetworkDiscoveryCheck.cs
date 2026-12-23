// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>
/// One check of a network discovery rule, as the server's <c>dchecks</c> table sends it. An SNMP check's community and
/// passphrases are secrets, and are not kept.
/// </summary>
public sealed record ZabbixProxyConfigurationNetworkDiscoveryCheck
{
    /// <summary>Initializes a check.</summary>
    /// <param name="networkDiscoveryCheckId">The check's id: what a discovered service reports its answer under.</param>
    /// <param name="type">What the check speaks.</param>
    public ZabbixProxyConfigurationNetworkDiscoveryCheck(ZabbixNetworkDiscoveryCheckId networkDiscoveryCheckId, ZabbixNetworkDiscoveryCheckType type)
    {
        NetworkDiscoveryCheckId = networkDiscoveryCheckId;
        Type = type;
    }

    /// <summary>Gets the check's id: what a <see cref="ZabbixProxyDiscoveredService"/> reports its answer under.</summary>
    public ZabbixNetworkDiscoveryCheckId NetworkDiscoveryCheckId { get; init; }

    /// <summary>Gets what the check speaks.</summary>
    public ZabbixNetworkDiscoveryCheckType Type { get; init; }

    /// <summary>Gets an agent check's item key or an SNMP check's OID; empty for the other types.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>Gets the ports to try, as Zabbix writes them: <c>22,8000-8010</c>.</summary>
    public string Ports { get; init; } = string.Empty;

    /// <summary>Gets whether the check's value, rather than the address, tells one device from another.</summary>
    public bool Unique { get; init; }

    /// <summary>Gets what the server names a new host by, as this check says it.</summary>
    public ZabbixDiscoveredNameSource HostSource { get; init; }

    /// <summary>Gets what the server takes a new host's visible name from, as this check says it.</summary>
    public ZabbixDiscoveredNameSource NameSource { get; init; }

    /// <summary>Gets whether an ICMP check takes an answer from another address than the one it asked.</summary>
    public bool AllowRedirect { get; init; }
}
