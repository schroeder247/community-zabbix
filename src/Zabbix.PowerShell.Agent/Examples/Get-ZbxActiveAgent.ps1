# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxActiveAgent -Name 'web-agent' -Hostname 'web-01' -Server 'zabbix.example:10051'
Start-ZbxActiveAgent -Name 'db-agent' -Hostname 'db-01' -Server 'zabbix.example:10051'

<#
.SYNOPSIS
Gets the running active agent sessions.
.DESCRIPTION
The Get-ZbxActiveAgent cmdlet writes the active agent sessions running in this runspace, every one or those -Name
selects, by name or with wildcards: each with its name, the host it reports as, when it started, and AgentStatus, the
counts of values delivered and rejected and the time of its last exchange with the server. It reads only the
runspace's own sessions and sends nothing. The session it writes binds to -Session and -Name of the other agent
commands. Start-ZbxActiveAgent starts a session and Stop-ZbxActiveAgent ends it.
#>
#region List the running active agents
# Every active agent session of this runspace.
Get-ZbxActiveAgent | Select-Object Name, Kind, Started
#endregion

#region Select agents with a wildcard
# A pattern that matches no session writes nothing; a plain name that matches none is an error.
Get-ZbxActiveAgent -Name '*-agent' | Select-Object Name
#endregion

#region Check what an agent has delivered
# AgentStatus counts what the server accepted and refused.
(Get-ZbxActiveAgent -Name 'web-agent').AgentStatus
#endregion

#region Stop the sessions a pattern selects
# A piped session binds to Stop-ZbxActiveAgent's -Name.
Get-ZbxActiveAgent -Name '*-agent' | Stop-ZbxActiveAgent
#endregion
