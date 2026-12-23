# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Version (Get-ZbxApiVersion) -Port 30160

<#
.SYNOPSIS
Gets the running passive proxy sessions.
.DESCRIPTION
The Get-ZbxPassiveProxy cmdlet writes the passive proxy sessions running in this runspace, every one or those -Name
selects, by name or with wildcards: each with its name, when it started, its Listener (the address and port the
server connects to), and the configuration the server last pushed. It reads only the runspace's own sessions and sends
nothing. The session it writes binds to -Session and -Name of the other passive-proxy commands.
Start-ZbxPassiveProxy starts a session and Stop-ZbxPassiveProxy ends it.
#>
#region List the running passive proxy sessions
# Every passive proxy session of this runspace.
Get-ZbxPassiveProxy | Select-Object Name, Started
#endregion

#region Find the port a passive proxy listens on
# Listener.LocalEndPoints are the addresses and ports to give the proxy object (New-ZbxProxy -Address -Port).
(Get-ZbxPassiveProxy -Name 'dmz-*').Listener.LocalEndPoints
#endregion

Get-ZbxPassiveProxy -Name 'dmz-proxy' | Stop-ZbxPassiveProxy
