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
public sealed class InvokeZbxUserProvisionCommand : ZabbixTargetCmdlet<ZabbixUser>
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
    [ValidateRange(ValidateRangeKind.Positive)]
    public override ulong[]? Id { get; set; }

    /// <summary>Provisions without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    private readonly List<ZabbixReference<ZabbixUser>> _users = [];

    /// <inheritdoc/>
    private protected override string Doing => "provision";

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (TryTargets(out List<ZabbixReference<ZabbixUser>> references)) _users.AddRange(references);
    }

    /// <inheritdoc/>
    protected override void EndProcessing()
    {
        if (!TryConfirm(_users, "Provision user", Force, out IReadOnlyList<ulong> ids)) return;
        TryRun(cancellationToken => ZabbixClient.Users.ProvisionAsync(ids, cancellationToken), out _, ids);
    }
}
