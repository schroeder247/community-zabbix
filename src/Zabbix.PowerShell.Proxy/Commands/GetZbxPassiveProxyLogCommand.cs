// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary><para type="synopsis">Gets the recent log lines of a running passive-proxy session's own ring buffer.</para></summary>
[Cmdlet(VerbsCommon.Get, "ZbxPassiveProxyLog")]
[OutputType(typeof(ZabbixSessionLogEntry))]
public sealed class GetZbxPassiveProxyLogCommand : ZabbixGetSessionLogCmdlet
{
    /// <summary>The session's name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>), or the session, piped or given.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixSessionCompleter<ZabbixPassiveProxySession>]
    public override string Name { get; set; } = null!;

    private protected override string SessionKind => "passive proxy";

    private protected override string NotFoundErrorId => "ZabbixPassiveProxyNotFound";

    private protected override IZabbixSession? Find(string name) => ZabbixContext.Sessions.TryGet(name, out ZabbixPassiveProxySession? session) ? session : null;
}
