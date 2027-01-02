// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Propagates a host group's permissions and tag filters to its subgroups (<c>hostgroup.propagate</c>).</para>
/// </summary>
[Cmdlet(VerbsLifecycle.Invoke, "ZbxHostGroupPropagation", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixHostGroup))]
public sealed class InvokeZbxHostGroupPropagationCommand : ZabbixTargetCmdlet<ZabbixHostGroup>
{
    /// <summary>The host groups to propagate, by name: exact, as Zabbix stores it, with no wildcards; a name two host groups share is an error, and neither is propagated. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixHostGroup>]
    public override string[]? Name { get; set; }

    /// <summary>The host groups to propagate, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ZabbixPositiveId]
    [ZabbixIdCompleter<ZabbixHostGroup>]
    public ZabbixHostGroupId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override ulong[]? IdValues
    {
        get => ZabbixIdValues.Numbers(Id);
        set => Id = ZabbixIdValues.Typed<ZabbixHostGroupId>(value);
    }

    /// <summary>Propagates the group's user permissions to its subgroups.</summary>
    [Parameter]
    public SwitchParameter Permissions { get; set; }

    /// <summary>Propagates the group's tag filters to its subgroups.</summary>
    [Parameter]
    public SwitchParameter TagFilters { get; set; }

    /// <summary>Writes the host groups, read back after the propagation; without it the command writes nothing.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>
    /// Propagates without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an
    /// explicit <c>-Confirm</c> still apply.
    /// </summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    private readonly List<ZabbixReference<ZabbixHostGroup>> _groups = [];

    /// <inheritdoc/>
    private protected override string Doing => "propagate";

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (TryTargets(out List<ZabbixReference<ZabbixHostGroup>> references)) _groups.AddRange(references);
    }

    /// <inheritdoc/>
    private protected override void FinishInput()
    {
        if (!TryConfirm(_groups, "Propagate to the subgroups of host group", Force, out IReadOnlyList<ulong> ids)) return;
        var request = new ZabbixHostGroupPropagateRequest
        {
            Groups = [.. ids.Select(id => new ZabbixHostGroupPropagateGroupRequest { GroupId = id })],
            PropagatePermissions = Permissions.IsPresent,
            PropagateTagFilters = TagFilters.IsPresent,
        };
        if (!TryRun(cancellationToken => ZabbixClient.HostGroups.PropagateAsync(request, cancellationToken), out _, ids) || !PassThru) return;
        if (TryRun(cancellationToken => ZabbixEntities.Of<ZabbixHostGroup>().SelectByIdAsync(ZabbixClient, ids, cancellationToken), out IReadOnlyList<ZabbixHostGroup>? groups, ids.ToArray()))
        {
            foreach (ZabbixHostGroup group in groups) WriteResult(group);
        }
    }
}
