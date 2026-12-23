# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Leave a planned outage out of an SLA
# The service's downtime inside the period does not count.
$start = [DateTimeOffset]'2027-01-16T22:00:00Z'
$outage = New-ZbxSlaExcludedDowntime 'Database upgrade' $start $start.AddHours(4)
New-ZbxSla -Name 'Business hours SLA' -Period Weekly -Slo 99.9 -EffectiveDate (Get-Date) -Timezone 'UTC' -ServiceTag (New-ZbxTag 'service' 'checkout') -ExcludedDowntime $outage |
    Select-Object Name, Slo
#endregion
