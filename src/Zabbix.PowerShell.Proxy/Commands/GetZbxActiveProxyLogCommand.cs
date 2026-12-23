// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary><para type="synopsis">Gets the recent log lines of a running active-proxy session's own ring buffer (its loop runs off any command's pipeline).</para></summary>
[Cmdlet(VerbsCommon.Get, "ZbxActiveProxyLog")]
[OutputType(typeof(ZabbixSessionLogEntry))]
public sealed class GetZbxActiveProxyLogCommand : ZabbixGetSessionLogCmdlet
{
    /// <summary>
    /// The sessions' names (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>), with wildcards, or the sessions themselves, given
    /// or piped. A name without wildcards that no session has is an <c>ObjectNotFound</c> error; a pattern that matches
    /// none does nothing.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public override string[]? Name { get; set; }

    private protected override string SessionKind => "active proxy";

    private protected override string NotFoundErrorId => "ZabbixActiveProxyNotFound";

    private protected override IReadOnlyList<IZabbixSession> Running => ZabbixContext.Sessions.OfType<ZabbixActiveProxySession>();
}
