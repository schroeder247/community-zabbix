# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Give the members of a directory group a role
# Users who sign in and belong to the directory's group get the role and join the user groups.
$operators = New-ZbxUserDirectoryGroup 'zabbix-operators' -RoleId (Get-ZbxRole -Name 'User role').RoleId -UserGroup (Get-ZbxUserGroup -Name 'Operators')
$operators
#endregion
