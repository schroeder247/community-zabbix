# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Wait until the server's configuration cache has loaded this web-01 (up to CacheUpdateFrequency, 10 s by default): a
# trapper item created with the others receives a probe value once it has.
$web = Get-ZbxHost -Name 'web-01'
# An internal item the server itself computes every two seconds: a steady stream of values to watch.
$null = New-ZbxItem -HostId $web.HostId -Name 'Item count' -Key 'zabbix[host,,items]' -Type Internal -ValueType Unsigned -Delay '2s'
$probe = New-ZbxItem -HostId $web.HostId -Name 'Cache probe' -Key 'app.probe' -Type Trapper -ValueType Unsigned -TrapperHosts '0.0.0.0/0,::/0'
$deadline = [DateTime]::UtcNow.AddSeconds(120)
do {
    if ([DateTime]::UtcNow -gt $deadline) { throw 'the server did not load web-01 in time' }
    $token = Get-Random -Minimum 1 -Maximum 1000000
    $null = Send-ZbxData -HostName 'web-01' -Key 'app.probe' -Value $token -Server 'zabbix.example:10051' -WarningAction SilentlyContinue
    Start-Sleep -Seconds 1
} until ((Get-ZbxItem -Id $probe.ItemId).LastValue -eq "$token")

<#
.SYNOPSIS
Starts a watch, as a job, that collects every value the items in its scope report.
.DESCRIPTION
The Start-ZbxWatch cmdlet starts a watch and writes it as a job, as Start-Job does: every -Interval it reads the values
the items in its scope collected since the last read, and the job's values start with its first read (the latest value
of each item, and every value an item collected since the command ran), each value once. The scope is one item (-Host
and -Key), a host's items (-Host), a host group's items (-HostGroup), or every host; -Host and -HostGroup take a name,
an id or the object. Use -WhatIf to preview starting the watch, Get-Job to list it, Receive-Job to read its values,
Show-ZbxWatch to display them, Stop-Job to end the watch and Remove-Job to remove it. The job holds up to -MaxItems values nobody
has received, 4096 by default, and then drops the oldest, counted in DroppedCount; -RefreshInterval and
-AllowedLateness set how often the item set is read again and how late a value may arrive. A failed read is an error
record of the job that carries the read's exception, and a watch whose reader fails ends Failed.
#>
#region Watch one item and read its values as they arrive
# -Interval takes Zabbix's time suffixes ('2s', '1m'), seconds or a time span; the watch reads every two seconds and
# Receive-Job -Wait writes each new value until Select-Object -First ends it.
$watch = Start-ZbxWatch -Name 'items' -Host 'web-01' -Key 'zabbix[host,,items]' -Interval '2s'
Receive-Job $watch -Wait | Select-Object -First 1 | Select-Object HostName, Key, Value
Stop-Job $watch
Remove-Job $watch
#endregion

#region Watch every item of a host group
# -HostGroup watches each item of each host in the group; Location is the connection the watch reads through. The job
# holds the newest 100 values nobody has received, and reads the group's item set again every five minutes.
$watch = Start-ZbxWatch -Name 'linux' -HostGroup 'Linux servers' -Interval '30s' -MaxItems 100 -RefreshInterval '5m'
$watch | Select-Object Name, Location, PSBeginTime, @{ Name = 'MaxItems'; Expression = { $_.Plan.MaxItems } }
Remove-Job $watch -Force
#endregion
