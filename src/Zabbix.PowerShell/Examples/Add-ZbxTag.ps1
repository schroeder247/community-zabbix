# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Adds a tag to hosts, templates, items and other tagged objects, and keeps their other tags.
#>
#region Add a tag to a host
# The tag is merged with the host's current tags (host.update with the full list), so env=prod stays. -PassThru
# writes the updated host.
Add-ZbxTag -Host 'web-01' -Name 'team' -Value 'shop' -PassThru | ForEach-Object Tags | Select-Object Tag, Value
#endregion

#region Tag every host a search finds, through the pipeline
# Get-ZbxHost writes host objects; Add-ZbxTag binds each one.
Get-ZbxHost -Group 'Linux servers' | Add-ZbxTag -Name 'backup' -Value 'daily'
Get-ZbxHost -Group 'Linux servers' -Include Tags |
    Select-Object HostName, @{ n = 'Tags'; e = { ($_.Tags | ForEach-Object { '{0}={1}' -f $_.Tag, $_.Value }) -join ', ' } }
#endregion

#region Tag the items and the trigger of a host
# Any tagged object is piped the same way: templates, items, triggers, web scenarios, services and prototypes.
Get-ZbxItem -Host 'web-01' -Name 'Requests' | Add-ZbxTag 'component' 'application'
Get-ZbxTrigger -Host 'web-01' | Add-ZbxTag 'component' 'application'
Get-ZbxItem -Host 'web-01' -Tag (New-ZbxTagFilter 'component' 'application') | Select-Object Name
#endregion

#region Add a tag without a value, positionally
# -Name and -Value are positions 0 and 1 (-Value may be left out); the hosts come from the pipeline or -Host.
Add-ZbxTag 'maintenance' -Host 'db-01'
(Get-ZbxHost -Name 'db-01' -Include Tags).Tags | Select-Object Tag, Value
#endregion
