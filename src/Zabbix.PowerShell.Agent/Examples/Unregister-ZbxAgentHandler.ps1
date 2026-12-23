# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Unregisters the scriptblocks that answer item keys on a running agent session.
.DESCRIPTION
The Unregister-ZbxAgentHandler cmdlet removes the scriptblock Register-ZbxAgentHandler registered for each -KeyName on the
agent session given in -Session, as the session object, its name or the session piped in. A key whose scriptblock
replaced a built-in, bundled or plugin key of the same name is answered by that key again, and any other key is no
longer answered. A key no scriptblock was registered for is an error. It writes nothing.
#>
#region Stop answering a key
# app.health is answered while its scriptblock is registered, and is a key nothing answers once it is removed.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Register-ZbxAgentHandler -Session 'web-agent' -KeyName 'app.health' -ScriptBlock { 'ok' }
Test-ZbxAgentItem -Key 'app.health' -Session 'web-agent' -Raw
Unregister-ZbxAgentHandler -Session 'web-agent' -KeyName 'app.health'
Test-ZbxAgentItem -Key 'app.health' -Session 'web-agent' | Select-Object Key, IsSupported, Error
Stop-ZbxPassiveAgent -Name 'web-agent'
#endregion

#region Give a built-in key back its own answer
# A scriptblock registered for agent.hostname answers instead of the built-in key until it is unregistered.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Register-ZbxAgentHandler -Session 'web-agent' -KeyName 'agent.hostname' -ScriptBlock { 'renamed' }
Test-ZbxAgentItem -Key 'agent.hostname' -Session 'web-agent' -Raw
Unregister-ZbxAgentHandler -Session 'web-agent' -KeyName 'agent.hostname'
Test-ZbxAgentItem -Key 'agent.hostname' -Session 'web-agent' -Raw
Stop-ZbxPassiveAgent -Name 'web-agent'
#endregion

#region Remove a catalogue of handlers
# A binding from New-ZbxAgentHandler binds -KeyName by property name, so the catalogue that registered the keys removes them.
$catalogue = @(
    New-ZbxAgentHandler -KeyName 'app.health' -ScriptBlock { 'ok' }
    New-ZbxAgentHandler -KeyName 'app.version' -ScriptBlock { '2.4.1' }
)
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
$catalogue | Register-ZbxAgentHandler -Session 'web-agent'
$catalogue | Unregister-ZbxAgentHandler -Session 'web-agent'
Stop-ZbxPassiveAgent -Name 'web-agent'
#endregion
