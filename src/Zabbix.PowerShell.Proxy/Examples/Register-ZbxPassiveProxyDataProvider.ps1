# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Version (Get-ZbxApiVersion) -Port 30160

<#
.SYNOPSIS
Registers a scriptblock that supplies values each time the server pulls a passive proxy session's data.
.DESCRIPTION
The Register-ZbxPassiveProxyDataProvider cmdlet adds a data provider to the passive proxy session named in -Session:
before each proxy data pull, the session runs the scriptblock on its own runspace with the configuration it holds, and
what the scriptblock writes joins what the server takes: history values from New-ZbxProxyHistoryItem, discovery,
autoregistration and availability entries, task results, or a whole page from New-ZbxProxyData. Writing nothing adds
nothing, and anything else is refused and logged as an error on the session. Each provider has a name on its session,
-ProviderName ('Default' without it): registering under a name again replaces that provider, every provider is asked
and what they write is merged, and Unregister-ZbxPassiveProxyDataProvider removes one. It writes the session only with
-PassThru.
#>
#region Supply a value with every pull
# The provider finds the item in the configuration and returns one value for it.
Register-ZbxPassiveProxyDataProvider -Session 'dmz-proxy' -ScriptBlock {
    param($config)
    $item = $config.Items.Values | Where-Object Key -eq 'app.requests'
    if (-not $item) { return }
    New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value '42'
}
#endregion

Stop-ZbxPassiveProxy -Name 'dmz-proxy'
