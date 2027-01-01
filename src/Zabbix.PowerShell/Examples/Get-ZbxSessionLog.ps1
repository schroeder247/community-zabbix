# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Gets the recent log entries of running agents, proxies and watches.
.DESCRIPTION
The Get-ZbxSessionLog cmdlet writes the log entries the sessions named in -Name, or piped from Get-ZbxSession, keep in
their own bounded buffers. A session works in the background, so its log is the place to see what it sent, answered or
refused, and what went wrong. -Tail keeps the last entries of each session and -Level the entries at or above a level.
#>
# An agent and a proxy on spare ports (the commands of the Community.Zabbix.Agent and Community.Zabbix.Proxy modules).
Start-ZbxPassiveAgent -Name 'web-agent' -HostName 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160
$null = Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'agent.ping'

#region Read the last entries of a session's log
# Each entry has a Timestamp, a Level, a Category and the Message.
Get-ZbxSessionLog -Name 'web-agent' -Tail 10 | Select-Object Timestamp, Level, Message
#endregion

#region Find the warnings of every session
# A peer the agent does not allow is refused, and logged as a warning.
Get-ZbxSession | Get-ZbxSessionLog -Level Warning
#endregion

Get-ZbxSession -Name 'web-agent', 'dmz-proxy' | Stop-ZbxSession
