// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary><para type="synopsis">Gets the running passive-agent sessions of this runspace, every one or those a name or pattern selects.</para></summary>
[Cmdlet(VerbsCommon.Get, "ZbxPassiveAgent")]
[OutputType(typeof(ZabbixAgentSession))]
public sealed class GetZbxPassiveAgentCommand : ZabbixAgentKindCommand
{
    private protected override ZabbixAgentKind Kind => ZabbixAgentKind.Passive;

    /// <summary>
    /// The sessions' names (<c>Start-ZbxPassiveAgent</c>'s <c>-Name</c>), with wildcards; every running passive-agent session
    /// when omitted. A name without wildcards that no session has is an <c>ObjectNotFound</c> error; a pattern that matches
    /// none writes nothing.
    /// </summary>
    [Parameter(Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    [ZabbixSessionCompleter<ZabbixAgentSession>]
    public string[]? Name { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord() => GetByName(Name);
}
