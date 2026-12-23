# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160

<#
.SYNOPSIS
Removes the statistics provider of a running passive proxy session.
.DESCRIPTION
The Unregister-ZbxPassiveProxyStatsProvider cmdlet removes the scriptblock Register-ZbxPassiveProxyStatsProvider set on
the passive proxy session given in -Session, as the session object, its name or the session piped in. The session
then answers statistics requests as it did before a provider was registered. A session without a statistics provider
is an error. It writes nothing.
#>
#region Remove the statistics provider
# The session is given by name, as the session object or piped in; HasStatsProvider says whether one is registered.
Register-ZbxPassiveProxyStatsProvider -Session 'dmz-proxy' -ScriptBlock { param($request) 0 }
Unregister-ZbxPassiveProxyStatsProvider -Session 'dmz-proxy'
(Get-ZbxPassiveProxy -Name 'dmz-proxy').HasStatsProvider
#endregion

#region Remove it without a prompt, and only when one is registered
# Removing what is not registered is an error; -Force skips the confirmation prompt a caller's $ConfirmPreference asks for.
Register-ZbxPassiveProxyStatsProvider -Session 'dmz-proxy' -ScriptBlock { param($request) 0 }
Get-ZbxPassiveProxy -Name 'dmz-proxy' | Where-Object HasStatsProvider | Unregister-ZbxPassiveProxyStatsProvider -Force
#endregion

Stop-ZbxPassiveProxy -Name 'dmz-proxy'
