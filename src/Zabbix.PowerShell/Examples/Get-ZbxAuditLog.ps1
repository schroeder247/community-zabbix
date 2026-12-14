# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxHost -Host 'web-02' -Group 'Web servers'
$null = Set-ZbxHost -Name 'web-02' -Status Disabled

#region Show the latest changes
# Audit records are returned oldest first unless sorted; -SortField clock -SortOrder Descending with -Limit gives
# the newest. Action is a number (0 add, 1 update, 2 delete, 8 login ...).
Get-ZbxAuditLog -SortField clock -SortOrder Descending -Limit 5 |
    Select-Object Time, UserName, Action, ResourceName
#endregion

#region Show what changed on one object
# -Filter takes auditlog.get's own parameters: here the records whose resourcename is the host, in the last hour.
# Details holds the changed fields as JSON.
Get-ZbxAuditLog -Filter @{ filter = @{ resourcename = 'web-02' }; TimeFrom = (Get-Date).AddHours(-1) } |
    Select-Object Action, Details
#endregion

#region List a user's logins
# -User takes a user name, id or object; with -Filter the server keeps only action 8 (login), newest first.
Get-ZbxAuditLog -User 'Admin' -Filter @{ filter = @{ action = 8 }; limit = 5 } -SortField clock -SortOrder Descending |
    Select-Object Time, IP
#endregion
