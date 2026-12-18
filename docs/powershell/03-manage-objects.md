<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 3. Manage objects

**The PowerShell path** · Chapter 3 of 8 · Before this: [2. Connect and read](02-connect-and-read.md)

## Why it's included

Administration is mostly change: new hosts from an inventory, a tag on every web server, a template linked to a group,
old hosts removed. The modules give every API object `New-`, `Set-` and `Remove-` commands that take their input from
the pipeline, so a CSV file or a `Get-` command drives them. Changes go in batches through the SDK, a refused object
doesn't fail the rest, and `-WhatIf` previews every change before it is made.

## What it can do

| Task | Where |
| --- | --- |
| Create, change and remove objects, from parameters, CSV rows or the pipeline | [Create and change objects](#create-and-change-objects) |
| Send large changes in batches, in parallel, and isolate refused objects | [Change many objects in batches](#change-many-objects-in-batches) |
| Preview each change, and know which commands ask first | [Preview a change](#preview-a-change) |
| Branch on an error's kind, and retry what is safe to retry | [Handle errors](#handle-errors) |

## Create and change objects

```powershell
New-ZbxHost -Name web-02 -Group 'Linux servers' -InterfaceType Agent -InterfaceIP '10.0.0.12' -Tag @{ env = 'prod' }
Get-ZbxHost -Group 'Linux servers' | New-ZbxItem -Name Uptime -Key system.uptime -Type Zabbix -ValueType Unsigned -Delay 1m
Get-ZbxHost -Name 'web-*' | Set-ZbxHost -Description 'web tier' -PassThru
Set-ZbxHostGroup -Name 'Databases' -NewName 'SQL servers'
Remove-ZbxHost -Id 10612                                  # a host's id, as Get-ZbxHost shows it
```

- `New-` writes the object as the server stored it. `Set-` writes nothing unless you pass `-PassThru`.
- `Set-` and `Remove-` take their objects by `-Name` (exact names, no wildcards), by `-Id`, or from the pipeline (objects, ids, or names), one of
  the three: a pipeline beside `-Name` or `-Id` is refused. They resolve them all, and change them in one call when the pipeline ends, unless you pass `-BatchSize` (below).
- `Set-` renames with `-NewName`. `-Name` takes names only: an id goes to `-Id` (`Remove-ZbxHost 10612` is refused; `'10612'` quoted is a name).
- A name that matches no object, or several, is an error and is left out. A name never picks one of many.
- A parameter the connected server's version doesn't have fails before the call is sent.
- `-AdditionalProperty`, on every generated `New-` and `Set-`, adds any field the command has no parameter for. It's merged last and wins over a named
  parameter. A `$null` value takes the field out of the request.
- An item polled through an interface (agent, SNMP, IPMI, JMX) takes it as `-Interface`, an id or the interface. Without it, a `New-` on a host
  uses the host's main interface of that type, and a host without one is that host's `ObjectNotFound` error.
- `Import-Csv` rows bind by column name, one object per row. A host's or a template's row takes the names the records give them, `HostName`
  and `VisibleName`, as well as `Name` and `DisplayName`, so a row exported from `Get-ZbxHost` names the host it creates. A column for a yes-or-no field (`FollowRedirects`) or a switch (`ManualClose`)
  takes `True`, `False`, `1` or `0`; an empty cell leaves the field as it is, and other text is that row's error.
- Hashtables bind as a cast (`[Community.Zabbix.Requests.ZabbixHostGroupCreateRequest]@{ name = 'Databases' }`), as an argument, and nested at any depth. A piped
  hashtable binds nothing: pipe a `[pscustomobject]`, or splat the hashtable.

### Change many objects in batches

Every command that changes several objects takes `-BatchSize`, `-ThrottleLimit` and `-FailurePolicy`: `New-`, `Set-`
and `Remove-`, the commands that change the objects they're given (`Enable-`/`Disable-ZbxHost`, `Confirm-ZbxProblem`,
`Unblock-ZbxUser`, `Reset-ZbxUserTotp`, `Invoke-ZbxUserProvision`, `Clear-ZbxHistory`, `Invoke-ZbxCheckNow`), and the
relationship commands (`Add-`/`Remove-ZbxHostGroupMember`, `Add-`/`Remove-ZbxHostTemplate`, `Add-`/`Remove-ZbxTag`).
They're the SDK's `BatchSize`,
`MaxDegreeOfParallelism` and `FailurePolicy` ([Split a call over many objects into batches](../sdk/04-api-at-scale.md#split-a-call-over-many-objects-into-batches)).
The module hands them to the SDK's own batch runner, so a list splits and fails the same way in both:

```powershell
Get-ZbxHost -Name 'tmp-*' | Remove-ZbxHost -BatchSize 1 -Confirm:$false            # one host a call, in order
Import-Csv hosts.csv | Set-ZbxHost -BatchSize 200 -ThrottleLimit 3 -PassThru | Export-Csv done.csv   # columns Name or HostId, and what to set
Import-Csv new-hosts.csv | New-ZbxHost -BatchSize 100                               # 100 hosts a host.create
```

What you can count on, wherever the command sits in the pipeline:

- **Without `-BatchSize`**, nothing changes until the input ends, and then every object goes in one call. A `New-`
  builds each record's request as it arrives, so a record's own values are what it creates, and a single record is
  created as one object, as before.
- **With `-BatchSize`**, objects go as they arrive: once `-BatchSize` times `-ThrottleLimit` objects are waiting, a round of batches is sent,
  and the rest go when the input ends. `-PassThru` output flows on after each round, so the next command starts before the input ends.
- **`-ThrottleLimit`** (default 1, as on `ForEach-Object -Parallel`) sends up to that many batches of a round at once. The results, the
  error records and their order are the same as with one batch after another. It's a dynamic parameter that `-BatchSize` adds:
  without a batch size every object goes in one call, so there's nothing to run at once and the parameter doesn't exist.
- **Each object is confirmed on its own.** `-WhatIf` and `-Confirm` name every object.
- **`-FailurePolicy` follows `-ErrorAction` unless you give it.** Under `-ErrorAction Stop` it's `Stop`: the refused batch is one
  error record naming its objects, nothing in it changed, and no later batch is sent. Otherwise it's `Bisect`: the SDK splits the
  refused batch down to the objects the server refuses, the rest are changed, and each failure is an error record naming the objects
  its call carried. `-FailurePolicy Continue` or `RetryIndividually` picks the others.
- **`Stop` sends nothing more, in this round or a later one.** Every object it didn't send is named in an error record (one a round),
  id ZabbixBatchNotSent (category `OperationStopped`, its target the ids), so a script can send exactly those again.
- **An early stop downstream** (`Select-Object -First 1`) ends the run. Objects that hadn't been sent yet aren't changed.

## Preview a change

| Commands | ConfirmImpact | What happens |
| --- | --- | --- |
| `New-`, `Set-`, `Remove-ZbxTag`, `Remove-ZbxHostGroupMember`, `Remove-ZbxHostTemplate`, `Import-ZbxConfiguration` | Medium | No prompt by default. `-WhatIf` previews, and `-Confirm` asks. An import whose rules delete what the document leaves out (`DeleteMissing`) asks once more unless you pass `-Confirm:$false` or `-Force`. |
| Every other `Remove-` (it deletes objects) | High | PowerShell asks unless you pass `-Confirm:$false` or `-Force`. `-Force` never overrides `-WhatIf`. |

## Handle errors

A failed API call is a non-terminating error whose `FullyQualifiedErrorId` starts with `ZabbixApi.<Kind>`, such as `ZabbixApi.Validation` or
`ZabbixApi.PermissionOrNotFound`, and ends with the command's class, named for the command (`Community.Zabbix.PowerShell.Commands.GetZbxHostCommand`).
Branch on the kind, not the message. `Get-ZbxError` lists the recent ones.

### Retry a failed call

```powershell
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -MaximumRetryCount 3 -RetryIntervalSec 2
Get-ZbxQueue -MaximumRetryCount 5 -RetryIntervalSec 10
```

A call is tried once, so a server that's down is reported after that one try. `-MaximumRetryCount` and `-RetryIntervalSec` retry as
`Invoke-RestMethod`'s do: that many retries, the same number of seconds apart (5 unless you say).

- `Connect-ZbxServer`'s apply to every API request of that connection. A read goes again after a failure a retry can help, such as a
  connection that failed, a timeout, or an HTTP 408, 429, or 5xx status; a change goes again only when it never reached the server.
  `-TimeoutSec` bounds each try.
- Each command that speaks a Zabbix protocol takes its own: `Send-ZbxData`, `Get-ZbxAgentItem`, `Get-ZbxQueue`, `Get-ZbxServerStatus`,
  `Test-ZbxItem`, `Test-ZbxExpression`, `Test-ZbxMediaType`, `Send-ZbxProxyData`, and `Receive-ZbxProxyConfig`. A request no node
  received goes again, and so does a read; values, an item test, or a message the server may have taken never go twice.
- Neither retries a request the server refused, or a TLS handshake either end refused: the same certificate, pin, or key would meet the
  same refusal.
- `-Verbose` shows each try and each retry.
- Agent and proxy sessions keep retrying on the SDK's own policies until you stop them. See [Agents](../sdk/07-agents.md#tune-how-an-agent-retries).

## Try it

**Exercise 3.1: Create hosts from a CSV file.** Create a *Lab* host group, and three hosts in it from a CSV file. Preview the
hosts first.

<details>
<summary>Solution</summary>

```powershell
New-ZbxHostGroup -Name 'Lab'
@'
Name,Group
lab-web-01,Lab
lab-web-02,Lab
lab-db-01,Lab
'@ | Set-Content ./lab-hosts.csv

Import-Csv ./lab-hosts.csv | New-ZbxHost -WhatIf
Import-Csv ./lab-hosts.csv | New-ZbxHost | Select-Object HostId, HostName
```

Each row binds by its column names, and makes one host. A column for a field without a parameter of its own goes in
`-AdditionalProperty`.

</details>

**Exercise 3.2: Tag the web hosts and link a template.** Tag the two web hosts `role` = `web`, link them to the *Linux by Zabbix agent
active* template, and list each lab host with its tags.

<details>
<summary>Solution</summary>

```powershell
Add-ZbxTag -Host 'lab-web-01', 'lab-web-02' -Name 'role' -Value 'web'
Add-ZbxHostTemplate -Host 'lab-web-01', 'lab-web-02' -Template 'Linux by Zabbix agent active'
Get-ZbxHost -Name 'lab-*' -Include Tags |
    Select-Object HostName, @{ n = 'Tags'; e = { ($_.Tags | ForEach-Object { '{0}={1}' -f $_.Tag, $_.Value }) -join ', ' } }
```

`Add-ZbxTag` keeps the tags a host already has. An active agent's template needs no interface on the host, which the CSV didn't give.

</details>

## Check yourself

- You preview a change with `-WhatIf` before you make it.
- You can say why `Remove-ZbxHost` asks before it deletes, and how a script skips the question.
- You know what happens to the other objects of a batch when the server refuses one.
- You branch on an error's `FullyQualifiedErrorId`, not on its message.

## Next

[4. Administration tasks](04-admin-tasks.md): maintenance, problems, users, templates, and configuration kept in files.
