# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Empties the log buffers of running agents, proxies and watches.
.DESCRIPTION
The Clear-ZbxSessionLog cmdlet deletes every entry the sessions named in -Name, or piped from Get-ZbxSession, keep in their
log buffers, so the next Get-ZbxSessionLog shows only what happens from now on. The sessions keep running and logging.
-WhatIf shows which sessions it would clear. It writes nothing.
#>
# An agent on a spare port (the commands of the Community.Zabbix.Agent module).
Start-ZbxPassiveAgent -Name 'web-agent' -HostName 'web-01' -AllowedPeer '127.0.0.1' -Port 30150

#region Start the log afresh before a test
# After the clear, the log holds only the check made next.
Clear-ZbxSessionLog -Name 'web-agent'
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'agent.version' | Out-Null
Get-ZbxSessionLog -Name 'web-agent' | Select-Object Timestamp, Message
#endregion

Stop-ZbxSession -Name 'web-agent'
