// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>
/// An address a host is reached at, as the server's <c>interface</c> table sends it: what a proxy that polls its hosts
/// connects to. An SNMP interface's community and passphrases (<c>interface_snmp</c>) are secrets, and are not kept.
/// </summary>
public sealed record ZabbixProxyConfigurationInterface
{
    /// <summary>Initializes an interface.</summary>
    /// <param name="interfaceId">The interface's id.</param>
    /// <param name="type">What answers at the address.</param>
    public ZabbixProxyConfigurationInterface(ZabbixHostInterfaceId interfaceId, ZabbixInterfaceType type)
    {
        InterfaceId = interfaceId;
        Type = type;
    }

    /// <summary>Gets the interface's id.</summary>
    public ZabbixHostInterfaceId InterfaceId { get; init; }

    /// <summary>Gets what answers at the address: an agent, SNMP, IPMI or JMX.</summary>
    public ZabbixInterfaceType Type { get; init; }

    /// <summary>Gets whether it is the host's main interface of its type, the one an item uses unless it names another.</summary>
    public bool IsMain { get; init; }

    /// <summary>Gets whether Zabbix connects to <see cref="IP"/> rather than to <see cref="Dns"/>.</summary>
    public bool UseIP { get; init; }

    /// <summary>Gets the IP address, macros unresolved; empty when the host has none.</summary>
    public string IP { get; init; } = string.Empty;

    /// <summary>Gets the DNS name, macros unresolved; empty when the host has none.</summary>
    public string Dns { get; init; } = string.Empty;

    /// <summary>Gets the port, a number or a macro.</summary>
    public ZabbixPort Port { get; init; }

    /// <summary>Gets where Zabbix connects: <see cref="IP"/> or <see cref="Dns"/>, as <see cref="UseIP"/> says. Macros are unresolved.</summary>
    public string Address => UseIP ? IP : Dns;
}
