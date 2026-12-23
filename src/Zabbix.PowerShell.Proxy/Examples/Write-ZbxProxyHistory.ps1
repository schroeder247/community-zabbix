# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Queues a value in a running proxy session, for the server.
.DESCRIPTION
The Write-ZbxProxyHistory cmdlet adds a value for the item -Key of the host -HostName to the store of the active or
passive proxy session given in -Session: an active proxy uploads it within a second, and keeps it while the server can't be
reached; a passive one gives it to the server at its next pull. The item
must be one the server's configuration gives the proxy, enabled on a monitored host: a value for any other is an error,
and isn't queued. Objects with HostName (or Host), Key, Value and, optionally, Clock bind by property name, so a batch can
be piped in. -WhatIf shows what would be queued.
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

while (-not (Get-ZbxSession -Name 'uplink').Configuration.HostsByName.ContainsKey('web-01')) {
    if ([DateTime]::UtcNow -gt $deadline) { throw 'the session has no configuration that names web-01' }
    Start-Sleep -Milliseconds 500
}

#region Queue one value
# The value waits in the session's store until the proxy uploads it, within a second when the server answers.
Write-ZbxProxyHistory -Session 'uplink' -HostName 'web-01' -Key 'app.requests' -Value 42
Start-Sleep -Seconds 5
Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests' | Select-Object Key, LastValue
#endregion

#region Queue a series with past clocks
# Each object binds by property name; -Clock takes a date, Unix seconds or a clock.
$start = (Get-Date).AddMinutes(-3)
0..2 | ForEach-Object { [pscustomobject]@{ Host = 'web-01'; Key = 'app.requests'; Value = 10 * $_; Clock = $start.AddMinutes($_) } } |
    Write-ZbxProxyHistory -Session 'uplink'
#endregion

Stop-ZbxSession -Name 'uplink'
