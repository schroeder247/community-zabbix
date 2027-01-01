// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Stops agent, proxy and watch sessions.</para>
/// <para type="description">
/// Each session delivers what it still holds, ends its loops and closes its listener before the command goes on. A name
/// selects every session that has it, so <c>-Kind</c> narrows the choice where an agent and a proxy share one. A watch is
/// a job too: it stops as <c>Stop-Job</c> stops it, and the values it collected stay with <c>Receive-Job</c>.
/// </para>
/// </summary>
[Cmdlet(VerbsLifecycle.Stop, "ZbxSession", SupportsShouldProcess = true, DefaultParameterSetName = ZabbixParameterSets.ByName)]
public sealed class StopZbxSessionCommand : ZabbixSessionCmdlet
{
    /// <summary>
    /// The sessions' names (the <c>-Name</c> each was started with), with wildcards, given or piped as text: every
    /// session that has the name, of whichever kind; <c>*</c> is every session. A name without wildcards that no session
    /// has is an <c>ObjectNotFound</c> error; a pattern that matches none does nothing.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ParameterSetName = ZabbixParameterSets.ByName)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    [ZabbixAnySessionCompleter]
    public override string[]? Name { get; set; }

    /// <summary>Stops the sessions without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        foreach (IZabbixSession session in Visit(Selected()))
        {
            if (!ShouldProcessUnlessForced(session.Name, $"Stop {session.Kind} session", Force)) continue;
            ZabbixContext.Sessions.Forget(session);
            using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
            TryRun(async _ => await session.DisposeAsync().ConfigureAwait(false), session.Name);
        }
    }
}
