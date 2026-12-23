# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160

<#
.SYNOPSIS
Removes the configuration handler of a running passive proxy session.
.DESCRIPTION
The Unregister-ZbxPassiveProxyConfigHandler cmdlet removes the scriptblock Register-ZbxPassiveProxyConfigHandler set on
the passive proxy session given in -Session, as the session object, its name or the session piped in. The session
then takes every configuration the server pushes, as before a handler was registered. A session without a
configuration handler is an error. It writes nothing.
#>
#region Remove the configuration handler
# The session is given by name, as the session object or piped in; HasConfigHandler says whether one is registered.
Register-ZbxPassiveProxyConfigHandler -Session 'dmz-proxy' -ScriptBlock { param($incoming, $held) $incoming.HostsByName.Count -gt 0 }
Unregister-ZbxPassiveProxyConfigHandler -Session 'dmz-proxy'
(Get-ZbxPassiveProxy -Name 'dmz-proxy').HasConfigHandler
#endregion

#region Remove it without a prompt, and only when one is registered
# Removing what is not registered is an error; -Force skips the confirmation prompt a caller's $ConfirmPreference asks for.
Register-ZbxPassiveProxyConfigHandler -Session 'dmz-proxy' -ScriptBlock { param($incoming, $held) $incoming.HostsByName.Count -gt 0 }
Get-ZbxPassiveProxy -Name 'dmz-proxy' | Where-Object HasConfigHandler | Unregister-ZbxPassiveProxyConfigHandler -Force
#endregion

Stop-ZbxPassiveProxy -Name 'dmz-proxy'
