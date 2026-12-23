# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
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
    if ((Get-ZbxActiveProxy -Name 'cache-wait' -WarningAction SilentlyContinue).Configuration.ConfigurationRevision) {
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
Stop-ZbxActiveProxy -Name 'cache-wait' -WarningAction SilentlyContinue

#region Start an active proxy
# The session pulls proxy-01's configuration from the server's trapper now and every -RefreshInterval (10 s by
# default) until Stop-ZbxActiveProxy; the command returns once the server has answered the first pull. Version is the
# protocol it speaks: the server's own, adopted from its first refusal. The configuration's revision is 0 while the
# server refuses the proxy; IsHeld says whether the server has disabled the proxy's uploads.
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051'
Get-ZbxActiveProxy -Name 'uplink' |
    Select-Object Name, ProxyName, Version, @{ Name = 'Revision'; Expression = { $_.Configuration.ConfigurationRevision } }, IsHeld
Stop-ZbxActiveProxy -Name 'uplink'
#endregion

#region Wait longer for the first configuration, or not at all
# The command returns once the server has answered the proxy's first pull, waiting up to -Timeout (30 seconds by
# default): a refusal returns the session with a warning, and with no answer the proxy is stopped and the command fails
# with an OperationTimeout error. -NoWait returns as soon as the proxy runs, and Status.LastConfigured shows when the
# configuration arrives.
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -Timeout '2m'
Stop-ZbxActiveProxy -Name 'uplink'
$session = Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -NoWait -PassThru
$session.Status | Select-Object Name, LastConfigured
Stop-ZbxActiveProxy -Name 'uplink'
#endregion

#region Start with a shorter refresh
# -RefreshInterval is a duration ('10s', seconds or a time span; Set-ZbxActiveProxy changes it on a running session);
# -PassThru writes the session.
# Several -Server entries are HA nodes, tried in turn.
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '10s' -PassThru |
    Select-Object Name, ProxyName, RefreshInterval
Stop-ZbxActiveProxy -Name 'uplink'
#endregion

#region Keep queued values through an outage and a restart
# Values queued with Write-ZbxActiveProxyHistory wait in memory by default, and end with the session. With -BufferMode Hybrid
# (ProxyBufferMode in a Zabbix proxy) they move to files under -BufferPath while the server is away and when the session
# stops, and the next session for proxy-01 sends them; Disk writes each one to the files first. -OfflineBuffer is how long a
# value is kept.
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -BufferMode Hybrid -BufferPath './proxy-buffer' -MemoryBufferSize 32MB -OfflineBuffer '12h'
Get-ZbxActiveProxy -Name 'uplink' | Select-Object Name, ProxyName, @{ Name = 'Waiting'; Expression = { $_.Status.Stored } }
Stop-ZbxActiveProxy -Name 'uplink'
Remove-Item -Path './proxy-buffer' -Recurse
#endregion

#region Push values from a data provider
# The session pushes nothing by itself: a data provider (Register-ZbxActiveProxyDataProvider) returns a page of
# values before each upload, every second, and the session sends it as proxy-01 ('proxy data').
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '2s'
Register-ZbxActiveProxyDataProvider -Session 'uplink' -ScriptBlock {
    param($config)
    $item = $config.Items.Values | Where-Object Key -eq 'app.requests'
    New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value '42'
}
Start-Sleep -Seconds 5
Stop-ZbxActiveProxy -Name 'uplink' -WarningAction SilentlyContinue
Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests' | Select-Object Key, LastValue
#endregion
