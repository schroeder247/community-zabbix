# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Stops running agents, proxies and watches.
.DESCRIPTION
The Stop-ZbxSession cmdlet stops the sessions named in -Name, or each one piped from Get-ZbxSession, and removes them from
the runspace. An active session sends what it still holds first, within the time its Start- command gave it; a passive one
closes its listener and frees the port. A session also stops when the runspace closes. It writes nothing.
#>
# An agent and a proxy on spare ports (the commands of the Community.Zabbix.Agent and Community.Zabbix.Proxy modules).
Start-ZbxPassiveAgent -Name 'web-agent' -HostName 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160

#region Stop one session by name
# Closes the agent's listener, so its port is free again; the proxy keeps running.
Stop-ZbxSession -Name 'web-agent'
Get-ZbxSession | Select-Object Name
#endregion

#region Stop every proxy
# Each piped session is stopped on its own; -WhatIf names the ones a command would stop.
Get-ZbxSession -Kind PassiveProxy | Stop-ZbxSession -WhatIf
Get-ZbxSession -Kind PassiveProxy | Stop-ZbxSession
#endregion
