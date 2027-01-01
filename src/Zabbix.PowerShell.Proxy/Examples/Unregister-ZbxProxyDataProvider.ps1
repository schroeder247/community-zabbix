# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
$null = New-ZbxProxy -Name 'proxy-01' -OperatingMode Active
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example:10051' -RefreshInterval '2s'

<#
.SYNOPSIS
Removes data providers from a running proxy session.
.DESCRIPTION
The Unregister-ZbxProxyDataProvider cmdlet removes the scriptblocks Register-ZbxProxyDataProvider registered on
the active or passive proxy session given in -Session, as the session object, its name or the session piped in. -ProviderName
names the providers to remove; without it the provider registered without a name, 'Default', is removed. The session
no longer asks a removed provider before an upload. An unknown provider name raises an error.
Use -WhatIf to preview removal without changing the session or returning objects.
#>
#region Remove the provider registered without a name
# A provider registered without -ProviderName is the one named 'Default'; the session's DataProviders lists the names.
Register-ZbxProxyDataProvider -Session 'uplink' -ScriptBlock { }
Unregister-ZbxProxyDataProvider -Session 'uplink'
(Get-ZbxSession -Name 'uplink').DataProviders
#endregion

#region Remove providers by name
# Each provider has a name on its session; registering under a name again replaces that provider, and -ProviderName
# removes the ones named and leaves the others.
Register-ZbxProxyDataProvider -Session 'uplink' -ProviderName 'requests' -ScriptBlock { }
Register-ZbxProxyDataProvider -Session 'uplink' -ProviderName 'status' -ScriptBlock { }
Unregister-ZbxProxyDataProvider -Session 'uplink' -ProviderName 'requests', 'status' -Force
(Get-ZbxSession -Name 'uplink').DataProviders.Count
#endregion

Stop-ZbxSession -Name 'uplink'
