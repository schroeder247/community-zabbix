// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets the running agent, proxy and watch sessions of this PowerShell session.</para>
/// <para type="description">
/// Writes the session objects: every one, or those <c>-Name</c> and <c>-Kind</c> select, oldest first. An agent's and a
/// proxy's object tell what it does (its status, its listener, the configuration it holds), and every other session
/// command takes the object from the pipeline.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxSession", DefaultParameterSetName = ZabbixParameterSets.ByName)]
[OutputType(typeof(IZabbixSession))]
public sealed class GetZbxSessionCommand : ZabbixSessionCmdlet
{
    /// <summary>
    /// The sessions' names (the <c>-Name</c> each was started with), with wildcards, given or piped as text: every
    /// session that has the name, of whichever kind, and every session when omitted. A name without wildcards that no session
    /// has is an <c>ObjectNotFound</c> error; a pattern that matches none writes
    /// nothing.
    /// </summary>
    [Parameter(Position = 0, ValueFromPipeline = true, ParameterSetName = ZabbixParameterSets.ByName)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    [ZabbixAnySessionCompleter]
    public override string[]? Name { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        foreach (IZabbixSession session in Selected()) WriteResult(session);
    }
}
