# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Patch

$now = Get-Date
$null = New-ZbxMaintenance -Name 'Patch window' -Host 'web-01' -ActiveSince $now -ActiveTill $now.AddHours(1) -TimePeriod (New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $now -Period 1h)

#region Extend a maintenance by an hour
# -Name takes the maintenance's name (-Id its id, the pipeline the object); only the parameters given are sent
# (maintenance.update). With -PassThru the changed maintenance is read back and written to the pipeline.
$m = Get-ZbxMaintenance -Name 'Patch window' -Include TimePeriods
$period = New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $m.ActiveSince -Period 2h
Set-ZbxMaintenance -Name 'Patch window' -ActiveTill ($m.ActiveSince + [TimeSpan]::FromHours(2)) -TimePeriod $period -PassThru |
    Select-Object Name, ActiveSince, ActiveTill
#endregion

#region Change the hosts a maintenance covers
# -Host (the alias of -HostReference) and -Group replace the whole list, they do not add to it: include every host
# that should stay covered.
Set-ZbxMaintenance -Name 'Patch window' -Host 'web-01', 'db-01'
(Get-ZbxMaintenance -Name 'Patch window' -Include Hosts).Hosts.HostName
#endregion

#region Update every maintenance a search finds, through the pipeline
# Get-ZbxMaintenance writes maintenance objects; Set-ZbxMaintenance binds each one. Run it with -WhatIf first.
Get-ZbxMaintenance -Name 'Patch*' | Set-ZbxMaintenance -Description 'Approved in CHG-1042' -WhatIf
Get-ZbxMaintenance -Name 'Patch*' | Set-ZbxMaintenance -Description 'Approved in CHG-1042' -PassThru | Select-Object Name, Description
#endregion
