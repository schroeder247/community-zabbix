// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary><para type="synopsis">Gets the running active-proxy sessions of this runspace, every one or those a name or pattern selects.</para></summary>
[Cmdlet(VerbsCommon.Get, "ZbxActiveProxy")]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class GetZbxActiveProxyCommand : ZabbixCmdlet
{
    /// <summary>
    /// The sessions' names (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>), with wildcards; every running active-proxy session
    /// when omitted. A name without wildcards that no session has is an <c>ObjectNotFound</c> error; a pattern that matches
    /// none writes nothing.
    /// </summary>
    [Parameter(Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    [ZabbixSessionCompleter<ZabbixActiveProxySession>]
    public string[]? Name { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        IReadOnlyList<ZabbixActiveProxySession> selected = ZabbixSessionNames.Select(ZabbixContext.Sessions.OfType<ZabbixActiveProxySession>(), Name, out IReadOnlyList<string> missing);
        foreach (ZabbixActiveProxySession session in selected) WriteObject(session);
        foreach (string name in missing)
            WriteError(new ErrorRecord(new ItemNotFoundException($"no active-proxy session is named '{name}'"), "ZabbixActiveProxyNotFound", ErrorCategory.ObjectNotFound, name));
    }
}
