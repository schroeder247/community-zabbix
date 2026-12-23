# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Start-ZbxPassiveAgent -Name 'web-agent-2' -Hostname 'web-02' -AllowedPeer '127.0.0.1' -Port 30151

<#
.SYNOPSIS
Gets the running passive agent sessions.
.DESCRIPTION
The Get-ZbxPassiveAgent cmdlet writes the passive agent sessions running in this runspace, every one or those -Name
selects, by name or with wildcards: each with its name, the host it answers as, when it started, and its Listener,
the address and port it listens on. It reads only the runspace's own sessions and sends nothing. The session it
writes binds to -Session and -Name of the other agent commands. Start-ZbxPassiveAgent starts a session and
Stop-ZbxPassiveAgent ends it.
#>
#region List the running passive agents
# Every passive agent session of this runspace.
Get-ZbxPassiveAgent | Select-Object Name, Kind, Started
#endregion

#region Find the ports the web agents listen on
# Listener.LocalEndPoints are the addresses and ports the server polls.
Get-ZbxPassiveAgent -Name 'web-*' | ForEach-Object { $_.Listener.LocalEndPoints }
#endregion

#region Register a handler on the session Get- wrote
# The session object binds to -Session as its name does.
$agent = Get-ZbxPassiveAgent -Name 'web-agent'
Register-ZbxAgentHandler -Session $agent -KeyName 'app.health' -ScriptBlock { 'ok' }
Test-ZbxAgentItem -Key 'app.health' -Session $agent | Select-Object Key, Value
#endregion

Get-ZbxPassiveAgent -Name 'web-*' | Stop-ZbxPassiveAgent
