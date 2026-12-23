# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160

<#
.SYNOPSIS
Removes data providers from a running passive proxy session.
.DESCRIPTION
The Unregister-ZbxPassiveProxyDataProvider cmdlet removes the scriptblocks Register-ZbxPassiveProxyDataProvider registered on
the passive proxy session given in -Session, as the session object, its name or the session piped in. -ProviderName
names the providers to remove; without it the provider registered without a name, 'Default', is removed. The session
no longer asks a removed provider when the server polls. A name no provider was registered under is an error. It writes nothing.
#>
#region Remove the provider registered without a name
# A provider registered without -ProviderName is the one named 'Default'; the session's DataProviders lists the names.
Register-ZbxPassiveProxyDataProvider -Session 'dmz-proxy' -ScriptBlock { }
Unregister-ZbxPassiveProxyDataProvider -Session 'dmz-proxy'
(Get-ZbxPassiveProxy -Name 'dmz-proxy').DataProviders
#endregion

#region Remove providers by name
# Each provider has a name on its session; registering under a name again replaces that provider, and -ProviderName
# removes the ones named and leaves the others.
Register-ZbxPassiveProxyDataProvider -Session 'dmz-proxy' -ProviderName 'requests' -ScriptBlock { }
Register-ZbxPassiveProxyDataProvider -Session 'dmz-proxy' -ProviderName 'status' -ScriptBlock { }
Unregister-ZbxPassiveProxyDataProvider -Session 'dmz-proxy' -ProviderName 'requests', 'status' -Force
(Get-ZbxPassiveProxy -Name 'dmz-proxy').DataProviders.Count
#endregion

Stop-ZbxPassiveProxy -Name 'dmz-proxy'
