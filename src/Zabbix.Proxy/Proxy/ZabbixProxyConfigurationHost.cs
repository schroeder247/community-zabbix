// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>A host the proxy monitors, as the server's <c>hosts</c> table sends it.</summary>
public sealed record ZabbixProxyConfigurationHost
{
    /// <summary>Initializes a host.</summary>
    /// <param name="hostId">The host's id.</param>
    /// <param name="hostName">The technical name, which senders and agents use.</param>
    /// <param name="name">The visible name.</param>
    /// <param name="status">Whether it is monitored.</param>
    public ZabbixProxyConfigurationHost(ZabbixHostId hostId, string hostName, string name, ZabbixHostStatus status)
    {
        HostId = hostId;
        HostName = hostName;
        Name = name;
        Status = status;
    }

    /// <summary>Gets the host's id.</summary>
    public ZabbixHostId HostId { get; init; }

    /// <summary>Gets the technical name, which senders and agents use.</summary>
    public string HostName { get; init; }

    /// <summary>Gets the visible name.</summary>
    public string Name { get; init; }

    /// <summary>Gets whether it is monitored.</summary>
    public ZabbixHostStatus Status { get; init; }
}
