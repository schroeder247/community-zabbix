# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Registers a scriptblock that answers an item key on a running agent session.
.DESCRIPTION
The Register-ZbxAgentHandler cmdlet adds a handler to an active or passive agent session, given in -Session as the
session object, its name or the session piped in: a scriptblock that answers the key -KeyName names, run on the session's own runspace with the parsed key as
its argument; its last output, as text, is the value. A binding from New-ZbxAgentHandler can be piped in instead of
-KeyName and -ScriptBlock. It writes the session only with -PassThru.
#>
#region Answer a key on a passive agent
# The handler's argument is the key; Parameters holds its parameters, here none.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Register-ZbxAgentHandler -Session 'web-agent' -KeyName 'app.health' -ScriptBlock { 'ok' }
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'app.health' | Select-Object Key, Value
Stop-ZbxPassiveAgent -Name 'web-agent'
#endregion

#region Answer a key with parameters
# app.queue[orders] reaches the handler as a key whose Parameters[0] is orders.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Register-ZbxAgentHandler -Session 'web-agent' -KeyName 'app.queue' -ScriptBlock {
    param($key)
    @{ orders = 12; mail = 0 }[$key.Parameters[0]]
}
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'app.queue[orders]' | Select-Object Key, Value
Stop-ZbxPassiveAgent -Name 'web-agent'
#endregion

#region Register on the session a start wrote
# -PassThru writes the session; it binds to -Session as its name does.
$agent = Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150 -PassThru
Register-ZbxAgentHandler -Session $agent -KeyName 'app.health' -ScriptBlock { 'ok' }
Test-ZbxAgentItem -Key 'app.health' -Session $agent | Select-Object Key, Value
Stop-ZbxPassiveAgent -Name 'web-agent'
#endregion

#region Register on the session Get-ZbxPassiveAgent writes
# The session from the pipeline binds to -Session, so a handler can be added to the sessions a wildcard selects.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Get-ZbxPassiveAgent -Name 'web-*' | Register-ZbxAgentHandler -KeyName 'app.health' -ScriptBlock { 'ok' }
Test-ZbxAgentItem -Key 'app.health' -Session 'web-agent' -Raw
Stop-ZbxPassiveAgent -Name 'web-agent'
#endregion

#region Register a catalogue of handlers through the pipeline
# New-ZbxAgentHandler bindings bind to -Binding from the pipeline, so one catalogue serves several sessions, active or
# passive alike.
Start-ZbxActiveAgent -Name 'web-active' -Hostname 'web-01' -Server 'zabbix.example:10051'
@(
    New-ZbxAgentHandler -KeyName 'app.health' -ScriptBlock { 'ok' }
    New-ZbxAgentHandler -KeyName 'app.version' -ScriptBlock { '2.4.1' }
) | Register-ZbxAgentHandler -Session 'web-active'
'app.health', 'app.version' | Test-ZbxAgentItem -Session 'web-active' | Select-Object Key, Value
Stop-ZbxActiveAgent -Name 'web-active'
#endregion
