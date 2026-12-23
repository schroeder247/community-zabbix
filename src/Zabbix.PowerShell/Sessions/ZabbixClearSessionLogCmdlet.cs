// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// Provides the base of every <c>Clear-Zbx&lt;Session&gt;Log</c> cmdlet, which empties each selected session's ring buffer
/// of log lines.
/// </summary>
public abstract class ZabbixClearSessionLogCmdlet : ZabbixSessionCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixClearSessionLogCmdlet()
    {
    }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        foreach (IZabbixLoggedSession logged in Selected().OfType<IZabbixLoggedSession>())
        {
            if (ShouldProcess(((IZabbixSession)logged).Name, $"Clear the {SessionKind} session's log")) logged.Logs.Clear();
        }
    }
}
