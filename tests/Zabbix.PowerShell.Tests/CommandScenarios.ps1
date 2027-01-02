# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Real cmdlets in RequestBehaviorTests. The only API connection is to FakeZabbix.
$ErrorActionPreference = 'Stop'
$failures = [Collections.Generic.List[string]]::new()
$cx = $sampleConnection
$cred = [PSCredential]::new('fixture', [Net.NetworkCredential]::new('', 'fixture').SecurePassword)
$key = [Net.NetworkCredential]::new('', ('ab' * 32)).SecurePassword
$clock = [DateTimeOffset]::FromUnixTimeSeconds(1700000000)
$root = [IO.Directory]::CreateTempSubdirectory('zbx-scenarios-').FullName

function Check([string] $case, [scriptblock] $body, [string] $errorId, [string] $method) {
    $checkpoint.Invoke($case)
    $requests.Clear()
    try {
        $null = & $body
        if ($errorId) { throw "Expected $errorId" }
    }
    catch {
        if (!$errorId -or $_.FullyQualifiedErrorId.Split(',')[0] -notlike $errorId -or
            ($errorId -eq 'Zabbix.Argument' -and $_.Exception.Message -notmatch 'CaFile')) {
            $failures.Add("$case $($_.FullyQualifiedErrorId.Split(',')[0]) $($_.Exception.Message)")
        }
    }
    $actual = $requests.ToArray().Item1 -join ','
    if ($actual -ne $method) { $failures.Add("$case expected [$method], received [$actual]") }
}

function Rpc([string] $expected, [scriptblock] $body) {
    Check "$expected at line $($body.Ast.Extent.StartLineNumber)" $body 'ZabbixApi.*' $expected
}

try {
    $batch = @{ Connection = $cx; BatchSize = 1; ThrottleLimit = 1; FailurePolicy = 'Continue'; Confirm = $false }
    $id = @{ Id = 42; Connection = $cx; Confirm = $false }
    $config = '{"zabbix_export":{"version":"7.4","hosts":[]}}'
    Rpc configuration.importcompare { Compare-ZbxConfiguration -Source $config -Connection $cx }
    $sourceFile = Join-Path $root 'configuration.json'
    Set-Content -LiteralPath $sourceFile -Value $config -NoNewline
    Rpc configuration.importcompare { Compare-ZbxConfiguration -Path $sourceFile -Connection $cx }
    if ($requests.ToArray()[0].Item2.GetProperty('source').GetString() -cne $config) { throw 'Configuration file content changed' }
    Rpc configuration.import { Import-ZbxConfiguration -Source $config -Connection $cx -Confirm:$false }
    Rpc configuration.export { Export-ZbxConfiguration -Host 42 -Connection $cx -BatchSize 1 -Force }
    Rpc host.get { Copy-ZbxHost @id -NewName 'copied' }
    Rpc template.get { Copy-ZbxTemplate @id -NewName 'copied' }
    Rpc item.get { Copy-ZbxItem -SourceHost 42 -TargetHost 43 -Connection $cx -Confirm:$false -PassThru }
    Rpc sla.getsli { Get-ZbxSli -Sla 42 -Connection $cx -Periods 4 }
    if ($requests.ToArray()[0].Item2.GetProperty('periods').ToString() -ne '4') { throw 'SLI periods' }
    Rpc task.get { Get-ZbxTask -Connection $cx -Id 42 }
    Rpc graphitem.get { Get-ZbxGraphItem -Connection $cx -Graph 42 }
    Rpc trend.get { Get-ZbxTrend -Item 42 -Connection $cx }
    foreach ($resource in 'event','host','httptest','item','problem','service','sla','template','trigger') {
        $getter = "Get-Zbx$resource"
        $filter = if ($resource -eq 'sla') { @{ ServiceTag='fixture' } } else { @{ Tag='fixture' } }
        Rpc "$resource.get" { & $getter @filter -Connection $cx -TagEvaluationType Or }
        $query = $requests.ToArray()[0].Item2
        if ($query.GetProperty('evaltype').ToString() -ne '2' -or $query.GetRawText() -notmatch 'fixture') {
            throw "Missing tag or operator for $resource"
        }
    }
    Rpc host.get { Invoke-ZbxApi host.get -Connection $cx -Force }
    Rpc task.create { Invoke-ZbxDiagnostic -Connection $cx -Force -Section HistoryCache -Top 7 }
    $diagnostic = $requests.ToArray()[0].Item2.GetRawText()
    if ($diagnostic -notmatch '"historycache".*"top".*"values":"?7' -or $diagnostic -match 'valuecache') { throw 'Diagnostic sections' }
    Rpc hostgroup.propagate { Invoke-ZbxHostGroupPropagation @id -Permissions }
    Rpc templategroup.propagate { Invoke-ZbxTemplateGroupPropagation @id -Permissions }
    Rpc script.execute { Invoke-ZbxScript -Host 42 -Script 43 -ManualInput example -Connection $cx -Confirm:$false }
    Rpc host.get { Resolve-ZbxTrapperEndpoint -Host 42 -Connection $cx }
    Rpc host.get { Wait-ZbxHost fixture -Connection $cx -Timeout 1s }
    Rpc history.push { Send-ZbxHistory -HostName fixture -Key agent.ping -Value 1 -Clock $clock -Ns 10 -Force -Connection $cx }
    Rpc task.create { Sync-ZbxProxyConfig @id }
    Rpc userdirectory.test { Test-ZbxUserDirectory -Credential $cred -LdapHost localhost -BaseDN 'dc=sample' -SearchAttribute uid -BindCredential $cred -SearchFilter '(uid=*)' -StartTls -AdditionalProperty @{fixture='extra'} -Connection $cx }
    Rpc hanode.get { Get-ZbxHANode -Address '127.0.0.1' -Connection $cx }
    if ($requests.ToArray()[0].Item2.GetProperty('filter').GetProperty('address').ToString() -notmatch '127\.0\.0\.1') {
        throw 'Address filter omitted'
    }
    Rpc history.get { Get-ZbxHistory -Item 42 -ValueType Log -Source fixture -Value sample -Editable -Connection $cx }
    Rpc host.massadd { Add-ZbxHostGroupMember -Group 42 -Member 43 @batch -PassThru -Force }
    Rpc host.massremove { Remove-ZbxHostGroupMember -Group 42 -Member 43 @batch -PassThru -Force }
    Rpc host.massadd { Add-ZbxHostTemplate -Host 42 -Template 43 @batch -PassThru -Force }
    Rpc host.massremove { Remove-ZbxHostTemplate -Host 42 -Template 43 @batch -PassThru -Force }
    Rpc history.clear { Clear-ZbxHistory @batch -Id 42 -Force }
    Rpc event.acknowledge { Confirm-ZbxProblem @batch -Id 42 -PassThru -Force }
    Rpc host.update { Disable-ZbxHost @batch -Id 42 -PassThru -Force }
    Rpc host.update { Enable-ZbxHost @batch -Id 42 -PassThru -Force }
    Rpc task.create { Invoke-ZbxCheckNow @batch -Id 42 -Force }
    Rpc user.provision { Invoke-ZbxUserProvision @batch -Id 42 -PassThru -Force }
    Rpc user.resettotp { Reset-ZbxUserTotp @batch -Id 42 -PassThru -Force }
    Rpc user.unblock { Unblock-ZbxUser @batch -Id 42 -PassThru -Force }
    $target = [Community.Zabbix.ZabbixHost]@{ HostId = 42; Name = 'fixture' }
    $tag = @{ team = 'sample' }
    Rpc host.get { $target | Add-ZbxTag @batch -Tag $tag -PassThru -Force }
    Rpc host.get { $target | Remove-ZbxTag @batch -Tag $tag -PassThru -Force }
    Rpc host.get { Add-ZbxTag @batch -Host 42 -Tag $tag -PassThru -Force }
    Rpc host.get { Remove-ZbxTag @batch -Host 42 -Tag $tag -PassThru -Force }
    Check 'engine output variables' {
        $result = @(Get-ZbxContext -Verbose -Debug:$false -ProgressAction SilentlyContinue -OutBuffer 1 -OutVariable observed -PipelineVariable item |
            ForEach-Object { [object]::ReferenceEquals($_, $item) })
        if ($observed.Count -ne 1 -or !$result[0] -or ![object]::ReferenceEquals($observed[0], (Get-ZbxContext))) {
            throw 'Context stream or pipeline variable mismatch'
        }
        $null = Show-ZbxWatch absent -ErrorAction SilentlyContinue -ErrorVariable refusal
        if (!$refusal -or $refusal[0].FullyQualifiedErrorId -notlike 'ZabbixWatchNotFound,*') { throw 'Missing error record' }
    }
    Check 'watch preview' { Start-ZbxWatch fixture -Connection $cx -WhatIf }
    Check 'no live watch created' { Show-ZbxWatch fixture -Live -Interval 2s } ZabbixWatchNotFound
    Check 'context' { Set-ZbxContext -Connection $cx -Force }
    Check 'page' {
        $uri = Show-ZbxPage -InputObject $target -Connection $cx -PassThru
        if ($uri -notmatch '42') { throw 'Missing host id' }
    }
    $dashboard = Join-Path $root 'dashboard.json'
    '{"name":"fixture","pages":[{"widgets":[]}]}' | Set-Content -LiteralPath $dashboard
    Check 'dashboard' { Publish-ZbxDashboard -Path $dashboard -Force -WhatIf -Connection $cx }
    Check 'telemetry' {
        if (Enable-ZbxTelemetry -Endpoint 'http://127.0.0.1:1' -Force -PassThru -WhatIf) { throw 'Preview returned telemetry settings' }
        Disable-ZbxTelemetry -PassThru -Force -WhatIf
    }

    $preview = @{ WhatIf = $true; Name = 'preview' }
    $cert = @{ CertificateRevocationList = "$root/crl"; ServerIssuer = 'CA'; ServerSubject = 'server' }
    $hybrid = @{ BufferMode = 'Hybrid'; BufferPath = "$root/buffer"; MemoryBufferSize = 1MB; MemoryBufferAge = '1h' }
    $tls = @{ Certificate = "$root/cert"; CertificateKey = "$root/key"; CertificateAuthority = "$root/ca" }
    $peer = '127.0.0.1:1'
    Check 'agent preview' { Start-ZbxPassiveAgent @preview -AllowedPeer 127.0.0.1 @cert -CheckTimeout 2s -NoBundledItems }
    Check 'proxy preview' { Start-ZbxPassiveProxy @preview @hybrid -AllowedServer 127.0.0.1 -Version 7.4 -Psk $key -PskIdentity fixture @tls @cert }
    Check 'active agent preview' { Start-ZbxActiveAgent @preview -Server $peer -HeartbeatInterval 15s @hybrid @cert @tls -KeyRule 'allow:agent.*' -NoBundledItems -PluginPath $root -PluginSetting @{ fixture = 'example' } }
    Check 'active agent identity' { Start-ZbxActiveAgent @preview -Server $peer -PskIdentity fixture } ZabbixPskMissing
    $configFile = Join-Path $root 'agent.conf'
    "ServerActive=$peer" | Set-Content -LiteralPath $configFile
    Check 'nonblocking path' { Start-ZbxActiveAgent @preview -NoWait -Path $configFile }
    Check 'active proxy preview' { Start-ZbxActiveProxy @preview -Server $peer -ProxyName fixture -Tls Certificate @cert }
    Check 'no previews started' { if (@(Get-ZbxSession).Count -or (Test-Path "$root/buffer")) { throw 'Preview created state' } }

    $wire = @{ Server=$peer; Connection=$cx; MaximumRetryCount=1; RetryIntervalSec=1 }
    $psk = @{ Psk=$key; PskIdentity='example' }
    Check 'connect' { Connect-ZbxServer -Uri $endpoint -ProxyCredential $cred -TrapperTls Certificate -TrapperServerIssuer CA -TrapperServerSubject peer -TrapperCertificateRevocationList "$root/crl" } Zabbix.Argument
    Check 'agent read' { Get-ZbxAgentItem -Agent $peer -Key agent.ping @cert -MaximumRetryCount 1 -RetryIntervalSec 1 } Zabbix.Argument
    Check 'proxy configuration' { Receive-ZbxProxyConfig -ProxyName fixture -Server $peer -Tls Certificate @cert } Zabbix.Argument
    Check 'proxy upload' { Send-ZbxProxyData -ProxyName fixture -Server $peer -ProxyData (New-ZbxProxyData -Autoregistration (New-ZbxProxyAutoregistrationItem -HostName fixture)) -Tls Certificate @cert -MaximumRetryCount 1 -RetryIntervalSec 1 } Zabbix.Argument
    Check 'data' { Send-ZbxData -HostName fixture -Key agent.ping -Value 1 @wire @cert -Force -WhatIf }
    Check 'queue' { Get-ZbxQueue @wire @cert @psk } ZabbixTlsModeAmbiguous
    Check 'status' { Get-ZbxServerStatus @wire @cert @psk } ZabbixTlsModeAmbiguous
    Check 'expression' { Test-ZbxExpression @wire @cert @psk -Expression 1 } ZabbixTlsModeAmbiguous
    Check 'item' { Test-ZbxItem @wire @cert @psk -Data @{} } ZabbixTlsModeAmbiguous
    Check 'media' { Test-ZbxMediaType @wire @cert @psk @tls -MediaType 42 -SendTo fixture -Force } ZabbixTlsModeAmbiguous
    Check 'queue PSK' { Get-ZbxQueue @wire -Tls Psk } ZabbixPskMissing
    Check 'expression PSK' { Test-ZbxExpression @wire -Tls Psk -Expression 1 } ZabbixPskMissing
    Check 'item PSK' { Test-ZbxItem @wire -Tls Psk -Data @{} } ZabbixPskMissing
    Check 'media PSK' { Test-ZbxMediaType @wire -Tls Psk -MediaType 42 -SendTo fixture -Force } ZabbixPskMissing

    $fixture = @{ Address='127.0.0.1'; Port=0; PassThru=$true; Confirm=$false }
    $agent = Start-ZbxPassiveAgent fixture 127.0.0.1 @fixture
    $proxy = Start-ZbxPassiveProxy fixture 127.0.0.1 @fixture -Version 7.4 -OfflineBuffer 2h
    Check 'uninitialized host' { Get-ZbxAgentHost $agent -Connection $cx } ZabbixAgentHostNotInitialized
    Rpc host.get { Initialize-ZbxAgentHost $agent -HostGroup fixture -InterfacePort 10053 -Connection $cx -Confirm:$false }
    Check 'unpublish' { Unpublish-ZbxAgentHost $agent -Connection $cx -Confirm:$false } ZabbixAgentHostNotInitialized
    Check 'session log' {
        $agent | Clear-ZbxSessionLog -Force
        Clear-ZbxSessionLog fixture -Kind PassiveProxy -Force
        if (@(Get-ZbxSessionLog fixture -Kind PassiveAgent).Count -or @($agent | Get-ZbxSessionLog).Count) {
            throw 'Agent log not cleared'
        }
    }
    Check 'agent handler' {
        if ((Test-ZbxAgentItem agent.hostname -HostName fixture -Raw) -cne 'fixture') { throw 'Agent hostname override' }
        Register-ZbxAgentHandler $agent fixture.check { 1 }
        Test-ZbxAgentItem fixture.check -Session $agent -Timeout 2s
        Unregister-ZbxAgentHandler $agent fixture.check -Force
    }
    Check 'proxy handlers' {
        Register-ZbxPassiveProxyConfigHandler $proxy { param($config,$state) } -ArgumentList 'sample'
        Register-ZbxProxyTaskHandler $proxy { param($task,$answer) $answer } -ArgumentList 'handled'
    }
    Check 'unconfigured item' { Write-ZbxProxyHistory -Session $proxy -Key agent.ping -HostName fixture -Value 1 -Clock $clock -Ns 3 } ZabbixProxyValueRefused
    Check 'proxy page' {
        $registration = New-ZbxProxyAutoregistrationItem -HostName fixture -Clock $clock -ConnectTo Dns -Dns localhost -TlsAccepted Certificate
        $discovery = New-ZbxProxyDiscoveryItem -IPAddress 127.0.0.1 -NetworkDiscoveryCheckId 1 -NetworkDiscoveryRuleId 2 -Dns localhost -Error example
        $task = [Community.Zabbix.ZabbixProxyTask]::new('Data', $clock, [TimeSpan]::Zero)
        $result = New-ZbxProxyTaskResult -Task $task -Info done
        $failure = $task | New-ZbxProxyTaskResult -Failed -Info 'unavailable'
        if ($failure.Status -ne 'Failed' -or $failure.Info -cne 'unavailable' -or $failure.Type -ne 'DataResult') {
            throw 'Failed task lost its state or reason'
        }
        $availability = New-ZbxProxyAvailabilityItem 7 False -Error 'no route'
        $page = New-ZbxProxyData -Availability $availability -Autoregistration $registration -NetworkDiscovery $discovery -TaskResult $result
        if ($page.Availability[0].Error -ne 'no route') { throw 'Interface availability dropped' }
        if ($page.Discovery[0].Error -ne 'example' -or $page.Discovery[0].Dns -ne 'localhost' -or $page.Tasks[0].Info -ne 'done' -or
            $registration.Clock -ne $clock -or $registration.Connection -ne 'Dns' -or $registration.TlsAccepted -ne 'Certificate') { throw 'Proxy page' }
    }
    Check 'failed proxy task requires a reason' {
        $task = [Community.Zabbix.ZabbixProxyTask]::new('Data', $clock, [TimeSpan]::Zero)
        New-ZbxProxyTaskResult -Task $task -Failed
    } ZabbixProxyTaskResultInfoMissing
    Check 'wait' { Wait-ZbxSession -Kind Watch -Timeout 1s }
    Check 'stop' { Stop-ZbxSession fixture -Force }
}
finally {
    Get-ZbxSession | Stop-ZbxSession -Confirm:$false
    [IO.Directory]::Delete($root, $true)
}
$failures
