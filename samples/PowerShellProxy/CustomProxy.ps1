# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
#Requires -Version 7.4
#Requires -Modules Community.Zabbix, Community.Zabbix.Proxy

<#
.SYNOPSIS
An active proxy that checks websites from an inventory of its own: the CustomProxy sample as a PowerShell session.

.DESCRIPTION
With -Setup, the script creates through the current connection's API (Connect-ZbxServer) the proxy, a host it monitors,
and the host's discovery rule sites.discovery with item and trigger prototypes, all External checks, which the proxy
answers itself. Without it, the script starts an active proxy session that takes its configuration from -Server, answers
the rule from the inventory, checks each discovered item on its own interval, and uploads the values at every refresh. The
session stays in this runspace until Stop-ZbxActiveProxy -Name <ProxyName>.

.EXAMPLE
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken (Read-Host -AsSecureString 'API token')
./CustomProxy.ps1 -Setup
./CustomProxy.ps1 -Server zabbix.example:10051
#>
[CmdletBinding(DefaultParameterSetName = 'Run')]
param(
    # Create the proxy, the host and its rule, then return.
    [Parameter(Mandatory, ParameterSetName = 'Setup')]
    [switch] $Setup,

    # The server's trapper: host or host:port.
    [Parameter(Mandatory, ParameterSetName = 'Run')]
    [string] $Server,

    # The proxy's name, as the server knows it; the session's name too.
    [string] $ProxyName = 'sites-proxy',

    [Parameter(ParameterSetName = 'Setup')]
    [string] $HostName = 'sites',

    [Parameter(ParameterSetName = 'Setup')]
    [string] $GroupName = 'Sites',

    # How often the rule discovers the sites, and how often each site is checked.
    [Parameter(ParameterSetName = 'Setup')]
    [string] $DiscoveryInterval = '10m',

    [Parameter(ParameterSetName = 'Setup')]
    [string] $CheckInterval = '1m',

    # The sites: {"sites": [{"name": …, "url": …}]}.
    [Parameter(ParameterSetName = 'Run')]
    [string] $Inventory = (Join-Path $PSScriptRoot 'inventory.json'),

    # How often the session pulls its configuration, checks what's due and uploads.
    [Parameter(ParameterSetName = 'Run')]
    [string] $RefreshInterval = '5s'
)

$ErrorActionPreference = 'Stop'

if ($Setup) {
    $proxy = New-ZbxProxy -Name $ProxyName -OperatingMode Active
    $group = New-ZbxHostGroup -Name $GroupName
    $created = New-ZbxHost -Name $HostName -Group $group.GroupId -MonitoredBy Proxy -Proxy $proxy.ProxyId
    $rule = New-ZbxDiscoveryRule -HostId $created.HostId -Name 'Sites' -Key 'sites.discovery' -Type External -Delay $DiscoveryInterval
    $null = New-ZbxItemPrototype -HostId $created.HostId -RuleId $rule.ItemId -Name '{#SITE}: HTTP status' -Key 'site.http.status[{#SITE}]' `
        -Type External -ValueType Unsigned -Delay $CheckInterval
    $null = New-ZbxItemPrototype -HostId $created.HostId -RuleId $rule.ItemId -Name '{#SITE}: response time' -Key 'site.http.time[{#SITE}]' `
        -Type External -ValueType Float -Units 's' -Delay $CheckInterval
    $null = New-ZbxTriggerPrototype -Name '{#SITE} answers with an error' -Expression "last(/$HostName/site.http.status[{#SITE}])>=400" -Severity Average
    [pscustomobject]@{ ProxyId = $proxy.ProxyId; GroupId = $group.GroupId; HostId = $created.HostId; RuleId = $rule.ItemId }
    return
}

# The inventory is checked here, so a bad file fails now and not in the session's log. A site's name goes into item keys,
# and a check finds the address by that name, so a key can't send the proxy to an address of its own.
$sites = @((Get-Content -LiteralPath $Inventory -Raw | ConvertFrom-Json).sites)
foreach ($site in $sites) {
    if ($site.name -cnotmatch '^[A-Za-z0-9_.-]{1,128}$') { throw "'$($site.name)' isn't a site name: use letters, digits, '_', '-' and '.'." }
    $address = $null
    if (-not [uri]::TryCreate($site.url, [UriKind]::Absolute, [ref]$address) -or $address.Scheme -notin 'http', 'https') {
        throw "$($site.name)'s address isn't an http or https URL."
    }
}

# Before each upload the session runs the provider on a runspace of its own, from the scriptblock's text, so the inventory
# goes into the text; $script: state stays in that runspace from one run to the next.
$provider = {
    param($config)
    if ($null -eq $script:siteUrls) {
        $script:siteUrls = [System.Collections.Generic.Dictionary[string, uri]]::new([StringComparer]::Ordinal)
        foreach ($site in (ConvertFrom-Json -InputObject '<sites>')) { $script:siteUrls[$site.name] = [uri]$site.url }
        $script:nextChecks = @{}
    }

    $now = [DateTimeOffset]::UtcNow
    $rows = [System.Collections.Generic.List[Community.Zabbix.Proxy.ZabbixProxyHistoryItem]]::new()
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
            $next = [Community.Zabbix.ZabbixIntervalExtensions]::GetNextCheck($item.Delay, $now, [TimeZoneInfo]::Local, [long]$item.ItemId)
        }
        catch [FormatException] {
            $next = $null
        }
        $script:nextChecks[$item.ItemId] = $next ?? [DateTimeOffset]::MaxValue
        if ($null -eq $next) { continue }

        $state = $null
        if ($key.Name -eq 'sites.discovery') {
            # ZabbixDiscovery checks the rows are low-level discovery JSON.
            $discovered = @($script:siteUrls.Keys | Sort-Object -CaseSensitive | ForEach-Object { @{ '{#SITE}' = $_ } })
            $value = [Community.Zabbix.ZabbixDiscovery]::Parse((ConvertTo-Json -InputObject $discovered -Compress)).ToString()
        }
        elseif ($key.Parameters.Count -ne 1 -or -not $script:siteUrls.ContainsKey($key.Parameters[0])) {
            $value = "No site is named $($key.Parameters -join ',') in the inventory."
            $state = 1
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
                # A redirect it doesn't follow, and an error status, come as an exception that carries the response.
                $status = [int]$_.Exception.Response.StatusCode
            }
            catch {
                $value = $_.Exception.Message
                $state = 1
            }
            if ($null -ne $status) {
                $value = if ($key.Name -eq 'site.http.status') { "$status" } else { $clock.Elapsed.TotalSeconds.ToString('0.000', [cultureinfo]::InvariantCulture) }
            }
        }

        # Any id will do: the session numbers each row above every id it has sent.
        $rows.Add([Community.Zabbix.Proxy.ZabbixProxyHistoryItem]::new(0, $item.ItemId, [DateTimeOffset]::UtcNow, $value, $state))
    }

    if ($rows.Count -gt 0) { [Community.Zabbix.Proxy.ZabbixProxyDataPage]::new($rows) }
}

$text = $provider.ToString().Replace('<sites>', (ConvertTo-Json -InputObject $sites -Compress).Replace("'", "''"))
# The schedule an agent keeps (ZabbixIntervalExtensions) is in the agent library, which a proxy session doesn't load: load
# it from the module's folder unless the agent module has, and the provider's runspace finds it too.
if (-not ('Community.Zabbix.ZabbixIntervalExtensions' -as [type])) {
    Add-Type -Path (Join-Path (Get-Module Community.Zabbix.Proxy | Select-Object -First 1).ModuleBase 'Community.Zabbix.Agent.dll')
}
Start-ZbxActiveProxy -Name $ProxyName -ProxyName $ProxyName -Server $Server -RefreshInterval $RefreshInterval
Register-ZbxActiveProxyDataProvider -Session $ProxyName -ScriptBlock ([scriptblock]::Create($text))
