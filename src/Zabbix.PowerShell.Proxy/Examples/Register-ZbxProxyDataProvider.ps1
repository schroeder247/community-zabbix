# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Registers a scriptblock that supplies values for the server to a running proxy session.
.DESCRIPTION
The Register-ZbxProxyDataProvider cmdlet adds a data provider to the active or passive proxy session given in -Session:
before each upload of an active proxy, and at each pull from a passive one, the session runs the scriptblock on its own
runspace with the configuration it holds, and what the scriptblock writes goes to the server: history values from
New-ZbxProxyHistoryItem, discovery, autoregistration and availability entries, task results, or a whole page from
New-ZbxProxyData. Writing nothing adds nothing, and anything else is refused and logged as an error on the session. Each
provider has a name on its session, -ProviderName ('Default' without it): registering under a name again replaces that
provider, every provider is asked and what they write is merged, and Unregister-ZbxProxyDataProvider removes one. It
writes the session only with -PassThru.
#>
# proxy-01 (active) monitors web-01. The server answers a proxy only once its configuration cache has loaded it (up to
# CacheUpdateFrequency, 10 s by default), and a cache that still holds a deleted proxy-01 or web-01 of the same name
# answers with their stale ids: wait until a pull returns this web-01's own id. web-01 moves onto proxy-01 only once
# the server has answered a pull for it: a host assigned in the call that creates the proxy can reach the cache before
# the proxy does, and then stays out of the proxy's configuration.
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active
$web = Get-ZbxHost -Name 'web-01'
Start-ZbxActiveProxy -Name 'cache-wait' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '1s'
$deadline = [DateTime]::UtcNow.AddSeconds(120)
$assigned = $false
$config = $null
while ($true) {
    if ((Get-ZbxSession -Name 'cache-wait' -WarningAction SilentlyContinue).Configuration.ConfigurationRevision) {
        if (-not $assigned) { Set-ZbxProxy 'proxy-01' -Host 'web-01'; $assigned = $true }
        $config = Receive-ZbxProxyConfig -ProxyName 'proxy-01' -Server 'zabbix.example:10051'
        if ($config.HostsByName.ContainsKey('web-01') -and "$($config.HostsByName['web-01'].HostId)" -eq "$($web.HostId)") { break }
    }
    if ([DateTime]::UtcNow -gt $deadline) {
        $last = if ($config) { "$($config.Hosts.Count) host(s) in the last pull" } else { 'no pull answered' }
        throw "the server did not load proxy-01 in time ($last)"
    }
    Start-Sleep -Seconds 1
}
Stop-ZbxSession -Name 'cache-wait' -WarningAction SilentlyContinue
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '2s'

#region Push a value at each upload
# Before each upload, every second, the session runs the scriptblock on its own runspace, where this module's commands
# are loaded, passing the configuration held; the history values it writes are sent. It may equally write discovery,
# autoregistration and availability entries, task results, or a whole page from New-ZbxProxyData.
Register-ZbxProxyDataProvider -Session 'uplink' -ScriptBlock {
    param($config)
    $item = $config.Items.Values | Where-Object Key -eq 'app.requests'
    New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value '42'
}
Start-Sleep -Seconds 5
Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests' | Select-Object Key, LastValue
#endregion

#region Push only when there is something to send
# Writing nothing sends nothing this time. Each provider has a name on its session (-ProviderName; 'Default' without
# it): every one is asked before every upload and what they write is merged into one page, and registering under a
# name again replaces that provider.
Register-ZbxProxyDataProvider -Session 'uplink' -ProviderName 'status' -ScriptBlock {
    param($config)
    $item = $config.Items.Values | Where-Object Key -eq 'app.status'
    if (-not $item) { return }
    New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value 'ok'
}
Start-Sleep -Seconds 5
Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.status' | Select-Object Key, LastValue
#endregion

#region Hand the provider data with -ArgumentList
# The scriptblock runs from its text alone, so what it needs from this script comes after the configuration as an
# argument: data, never spliced into its code.
Register-ZbxProxyDataProvider -Session 'uplink' -ProviderName 'status' -ArgumentList 'from the caller' -ScriptBlock {
    param($config, $note)
    $item = $config.Items.Values | Where-Object Key -eq 'app.status'
    if (-not $item) { return }
    New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value $note
}
Start-Sleep -Seconds 5
Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.status' | Select-Object Key, LastValue
#endregion

Stop-ZbxSession -Name 'uplink' -WarningAction SilentlyContinue
