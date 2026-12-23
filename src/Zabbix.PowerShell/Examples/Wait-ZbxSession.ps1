# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Waits while sessions run, and stops them when the wait is interrupted or the process is asked to end.
.DESCRIPTION
The Wait-ZbxSession cmdlet keeps a script running while its sessions (agents, proxies and watches) work in the
background, writes the warnings and errors they log as they happen, and returns when the last of them has stopped.
Without arguments it waits for every session of the PowerShell session, whichever module started it; -Name selects
sessions of any kind by name, and sessions piped from a Get- command are waited for themselves. Ctrl+C, a stopped
pipeline or a termination signal sent to the process (SIGTERM, as a service manager or a container runtime sends) stops
the sessions cleanly first, so a script that ends with this cmdlet is a complete agent or proxy. After such a signal
the cmdlet returns, and every later Wait-ZbxSession stops its sessions and returns at once. With -Timeout it returns
after that long, leaves the sessions running and writes nothing.
#>
# Two kinds of session to wait for: a passive agent and a passive proxy on spare ports (the commands of the
# Community.Zabbix.Agent and Community.Zabbix.Proxy modules).
Start-ZbxPassiveAgent -Name 'web-agent' -HostName 'web-01' -AllowedPeer '127.0.0.1' -Port 30153
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160

#region Run every session until the script is interrupted
# The last line of a service script: every session works until Ctrl+C or SIGTERM, which stops them all cleanly.
# -Timeout here ends the wait after five seconds and leaves the sessions running.
Wait-ZbxSession -Timeout '5s'
(Get-ZbxPassiveAgent -Name 'web-agent').Name
(Get-ZbxPassiveProxy -Name 'dmz-proxy').Name
#endregion

#region Wait for sessions by name
# -Name takes names and wildcards, and selects the sessions of any kind that have the name.
Wait-ZbxSession -Name 'web-*', 'dmz-proxy' -Timeout '2s'
#endregion

#region Wait for the sessions a Get- command wrote
# Sessions of several kinds are piped together; the wait ends when they have all stopped.
@(Get-ZbxPassiveAgent -Name 'web-agent'; Get-ZbxPassiveProxy -Name 'dmz-proxy') | Wait-ZbxSession -Timeout '2s'
#endregion

Stop-ZbxPassiveAgent -Name 'web-agent'
Stop-ZbxPassiveProxy -Name 'dmz-proxy'
