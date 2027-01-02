# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Discover the usual file systems only
# Every condition must match for a discovered row to make items.
$filter = New-ZbxLldFilter And -Condition @(
    New-ZbxLldFilterCondition FSTYPE '^(ext4|xfs|btrfs)$'
    New-ZbxLldFilterCondition FSNAME '^/(snap|run)/' -Operator NotRegularExpression
)
New-ZbxDiscoveryRule -Host 'web-01' -Name 'Mounted filesystems' -Key 'vfs.fs.discovery' -Type ZabbixActive -Delay '1h' -Filter $filter |
    Select-Object Name, Key
#endregion
