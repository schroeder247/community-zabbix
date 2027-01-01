// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Empties the log lines running agent and proxy sessions keep.</para>
/// <para type="description">The sessions keep running and log on. A watch keeps no log.</para>
/// </summary>
[Cmdlet(VerbsCommon.Clear, "ZbxSessionLog", SupportsShouldProcess = true, DefaultParameterSetName = ZabbixParameterSets.ByName)]
public sealed class ClearZbxSessionLogCommand : ZabbixSessionCmdlet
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

    /// <summary>Empties the logs without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    private protected override bool Concerns(IZabbixSession session) => session is IZabbixLoggedSession;

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        foreach (IZabbixSession session in Visit(Selected()))
        {
            if (session is IZabbixLoggedSession logged && ShouldProcessUnlessForced(session.Name, $"Clear the {session.Kind} session's log", Force)) logged.Logs.Clear();
        }
    }
}
