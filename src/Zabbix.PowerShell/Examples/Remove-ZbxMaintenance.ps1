# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Patch

$now = Get-Date
$null = New-ZbxMaintenance -Name 'Patch window' -Host 'web-01' -ActiveSince $now -ActiveTill $now.AddHours(1) -TimePeriod (New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $now -Period 1h)

#region Delete a maintenance by name
# -Name takes maintenance names, -Id their ids, and the pipeline maintenance objects. ConfirmImpact is High, so
# PowerShell asks first unless -Confirm:$false is given. The hosts leave maintenance at once.
Remove-ZbxMaintenance -Name 'Patch window' -Confirm:$false
#endregion

$now = Get-Date
$null = New-ZbxMaintenance -Name 'Patch window' -Host 'web-01' -ActiveSince $now.AddHours(-2) -ActiveTill $now.AddHours(-1) -TimePeriod (New-ZbxMaintenanceTimePeriod -TimePeriodType Onetime -StartDate $now.AddHours(-2) -Period 1h)

#region Delete every expired maintenance, through the pipeline
# Get-ZbxMaintenance writes maintenance objects; the ones whose ActiveTill has passed are piped to
# Remove-ZbxMaintenance, which deletes them in one call. Run it with -WhatIf first to see what would go.
$now = [DateTimeOffset]::UtcNow
Get-ZbxMaintenance -Name 'Patch*' | Where-Object ActiveTill -LT $now | Remove-ZbxMaintenance -WhatIf
Get-ZbxMaintenance -Name 'Patch*' | Where-Object ActiveTill -LT $now | Remove-ZbxMaintenance -Confirm:$false
Get-ZbxMaintenance -Name 'Patch*' -IncludeTotalCount -First 0
#endregion
