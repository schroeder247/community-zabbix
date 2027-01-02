// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets the server's "System information" statistics (<c>status.get type=full</c>, super admin only).</para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxServerStatus")]
[OutputType(typeof(ZabbixServerStatus))]
public sealed class GetZbxServerStatusCommand : ZabbixServerWireCmdlet
{
    /// <summary>
    /// The server's trapper: <c>host</c> or <c>host:port</c> (port 10051 when omitted; an IPv6 address with a port is
    /// bracketed, <c>[::1]:10051</c>). Several are the nodes of one HA cluster, tried in order. The connection's
    /// (<c>Connect-ZbxServer -Trapper</c>), else the active HA node's, when omitted.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    [ZabbixEndPoint]
    public DnsEndPoint[]? Server { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (TryRun(async cancellationToken =>
            {
                ZabbixServerStatus status = await CallWireAsync(Server, WireRequestClass.NoCredentials,
                    (wire, token) => wire.GetStatusAsync(token), cancellationToken).ConfigureAwait(false);
                return (status, await ProxyNamesAsync(status.Proxies.Select(proxy => proxy.ProxyId.Value), cancellationToken).ConfigureAwait(false));
            }, out (ZabbixServerStatus Status, Dictionary<ulong, string> Names) answer, Connected.Name))
        {
            // Each proxy's row names it (ZabbixProxyLoad's view), its id beside the name.
            foreach (ZabbixProxyLoad proxy in answer.Status.Proxies) Note(proxy, "Proxy", answer.Names.GetValueOrDefault(proxy.ProxyId.Value));
            WriteResult(answer.Status);
        }
    }
}
