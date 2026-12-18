# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$web = Get-ZbxHost -Name 'web-01' -Include Interfaces
$null = New-ZbxItem -HostId $web.HostId -InterfaceId $web.Interfaces[0].InterfaceId -Name 'Uptime' -Key 'system.uptime' -Type Zabbix -ValueType Unsigned -Delay '1h'

<#
.SYNOPSIS
Asks the server to check items now.
.DESCRIPTION
The Invoke-ZbxCheckNow cmdlet asks the server to poll the items given to -Name, -Id or the pipeline at once, rather than at their next scheduled check, with task.create; it is the frontend's Execute now. Only polled items
can be checked now; a trapper, dependent or active agent item cannot. The command writes the id of each task it
created; the server keeps no record of a check-now task that task.get answers, so the new value is what shows it ran.
-WhatIf shows what it would ask.
#>
#region Check an item now
# The task runs on the server (or the host's proxy) within a few seconds; the new value arrives as usual.
Get-ZbxItem -Host 'web-01' -Name 'Uptime' | Invoke-ZbxCheckNow
#endregion

#region See which items would be checked
# -WhatIf names each item the command would ask the server to check.
Get-ZbxItem -Host 'web-01' -Name 'Uptime' | Invoke-ZbxCheckNow -WhatIf
#endregion
