# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '2s'

<#
.SYNOPSIS
Removes data providers from a running active proxy session.
.DESCRIPTION
The Unregister-ZbxActiveProxyDataProvider cmdlet removes the scriptblocks Register-ZbxActiveProxyDataProvider registered on
the active proxy session given in -Session, as the session object, its name or the session piped in. -ProviderName
names the providers to remove; without it the provider registered without a name, 'Default', is removed. The session
no longer asks a removed provider before an upload. A name no provider was registered under is an error. It writes nothing.
#>
#region Remove the provider registered without a name
# A provider registered without -ProviderName is the one named 'Default'; the session's DataProviders lists the names.
Register-ZbxActiveProxyDataProvider -Session 'uplink' -ScriptBlock { }
Unregister-ZbxActiveProxyDataProvider -Session 'uplink'
(Get-ZbxActiveProxy -Name 'uplink').DataProviders
#endregion

#region Remove providers by name
# Each provider has a name on its session; registering under a name again replaces that provider, and -ProviderName
# removes the ones named and leaves the others.
Register-ZbxActiveProxyDataProvider -Session 'uplink' -ProviderName 'requests' -ScriptBlock { }
Register-ZbxActiveProxyDataProvider -Session 'uplink' -ProviderName 'status' -ScriptBlock { }
Unregister-ZbxActiveProxyDataProvider -Session 'uplink' -ProviderName 'requests', 'status' -Force
(Get-ZbxActiveProxy -Name 'uplink').DataProviders.Count
#endregion

Stop-ZbxActiveProxy -Name 'uplink'
