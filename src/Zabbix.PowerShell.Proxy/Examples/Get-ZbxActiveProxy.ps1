# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '2s'
Start-Sleep -Seconds 3

<#
.SYNOPSIS
Gets the running active proxy sessions.
.DESCRIPTION
The Get-ZbxActiveProxy cmdlet writes the active proxy sessions running in this runspace, every one or those -Name
selects, by name or with wildcards: each with its name, the proxy it acts as, when it started, the configuration it
holds, and whether the server holds its uploads. It reads only the runspace's own sessions and sends nothing. The
session it writes binds to -Session and -Name of the other active-proxy commands. Start-ZbxActiveProxy starts a
session and Stop-ZbxActiveProxy ends it.
#>
#region List the running active proxy sessions
# Every active proxy session of this runspace.
Get-ZbxActiveProxy | Select-Object Name, Started, IsHeld
#endregion

#region Check that a session holds a configuration
# The configuration's revision is 0 until the server has answered a pull.
(Get-ZbxActiveProxy -Name 'up*').Configuration.ConfigurationRevision
#endregion

Get-ZbxActiveProxy -Name 'uplink' | Stop-ZbxActiveProxy
