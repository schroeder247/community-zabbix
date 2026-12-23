// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Represents the trapper a host's values go to, <c>Resolve-ZbxTrapperEndpoint</c>'s output: the proxy that monitors the
/// host, or the server.
/// </summary>
public sealed class ZabbixTrapperEndpoint
{
    /// <summary>The host's id.</summary>
    public required ZabbixHostId HostId { get; init; }

    /// <summary>The host's technical name.</summary>
    public string? HostName { get; init; }

    /// <summary>The proxy whose trapper it is (the host's proxy, or the proxy its proxy group assigned it); <see langword="null"/> for the server's.</summary>
    public ZabbixProxyId? ProxyId { get; init; }

    /// <summary>The address of the first node to try.</summary>
    public required string Address { get; init; }

    /// <summary>The port of the first node to try.</summary>
    public required int Port { get; init; }

    /// <summary>Every node to try, in order: the server's high-availability nodes when <c>Connect-ZbxServer -Trapper</c> named several.</summary>
    public required IReadOnlyList<DnsEndPoint> Nodes { get; init; }
}
