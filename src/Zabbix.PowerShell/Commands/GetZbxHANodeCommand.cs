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
/// All nodes, the nodes with the given ids, or the nodes whose <c>-Name</c>, <c>-Address</c> and <c>-Status</c> match
/// exactly (no wildcards: <c>hanode.get</c> has no search). <c>-First</c> and <c>-Skip</c> page the answer.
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
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ById)]
    [ValidateNotNullOrEmpty]
    public string[]? Id { get; set; }

    /// <summary>The node's visible name; exact match.</summary>
    [Parameter(ParameterSetName = ZabbixParameterSets.All)]
    public string? Name { get; set; }

    /// <summary>The node's address; exact match.</summary>
    [Parameter(ParameterSetName = ZabbixParameterSets.All)]
    public string? Address { get; set; }

    /// <summary>The node's status; exact match.</summary>
    [Parameter(ParameterSetName = ZabbixParameterSets.All)]
    public ZabbixHANodeStatus? Status { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (Paging.Exhausted) return;
        Dictionary<string, ZabbixFieldValue>? filter = null;
        if (Name is not null || Address is not null || Status is not null)
        {
            filter = new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal);
            if (Name is not null) filter["name"] = Name;
            if (Address is not null) filter["address"] = Address;
            if (Status is not null) filter["status"] = (int)Status.Value;
        }
        var parameters = new ZabbixHANodeGetParameters
        {
            HANodeIds = ParameterSetName == ZabbixParameterSets.ById ? [.. Id!] : null,
            Filter = new(filter),
            Limit = Paging.Limit,
        };
        if (TryRun(cancellationToken => ZabbixClient.HANodes.GetAsync(parameters, cancellationToken), out IReadOnlyList<ZabbixHANode>? nodes, parameters)) WritePaged(nodes);
    }
}
