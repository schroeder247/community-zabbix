// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>Shared body for <c>Get-ZbxActiveAgent</c> and <c>Get-ZbxPassiveAgent</c>: both kinds are kept as the same <see cref="ZabbixAgentSession"/>, told apart by <see cref="ZabbixAgentSession.Kind"/>.</summary>
public abstract class ZabbixAgentKindCommand : ZabbixCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixAgentKindCommand()
    {
    }

    private protected abstract ZabbixAgentKind Kind { get; }

    private protected void GetByName(string[]? names)
    {
        IEnumerable<ZabbixAgentSession> running = ZabbixContext.Sessions.OfType<ZabbixAgentSession>().Where(session => session.Kind == Kind);
        IReadOnlyList<ZabbixAgentSession> selected = ZabbixSessionNames.Select(running, names, out IReadOnlyList<string> missing);
        foreach (ZabbixAgentSession session in selected) WriteObject(session);
        foreach (string name in missing)
            WriteError(new ErrorRecord(new ItemNotFoundException($"no {ZabbixAgentSession.Word(Kind)} agent session is named '{name}'"), "ZabbixAgentNotFound", ErrorCategory.ObjectNotFound, name));
    }
}
