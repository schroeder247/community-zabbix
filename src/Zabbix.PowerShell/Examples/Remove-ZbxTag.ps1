# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Removes a tag from hosts, templates, items and other tagged objects, and keeps their other tags.
.DESCRIPTION
The Remove-ZbxTag cmdlet reads the current tags of the objects piped to it (hosts, templates, items, triggers, web
scenarios, services and the item, trigger and host prototypes), or of the hosts given to -Host, takes out every tag named
-Name, or only the one with -Value, and writes the rest back, so the other tags stay. Like Add-ZbxTag, it asks for confirmation only with
-Confirm or a $ConfirmPreference of Medium or lower, and writes the objects only with -PassThru.
#>
$null = Add-ZbxTag -Host 'web-01' -Name 'team' -Value 'shop'
$null = Add-ZbxTag -Host 'web-01' -Name 'team' -Value 'checkout'

#region Remove a tag from a host
# Every tag named team goes, whatever its value; the host's other tags stay. -PassThru writes the updated host.
Remove-ZbxTag -Host 'web-01' -Name 'team' -PassThru | ForEach-Object Tags | Select-Object Tag, Value
#endregion

$null = Add-ZbxTag -Host 'web-01' -Name 'team' -Value 'shop'
$null = Add-ZbxTag -Host 'web-01' -Name 'team' -Value 'checkout'

#region Remove only one value of a tag
# With -Value, only the tag with that exact name and value is removed.
Remove-ZbxTag 'team' 'checkout' -Host 'web-01'
(Get-ZbxHost -Name 'web-01' -Include Tags).Tags | Select-Object Tag, Value
#endregion

#region Remove a tag from every host of a group, through the pipeline
# Get-ZbxHost writes host objects; Remove-ZbxTag binds each one. Hosts without the tag are left as they are.
Get-ZbxHost -Group 'Web servers' | Remove-ZbxTag -Name 'env' -WhatIf
Get-ZbxHost -Group 'Web servers' | Remove-ZbxTag -Name 'env'
Get-ZbxHost -Group 'Web servers' -Include Tags | Select-Object HostName, @{ n = 'TagCount'; e = { @($_.Tags).Count } }
#endregion
