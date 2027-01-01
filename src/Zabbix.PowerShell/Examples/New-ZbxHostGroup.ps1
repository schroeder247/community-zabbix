# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Vocabulary: Database servers/PostgreSQL; Database servers
#region Create a host group
# Writes the created group (hostgroup.create, read back with hostgroup.get).
New-ZbxHostGroup -Name 'Database servers'
#endregion

#region Create a nested group
# Zabbix nests groups by name: a / in the name puts it under the group named by the part before it.
New-ZbxHostGroup -Name 'Database servers/PostgreSQL' | Select-Object GroupId, Name
#endregion

Remove-ZbxHostGroup -Name 'Database servers/PostgreSQL', 'Database servers' -Confirm:$false

#region Create a group and move a host into it
# The written group object can be passed on directly: -Group takes names, ids or objects. Set-ZbxHost -Group
# replaces the host's groups, so list every group the host should stay in.
$group = New-ZbxHostGroup -Name 'Database servers'
Set-ZbxHost 'db-01' -Group 'Linux servers', $group | Out-Null
Get-ZbxHost -Group $group | Select-Object HostId, HostName
#endregion

#region Preview the change first
# ConfirmImpact is Medium: -WhatIf describes the create without sending it; -Confirm asks first.
New-ZbxHostGroup -Name 'Database servers/PostgreSQL' -WhatIf
#endregion
