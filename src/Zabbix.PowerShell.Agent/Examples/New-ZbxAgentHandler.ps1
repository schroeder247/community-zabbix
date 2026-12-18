# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Builds a handler for an item key, to register on agent sessions.
.DESCRIPTION
The New-ZbxAgentHandler cmdlet writes a binding of an item key's name and the scriptblock that answers it, without
registering it anywhere. Piped into Register-ZbxAgentHandler, the binding is added to that session, active or passive,
so a catalogue of handlers can be built once and registered on several sessions. Nothing is sent anywhere.
#>
#region Build a handler binding
# A key's name and the scriptblock that answers it, as one object; nothing is registered yet.
New-ZbxAgentHandler -KeyName 'app.health' -ScriptBlock { 'ok' }
#endregion

#region Register one catalogue on several agents
# Built once, piped into Register-ZbxAgentHandler for each session, which binds each object to -Binding.
$catalogue = @(
    New-ZbxAgentHandler -KeyName 'app.health' -ScriptBlock { 'ok' }
    New-ZbxAgentHandler -KeyName 'app.version' -ScriptBlock { '2.4.1' }
)
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Start-ZbxPassiveAgent -Name 'db-agent' -Hostname 'db-01' -AllowedPeer '127.0.0.1' -Port 30151
$catalogue | Register-ZbxAgentHandler -Session 'web-agent'
$catalogue | Register-ZbxAgentHandler -Session 'db-agent'
Get-ZbxAgentItem -Agent '127.0.0.1:30151' -Key 'app.health', 'app.version' | Select-Object Key, Value
Stop-ZbxPassiveAgent -Name 'web-agent'
Stop-ZbxPassiveAgent -Name 'db-agent'
#endregion

#region Build handlers from data
# A realistic script: one binding per service, keyed svc.<name>, ready to pipe into Register-ZbxAgentHandler.
$services = 'nginx', 'redis'
$services | ForEach-Object { New-ZbxAgentHandler -KeyName "svc.$_" -ScriptBlock { 'running' } } | Select-Object KeyName
#endregion
