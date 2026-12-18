# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Stops monitoring hosts.
.DESCRIPTION
The Disable-ZbxHost cmdlet sets the hosts given to -Name, -Id or the pipeline to not monitored with
host.update: the server stops collecting their items and evaluating their triggers, and keeps their configuration and
history. Every host the pipeline brings is changed in one call when the pipeline ends. The command writes nothing unless
-PassThru is given; Enable-ZbxHost monitors the hosts again.
#>
#region Stop monitoring a host
# -Name (position 0) takes the host's technical name; -Id takes its id.
Disable-ZbxHost -Name 'db-01'
#endregion

#region Stop monitoring the hosts a search finds
# -WhatIf names each host the command would disable; -PassThru writes the hosts back with their Status.
Get-ZbxHost -Name 'web-*' | Disable-ZbxHost -WhatIf
Get-ZbxHost -Name 'web-*' | Disable-ZbxHost -PassThru | Select-Object HostName, Status
#endregion
