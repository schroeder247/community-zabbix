# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Removes hosts from a host group.
.DESCRIPTION
The Remove-ZbxHostGroupMember cmdlet takes the hosts given to -Member (names, ids or piped hosts) out of the host
group in -Group with host.massremove, in one call when the pipeline ends; their other groups stay. A host must stay in at
least one group, so the server refuses to remove its last. Like Add-ZbxHostGroupMember, it asks for confirmation only
with -Confirm or a $ConfirmPreference of Medium or lower, and writes the hosts only with -PassThru.
#>
#region Take a host out of a group
# The host keeps its other groups. ConfirmImpact is Medium, as for Add-ZbxHostGroupMember, so PowerShell asks first
# only when -Confirm is given.
Remove-ZbxHostGroupMember -Member 'web-01' -Group 'Web servers'
#endregion

#region Preview taking every host of a group out of it
# -WhatIf names each host the command would change, and changes nothing.
Get-ZbxHost -Group 'Linux servers' | Remove-ZbxHostGroupMember -Group 'Linux servers' -WhatIf
#endregion
