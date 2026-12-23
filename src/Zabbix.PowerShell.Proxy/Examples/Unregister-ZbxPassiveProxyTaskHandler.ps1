# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160

<#
.SYNOPSIS
Removes the task handler of a running passive proxy session.
.DESCRIPTION
The Unregister-ZbxPassiveProxyTaskHandler cmdlet removes the scriptblock Register-ZbxPassiveProxyTaskHandler set on the
passive proxy session given in -Session, as the session object, its name or the session piped in. The session then
runs no task: what the server hands it is left unanswered, as before a handler was registered. A session without a
task handler is an error. It writes nothing.
#>
#region Remove the task handler
# The session is given by name, as the session object or piped in; HasTaskHandler says whether one is registered.
Register-ZbxPassiveProxyTaskHandler -Session 'dmz-proxy' -ScriptBlock { 'done' }
Unregister-ZbxPassiveProxyTaskHandler -Session 'dmz-proxy'
(Get-ZbxPassiveProxy -Name 'dmz-proxy').HasTaskHandler
#endregion

#region Remove it without a prompt, and only when one is registered
# Removing what is not registered is an error; -Force skips the confirmation prompt a caller's $ConfirmPreference asks for.
Register-ZbxPassiveProxyTaskHandler -Session 'dmz-proxy' -ScriptBlock { 'done' }
Get-ZbxPassiveProxy -Name 'dmz-proxy' | Where-Object HasTaskHandler | Unregister-ZbxPassiveProxyTaskHandler -Force
#endregion

Stop-ZbxPassiveProxy -Name 'dmz-proxy'
