# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#Requires -Version 7.6
#Requires -Modules Community.Zabbix, Community.Zabbix.Proxy

<#
.SYNOPSIS
An active proxy that checks websites from an inventory of its own: the CustomProxy sample as a PowerShell session.

.DESCRIPTION
With -Setup, the script creates through the current connection's API (Connect-ZbxServer) the proxy, a host it monitors,
and the host's discovery rule sites.discovery with item and trigger prototypes, all External checks, which the proxy
answers itself. It creates only what the server doesn't have, so it can run again. With -Cleanup, it deletes them.
With -Server, the script starts an active proxy session that takes its configuration from -Server, answers
the rule from the inventory, checks each discovered item on its own interval, and uploads the values. The
session stays in this runspace until Stop-ZbxActiveProxy -Name <ProxyName>.

.EXAMPLE
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken (Read-Host -AsSecureString 'API token')
./CustomProxy.ps1 -Setup
./CustomProxy.ps1 -Server zabbix.example:10051
Stop-ZbxActiveProxy -Name sample_sites
./CustomProxy.ps1 -Cleanup
#>
[CmdletBinding(DefaultParameterSetName = 'Run')]
param(
    # Create the proxy, the host and its rule, then return.
    [Parameter(Mandatory, ParameterSetName = 'Setup')]
    [switch] $Setup,

    # Delete what -Setup created, then return.
    [Parameter(Mandatory, ParameterSetName = 'Cleanup')]
    [switch] $Cleanup,

    # The server's trapper: host or host:port.
    [Parameter(Mandatory, ParameterSetName = 'Run')]
    [string] $Server,

    # The proxy's name, as the server knows it; the session's name too.
    [string] $ProxyName = 'sample_sites',

    [Parameter(ParameterSetName = 'Setup')]
    [Parameter(ParameterSetName = 'Cleanup')]
    [string] $HostName = 'sample-sites',

    [Parameter(ParameterSetName = 'Setup')]
    [Parameter(ParameterSetName = 'Cleanup')]
    [string] $GroupName = 'SDK samples/Sites',

    # How often the rule discovers the sites, and how often each site is checked.
    [Parameter(ParameterSetName = 'Setup')]
    [string] $DiscoveryInterval = '10m',

    [Parameter(ParameterSetName = 'Setup')]
    [string] $CheckInterval = '1m',

    # The sites: {"sites": [{"name": …, "url": …}]}.
    [Parameter(ParameterSetName = 'Run')]
    [string] $Inventory = (Join-Path $PSScriptRoot 'inventory.json'),

    # How often the session pulls its configuration. It asks the provider, which checks what's due, before each upload.
    [Parameter(ParameterSetName = 'Run')]
    [string] $RefreshInterval = '5s'
)

$ErrorActionPreference = 'Stop'

if ($Setup) {
    # Each object is created only when the server doesn't have it, so a second -Setup creates nothing. A Get by name
    # that finds nothing is an error, which -ErrorAction Ignore turns into no object.
    $proxy = Get-ZbxProxy -Name $ProxyName -ErrorAction Ignore
    if (-not $proxy) {
        $proxy = New-ZbxProxy -Name $ProxyName -OperatingMode Active
        Write-Information "created: proxy $ProxyName ($($proxy.ProxyId))" -InformationAction Continue
    }

    $group = Get-ZbxHostGroup -Name $GroupName -ErrorAction Ignore
    if (-not $group) {
        $group = New-ZbxHostGroup -Name $GroupName
        Write-Information "created: host group $GroupName ($($group.GroupId))" -InformationAction Continue
    }

    $created = Get-ZbxHost -Name $HostName -ErrorAction Ignore
    if (-not $created) {
        $created = New-ZbxHost -Name $HostName -Group $group.GroupId -MonitoredBy Proxy -Proxy $proxy.ProxyId
        Write-Information "created: host $HostName ($($created.HostId)), monitored by the proxy" -InformationAction Continue
    }

    $rule = Get-ZbxDiscoveryRule -HostId $created.HostId | Where-Object Key -EQ 'sites.discovery'
    if (-not $rule) {
        $rule = New-ZbxDiscoveryRule -HostId $created.HostId -Name 'Sites' -Key 'sites.discovery' -Type External -Delay $DiscoveryInterval
        Write-Information "created: discovery rule sites.discovery ($($rule.ItemId)), every $DiscoveryInterval" -InformationAction Continue
    }

    $prototypes = @(Get-ZbxItemPrototype -Discovery $rule.ItemId).Key
    if ('site.http.status[{#SITE}]' -notin $prototypes) {
        $null = New-ZbxItemPrototype -HostId $created.HostId -RuleId $rule.ItemId -Name '{#SITE}: HTTP status' -Key 'site.http.status[{#SITE}]' `
            -Type External -ValueType Unsigned -Delay $CheckInterval
        Write-Information "created: item prototype site.http.status[{#SITE}], every $CheckInterval" -InformationAction Continue
    }

    if ('site.http.time[{#SITE}]' -notin $prototypes) {
        $null = New-ZbxItemPrototype -HostId $created.HostId -RuleId $rule.ItemId -Name '{#SITE}: response time' -Key 'site.http.time[{#SITE}]' `
            -Type External -ValueType Float -Units 's' -Delay $CheckInterval
        Write-Information "created: item prototype site.http.time[{#SITE}], every $CheckInterval" -InformationAction Continue
    }

    if (-not (Get-ZbxTriggerPrototype -HostId $created.HostId | Where-Object Name -EQ '{#SITE} answers with an error')) {
        $null = New-ZbxTriggerPrototype -Name '{#SITE} answers with an error' -Expression "last(/$HostName/site.http.status[{#SITE}])>=400" -Severity Average
        Write-Information 'created: trigger prototype "{#SITE} answers with an error"' -InformationAction Continue
    }

    [pscustomobject]@{ ProxyId = $proxy.ProxyId; GroupId = $group.GroupId; HostId = $created.HostId; RuleId = $rule.ItemId }
    return
}

if ($Cleanup) {
    # The host first, with its rule and what was discovered from it; then the proxy that monitored it; then the group,
    # when no other host is in it.
    Stop-ZbxActiveProxy -Name $ProxyName -WarningAction SilentlyContinue -ErrorAction SilentlyContinue
    $zbxHost = Get-ZbxHost -Name $HostName -ErrorAction Ignore
    if ($zbxHost) {
        $zbxHost | Remove-ZbxHost -Confirm:$false
        Write-Information "deleted: host $HostName" -InformationAction Continue
    }
    $proxy = Get-ZbxProxy -Name $ProxyName -ErrorAction Ignore
    if ($proxy) {
        $proxy | Remove-ZbxProxy -Confirm:$false
        Write-Information "deleted: proxy $ProxyName" -InformationAction Continue
    }
    $group = Get-ZbxHostGroup -Name $GroupName -ErrorAction Ignore
    if ($group -and -not (Get-ZbxHost -Group $group.GroupId)) {
        $group | Remove-ZbxHostGroup -Confirm:$false
        Write-Information "deleted: host group $GroupName" -InformationAction Continue
    }
    if (-not ($zbxHost -or $proxy -or $group)) { Write-Information 'Nothing of the sample is on the server.' -InformationAction Continue }
    return
}

# Before each upload the session runs the provider on a runspace of its own, from the scriptblock's text alone. So the
# provider reads the inventory itself, from the path -ArgumentList hands it after the configuration, and the file stays
# data: none of it becomes code. Each run has a scope of its own, and $script: state stays in that runspace from one run
# to the next. What the provider writes is what the session uploads: the history values New-ZbxProxyHistoryItem builds,
# and nothing else, so every other command's output is assigned or discarded.
$inventoryPath = (Resolve-Path -LiteralPath $Inventory).ProviderPath
$provider = {
    param($config, $inventoryPath)
    if ($null -eq $script:siteUrls) {
        # A site's name goes into item keys, and a check finds the address by that name, so a key can't send the proxy to
        # an address of its own.
        $urls = [System.Collections.Generic.Dictionary[string, uri]]::new([StringComparer]::Ordinal)
        foreach ($site in @((Get-Content -LiteralPath $inventoryPath -Raw | ConvertFrom-Json).sites)) {
            if ($site.name -cnotmatch '^[A-Za-z0-9_.-]{1,128}$') { throw "'$($site.name)' isn't a site name: use letters, digits, '_', '-' and '.'." }
            $address = $null
            if (-not [uri]::TryCreate($site.url, [UriKind]::Absolute, [ref]$address) -or $address.Scheme -notin 'http', 'https') {
                throw "$($site.name)'s address isn't an http or https URL."
            }
            $urls[$site.name] = $address
        }
        $script:siteUrls = $urls
        $script:nextChecks = @{}
    }

    $now = [DateTimeOffset]::UtcNow
    foreach ($item in $config.Items.Values) {
        $hostRecord = $null
        $key = [Community.Zabbix.ZabbixItemKey]::new()
        if ($item.Type -ne 'External' -or $item.Status -ne 'Active') { continue }
        if (-not $config.Hosts.TryGetValue($item.HostId, [ref]$hostRecord) -or $hostRecord.Status -ne 'Enabled') { continue }
        if (-not [Community.Zabbix.ZabbixItemKey]::TryParse($item.Key, [ref]$key) -or $key.Name -notin 'sites.discovery', 'site.http.status', 'site.http.time') { continue }

        # Each item on its own interval, phased by its id as an agent phases an active check; an item new to the
        # configuration at once. An interval that never falls due, or that an agent can't schedule (one with a user
        # macro), is never checked.
        $due = $script:nextChecks[$item.ItemId]
        if ($null -ne $due -and $due -gt $now) { continue }
        try {
            $next = [Community.Zabbix.ZabbixIntervalExtensions]::GetNextCheck($item.Delay, $now, [TimeZoneInfo]::Local, [long]$item.ItemId.Value)
        }
        catch [FormatException] {
            $next = $null
        }
        $script:nextChecks[$item.ItemId] = $next ?? [DateTimeOffset]::MaxValue
        if ($null -eq $next) { continue }

        $failed = $false
        if ($key.Name -eq 'sites.discovery') {
            # ZabbixDiscovery checks the rows are low-level discovery JSON.
            $discovered = @($script:siteUrls.Keys | Sort-Object -CaseSensitive | ForEach-Object { @{ '{#SITE}' = $_ } })
            $value = [Community.Zabbix.ZabbixDiscovery]::Parse((ConvertTo-Json -InputObject $discovered -Compress)).ToString()
        }
        elseif ($key.Parameters.Count -ne 1 -or -not $script:siteUrls.ContainsKey($key.Parameters[0])) {
            $value = "No site is named $($key.Parameters -join ',') in the inventory."
            $failed = $true
        }
        else {
            # The item's timeout, or Zabbix's default; PowerShell hands a nullable value over as the value or $null.
            $seconds = if ($null -ne $item.Timeout -and $null -ne $item.Timeout.Length) { [Math]::Max(1, [int][Math]::Ceiling($item.Timeout.Length.TotalSeconds)) } else { 3 }
            $clock = [System.Diagnostics.Stopwatch]::StartNew()
            $status = $null
            try {
                $status = [int](Invoke-WebRequest -Uri $script:siteUrls[$key.Parameters[0]] -MaximumRedirection 0 -TimeoutSec $seconds -ErrorAction Stop).StatusCode
            }
            catch [Microsoft.PowerShell.Commands.HttpResponseException] {
                # A redirect it doesn't follow, and an error status, come as an exception that carries the response. One
                # without a response is a site that gave no status: the item has no value then, never a status of 0.
                if ($null -ne $_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode }
                else { $value = $_.Exception.Message; $failed = $true }
            }
            catch {
                $value = $_.Exception.Message
                $failed = $true
            }
            if ($null -ne $status) {
                $value = if ($key.Name -eq 'site.http.status') { "$status" } else { $clock.Elapsed.TotalSeconds.ToString('0.000', [cultureinfo]::InvariantCulture) }
            }
        }

        # The value, or with -NotSupported the reason the item has none; the session numbers each row as it uploads it.
        New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value $value -NotSupported:$failed
    }
}

# The provider's first run reads and checks the inventory. Run it once here, with no configuration, so a bad file fails
# now and not in the session's log.
$null = & $provider $null $inventoryPath
Start-ZbxActiveProxy -Name $ProxyName -ProxyName $ProxyName -Server $Server -RefreshInterval $RefreshInterval
Register-ZbxActiveProxyDataProvider -Session $ProxyName -ProviderName 'Sites' -ScriptBlock $provider -ArgumentList $inventoryPath
