# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# The samples that are PowerShell scripts, against every live server of the matrix, as Live.Tests.ps1 runs (its header
# says how): samples/PowerShellProxy/CustomProxy.ps1 creates its proxy, host and rule through the module, then runs its
# session, which discovers the lab's own frontend from its inventory and uploads the site's checks. ZBX_MODULE and
# ZBX_PROXY_MODULE override the manifests (default: the Debug builds of src/Zabbix.PowerShell and
# src/Zabbix.PowerShell.Proxy). Every object is named zbx-it-pester-<8 hex>-…, and the lab's leak sweep must then find
# nothing under that prefix. LiveSampleProxyTests runs the C# proxy the same way.

BeforeDiscovery {
    Import-Module (Join-Path $PSScriptRoot '../lab/Lab.psm1') -Force
    $script:servers = @(Get-LabServer | Where-Object { $env:ZABBIX_TEST_APIS -and ($_.Token -or ($_.TokenFile -and (Test-Path $_.TokenFile))) })
}

Describe 'The PowerShell proxy sample against <_.Label> (<_.Url>)' -ForEach $servers -Skip:(-not $servers) {
    BeforeAll {
        Import-Module (Join-Path $PSScriptRoot '../lab/Lab.psm1') -Force
        Import-Module ($env:ZBX_MODULE ?? (Join-Path $PSScriptRoot '../../src/Zabbix.PowerShell/bin/Debug/net10.0/Community.Zabbix.psd1')) -ErrorAction Stop
        Import-Module ($env:ZBX_PROXY_MODULE ?? (Join-Path $PSScriptRoot '../../src/Zabbix.PowerShell.Proxy/bin/Debug/net10.0/Community.Zabbix.Proxy.psd1')) -ErrorAction Stop
        $server = $_
        $token = ConvertTo-SecureString (Get-LabServerToken -Server $server) -AsPlainText -Force
        $null = Connect-ZbxServer -Uri $server.Url -ApiToken $token -Name samples -ErrorAction Stop
        $run = 'zbx-it-pester-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
        $sample = Join-Path $PSScriptRoot '../../samples/PowerShellProxy/CustomProxy.ps1'

        # Waits on an observable, never on time: $Probe returns something when the awaited state holds.
        function Wait-Live([scriptblock]$Probe, [string]$Awaited, [int]$Seconds = 60) {
            $clock = [System.Diagnostics.Stopwatch]::StartNew()
            while ($true) {
                $value = & $Probe
                if ($value) { return $value }
                if ($clock.Elapsed.TotalSeconds -gt $Seconds) { throw "waited $Seconds s for $Awaited" }
                Start-Sleep -Milliseconds 250
            }
        }
    }

    AfterAll {
        Stop-ZbxActiveProxy -Name "$run-proxy" -WarningAction SilentlyContinue -ErrorAction SilentlyContinue
        # The host first, then its group and the proxy that monitored it: swept by id, every type.
        Invoke-LabLeakSweep -ServerId $server.Label -Prefix $run | Out-Null
        Disconnect-ZbxServer -Name samples -ErrorAction SilentlyContinue
    }

    It 'creates its proxy and host, discovers its site, and uploads the site''s checks' {
        if (-not $server.ServerPort) { Set-ItResult -Skipped -Because "ZABBIX_TEST_TRAPPERS has no $($server.Label) trapper" }
        # The site is the lab's own frontend, which this test reaches as the proxy does.
        $frontend = [uri]::new([uri]$server.Url, '/')
        try { $expected = [int](Invoke-WebRequest -Uri $frontend -MaximumRedirection 0 -ErrorAction Stop).StatusCode }
        catch [Microsoft.PowerShell.Commands.HttpResponseException] { $expected = [int]$_.Exception.Response.StatusCode }
        $inventory = Join-Path $TestDrive 'inventory.json'
        ConvertTo-Json -InputObject @{ sites = @(@{ name = 'frontend'; url = "$frontend" }) } -Depth 3 | Set-Content -LiteralPath $inventory

        # Seconds rather than the sample's 10 minutes and 1 minute: a value the server drops while its cache doesn't yet
        # hold the rule or an item comes again soon.
        $created = & $sample -Setup -ProxyName "$run-proxy" -HostName "$run-sites" -GroupName "$run-group" -DiscoveryInterval '5s' -CheckInterval '1s'
        & $sample -Server "$($server.ServerHost):$($server.ServerPort)" -ProxyName "$run-proxy" -Inventory $inventory -RefreshInterval '1s'

        $value = Wait-Live {
            $item = Get-ZbxItem -Host "$run-sites" -ErrorAction SilentlyContinue | Where-Object Key -EQ 'site.http.status[frontend]'
            if ($item) { $h = @(Get-ZbxHistory -Item $item.ItemId -ValueType Unsigned -First 1); if ($h.Count -gt 0) { $h[0] } }
        } 'a value of the discovered item site.http.status[frontend]' -Seconds 120

        $created.HostId | Should -Not -BeNullOrEmpty
        (Get-ZbxActiveProxy -Name "$run-proxy" -WarningAction SilentlyContinue).ProxyName | Should -Be "$run-proxy"
        $value.Value | Should -Be "$expected"
    }
}
