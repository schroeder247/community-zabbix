# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Web readers

#region Show a user group the problems of production only
# In the host group, the user group sees the problems that carry the tag.
$group = Get-ZbxHostGroup -Name 'Web servers'
$right = $group | New-ZbxUserGroupRight -Permission Read
$filter = $group | New-ZbxUserGroupTagFilter -Tag 'env' -Value 'prod'
New-ZbxUserGroup -Name 'Web readers' -HostGroupRight $right -TagFilter $filter | Select-Object Name
#endregion
