// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets graph items (<c>graphitem.get</c>): the items plotted on a graph, and how.</para>
/// <para type="description">
/// By graph (<c>-Id</c>; piped objects with a <c>GraphId</c> bind to it) or by item (<c>-ItemId</c>). There is no
/// name, <c>-Filter</c> or search selection: <c>graphitem.get</c> takes only graph and item ids. <c>-Include Graphs</c>
/// adds each graph item's graphs; <c>-First</c> and <c>-Skip</c> page the answer.
/// </para>
/// </summary>
/// <remarks>
/// Hand-written: <c>ZabbixGraphItemGetParameters</c> has neither <c>filter</c> nor <c>search</c> (only
/// <c>graphids</c>/<c>itemids</c>), so it cannot implement <see cref="IZabbixGetParameters"/> and
/// <see cref="ZabbixGetCmdlet{TEntity,TParameters}"/> does not fit it.
/// </remarks>
[Cmdlet(VerbsCommon.Get, "ZbxGraphItem", DefaultParameterSetName = ById, SupportsPaging = true)]
[OutputType(typeof(ZabbixGraphItem))]
public sealed class GetZbxGraphItemCommand : ZabbixServerCmdlet
{
    private const string ById = "ById";
    private const string ByItem = "ByItem";

    /// <summary>The graphs whose items to get.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ById, ValueFromPipelineByPropertyName = true)]
    [Alias("GraphId")]
    [ZabbixId]
    public ZabbixGraphId[]? Id { get; set; }

    /// <summary>The items whose graph items to get, instead of a graph.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ByItem)]
    public ZabbixItemId[]? ItemId { get; set; }

    /// <summary>The related objects to return with every field: <c>Graphs</c>, each graph item's graphs.</summary>
    [Parameter]
    [ValidateSet("Graphs")]
    public string[]? Include { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (Paging.Exhausted) return;
        var parameters = new ZabbixGraphItemGetParameters
        {
            GraphIds = ParameterSetName == ById ? [.. Id!] : null,
            ItemIds = ParameterSetName == ByItem ? [.. ItemId!] : null,
            Limit = Paging.Limit,
            SelectGraphs = Includes(Include, "Graphs") ? ZabbixOutput.Extend : null,
        };
        if (TryRun(cancellationToken => ZabbixClient.GraphItems.GetAsync(parameters, cancellationToken), out IReadOnlyList<ZabbixGraphItem>? items, parameters)) WritePaged(items);
    }
}
