// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Represents a connection's API info, <c>Get-ZbxApiInfo</c>'s output: the server's API version alongside the
/// connection's own name, endpoint, trapper and how it authenticates.
/// </summary>
public sealed record ZabbixApiInfo
{
    /// <summary>Gets the server's API version (<c>apiinfo.version</c>).</summary>
    public required Version Version { get; init; }

    /// <summary>Gets the connection's name in the runspace's context.</summary>
    public required string Connection { get; init; }

    /// <summary>Gets the JSON-RPC endpoint.</summary>
    public required Uri Endpoint { get; init; }

    /// <summary>Gets the trapper the connection sends the server's own protocol to (<c>Connect-ZbxServer -Trapper</c>): the nodes of a cluster, in order; empty when none was given, and the active node is asked for.</summary>
    public required IReadOnlyList<System.Net.DnsEndPoint> Trapper { get; init; }

    /// <summary>Gets how the connection authenticates, e.g. <c>ZabbixApiTokenCredential</c>.</summary>
    public required string Credential { get; init; }
}
