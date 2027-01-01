// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The commands that act on running agents and proxies, and the ones that build a proxy's data, with several records
/// piped: each record is done as it arrives, one that can't be is its own error, and the ones after it go on.
/// </summary>
public sealed class SessionPipelineTests
{
    // What a script writes when every name, session or row before it was handled.
    private static void Expect(Shell shell, string script, string[] output, params string[] errors)
    {
        Run run = shell.Invoke(script);

        Assert.True(errors.Length == run.Errors.Count && errors.Zip(run.Errors).All(pair => pair.Second.FullyQualifiedErrorId.StartsWith(pair.First, StringComparison.Ordinal)),
            script + ": " + string.Join(" | ", run.Errors.Select(error => error.FullyQualifiedErrorId + " " + error.Exception.Message)));
        Assert.Equal(output, run.Output.Select(value => value.ToString()));
    }

    [Fact]
    public void Piping_a_session_preserves_identity_when_another_kind_has_the_same_name()
    {
        using Shell shell = Shell.Open();
        try
        {
            Expect(shell, """
                $agent = Start-ZbxPassiveAgent shared 127.0.0.1 -Address 127.0.0.1 -Port 0 -PassThru -Confirm:$false
                $proxy = Start-ZbxPassiveProxy shared 127.0.0.1 -Address 127.0.0.1 -Port 0 -PassThru -Confirm:$false
                @('shared' | Get-ZbxSession).Count
                @(Get-ZbxSession -InputObject @($agent, $proxy)).Count
                $agent | Get-ZbxSession | ForEach-Object Kind
                $agent | Stop-ZbxSession -Confirm:$false
                Get-ZbxSession | ForEach-Object Kind
                """, ["2", "2", "PassiveAgent", "PassiveProxy"]);
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession -Name shared -Confirm:$false");
        }
    }

    [Fact]
    public void Several_sessions_piped_are_each_acted_on_and_a_missing_one_is_its_own_error()
    {
        using Shell shell = Shell.Open();
        try
        {
            Expect(shell, "1..3 | ForEach-Object { Start-ZbxPassiveAgent \"a$_\" 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false; Start-ZbxPassiveProxy \"p$_\" 127.0.0.1 -Address 127.0.0.1 -Port 0 -Confirm:$false }", []);

            Expect(shell, "'a1', 'none', 'p2' | Get-ZbxSession | ForEach-Object Name", ["a1", "p2"], "ZabbixSessionNotFound,");
            Expect(shell, "@(Get-ZbxSession | Select-Object -First 1).Count", ["1"]);
            Expect(shell, "'a1', 'none', 'p1' | Get-ZbxSessionLog | Out-Null; 'a1', 'none', 'p1' | Clear-ZbxSessionLog -Confirm:$false; 'after'", ["after"], "ZabbixSessionNotFound,", "ZabbixSessionNotFound,");

            Expect(shell, "Get-ZbxSession a* | Register-ZbxAgentHandler -KeyName app.x -ScriptBlock { 'x' } -PassThru | ForEach-Object Name", ["a1", "a2", "a3"]);
            Expect(shell, "'a1', 'none', 'a3' | Register-ZbxAgentHandler -KeyName app.y -ScriptBlock { 'y' } -PassThru | ForEach-Object Name", ["a1", "a3"], "ParameterArgumentTransformationError,");
            Expect(shell, "'app.x', 'app.none', 'app.y' | Test-ZbxAgentItem -Session a1 | ForEach-Object { [bool]$_.Error }", ["False", "True", "False"]);
            Expect(shell, "[pscustomobject]@{ KeyName = 'app.one'; ScriptBlock = { 'one' } }, [pscustomobject]@{ KeyName = 'app.two'; ScriptBlock = { 'two' } } | New-ZbxAgentHandler | Register-ZbxAgentHandler -Session a2; 'app.one', 'app.two' | Test-ZbxAgentItem -Session a2 | ForEach-Object Value", ["one", "two"]);
            Expect(shell, "Get-ZbxSession a* | Unregister-ZbxAgentHandler -KeyName app.y -Confirm:$false; 'after'", ["after"], "ZabbixAgentHandlerNotFound,");

            Expect(shell, "Get-ZbxSession p* | Register-ZbxProxyDataProvider -ScriptBlock { } -PassThru | ForEach-Object Name", ["p1", "p2", "p3"]);
            Expect(shell, "'p1', 'none', 'p3' | Unregister-ZbxProxyDataProvider -Confirm:$false; Get-ZbxSession p* | ForEach-Object { $_.DataProviders.Count }", ["0", "1", "0"], "ParameterArgumentTransformationError,");
            Expect(shell, "Get-ZbxSession p* | Register-ZbxProxyTaskHandler -ScriptBlock { } -PassThru | ForEach-Object Name", ["p1", "p2", "p3"]);
            Expect(shell, "'p1', 'p3', 'p3' | Unregister-ZbxProxyTaskHandler -Confirm:$false; Get-ZbxSession p* | ForEach-Object HasTaskHandler", ["False", "True", "False"], "ZabbixProxyHandlerNotFound,");
            // No configuration yet, so each session refuses the value; none of them ends the pipeline.
            Expect(shell, "Get-ZbxSession p* | Write-ZbxProxyHistory -HostName web-01 -Key app.x -Value 1 -Confirm:$false; 'after'", ["after"], "ZabbixProxyValueRefused,", "ZabbixProxyValueRefused,", "ZabbixProxyValueRefused,");

            Expect(shell, "Get-ZbxSession | Stop-ZbxSession -WhatIf; @(Get-ZbxSession).Count", ["6"]);
            Expect(shell, "'a1', 'none', 'p1' | Stop-ZbxSession -Confirm:$false; Get-ZbxSession | ForEach-Object Name | Sort-Object", ["a2", "a3", "p2", "p3"], "ZabbixSessionNotFound,");
            Expect(shell, "Get-ZbxSession -Kind PassiveProxy | Stop-ZbxSession -Confirm:$false; Get-ZbxSession | ForEach-Object Name | Sort-Object", ["a2", "a3"]);
        }
        finally
        {
            shell.Invoke("Get-ZbxSession | Stop-ZbxSession -Confirm:$false");
        }
    }

    [Fact]
    public void Each_row_of_proxy_data_is_an_entry_of_its_own_columns()
    {
        using Shell shell = Shell.Open();

        // The middle row gives what the others don't: none of it is left in the row after it.
        Expect(shell, """
            $rows = [pscustomobject]@{ ItemId = 1; Value = 'a'; Clock = 1700000000; Ns = 5 }, [pscustomobject]@{ ItemId = 2; Value = 'b'; Clock = 1700000001; NotSupported = $true; Id = 9 }, [pscustomobject]@{ ItemId = 3; Value = 'c'; Clock = 1700000002 }
            $rows | New-ZbxProxyHistoryItem | ForEach-Object { "$($_.ItemId) $($_.Value) $($_.State) $($_.Sequence -eq 9) $($_.Clock.ToUnixTimeSeconds())" }
            """, ["1 a  False 1700000000", "2 b NotSupported True 1700000001", "3 c  False 1700000002"]);
        Expect(shell, """
            [pscustomobject]@{ HostName = 'h1' }, [pscustomobject]@{ HostName = 'h2'; IPAddress = '192.0.2.2'; Port = 10050; HostMetadata = 'web' }, [pscustomobject]@{ HostName = 'h3' } |
                New-ZbxProxyAutoregistrationItem | ForEach-Object { "$($_.HostName) $($_.IP) $($_.Port) $($_.HostMetadata)".TrimEnd() }
            """, ["h1", "h2 192.0.2.2 10050 web", "h3"]);
        Expect(shell, """
            [pscustomobject]@{ InterfaceId = 1; Available = 'True' }, [pscustomobject]@{ InterfaceId = 2; Available = 'False'; Error = 'timeout' }, [pscustomobject]@{ InterfaceId = 3; Available = 'True' } |
                New-ZbxProxyAvailabilityItem | ForEach-Object { "$($_.InterfaceId) $($_.Available) $($_.Error)".TrimEnd() }
            """, ["1 True", "2 False timeout", "3 True"]);
        Expect(shell, """
            [pscustomobject]@{ NetworkDiscoveryRuleId = 1; NetworkDiscoveryCheckId = 1; IPAddress = '192.0.2.1'; Port = 80 }, [pscustomobject]@{ NetworkDiscoveryRuleId = 1; NetworkDiscoveryCheckId = 1; IPAddress = '192.0.2.2'; Port = 80; Down = $true }, [pscustomobject]@{ NetworkDiscoveryRuleId = 1; NetworkDiscoveryCheckId = 1; IPAddress = '192.0.2.3'; Port = 80 } |
                New-ZbxProxyDiscoveryItem | ForEach-Object { "$($_.IP) $($_.Status)" }
            """, ["192.0.2.1 0", "192.0.2.2 1", "192.0.2.3 0"]);
        Expect(shell, "@((New-ZbxProxyHistoryItem 1 'a'), (New-ZbxProxyHistoryItem 2 'b'), 'junk') | New-ZbxProxyData | ForEach-Object { $_.History.Count }", ["2"], "ZabbixProxyDataItemInvalid,");
    }
}
