// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary><para type="synopsis">Stops an active-proxy session.</para></summary>
[Cmdlet(VerbsLifecycle.Stop, "ZbxActiveProxy", SupportsShouldProcess = true)]
public sealed class StopZbxActiveProxyCommand : ZabbixStopSessionCmdlet
{
    /// <summary>The session's name (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>), or the session, piped or given.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public override string Name { get; set; } = null!;

    private protected override string SessionKind => "active proxy";

    private protected override string NotFoundErrorId => "ZabbixActiveProxyNotFound";

    private protected override IZabbixSession? Find(string name) => ZabbixContext.Sessions.TryGet(name, out ZabbixActiveProxySession? session) ? session : null;
}
