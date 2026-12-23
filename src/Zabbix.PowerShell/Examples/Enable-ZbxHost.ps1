# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Disable-ZbxHost -Name 'web-01', 'db-01'

<#
.SYNOPSIS
Starts monitoring hosts.
.DESCRIPTION
The Enable-ZbxHost cmdlet sets the hosts given to -Name, -Id or the pipeline to monitored with
host.update, so the server collects their items and evaluates their triggers again. Every host the pipeline brings is
changed in one call when the pipeline ends. The command writes nothing unless -PassThru is given, which reads the hosts
back and writes them; -WhatIf shows what would change.
#>
#region Monitor a host again
# -Name (position 0) takes the host's technical name; -Id takes its id.
Enable-ZbxHost -Name 'web-01'
#endregion

#region Monitor every host of a group and show the result
# The piped hosts are enabled in one host.update; -PassThru writes them back with their Status.
Get-ZbxHost -Group 'Linux servers' | Enable-ZbxHost -PassThru | Select-Object HostName, Status
#endregion
