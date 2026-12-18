<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 5. Send, read and watch values

**The PowerShell path** · Chapter 5 of 8 · Before this: [4. Administration tasks](04-admin-tasks.md)

## Why it's included

Scripts often produce monitoring data that no agent collects: the result of a backup job, the size of a queue, a
licence expiry date. Others need data back: the last value of an item for a report, or a stream of new values to react
to. These commands replace `zabbix_sender` and `zabbix_get` with typed results, and add history reads and watches that
behave like PowerShell jobs.

## What it can do

| Task | Where |
| --- | --- |
| Send values to trapper items, with or without a connection | [Send, read and watch](#send-read-and-watch) |
| Send discovery data, so the server creates items for what a script finds | [Send discovery data](#send-discovery-data) |
| Read history and trends, and watch new values as a job | [Send, read and watch](#send-read-and-watch), [How a watch behaves](#how-a-watch-behaves) |
| Read an item from an agent, and ask the server for its status and queue | [Read an agent and ask the server](#read-an-agent-and-ask-the-server) |

## Send, read and watch

```powershell
$watch = Start-ZbxWatch -Name cpu -Host 'web-01' -Key 'system.cpu.load[all,avg1]'
Receive-Job $watch                                       # the values that arrived so far
Receive-Job $watch -Wait | Select-Object -First 5        # waits for each value
Stop-Job $watch; Remove-Job $watch
```

A watch is a job. Its values start with the watch's first read, the latest value of each item, and go on with each
value read after, each once. `Get-Job` lists it, `Receive-Job` reads its values, `Wait-Job` waits for it to end, and `Stop-Job`
stops it. It also stops when its connection closes. `Remove-Module Community.Zabbix` stops and removes every watch job.
A failed read is an error record of the job, with the read's exception and its category, such as `AuthenticationError`
for an expired token. A watch whose reader fails ends `Failed`. `-MaxItems` bounds the values the job holds.

| Commands | What they do |
| --- | --- |
| `Send-ZbxData` | Send values to trapper items over the sender protocol. With `-Server`, it needs no connection. |
| `Send-ZbxHistory` | Write values with their own clocks through the API's `history.push`, to backfill. |
| `Get-ZbxAgentItem` | Ask a passive agent for keys, as `zabbix_get` does. It needs no server. |
| `Get-ZbxHistory`, `Get-ZbxTrend` | Read history and trends. A piped item gives its id and value type. |
| `Start-ZbxWatch`, `Show-ZbxWatch` | Start a watch job: new values of an item, a host, a group, or every host, each `-Interval`. Show the newest values as a table. |
| `Get-ZbxQueue`, `Get-ZbxServerStatus`, `Test-ZbxItem`, `Test-ZbxMediaType` | Send the server's own requests over its trapper: `queue.get` and `status.get` with a Super admin's token, `item.test` and `alert.send`. Each writes the reply's record, such as `ZabbixServerStatus` or `ZabbixItemTestResult`. |
| `Export-`, `Import-`, `Compare-`, `Test-ZbxConfiguration` | Move a configuration document in JSON, XML, or YAML, and back. |

The commands that speak a Zabbix protocol take TLS parameters named after Zabbix's own configuration, as PEM files. Given once on `Connect-ZbxServer`, they
apply to every command that uses the trapper. See [TLS and PSK](../sdk/14-tls-and-psk.md).

Each tries its request once, unless `-MaximumRetryCount` asks for retries, and a write the server may have received, such as
`Send-ZbxData`'s values, is never sent twice. See [Retry a failed call](03-manage-objects.md#retry-a-failed-call).

## Send discovery data

A discovery rule of type *Zabbix trapper* creates items from a JSON list that you send, one row of LLD macros per thing
found. Send the list to the rule's key, then send values to the items its prototypes created:

```powershell
$rule = New-ZbxDiscoveryRule -Host 'web-01' -Name 'Queues' -Type Trapper -Key 'app.queue.discovery'
New-ZbxItemPrototype -Host 'web-01' -RuleId $rule.ItemId -Name 'Queue {#QUEUE}: depth' -Type Trapper -Key 'app.queue.depth[{#QUEUE}]' -ValueType Unsigned

$rows = 'orders', 'invoices' | ForEach-Object { @{ '{#QUEUE}' = $_ } }
Send-ZbxData -HostName 'web-01' -Key 'app.queue.discovery' -Value (ConvertTo-Json -InputObject @($rows) -Compress)
Send-ZbxData -HostName 'web-01' -Key 'app.queue.depth[orders]' -Value 17     # after the server's next configuration refresh
```

- `ConvertTo-Json -InputObject @($rows)` keeps a list of one row a list.
- Send the full list each time. A thing missing from a later list is marked lost, and the rule's lost-resource settings
  (`-EnabledLifetime` and `-Lifetime`) decide when its items are disabled and deleted.
- Values for an item the server hasn't created yet come back failed. Send them after the server's next configuration refresh.

## How a watch behaves

`Start-ZbxWatch` in the `Community.Zabbix` module is built on this watcher. It writes the watch as a job, which the
job commands read and stop:

```powershell
$watch = Start-ZbxWatch -Name cpu -Host 'web-01' -Key 'system.cpu.load[all,avg1]' -Interval '30s'
Receive-Job $watch -Wait | Select-Object -First 5        # waits for each value
Stop-Job $watch; Remove-Job $watch
```

The job's values start with the watch's first read and go on with each value read after, each once: the command's watch sets
`StartsOnFirstReader`, and the job attaches its reader before that read begins. `-MaxItems`, `-RefreshInterval` and
`-AllowedLateness` set the plan's other members. `-MaxItems` also bounds the values the job holds
for `Receive-Job`. A failed read is an error record of the job that carries the read's exception, and the watch reads again at its next
interval. A watch whose reader fails ends `Failed`, with that exception as `JobStateInfo.Reason`; `Stop-Job` ends it `Stopped`.


## Read an agent and ask the server

The `Community.Zabbix` module has the same requests as commands: `Send-ZbxData`, `Get-ZbxAgentItem`, `Get-ZbxQueue`, and
`Get-ZbxServerStatus`.

```powershell
Send-ZbxData -HostName 'web-01' -Key 'app.requests' -Value 42 -Server 'zabbix.example:10051'
Get-ZbxAgentItem -Agent 'web-01' -Key 'agent.ping', 'system.uname'
```

With `-Server`, `Send-ZbxData` needs no connection. Without it, the trapper is `Connect-ZbxServer -Trapper`'s.

A command tries its request once. `-MaximumRetryCount` and `-RetryIntervalSec` retry it as `Invoke-RestMethod` does, at a constant
interval, within what the table in [Retry a call](../sdk/05-wire-client.md#retry-a-call) allows. See
[Retry a failed call](03-manage-objects.md#retry-a-failed-call).

## Try it

**Exercise 5.1: Watch what you send.** Give *lab-web-01* a trapper item, watch it, send it five values ten seconds apart, and read
them from the watch.

<details>
<summary>Solution</summary>

```powershell
Get-ZbxHost -Name 'lab-web-01' |
    New-ZbxItem -Name 'Requests' -Key 'app.requests' -Type Trapper -ValueType Unsigned -TrapperHosts '0.0.0.0/0,::/0'

$watch = Start-ZbxWatch -Name lab -Host 'lab-web-01' -Key 'app.requests' -Interval '10s'
1..5 | ForEach-Object {
    Send-ZbxData -HostName 'lab-web-01' -Key 'app.requests' -Value $_
    Start-Sleep -Seconds 10
}
Receive-Job $watch
Stop-Job $watch; Remove-Job $watch
```

The server learns about a new item at its next configuration refresh, so the first values can come back failed. Send again, or
wait a minute before you start. `0.0.0.0/0,::/0` accepts every sender, which is right only on a lab server.

</details>

## Check yourself

- You know when `Send-ZbxData` needs a connection, and when it doesn't.
- You can tell from a send's result how many values the server took.
- You can feed a discovery rule from a script.
- You know what a watch job does when a read fails, and how to stop it.

## Next

[6. Agents](06-agents.md): answer item keys from scriptblocks in an agent session.
