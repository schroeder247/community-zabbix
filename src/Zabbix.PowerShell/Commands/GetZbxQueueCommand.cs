// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets the item queue: how many items are overdue, and by how much (<c>queue.get</c>, super admin only).</para>
/// <para type="description">
/// An overview grouped by item type (default) or by proxy (<c>-ByProxy</c>); the overdue items themselves with
/// <c>-Details</c>. <c>-First</c> and <c>-Skip</c> page the overview's rows, or with <c>-Details</c> the overdue items
/// (the 100 most overdue when <c>-First</c> is omitted, at most 10,000).
/// </para>
/// </summary>
/// <remarks>
/// The trapper keys its rows by id. A row by proxy gets the proxy's name as a <c>Proxy</c> note (proxy 0, the server
/// itself, none), and an overdue item its <c>Item</c> and <c>Host</c> names, from <c>proxy.get</c> and <c>item.get</c>,
/// best effort: the views show the names, the ids stay on the rows.
/// </remarks>
[Cmdlet(VerbsCommon.Get, "ZbxQueue", DefaultParameterSetName = OverviewSet, SupportsPaging = true)]
[OutputType(typeof(ZabbixQueueDelays), ParameterSetName = new[] { OverviewSet })]
[OutputType(ByProxyTypeName, ParameterSetName = new[] { OverviewSet })]
[OutputType(typeof(ZabbixQueueDetails), ParameterSetName = new[] { DetailsSet })]
public sealed class GetZbxQueueCommand : ZabbixServerWireCmdlet
{
    private const string OverviewSet = "Overview";
    private const string DetailsSet = "Details";

    /// <summary>The type name the by-proxy rows carry first, so their view names the proxy rather than the item type.</summary>
    internal const string ByProxyTypeName = "Community.Zabbix.ZabbixQueueDelays#ByProxy";

    /// <summary>
    /// The server's trapper: <c>host</c> or <c>host:port</c> (port 10051 when omitted; an IPv6 address with a port is
    /// bracketed, <c>[::1]:10051</c>). Several are the nodes of one HA cluster, tried in order. The connection's
    /// (<c>Connect-ZbxServer -Trapper</c>), else the active HA node's, when omitted.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    [ZabbixEndPoint]
    public DnsEndPoint[]? Server { get; set; }

    /// <summary>Groups the overview by proxy rather than by item type.</summary>
    [Parameter(ParameterSetName = OverviewSet)]
    public SwitchParameter ByProxy { get; set; }

    /// <summary>Lists the overdue items themselves, most overdue first, instead of the overview.</summary>
    [Parameter(Mandatory = true, ParameterSetName = DetailsSet)]
    public SwitchParameter Details { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (Paging.Exhausted) return;
        if (ParameterSetName == DetailsSet)
        {
            if (TryRun(async cancellationToken =>
                {
                    ZabbixQueueDetails details = await CallWireAsync(Server, WireRequestClass.NoCredentials,
                        (wire, token) => wire.GetQueueDetailsAsync(DetailsCount(), token), cancellationToken).ConfigureAwait(false);
                    return (details, await ItemNamesAsync(details.Items.Select(item => item.ItemId.Value), cancellationToken).ConfigureAwait(false));
                }, out (ZabbixQueueDetails Details, Dictionary<ulong, (string? Item, string? Host)> Names) answer, Server is null ? Connected.Name : string.Join(", ", Server.Select(ZabbixEndPoint.Format))))
            {
                foreach (ZabbixQueuedItem item in answer.Details.Items)
                {
                    (string? name, string? host) = answer.Names.GetValueOrDefault(item.ItemId.Value);
                    Note(item, "Item", name);
                    Note(item, "Host", host);
                }
                if (PagingParameters.IncludeTotalCount.IsPresent) WriteObject(PagingParameters.NewTotalCount((ulong)answer.Details.Total, 1.0));
                WriteResult(answer.Details with { Items = answer.Details.Items.Where(_ => Paging.Admit()).ToArray() });  // an array, which the shell indexes
            }
        }
        else if (TryRun(async cancellationToken =>
            {
                ZabbixQueueOverview overview = ByProxy ? ZabbixQueueOverview.ByProxy : ZabbixQueueOverview.ByItemType;
                IReadOnlyList<ZabbixQueueDelays> rows = await CallWireAsync(Server, WireRequestClass.NoCredentials,
                    (wire, token) => wire.GetQueueAsync(overview, token), cancellationToken).ConfigureAwait(false);
                return (rows, ByProxy ? await ProxyNamesAsync(rows.Select(row => row.ProxyId?.Value ?? 0), cancellationToken).ConfigureAwait(false) : []);
            }, out (IReadOnlyList<ZabbixQueueDelays> Rows, Dictionary<ulong, string> Names) queue, Server is null ? Connected.Name : string.Join(", ", Server.Select(ZabbixEndPoint.Format))))
        {
            WritePaged<object>([.. queue.Rows.Select(row =>
            {
                if (!ByProxy) return (object)row;
                // The by-proxy view (Zabbix.PowerShell.format.ps1xml) names the proxy; proxy 0 is the server itself.
                PSObject shell = Note(row, "Proxy", row.ProxyId is { } id && queue.Names.TryGetValue(id.Value, out string? name) ? name : null);
                shell.TypeNames.Insert(0, ByProxyTypeName);
                return shell;
            })]);
        }
    }

    // The overdue items the trapper lists: what -First lets through plus what -Skip passes over, the 100 most overdue
    // without -First; the trapper lists at most 10,000.
    private int DetailsCount() => Math.Min(10000, Paging.Limit ?? (PagingParameters.First == ulong.MaxValue ? 100 + (int)Math.Min(PagingParameters.Skip, 10000) : 10000));
}
