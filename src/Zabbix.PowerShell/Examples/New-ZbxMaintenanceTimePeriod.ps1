# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Sunday patching; Month-end freeze

#region Build a one-time window and use it in a maintenance
# A Onetime period starts at -StartDate (a date; Unix seconds bind too) and lasts -Period (2h, or a TimeSpan). The
# builder only writes a hashtable in the wire shape; New-ZbxMaintenance sends it in -TimePeriod.
$start = (Get-Date).AddHours(1)
$window = New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $start -Period 2h
New-ZbxMaintenance -Name 'Patch window' -Host 'web-01' -ActiveSince $start -ActiveTill $start.AddHours(2) -TimePeriod $window |
    Select-Object MaintenanceId, Name
#endregion

#region A weekly window: Sundays 02:00 to 04:00
# Weekly periods take -DayOfWeek as day names, one or several (the API's bit mask binds too: Monday = 1 ... Sunday = 64),
# -StartTime as the time of day and -Every as the week interval. -Include TimePeriods reads the stored periods back.
$weekly = New-ZbxMaintenanceTimePeriod -TimePeriodType Weekly -Every 1 -DayOfWeek Sunday -StartTime '02:00' -Period 2h
$since = Get-Date
$null = New-ZbxMaintenance -Name 'Sunday patching' -Group 'Web servers' -ActiveSince $since -ActiveTill $since.AddDays(90) -TimePeriod $weekly
(Get-ZbxMaintenance -Name 'Sunday patching' -Include TimePeriods).TimePeriods | Format-Table TimePeriodType, Every, DayOfWeek, StartTime, Period
#endregion

#region Several windows in one maintenance: the last Friday of every month, and every night
# A Monthly period with -Every 5 (the API's "last" week) and -DayOfWeek Friday means "the last Friday"; -Month takes the
# months by name, several separated by commas, or All for all twelve. -TimePeriod takes an array, so one maintenance can hold several windows.
$periods = @(
    New-ZbxMaintenanceTimePeriod -TimePeriodType Monthly -Every 5 -DayOfWeek Friday -Month All -StartTime '22:00' -Period 1h
    New-ZbxMaintenanceTimePeriod -TimePeriodType Daily -Every 1 -StartTime '03:00' -Period 15m
)
$since = Get-Date
$null = New-ZbxMaintenance -Name 'Month-end freeze' -Host 'db-01' -ActiveSince $since -ActiveTill $since.AddDays(365) -TimePeriod $periods
(Get-ZbxMaintenance -Name 'Month-end freeze' -Include TimePeriods).TimePeriods | Format-Table TimePeriodType, Every, DayOfWeek, Month, StartTime, Period
#endregion
