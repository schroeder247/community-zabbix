# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Builds one page of proxy data without sending it.
.DESCRIPTION
The New-ZbxProxyData cmdlet builds a page of everything a proxy reports to the server in one upload: history values
from New-ZbxProxyHistoryItem, network discovery results from New-ZbxProxyDiscoveryItem, autoregistrations from
New-ZbxProxyAutoregistrationItem, interface availability from New-ZbxProxyAvailabilityItem and task results from
New-ZbxProxyTaskResult, each by its parameter or all of them piped in together. Send-ZbxProxyData -ProxyData sends the page
as an active proxy, and a data provider of a proxy session returns one. Nothing is sent to the server.
#>
#region Build a page of history values
# -History (position 0) takes entries from New-ZbxProxyHistoryItem; the page carries them as its history data.
$item = Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests'
$history = 1..3 | ForEach-Object { New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value (10 * $_) }
(New-ZbxProxyData -History $history).History | Select-Object Id, ItemId, Value
#endregion

#region Build a page of every kind of data
# Each kind has its own parameter; a page may carry any of them, and a list left out is not sent.
$item = Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests'
$interface = Get-ZbxHostInterface -Host 'web-01' | Select-Object -First 1
$page = New-ZbxProxyData -History (New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value 42) `
    -Autoregistration (New-ZbxProxyAutoregistrationItem -HostName 'web-02' -IPAddress '192.0.2.20') `
    -Availability (New-ZbxProxyAvailabilityItem -InterfaceId $interface.InterfaceId -Available True)
$page | Select-Object @{ n = 'History'; e = { $_.History.Count } }, @{ n = 'Autoregistration'; e = { $_.Autoregistration.Count } }, @{ n = 'Availability'; e = { $_.Availability.Count } }
#endregion

#region Gather piped entries into one page
# Entries of any kind piped in are sorted into the page by their type; the page is written when the input ends.
$item = Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests'
$page = & {
    New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value 1
    New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value 2
    New-ZbxProxyAutoregistrationItem -HostName 'web-02' -IPAddress '192.0.2.20'
} | New-ZbxProxyData
$page.History.Count
#endregion
