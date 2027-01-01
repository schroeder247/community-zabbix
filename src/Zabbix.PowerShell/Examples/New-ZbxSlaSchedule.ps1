# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Measure an SLA in business hours
# A period is counted from the start of the week, Sunday 00:00: day 1 is Monday.
$schedule = 1..5 | ForEach-Object { New-ZbxSlaSchedule ([TimeSpan]::new($_, 8, 0, 0)) ([TimeSpan]::new($_, 18, 0, 0)) }
New-ZbxSla -Name 'Business hours SLA' -Period Weekly -Slo 99.9 -EffectiveDate (Get-Date) -Timezone 'UTC' -ServiceTag (New-ZbxTag 'service' 'checkout') -Schedule $schedule |
    Select-Object Name, Slo
#endregion
