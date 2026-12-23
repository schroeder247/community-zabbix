# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Applies a host group's permissions and tag filters to its subgroups.
.DESCRIPTION
The Invoke-ZbxHostGroupPropagation cmdlet copies the user group permissions (-Permissions) and tag filters
(-TagFilters) of the host groups given to -Name, -Id or the pipeline to their subgroups, with
hostgroup.propagate; a subgroup is a group whose name starts with the group's name and a slash, such as
Linux servers/Databases. Give at least one of the two switches. The command writes nothing, and -WhatIf shows what it
would change.
#>
#region Give a group's subgroups its permissions
# Every user group with a permission on Linux servers gets the same permission on Linux servers/...
Invoke-ZbxHostGroupPropagation -Name 'Linux servers' -Permissions
#endregion

#region Preview propagating permissions and tag filters
# A group piped from Get-ZbxHostGroup is the group to propagate; -WhatIf names it and changes nothing.
Get-ZbxHostGroup -Name 'Web servers' | Invoke-ZbxHostGroupPropagation -Permissions -TagFilters -WhatIf
#endregion
