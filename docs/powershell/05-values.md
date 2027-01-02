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

## Start here

Connect with the server's trapper, as in [chapter 1](01-quickstart.md#1-connect): the commands that send values and ask the
server use it. On the [lab server](../start/lab.md) the addresses are `http://localhost:8080/` and `localhost:10051`.

```powershell
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -Trapper zabbix.example:10051
```

The samples in this chapter send values to a trapper item on a host, which this block creates. Its loop sends until the server
accepts a value: the server learns about a new item at its next configuration refresh, which comes every 10 seconds by default
(`CacheUpdateFrequency`) and every second on the [lab server](../start/lab.md#start-the-server). [Clean up](#clean-up) removes
the objects again.

```powershell
$lessonGroup = New-ZbxHostGroup -Name 'Web servers' -ErrorAction Stop
$web = New-ZbxHost -Name 'web-01' -Group $lessonGroup -ErrorAction Stop
$item = $web | New-ZbxItem -Name 'Requests' -Key 'app.requests' -Type Trapper -ValueType Unsigned -TrapperHosts '0.0.0.0/0,::/0'
do {
    $sent = Send-ZbxData -HostName 'web-01' -Key 'app.requests' -Value 1 -WarningAction SilentlyContinue
    if ($sent.Processed -eq 0) { Start-Sleep -Seconds 5 }
} while ($sent.Processed -eq 0)
$sent
```

```text
Processed Failed Total TimeSpent        HasFailures
--------- ------ ----- ---------        -----------
1         0      1     00:00:00.0002040 False
```

`0.0.0.0/0,::/0` accepts every sender, which is right only on a lab server.

## Send, read and watch

```powershell
$watch = Start-ZbxWatch -Name requests -Host 'web-01' -Key 'app.requests' -Interval 5s
17, 21, 34 | ForEach-Object {
    Send-ZbxData -HostName 'web-01' -Key 'app.requests' -Value $_ | Out-Null
    Start-Sleep -Seconds 6
}
Receive-Job $watch                                       # the values that arrived so far
$item | Get-ZbxHistory -From (Get-Date).AddMinutes(-10) -SortField Clock
Stop-Job $watch; Remove-Job $watch
```

```text
Host   Key          Value Clock               IsSupported
----   ---          ----- -----               -----------
web-01 app.requests 1     12/21/2026 21:59:56 True
web-01 app.requests 17    12/21/2026 21:59:56 True
web-01 app.requests 21    12/21/2026 22:00:02 True
web-01 app.requests 34    12/21/2026 22:00:08 True

Clock               Hosts  ItemName Value
-----               -----  -------- -----
12/21/2026 21:59:56 web-01 Requests 1
12/21/2026 21:59:56 web-01 Requests 17
12/21/2026 22:00:02 web-01 Requests 21
12/21/2026 22:00:08 web-01 Requests 34
```

A watch is a job. Its values start with the watch's first read, the latest value of each item, and go on with each
value read after, each once. `Get-Job` lists it, `Receive-Job` reads its values, `Wait-Job` waits for it to end, and `Stop-Job`
stops it. It also stops when its connection closes. `Remove-Module Community.Zabbix` stops and removes every watch job.
A failed read is an error record of the job, with the read's exception and its category, such as `AuthenticationError`
for an expired token. A watch whose reader fails ends `Failed`. `-MaxItems` bounds the values the job holds.

> [!NOTE]
> `Receive-Job $watch -Wait` writes each value as it arrives, and returns only when the job ends. Piped to `Select-Object -First 5`, it
> returns after five values, and it waits for as long as the items collect fewer: press Ctrl+C to stop waiting. A watch on a host or a key
> that matches no item starts all the same and stays `Running` without values, so check the names with `Get-ZbxItem` first.

| Commands | What they do |
| --- | --- |
| `Send-ZbxData` | Send values to trapper items over the sender protocol. With `-Server`, it needs no connection. |
| `Send-ZbxHistory` | Write values with their own clocks through the API's `history.push`, to backfill. |
| `Get-ZbxAgentItem` | Ask a passive agent for keys, as `zabbix_get` does. It needs no server. |
| `Get-ZbxHistory`, `Get-ZbxTrend` | Read history and trends. A piped item gives its id and value type. |
| `Start-ZbxWatch`, `Show-ZbxWatch` | Start a watch job: new values of an item, a host, a group, or every host, each `-Interval`. Show the newest values as a table. |
| `Get-ZbxQueue`, `Get-ZbxServerStatus`, `Test-ZbxItem`, `Test-ZbxMediaType` | Send the server's own requests over its trapper: `queue.get` and `status.get` with a Super admin's token, `item.test` and `alert.send`. |

The commands that speak a Zabbix protocol take TLS parameters named after Zabbix's own configuration, as PEM files. Given once
on `Connect-ZbxServer`, they apply to every command that uses the trapper. See [Encrypt the Zabbix
protocol](08-automation.md#encrypt-the-zabbix-protocol).

Each tries its request once, unless `-MaximumRetryCount` asks for retries, and a write the server may have received, such as
`Send-ZbxData`'s values, is never sent twice. See [Retry a failed call](03-manage-objects.md#retry-a-failed-call).

## Send discovery data

A discovery rule of type *Zabbix trapper* creates items from a JSON list that you send, one row of LLD macros per thing
found. Send the list to the rule's key, then send values to the items its prototypes created:

```powershell
$anyone = '0.0.0.0/0,::/0'                                                   # any sender: a lab server only
$rule = New-ZbxDiscoveryRule -Host 'web-01' -Name 'Queues' -Type Trapper -Key 'app.queue.discovery' -TrapperHosts $anyone
New-ZbxItemPrototype -Host 'web-01' -RuleId $rule.ItemId -Name 'Queue {#QUEUE}: depth' -Type Trapper -Key 'app.queue.depth[{#QUEUE}]' `
    -ValueType Unsigned -TrapperHosts $anyone

$rows = 'orders', 'invoices' | ForEach-Object { @{ '{#QUEUE}' = $_ } }
Send-ZbxData -HostName 'web-01' -Key 'app.queue.discovery' -Value (ConvertTo-Json -InputObject @($rows) -Compress)
Send-ZbxData -HostName 'web-01' -Key 'app.queue.depth[orders]' -Value 17     # after the server's next configuration refresh
```

- `ConvertTo-Json -InputObject @($rows)` keeps a list of one row a list.
- Send the full list each time. A thing missing from a later list is marked lost, and the rule's lost-resource settings
  (`-EnabledLifetime` and `-Lifetime`) decide when its items are disabled and deleted.
- The server learns about the new rule at its next configuration refresh, 10 seconds later by default. Until then the list
  comes back failed, with a warning: send it again.
- Values for an item the server hasn't created yet come back failed. Send them after the server's next configuration refresh.

## How a watch behaves

`Start-ZbxWatch` reads the newest values of its items every `-Interval`, and writes each value once to its job. Its first read
writes the latest value each item already has, so this sample returns at once:

```powershell
$watch = Start-ZbxWatch -Name requests -Host 'web-01' -Key 'app.requests' -Interval '30s'
Receive-Job $watch -Wait | Select-Object -First 1        # waits for each value
Show-ZbxWatch -Name requests                             # the newest value of each item, as a table
Stop-Job $watch; Remove-Job $watch
```

```text
Host   Key          Value Clock               IsSupported
----   ---          ----- -----               -----------
web-01 app.requests 34    12/21/2026 22:00:08 True

requests  (succeeded=1 failed=0 dropped=0)
Host    Key           Value  Clock
web-01  app.requests  34     2026-12-21T22:00:08.3559158+00:00
```

| Parameter | What it sets |
| --- | --- |
| `-Host`, `-Key`, `-HostGroup` | The items to watch: a host's items, with `-Key` that host's one item, or a host group's. Without any of them, every host's. |
| `-Interval` | How often the watch reads what the items collected. The default is 30 seconds. |
| `-RefreshInterval` | How often it looks for items created since it started. The default is one minute. |
| `-AllowedLateness` | How late a value may reach the server's history and still be read. The default is one `-Interval`. |
| `-MaxItems` | How many values the job holds that nobody has received, before it drops the oldest. The default is 4,096. |

Each of the three intervals takes Zabbix's text (`30s`, `5m`), a number of seconds or a `[timespan]`.

A failed read is an error record of the job that carries the read's exception, and the watch reads again at its next
interval. A watch whose reader fails ends `Failed`, and `$watch.JobStateInfo.Reason` holds the exception. `Stop-Job` ends it `Stopped`.

## Read an agent and ask the server

```powershell
Send-ZbxData -HostName 'web-01' -Key 'app.requests' -Value 42 -Server 'zabbix.example:10051'
Send-ZbxHistory -HostName 'web-01' -Key 'app.requests' -Value 8 -Clock (Get-Date).AddHours(-1)
Get-ZbxAgentItem -Agent 'agent.example' -Key 'agent.ping', 'system.uname'
Get-ZbxServerStatus
```

```text
Processed Failed Total TimeSpent        HasFailures
--------- ------ ----- ---------        -----------
1         0      1     00:00:00.0001299 False

Response
--------
success

Key          Value                                                                IsSupported Error
---          -----                                                                ----------- -----
agent.ping   1                                                                    True
system.uname Linux 849751e24504 6.18.44-fc-v3140 #1 SMP PREEMPT_DYNAMIC @0 x86_64 True

Version                                : 7.0.32
Hosts (enabled/disabled)               : 7 / 0
Templates                              : 356
Items (enabled/disabled/not supported) : 138 / 120 / 11
Triggers (ok/problem/disabled)         : 71 / 1 / 40
Users (online/offline)                 : 0 / 2
Required performance (vps)             : 2.92222222222222
Proxies                                : 2
```

- With `-Server`, `Send-ZbxData` needs no connection. Without it, the trapper is `Connect-ZbxServer -Trapper`'s.
- `Send-ZbxHistory` writes a value with a clock of its own, here an hour ago, through the API. Use it to backfill.
- `-Agent` is the agent's `host` or `host:port`, with port 10050 if you name none. Replace `agent.example` with a host that runs a
  Zabbix agent which accepts your address. On the lab server the agent is at `localhost:10060`. The agent answers directly, so the
  command needs no connection and no host in Zabbix.
- `Get-ZbxServerStatus` and `Get-ZbxQueue` need a Super admin's token. `Get-ZbxQueue` prints nothing while no item is overdue.

A command tries its request once. `-MaximumRetryCount` and `-RetryIntervalSec` retry it as `Invoke-RestMethod` does, at a constant
interval. See [Retry a failed call](03-manage-objects.md#retry-a-failed-call).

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

## Clean up

```powershell
Remove-ZbxHost -Id $web.HostId -Confirm:$false
Remove-ZbxHostGroup -Id $lessonGroup.GroupId -Confirm:$false
```

Chapters 6 to 8 use the exercises' *Lab* group and hosts, so keep those.

## Check yourself

- You know when `Send-ZbxData` needs a connection, and when it doesn't.
- You can tell from a send's result how many values the server took.
- You can feed a discovery rule from a script.
- You know what a watch job does when a read fails, and how to stop it.

## Next

[6. Agents](06-agents.md): answer item keys from scriptblocks in an agent session.
