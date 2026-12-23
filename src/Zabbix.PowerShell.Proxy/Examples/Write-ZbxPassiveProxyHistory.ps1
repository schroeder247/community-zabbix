# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# The store takes a value only for an item the server's configuration gives the proxy, so the setup has the server give
# one: a passive proxy at this machine, which monitors web-01, and a session that announces the server's own version.
# The session lets every peer in, because the address the server connects from depends on the network between them.
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Passive -Address 'dmz-proxy.example' -Port 30160 -Confirm:$false
Set-ZbxHost -Name 'web-01' -MonitoredBy Proxy -Proxy 'proxy-01' -Confirm:$false
$server = (Get-ZbxApiInfo).Version
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '0.0.0.0/0', '::/0' -Version "$($server.Major).$($server.Minor)" -Port 30160
# The server pushes the configuration at its next proxy sync: wait on the effect, never a fixed time.
$deadline = [DateTime]::UtcNow.AddSeconds(180)
while (-not (Get-ZbxPassiveProxy -Name 'dmz-proxy').Configuration.HostsByName.ContainsKey('web-01')) {
    if ([DateTime]::UtcNow -gt $deadline) { throw 'the server pushed no configuration that names web-01' }
    Start-Sleep -Milliseconds 500
}

<#
.SYNOPSIS
Queues a value in a running passive proxy session, for the server to pull.
.DESCRIPTION
The Write-ZbxPassiveProxyHistory cmdlet adds a value for the item -Key of the host -HostName to the store of the passive
proxy session named in -Session; the server takes it with the next proxy data it pulls. The item must be one the server's
configuration gives the proxy, enabled on a monitored host: a value for any other is an error, and isn't queued. Objects
with HostName (or Host), Key, Value and, optionally, Clock bind by property name, so a batch can be piped in. -WhatIf
shows what would be queued.
#>
#region Queue one value
# The value waits in the session's store until the server pulls it.
Write-ZbxPassiveProxyHistory -Session 'dmz-proxy' -HostName 'web-01' -Key 'app.requests' -Value 42
#endregion

#region Queue a series with past clocks
# Each object binds by property name; -Clock takes a date, Unix seconds or a clock.
$start = (Get-Date).AddMinutes(-3)
0..2 | ForEach-Object { [pscustomobject]@{ Host = 'web-01'; Key = 'app.requests'; Value = 10 * $_; Clock = $start.AddMinutes($_) } } |
    Write-ZbxPassiveProxyHistory -Session 'dmz-proxy'
#endregion

Stop-ZbxPassiveProxy -Name 'dmz-proxy'
