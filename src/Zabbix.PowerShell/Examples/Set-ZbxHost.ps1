# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxHost -Host 'web-02' -Group 'Web servers' -InterfaceType Agent -InterfaceIP '10.0.0.12'

#region Disable a host
# -Name (position 0) takes a host name, -Id an id, the pipeline a host object. Set-ZbxHost writes nothing by itself;
# -PassThru reads the changed host back and writes it.
Set-ZbxHost 'web-02' -Status Disabled -PassThru | Select-Object HostName, Status
#endregion

#region Change the hosts a search finds, through the pipeline
# Get-ZbxHost writes host objects and Set-ZbxHost binds each one; every host gets the same change (host.update).
Get-ZbxHost -Group 'Web servers' | Set-ZbxHost -Description 'Front end pool' -PassThru |
    Select-Object HostName, Description
#endregion

#region Link a template and set the host's groups
# -Template and -Group REPLACE the host's current lists (host.update semantics): list every group the host
# should stay in. To unlink one template and keep the rest, use -UnlinkTemplate (next example).
Set-ZbxHost 'web-02' -Group 'Web servers', 'Linux servers' -Template 'Web App'
Get-ZbxHost -Name 'web-02' -Include HostGroups, ParentTemplates |
    Select-Object HostName, @{ n = 'Groups'; e = { $_.HostGroups.Name -join ', ' } },
        @{ n = 'Templates'; e = { $_.ParentTemplates.HostName -join ', ' } }
#endregion

#region Unlink a template, keeping or deleting what it created
# -UnlinkTemplate unlinks the template and leaves its items, triggers and graphs on the host as the host's own.
# -Clear, which -UnlinkTemplate adds, deletes them too; it asks first unless -Force or -Confirm:$false is given.
Set-ZbxHost 'web-02' -UnlinkTemplate 'Web App'
Set-ZbxHost 'web-02' -Template 'Web App'
Set-ZbxHost 'web-02' -UnlinkTemplate 'Web App' -Clear -Confirm:$false
#endregion

#region Replace a host's tags
# -Tag replaces every tag the host has; use Add-ZbxTag/Remove-ZbxTag to change one tag and keep the rest.
Set-ZbxHost 'web-02' -Tag @{ tag = 'env'; value = 'staging' }, @{ tag = 'team'; value = 'shop' }
(Get-ZbxHost -Name 'web-02' -Include Tags).Tags | Select-Object Tag, Value
#endregion
