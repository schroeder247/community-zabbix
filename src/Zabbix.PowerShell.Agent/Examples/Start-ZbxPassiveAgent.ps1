# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.DESCRIPTION
The Start-ZbxPassiveAgent cmdlet starts a passive agent as a session of this runspace: a listener on -Port (10050 by
default) that answers the built-in keys (agent.ping, agent.version, agent.hostname, system.uname, and the bundled items:
Zabbix's own system, process, file, network and web keys, such as vfs.fs.size and proc.num) and every handler
registered on it, to the peers -AllowedPeer lets in. -KeyRule limits which keys it answers, with Zabbix's AllowKey and
DenyKey lines, and -NoBundledItems leaves the bundled items out. -AllowedPeer is the agent's Server= line and is required, as Zabbix's
own agent requires it. Give the agent's credentials (-PskIdentity and -Psk, or
-Certificate, -CertificateKey and -CertificateAuthority) to require TLS: the listener then accepts those kinds only,
unless -TlsAccept says otherwise, and without credentials it accepts unencrypted connections only.
Use -WhatIf to preview startup, -PassThru to return the session and Stop-ZbxSession to end it.
#>
#region Start a passive agent and query it
# The session listens on -Port (10050 by default) in the background of this runspace and answers the built-in keys
# (agent.ping, agent.version, agent.hostname, system.uname, and Zabbix's own keys such as vfs.fs.size) to whoever
# -AllowedPeer lets in: here, loopback only.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'agent.ping', 'agent.hostname' | Select-Object Key, Value
Stop-ZbxSession -Name 'web-agent'
#endregion

#region Let the Zabbix server poll the agent
# -AllowedPeer is Zabbix's Server= line: IP addresses, CIDR blocks or DNS names. Anything not listed is refused.
# -Address binds the addresses it lists instead of every interface; -PassThru writes the session.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1', '10.0.0.0/24' -Address '127.0.0.1' `
    -Port 30150 -PassThru | Select-Object Name, Kind, Started
Stop-ZbxSession -Name 'web-agent'
#endregion

#region Answer only the keys you allow
# -KeyRule takes Zabbix's AllowKey and DenyKey lines, tried in order: here the agent answers agent.* and vfs.fs.* keys and
# nothing else. A denied key is answered as "This agent does not answer the key.", as a key nobody answers is.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150 -KeyRule 'AllowKey=agent.*', 'AllowKey=vfs.fs.*[*]', 'DenyKey=*'
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'vfs.fs.size[/,pfree]', 'proc.num' | Select-Object Key, Value, Error
Stop-ZbxSession -Name 'web-agent'
#endregion

#region Take the settings of an installed agent
# -Path reads a zabbix_agentd.conf or zabbix_agent2.conf as Zabbix's agent does: its Server is who may ask. A parameter
# beside it wins over the file's setting: here the port, so the two agents can run side by side.
Set-Content -Path './web-agent.conf' -Value 'Server=127.0.0.1', 'Hostname=web-01', 'ListenIP=127.0.0.1', 'DenyKey=vfs.file.*[*]'
Start-ZbxPassiveAgent -Name 'web-agent' -Path './web-agent.conf' -Port 30150
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'agent.hostname' | Select-Object Key, Value
Stop-ZbxSession -Name 'web-agent'
Remove-Item -Path './web-agent.conf'
#endregion

#region Answer a key of your own
# A scriptblock registered on the session answers its key; the server (or Get-ZbxAgentItem) sees an ordinary item.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
Register-ZbxAgentHandler -Session 'web-agent' -KeyName 'app.health' -ScriptBlock { 'ok' }
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'app.health' | Select-Object Key, Value, IsSupported
Stop-ZbxSession -Name 'web-agent'
#endregion

#region Keep an agent running for the length of a script
# A script that serves checks while it does its own work, and always stops the listener, even on failure.
Start-ZbxPassiveAgent -Name 'web-agent' -Hostname 'web-01' -AllowedPeer '127.0.0.1' -Port 30150
try {
    (Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'agent.version').Value
}
finally {
    Stop-ZbxSession -Name 'web-agent'
}
#endregion
