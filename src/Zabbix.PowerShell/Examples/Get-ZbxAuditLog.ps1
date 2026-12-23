# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxHost -Host 'web-02' -Group 'Web servers'
$null = Set-ZbxHost -Name 'web-02' -Status Disabled

#region Show the latest changes
# Audit records are returned oldest first unless sorted; -SortField Clock -SortOrder Descending with -First gives
# the newest. Action names what was done (Add, Update, Delete, LoginSuccess ...).
Get-ZbxAuditLog -SortField Clock -SortOrder Descending -First 5 |
    Select-Object Time, UserName, Action, ResourceName
#endregion

#region Show what changed on one object
# -ResourceName keeps the records of the object with that name and -From those of the last hour.
# Details holds the changed fields as JSON.
Get-ZbxAuditLog -ResourceName 'web-02' -From (Get-Date).AddHours(-1) |
    Select-Object Action, Details
#endregion

#region Read a record again by its id
# An audit record's id is text, not a number. -Id takes one or more, and a record's AuditId pipes in.
$change = Get-ZbxAuditLog -ResourceName 'web-02' -First 1
Get-ZbxAuditLog -Id $change.AuditId | Select-Object Time, UserName, Action
#endregion

#region List a user's logins
# -User takes a user name, id or object. No parameter selects by action, so -Filter passes auditlog.get's own filter,
# which names the field and its value as the API does: action 8 is a successful login. The server keeps only those,
# newest first.
Get-ZbxAuditLog -User 'Admin' -Filter @{ Filter = @{ action = 8 }; Limit = 5 } -SortField Clock -SortOrder Descending |
    Select-Object Time, IP
#endregion
