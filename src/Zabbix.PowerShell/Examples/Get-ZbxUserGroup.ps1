# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxUser -UserName 'jdoe' -Password (ConvertTo-SecureString 'Chang3-me-at-first-login!' -AsPlainText -Force) -Role 'User role' -UserGroup 'Operators'

#region Get a user group by name
# -Name matches exactly; a * turns it into a search. The result is a ZabbixUserGroup record.
Get-ZbxUserGroup -Name 'Operators' | Select-Object UserGroupId, Name, GuiAccess, UsersStatus
#endregion

#region List a group's members
# -Include Users adds the group's users to each group.
(Get-ZbxUserGroup -Name 'Operators' -Include Users).Users | Select-Object UserName
#endregion

#region Find the groups a user is in
# -User takes a username, id or object.
Get-ZbxUserGroup -User 'jdoe' | Select-Object Name
#endregion

#region Report every group with its member count
# A realistic inventory: one row per group, sorted by the number of members.
Get-ZbxUserGroup -Include Users | Select-Object Name, @{ n = 'Members'; e = { @($_.Users).Count } } |
    Sort-Object Members -Descending
#endregion
