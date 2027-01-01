# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Raise fewer alerts for the backup volume
# For the rows its filter matches, the override lowers the severity of the triggers whose name contains 'space'.
$override = New-ZbxLldOverride 'Backup volume' 1 `
    -Filter (New-ZbxLldFilter And -Condition (New-ZbxLldFilterCondition FSNAME '^/backup$')) `
    -Operation (New-ZbxLldOverrideOperation TriggerPrototype 'space' -Operator Like -Severity Information)
New-ZbxDiscoveryRule -Host 'web-01' -Name 'Mounted filesystems' -Key 'vfs.fs.discovery' -Type ZabbixActive -Delay '1h' -Override $override |
    Select-Object Name, Key
#endregion
