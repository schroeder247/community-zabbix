// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets the server's HA cluster nodes (<c>hanode.get</c>).</para>
/// <para type="description">
/// All nodes, the nodes with the given ids, or the nodes whose <c>-Name</c>, <c>-Address</c> and <c>-Status</c> match.
/// <c>-Name</c> takes several names, and patterns with <c>*</c> and <c>?</c> as every <c>Get-</c> does; <c>hanode.get</c>
/// has no search, so a pattern is matched here, among the few nodes a cluster has. <c>-Address</c> and <c>-Status</c>
/// match exactly. <c>-First</c> and <c>-Skip</c> page the answer.
/// </para>
/// </summary>
/// <remarks>
/// Hand-written: <c>ZabbixHANodeGetParameters</c> has <c>filter</c> but no <c>search</c>, so it cannot implement
/// <see cref="IZabbixGetParameters"/>.
/// </remarks>
[Cmdlet(VerbsCommon.Get, "ZbxHANode", DefaultParameterSetName = ZabbixParameterSets.All, SupportsPaging = true)]
[OutputType(typeof(ZabbixHANode))]
public sealed class GetZbxHANodeCommand : ZabbixServerCmdlet
{
    /// <summary>The node ids: CUIDs, 25-character strings, not numbers.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ValidateNotNullOrEmpty]
    public string[]? Id { get; set; }

    /// <summary>The nodes' names: exact, or patterns with <c>*</c> and <c>?</c>. An exact name is matched by the server; a pattern is matched here, against every node the other parameters select.</summary>
    [Parameter(Position = 0, ParameterSetName = ZabbixParameterSets.All)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    public string[]? Name { get; set; }

    /// <summary>The node's address; exact match.</summary>
    [Parameter(ParameterSetName = ZabbixParameterSets.All)]
    public string? Address { get; set; }

    /// <summary>The node's status; exact match.</summary>
    [Parameter(ParameterSetName = ZabbixParameterSets.All)]
    public ZabbixHANodeStatus? Status { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (Paging.Exhausted) return;
        // hanode.get has a filter and no search: exact names go to the server, and a pattern is matched here.
        WildcardPattern[]? patterns = Name is { Length: > 0 } && Name.Any(WildcardPattern.ContainsWildcardCharacters)
            ? [.. Name.Select(name => WildcardPattern.Get(name, WildcardOptions.IgnoreCase))]
            : null;
        Dictionary<string, ZabbixFieldValue>? filter = null;
        if (Name is not null || Address is not null || Status is not null)
        {
            filter = new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal);
            if (Name is { Length: > 0 } && patterns is null) filter["name"] = Name;
            if (Address is not null) filter["address"] = Address;
            if (Status is not null) filter["status"] = (int)Status.Value;
        }
        var parameters = new ZabbixHANodeGetParameters
        {
            HANodeIds = ParameterSetName == ZabbixParameterSets.ById ? [.. Id!] : null,
            Filter = new(filter),
            // A page of the nodes a pattern matches is cut here, after the match.
            Limit = patterns is null ? Paging.Limit : null,
        };
        if (!TryRun(cancellationToken => ZabbixClient.HANodes.ListAsync(parameters, cancellationToken), out IReadOnlyList<ZabbixHANode>? nodes, parameters)) return;
        WritePaged(patterns is null ? nodes : [.. nodes.Where(node => node.Name is { } name && patterns.Any(pattern => pattern.IsMatch(name)))]);
    }
}
