# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets the agents, proxies and watches running in this PowerShell session.
.DESCRIPTION
The Get-ZbxSession cmdlet writes the sessions the Start- commands of the three modules began in this runspace and that
still run: active and passive agents, active and passive proxies, and watches. -Name selects them by name, with
wildcards, and -Kind by what they are. It reads only the runspace's own sessions and sends nothing. The object it writes
is the one the Start- command's -PassThru wrote.
#>
# An agent and a proxy on spare ports (the commands of the Community.Zabbix.Agent and Community.Zabbix.Proxy modules).
Start-ZbxPassiveAgent -Name 'web-agent' -HostName 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160

#region List what runs in this PowerShell session
# Every agent, proxy and watch, whichever module started it.
Get-ZbxSession
#endregion

#region Choose sessions by kind or by name
# -Name takes wildcards, and -Kind tells an agent from a proxy of the same name.
Get-ZbxSession -Kind ActiveProxy, PassiveProxy | Select-Object Name, Kind, Started
Get-ZbxSession -Name 'web-*' | Select-Object Name, Kind
#endregion

#region Give the session to another command
# The object binds to -Session of the agent and proxy commands.
Get-ZbxSession -Name 'web-agent' | ForEach-Object { $_.Listener.LocalEndPoints }
#endregion

Get-ZbxSession -Name 'web-agent', 'dmz-proxy' | Stop-ZbxSession
