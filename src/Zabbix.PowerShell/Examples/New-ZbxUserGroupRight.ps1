# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Web readers

#region Let a user group read two host groups
# A host group object binds its id from the pipeline, one permission for each group.
$rights = Get-ZbxHostGroup -Name 'Web servers', 'Linux servers' | New-ZbxUserGroupRight -Permission Read
New-ZbxUserGroup -Name 'Web readers' -HostGroupRight $rights | Select-Object Name
#endregion
