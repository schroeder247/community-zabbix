# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '2s'

<#
.SYNOPSIS
Removes the task handler of a running active proxy session.
.DESCRIPTION
The Unregister-ZbxActiveProxyTaskHandler cmdlet removes the scriptblock Register-ZbxActiveProxyTaskHandler set on the
active proxy session given in -Session, as the session object, its name or the session piped in. The session then
runs no task: what the server hands it is left unanswered, as before a handler was registered. A session without a
task handler is an error. It writes nothing.
#>
#region Remove the task handler
# The session is given by name, as the session object or piped in; HasTaskHandler says whether one is registered.
Register-ZbxActiveProxyTaskHandler -Session 'uplink' -ScriptBlock { 'done' }
Unregister-ZbxActiveProxyTaskHandler -Session 'uplink'
(Get-ZbxActiveProxy -Name 'uplink').HasTaskHandler
#endregion

#region Remove it without a prompt, and only when one is registered
# Removing what is not registered is an error; -Force skips the confirmation prompt a caller's $ConfirmPreference asks for.
Register-ZbxActiveProxyTaskHandler -Session 'uplink' -ScriptBlock { 'done' }
Get-ZbxActiveProxy -Name 'uplink' | Where-Object HasTaskHandler | Unregister-ZbxActiveProxyTaskHandler -Force
#endregion

Stop-ZbxActiveProxy -Name 'uplink'
