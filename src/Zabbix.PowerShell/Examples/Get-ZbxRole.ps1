# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxUser -UserName 'jdoe' -Password (ConvertTo-SecureString 'Chang3-me-at-first-login!' -AsPlainText -Force) -Role 'User role' -UserGroup 'Operators'

#region List the roles
# Without parameters every role is returned. Type is the user type the role grants (User, Admin, SuperAdmin);
# ReadOnly marks the built-in roles that cannot be changed.
Get-ZbxRole | Select-Object RoleId, Name, Type, ReadOnly
#endregion

#region Read a role's id by its name
# New-ZbxUser and Set-ZbxUser take the role by name too (-Role 'User role'); its id is RoleId.
(Get-ZbxRole -Name 'User role').RoleId
#endregion

#region Show which users have a role
# -Include Users adds the role's users to each role.
Get-ZbxRole -Name 'User role' -Include Users | Select-Object -ExpandProperty Users | Select-Object UserName
#endregion

#region Check whether a role may use the API
# -Include Rules adds the role's rules; they keep the API's dotted names, so read them with PSObject.Properties.
$rules = (Get-ZbxRole -Name 'User role' -Include Rules).Rules
$rules.PSObject.Properties['api.access'].Value
#endregion
