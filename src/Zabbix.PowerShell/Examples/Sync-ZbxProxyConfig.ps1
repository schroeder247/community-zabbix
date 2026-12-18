# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active

<#
.SYNOPSIS
Asks the server to send its configuration to proxies now.
.DESCRIPTION
The Sync-ZbxProxyConfig cmdlet asks the server, with task.create, to send the current configuration to the proxies
given to -Name, -Id or the pipeline now, rather than at their next configuration sync; it is the
frontend's Refresh configuration. Every proxy the pipeline brings goes into one task. The command writes the task it
created, read back with task.get, and -WhatIf shows what it would ask.
#>
#region Refresh a proxy's configuration
# -Name (position 0) takes the proxy's name; -Id takes its id.
Sync-ZbxProxyConfig -Name 'proxy-01'
#endregion

#region Refresh every proxy
# Get-ZbxProxy writes every proxy, and the command asks for all of them in one task.
Get-ZbxProxy | Sync-ZbxProxyConfig -WhatIf
#endregion
