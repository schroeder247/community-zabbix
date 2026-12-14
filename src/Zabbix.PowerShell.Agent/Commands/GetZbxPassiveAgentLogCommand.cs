// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary><para type="synopsis">Gets the recent log lines of a running passive-agent session's own ring buffer (its loop runs off any command's pipeline).</para></summary>
[Cmdlet(VerbsCommon.Get, "ZbxPassiveAgentLog")]
[OutputType(typeof(ZabbixSessionLogEntry))]
public sealed class GetZbxPassiveAgentLogCommand : ZabbixGetSessionLogCmdlet
{
    /// <summary>The session's name (<c>Start-ZbxPassiveAgent</c>'s <c>-Name</c>), or the session, piped or given.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixSessionCompleter<ZabbixAgentSession>]
    public override string Name { get; set; } = null!;

    private protected override string SessionKind => "passive agent";

    private protected override string NotFoundErrorId => "ZabbixAgentNotFound";

    private protected override IZabbixSession? Find(string name) => ZabbixAgentSession.Find(ZabbixContext, name, ZabbixAgentKind.Passive);
}
