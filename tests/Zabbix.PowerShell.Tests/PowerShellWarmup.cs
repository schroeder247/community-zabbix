// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
[assembly: AssemblyFixture(typeof(Community.Zabbix.PowerShell.Tests.PowerShellWarmup))]

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Runs once, alone, before the first test: uses <c>ConvertTo-SecureString</c> in one runspace, so the engine's first
/// autoload of Microsoft.PowerShell.Security, and the process-wide module cache it fills, is done before the tests open
/// runspaces in parallel. Fresh runspaces that first use the same autoloaded command at the same moment race in that cache,
/// and one can find the command missing: the first tests of a Windows run, whose <c>Connect-ZbxServer</c> then never ran
/// and which failed later as <c>not connected</c>. The tests' own inline <c>ConvertTo-SecureString</c> calls find the
/// module cached.
/// </summary>
public sealed class PowerShellWarmup
{
    public PowerShellWarmup()
    {
        using Shell shell = Shell.Open();
        Assert.Empty(shell.Invoke("$null = ConvertTo-SecureString 'warm-up' -AsPlainText -Force").Errors);
    }
}
