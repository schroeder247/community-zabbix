# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Builds one value for the history data of a proxy data request.
.DESCRIPTION
The New-ZbxProxyHistoryItem cmdlet writes one ZabbixProxyHistoryItem: the item's id, the value as text, its clock (now
when -Clock is not given, with a sub-second -Ns so two values in one second never collide) and a sequence id the server
removes duplicates by. It is one entry of the history data a proxy sends, for New-ZbxProxyData, Send-ZbxProxyData or a
data provider's page. With -NotSupported the entry reports its item as not supported, and -Value is the reason. -ItemId,
-Value, -Clock, -Ns, -NotSupported and -Id bind by property name, so items piped from Get-ZbxItem give their own ids.
Nothing is sent to the server.
#>
#region Build one history value for an item
# One entry of a proxy's 'history data' array: the item's id, the value as text, and now as its clock (Unix seconds,
# with a stamped sub-second -Ns so two values in one second never collide). Its Sequence property is the sequence id the
# server removes duplicates by: auto-assigned, or the number -Id gives.
$item = Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests'
New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value 42
#endregion

#region Build a series with past timestamps
# -Clock stamps each value (a date, Unix seconds or a clock); -Ns and -Id may be given too when replaying stored data.
$item = Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests'
$start = (Get-Date).AddMinutes(-5)
0..4 | ForEach-Object { New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value (100 + $_) -Clock $start.AddMinutes($_) } |
    Select-Object ItemId, Clock, Value
#endregion

#region Take the item id from the pipeline
# -ItemId (and -Value, -Clock, -Ns, -Id) bind by property name, so an item from Get-ZbxItem supplies its own ItemId.
Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.status' | New-ZbxProxyHistoryItem -Value 'degraded' |
    Select-Object ItemId, Value
#endregion

#region Report an item as not supported
# -NotSupported marks the entry not supported, as a proxy reports a check that failed: -Value is then the reason, which
# the server shows as the item's error.
$item = Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.status'
New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value 'The status file is missing.' -NotSupported | Select-Object ItemId, Value, State
#endregion

#region Put the entries into a proxy data request
# The entries are what Send-ZbxProxyData -History pushes, and what New-ZbxProxyData -History wraps for inspection.
$item = Get-ZbxItem -Host 'web-01' | Where-Object Key -eq 'app.requests'
$history = 1..3 | ForEach-Object { New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value $_ }
(New-ZbxProxyData -History $history).History.Count
#endregion
