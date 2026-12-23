// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// Provides the base of every <c>Stop-Zbx&lt;Session&gt;</c> cmdlet, which forgets each selected session in this runspace
/// and stops it (its loops cancelled and awaited), each confirmed with <c>ShouldProcess</c>.
/// </summary>
public abstract class ZabbixStopSessionCmdlet : ZabbixSessionCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixStopSessionCmdlet()
    {
    }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        foreach (IZabbixSession session in Selected())
        {
            if (!ShouldProcess(session.Name, $"Stop {SessionKind}")) continue;
            ZabbixContext.Sessions.Forget(session);
            using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
            TryRun(async _ => await session.DisposeAsync().ConfigureAwait(false), session.Name);
        }
    }
}
