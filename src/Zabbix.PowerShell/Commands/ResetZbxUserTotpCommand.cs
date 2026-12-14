// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Resets users' TOTP secret, forcing MFA re-enrollment (<c>user.resettotp</c>).</para>
/// </summary>
[Cmdlet(VerbsCommon.Reset, "ZbxUserTotp", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixUser))]
public sealed class ResetZbxUserTotpCommand : ZabbixTargetCmdlet<ZabbixUser>
{
    /// <summary>The users whose TOTP secret to reset, by user name: exact, as Zabbix stores it, with no wildcards; a name two users share is an error, and neither is reset. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixUser>]
    public override string[]? Name { get; set; }

    /// <summary>The users whose TOTP secret to reset, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ValidateRange(ValidateRangeKind.Positive)]
    public override ulong[]? Id { get; set; }

    /// <summary>Writes the users, read back after the change; without it the command writes nothing.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>Resets without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    private readonly List<ZabbixReference<ZabbixUser>> _users = [];

    /// <inheritdoc/>
    private protected override string Doing => "reset the TOTP of";

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (TryTargets(out List<ZabbixReference<ZabbixUser>> references)) _users.AddRange(references);
    }

    /// <inheritdoc/>
    protected override void EndProcessing()
    {
        if (!TryConfirm(_users, "Reset TOTP of user", Force, out IReadOnlyList<ulong> ids)) return;
        if (!TryRun(async cancellationToken =>
        {
            IReadOnlyList<ulong> changed = await ZabbixClient.Users.ResetTotpAsync(ids, cancellationToken).ConfigureAwait(false);
            return PassThru ? await ZabbixEntities.Of<ZabbixUser>().SelectByIdAsync(ZabbixClient, changed, cancellationToken).ConfigureAwait(false) : [];
        }, out IReadOnlyList<ZabbixUser>? users, ids)) return;
        foreach (ZabbixUser user in users) WriteObject(user);
    }
}
