# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Add-ZbxHostTemplate -Host 'web-01', 'db-01' -Template 'Web App'

<#
.SYNOPSIS
Unlinks templates from hosts.
.DESCRIPTION
The Remove-ZbxHostTemplate cmdlet unlinks the template in -Template from the hosts given to -Host (names, ids or piped
hosts) with host.massremove, in one call when the pipeline ends. The items, triggers and graphs the template
brought stay on each host as the host's own, no longer linked. Like Add-ZbxHostTemplate, it asks for confirmation only
with -Confirm or a $ConfirmPreference of Medium or lower, and writes the hosts only with -PassThru.
#>
#region Unlink a template from a host
# ConfirmImpact is Medium, as for Add-ZbxHostTemplate, so PowerShell asks first only when -Confirm is given.
Remove-ZbxHostTemplate -Host 'web-01' -Template 'Web App'
#endregion

#region Unlink a template from the hosts a search finds
# -WhatIf first shows each host the command would change; the second call changes them.
Get-ZbxHost -Name 'db-*' | Remove-ZbxHostTemplate -Template 'Web App' -WhatIf
Get-ZbxHost -Name 'db-*' | Remove-ZbxHostTemplate -Template 'Web App'
#endregion
