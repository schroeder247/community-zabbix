// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Provisions users from their directory's mapped groups and media (<c>user.provision</c>).</para>
/// </summary>
[Cmdlet(VerbsLifecycle.Invoke, "ZbxUserProvision", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true)]
public sealed class InvokeZbxUserProvisionCommand : ZabbixBatchedTargetCmdlet<ZabbixUser>
{
    /// <summary>The users to provision, by user name: exact, as Zabbix stores it, with no wildcards; a name two users share is an error, and neither is provisioned. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixUser>]
    public override string[]? Name { get; set; }

    /// <summary>The users to provision, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ZabbixPositiveId]
    public ZabbixUserId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override ulong[]? IdValues
    {
        get => ZabbixIdValues.Numbers(Id);
        set => Id = ZabbixIdValues.Typed<ZabbixUserId>(value);
    }

    /// <summary>Provisions without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override string Doing => "provision";

    /// <inheritdoc/>
    protected override void ProcessRecord() => Gather(Change);

    /// <inheritdoc/>
    protected override void EndProcessing() => Release(Change);

    private void Change(IReadOnlyList<ZabbixReference<ZabbixUser>> arrived)
    {
        IReadOnlyList<ulong> changed = ConfirmAndChange(arrived, "Provision user", Force, (ids, options, cancellationToken)
            => ZabbixBatchIds.OfAsync<ZabbixUserId>(ZabbixClient.Users.ProvisionAsync([.. ids], options, cancellationToken), id => id.Value));
    }
}
