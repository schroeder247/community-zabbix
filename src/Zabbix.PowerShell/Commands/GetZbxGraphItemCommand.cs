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
/// By graph (<c>-Graph</c>: an id, a name or the object; a piped graph, or an object with a <c>GraphId</c>, binds to it)
/// or by item (<c>-Item</c>). There is no <c>-Id</c>, name, <c>-Filter</c> or search selection: <c>graphitem.get</c>
/// selects by graph and by item only, never by a graph item's own id. <c>-Include Graphs</c> adds each graph item's
/// graphs; <c>-First</c> and <c>-Skip</c> page the answer.
/// </para>
/// </summary>
/// <remarks>
/// Hand-written: <c>ZabbixGraphItemGetParameters</c> has neither <c>filter</c> nor <c>search</c> (only
/// <c>graphids</c>/<c>itemids</c>), so it cannot implement <see cref="IZabbixGetParameters"/> and
/// <see cref="ZabbixGetCmdlet{TEntity,TParameters}"/> does not fit it. Its parameters are the generated ones a graph
/// and an item are given by everywhere: a reference, with the id member as the alias.
/// </remarks>
[Cmdlet(VerbsCommon.Get, "ZbxGraphItem", DefaultParameterSetName = ByGraph, SupportsPaging = true)]
[OutputType(typeof(ZabbixGraphItem))]
public sealed class GetZbxGraphItemCommand : ZabbixServerCmdlet
{
    private const string ByGraph = "ByGraph";
    private const string ByItem = "ByItem";

    /// <summary>The graphs whose items to get: ids, names or objects (e.g. from <c>Get-ZbxGraph</c>).</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ByGraph, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [Alias("GraphId")]
    [ZabbixReference<ZabbixGraph>(PipelineProperty = nameof(Graph))]
    [ZabbixCompleter<ZabbixGraph>]
    public ZabbixReference<ZabbixGraph>[]? Graph { get; set; }

    /// <summary>The items whose graph items to get, instead of a graph: ids, names or objects (e.g. from <c>Get-ZbxItem</c>).</summary>
    [Parameter(Mandatory = true, ParameterSetName = ByItem)]
    [Alias("ItemId")]
    [ZabbixReference<ZabbixItem>]
    [ZabbixCompleter<ZabbixItem>]
    public ZabbixReference<ZabbixItem>[]? Item { get; set; }

    /// <summary>The related objects to return with every field: <c>Graphs</c>, each graph item's graphs.</summary>
    [Parameter]
    [ValidateSet("Graphs")]
    public string[]? Include { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (Paging.Exhausted) return;
        object? target = ParameterSetName == ByGraph ? Graph : Item;
        TryRun(async cancellationToken =>
        {
            // A name that matches nothing is its own error (ResolveAsync); when none is left, nothing is read.
            IReadOnlyList<ulong> ids = ParameterSetName == ByGraph
                ? await ResolveAsync(Graph!, cancellationToken).ConfigureAwait(false)
                : await ResolveAsync(Item!, cancellationToken).ConfigureAwait(false);
            if (ids.Count == 0) return (IReadOnlyList<ZabbixGraphItem>)[];
            var query = ParameterSetName == ByGraph ? ZabbixClient.GraphItems.Where(i => i.GraphId.In([.. ids])) : ZabbixClient.GraphItems.Where(i => i.ItemId.In([.. ids]));
            if (Paging.Limit is { } limit) query = query.Take(limit);
            if (Includes(Include, "Graphs")) query = query.Include(i => i.Graphs);
            return await NamedAsync(await query.ToListAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }, out IReadOnlyList<ZabbixGraphItem>? items, target);
        if (items is not null) WritePaged(items);
    }
}
