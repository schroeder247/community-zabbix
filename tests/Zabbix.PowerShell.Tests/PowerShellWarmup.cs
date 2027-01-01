// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
[assembly: AssemblyFixture(typeof(Community.Zabbix.PowerShell.Tests.PowerShellWarmup))]

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Runs once, alone, before the first test: opens one runspace and uses <c>ConvertTo-SecureString</c> in it, so the
/// process's first import of PowerShell's core modules, and the process-wide caches it fills, is done before the tests open
/// runspaces in parallel. Fresh runspaces that first auto-loaded the same command at the same moment raced in those caches,
/// and one could find the command missing: the first tests of a Windows run, whose <c>Connect-ZbxServer</c> then never ran
/// and which failed later as <c>not connected</c>. <see cref="Shell.Open()"/> imports the core modules as each runspace
/// opens, so no test's script auto-loads one.
/// </summary>
public sealed class PowerShellWarmup
{
    public PowerShellWarmup()
    {
        using Shell shell = Shell.Open();
        Assert.Empty(shell.Invoke("$null = ConvertTo-SecureString 'warm-up' -AsPlainText -Force").Errors);
    }
}
