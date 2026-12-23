# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Start a passive proxy's listener
# The session listens on -Port (10051 by default) for the server, which pushes the configuration and pulls history.
# -AllowedServer is required: the server's addresses, CIDR blocks or DNS names; only they may push the configuration and pull
# history. -AllowedPeer adds the agents and senders that report here; anyone else is refused.
# -Version is required: the server's major.minor, which a server never tells a passive proxy.
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Version (Get-ZbxApiVersion) -Port 30160
Get-ZbxPassiveProxy -Name 'dmz-proxy' | Select-Object Name, Started
Stop-ZbxPassiveProxy -Name 'dmz-proxy'
#endregion

#region Listen on one interface for the server's subnet
# -Address binds the addresses it lists instead of every interface. The server polls the proxy object's Address/Port
# (New-ZbxProxy -OperatingMode Passive); Write-ZbxPassiveProxyHistory then queues values for hosts it has configured.
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1', '10.0.0.0/24' -Version (Get-ZbxApiVersion) -Address '127.0.0.1' -Port 30160
(Get-ZbxPassiveProxy -Name 'dmz-proxy').Listener | Select-Object LocalEndPoints
Stop-ZbxPassiveProxy -Name 'dmz-proxy'
#endregion

#region Keep queued values until the server pulls them
# Values queued with Write-ZbxPassiveProxyHistory wait in memory by default, and end with the session. With -BufferMode Hybrid
# (ProxyBufferMode in a Zabbix proxy) they move to files under -BufferPath when the server stays away and when the session
# stops, and the next session of this name hands them over. -OfflineBuffer is how long a value is kept.
$version = Get-ZbxApiVersion
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Version $version -Port 30160 -BufferMode Hybrid -BufferPath './dmz-proxy-buffer' -OfflineBuffer '12h'
Get-ZbxPassiveProxy -Name 'dmz-proxy' | Select-Object Name, Started
Stop-ZbxPassiveProxy -Name 'dmz-proxy'
Remove-Item -Path './dmz-proxy-buffer' -Recurse
#endregion

#region Keep the listener for the length of a script
# -PassThru writes the session; the finally block always frees the port, even on failure.
$proxy = Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Version (Get-ZbxApiVersion) -Port 30160 -PassThru
try {
    'Listening as {0} since {1:u}' -f $proxy.Name, $proxy.Started
}
finally {
    Stop-ZbxPassiveProxy -Name 'dmz-proxy'
}
#endregion
