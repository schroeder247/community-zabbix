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
| Give a parameter a name for a code, a switch, an interval, a macro or a colour | [Names, switches and durations](#names-switches-and-durations) |
| Send large changes in batches, in parallel, and isolate refused objects | [Change many objects in batches](#change-many-objects-in-batches) |
| Preview each change, and know which commands ask first | [Preview a change](#preview-a-change) |
| Branch on an error's kind, and retry what is safe to retry | [Handle errors](#handle-errors) |

## Start here

Connect as in [chapter 2](02-connect-and-read.md#start-here). The samples in this chapter change two host groups and a host, which this
block creates. [Clean up](#clean-up) removes them again.

```powershell
$lessonGroup = New-ZbxHostGroup -Name 'Web servers' -ErrorAction Stop
$databaseGroup = New-ZbxHostGroup -Name 'Database servers' -ErrorAction Stop
$lessonWeb1 = New-ZbxHost -Name 'web-01' -Group $lessonGroup -InterfaceType Agent -InterfaceIP '10.0.0.11' -ErrorAction Stop
```

## Create and change objects

```mermaid
flowchart LR
    in["Import-Csv / Get-Zbx*"] --> build["New-Zbx* part builders<br/>(tags, macros, steps)"]
    build --> prev["Preview with -WhatIf"]
    prev --> apply["Apply in batches<br/>(-BatchSize · -ThrottleLimit)"]
```

```powershell
$lessonWeb2 = New-ZbxHost -Name web-02 -Group $lessonGroup -InterfaceType Agent -InterfaceIP '10.0.0.12' -Tag @{ env = 'prod' } -ErrorAction Stop
$lessonWeb2 | Select-Object HostId, HostName, Status
Get-ZbxHost -Group 'Web servers' | New-ZbxItem -Name Uptime -Key system.uptime -Type Zabbix -ValueType Unsigned -Delay 1m |
    Format-Table ItemId, HostId, Name, Key, Delay
$lessonWeb1, $lessonWeb2 | Set-ZbxHost -Description 'web tier' -PassThru | Select-Object HostName, Description
Set-ZbxHostGroup -Name 'Database servers' -NewName 'SQL servers'
$id = $lessonWeb2.HostId
Remove-ZbxHost -Id $id -WhatIf                            # a host's id, as Get-ZbxHost reads it
Remove-ZbxHost -Id $id -Confirm:$false -PassThru
```

```text
HostId HostName  Status
------ --------  ------
10780  web-02   Enabled

ItemId HostId Name   Key           Delay
------ ------ ----   ---           -----
51987  10779  Uptime system.uptime 1m
51988  10780  Uptime system.uptime 1m

HostName Description
-------- -----------
web-01   web tier
web-02   web tier

What if: Performing the operation "Remove host" on target "host 10780".

Value
-----
10780
```

`Set-ZbxHostGroup` prints nothing: a change that succeeds is silent unless you ask for output.

- `New-` writes the object as the server stored it. `Set-` writes nothing unless you pass `-PassThru`, which reads the changed
  objects back. `Remove-` writes nothing either, and its `-PassThru` writes the id of each object it deleted, a typed id such as
  `ZabbixHostId` ([chapter 2](02-connect-and-read.md#what-the-objects-hold)), for a log or a report.
- `Set-` and `Remove-` take their objects by `-Name` (exact names, no wildcards), by `-Id`, or from the pipeline (objects, ids,
  or names), one of the three: a pipeline beside `-Name` or `-Id` is refused. They resolve them all, and change them in one call
  when the pipeline ends, unless you pass `-BatchSize` (below).
- `Set-` renames with `-NewName`. `-Name` takes names only: an id goes to `-Id` (`Remove-ZbxHost 10612` is refused; `'10612'`
  quoted is a name).
- A name that matches no object, or several, is an error and is left out. A name never picks one of many.
- A parameter the connected server's version doesn't have fails before the call is sent.
- `-AdditionalProperty`, on every generated `New-` and `Set-`, adds any field the command has no parameter for. It's merged last
  and wins over a named parameter. A `$null` value takes the field out of the request.
- An item polled through an interface (agent, SNMP, IPMI, JMX) takes it as `-Interface`, an id or the interface. Without it, a
  `New-` on a host uses the host's main interface of that type, and a host without one is that host's `ObjectNotFound` error.
- `Import-Csv` rows bind by column name, one object per row. A host's or a template's row takes the names the records give them,
  `HostName` and `VisibleName`, as well as `Name` and `DisplayName`, so a row exported from `Get-ZbxHost` names the host it
  creates. A column for a yes-or-no field (`FollowRedirects`) or a switch (`ManualClose`) takes `True`, `False`, `1` or `0`, and
  other text is that row's error. An empty cell of any column is not given, so a `Set-` leaves the field as it is. To clear a field,
  write the empty text yourself: `Set-ZbxItem -Id 42 -Description ''`.
- A `Tag` column needs a transform, because `-Tag` takes a hashtable or a tag and refuses plain text such as `env=prod`:
  `Import-Csv ./hosts.csv | Select-Object Name, Group, @{ n = 'Tag'; e = { ConvertFrom-StringData $_.Tag } } | New-ZbxHost`.
- A parameter that takes an object with fields of its own, such as an item's preprocessing steps, has a command that builds it
  ([below](#build-the-parts-of-an-object)).

### Build the parts of an object

Some fields hold objects: a host's tags and macros, an item's preprocessing steps, a user's media. Each kind has a `New-` command
that builds one, with tab completion and checks for its fields. It only builds the object: nothing is sent until you give it to the
command that creates or changes the host or the item.

```powershell
$tags = @(
    New-ZbxTag 'env' 'prod'
    New-ZbxTag 'team' 'web'
)
$macros = @(
    New-ZbxMacro 'APP.PORT' '9090' -Description 'Port of the shop application'
    New-ZbxMacro 'APP.TIMEOUT' '5s'
)
$lessonShop = New-ZbxHost -Name 'shop-01' -Group $lessonGroup -Tag $tags -Macro $macros -ErrorAction Stop

$steps = @(
    New-ZbxPreprocessingStep JsonPath '$.requests.total'
    New-ZbxPreprocessingStep DeltaSpeed
)
New-ZbxItem -Host 'shop-01' -Name 'Request rate' -Key 'app.request.rate' -Type Trapper -ValueType Float -Preprocessing $steps | Out-Null
```

Common builders (27 of 77; the command reference lists all 77 by task):

| For | Build it with |
| --- | --- |
| Tags of any object, and what a `Get-` command's `-Tag` looks for | `New-ZbxTag`, `New-ZbxTagFilter` |
| A host | `New-ZbxInterface`, `New-ZbxSnmpDetail`, `New-ZbxMacro` |
| An item or a discovery rule | `New-ZbxPreprocessingStep`, `New-ZbxLldFilter`, `New-ZbxLldFilterCondition`, `New-ZbxLldMacroPath`, `New-ZbxLldOverride`, `New-ZbxLldOverrideOperation` |
| A graph, a value map, an icon map, a regular expression | `New-ZbxGraphItem`, `New-ZbxValueMapping`, `New-ZbxIconMapping`, `New-ZbxRegularExpressionPart` |
| An action | `New-ZbxActionFilter`, `New-ZbxActionCondition`, `New-ZbxActionOperation`, `New-ZbxActionMessage` |
| A user, a user group, a role | `New-ZbxUserMedia`, `New-ZbxUserGroupRight`, `New-ZbxUserGroupTagFilter`, `New-ZbxRoleRule` |
| A dashboard | `New-ZbxDashboardPage`, `New-ZbxDashboardWidget`, `New-ZbxDashboardWidgetField` |
| An import | `New-ZbxImportRule` |

The [command reference](../reference/Community.Zabbix/README.md) lists them all, by task.

- **They work in a pipeline.** Each piped row or Zabbix object gives one part, built from that row alone, and a row that can't be
  one is an error of its own. A CSV file with the columns `Macro` and `Value` is a list of macros:
  `Import-Csv ./macros.csv | New-ZbxMacro`. A host group from `Get-ZbxHostGroup` gives `New-ZbxUserGroupRight` its id.
- **What you read goes back in.** The tags, macros or steps of an object you read are accepted where a built one is:
  `New-ZbxHost … -Tag (Get-ZbxHost -Name 'web-01' -Include Tags).Tags`.
- **`Add-ZbxTag` and `Remove-ZbxTag` change one tag and keep the others**, on every object that has tags: hosts, templates, items,
  triggers, web scenarios, services and the prototypes. A `Set-` with `-Tag` replaces them all.
- **A hashtable is a shortcut.** `-Tag @{ env = 'prod' }` is a tag for each key, and any part can be written as a hashtable of its
  fields. The names in it aren't completed, so the helpers are easier to get right. A piped hashtable binds nothing: pipe a
  `[pscustomobject]`, or splat the hashtable.

### Names, switches and durations

The parameters take what you would say, not the API's codes. This block gives *web-01* an item, a graph and a macro:

```powershell
$item = Get-ZbxItem -Host web-01 -Key system.uptime
Set-ZbxItem -Id $item.ItemId -Delay 5m -Status Disabled -PassThru | Select-Object Name, Delay, Status
New-ZbxGraph -Name 'Uptime' -GraphItem ($item | New-ZbxGraphItem -Color '1A7C11') -ShowTriggers -ShowWorkPeriod:$false |
    Select-Object Name, ShowTriggers, ShowWorkPeriod
Set-ZbxGraph -Name 'Uptime' -ShowWorkPeriod $true -PassThru | Select-Object Name, ShowTriggers, ShowWorkPeriod
New-ZbxUserMacro -Host web-01 -Macro 'app.port' -Value 8080 | Select-Object Macro, Value
Get-ZbxUserMacro -Host web-01 -Name 'APP.*' | Select-Object Macro, Value
```

```text
Name   Delay   Status
----   -----   ------
Uptime 5m    Disabled

Name   ShowTriggers ShowWorkPeriod
----   ------------ --------------
Uptime         True          False

Name   ShowTriggers ShowWorkPeriod
----   ------------ --------------
Uptime         True           True

Macro       Value
-----       -----
{$APP.PORT} 8080

Macro       Value
-----       -----
{$APP.PORT} 8080
```

- **A code is a name.** `-Status Disabled`, `-Type Trapper` and `-ValueType Unsigned` take the names the records show, and tab completes
  them. A name the parameter doesn't have is refused with the names it has: `Set-ZbxHost -Status Off` answers
  `Specify one of the following enumerator names and try again: Enabled, Disabled, Template`. The API's number binds too
  (`-Status 1`), and so does a name inside a hashtable for `-AdditionalProperty` (`@{ status = 'Disabled' }`).
- **A yes-or-no setting is a switch on a `New-` and a value on a `Set-`.** A `New-` turns it on by naming it (`-ShowTriggers`) and off
  with `-ShowWorkPeriod:$false`. A `Set-` takes `$true` or `$false` (`-ShowWorkPeriod $true`), so a script can pass a variable, and a
  parameter you leave out leaves the setting as it is. `Get-Help` shows which a parameter is: `SwitchParameter` or `bool`.
- **An interval or a period** takes Zabbix's text (`5m`, `1h`, `7d`), a number of seconds (`-Delay 90`) or a `[timespan]`
  (`-Delay ([timespan]::FromMinutes(2))`, stored as `2m`).
- **A macro name** takes the bare name or the whole macro: `-Macro 'app.port'` creates `{$APP.PORT}`, and
  `Get-ZbxUserMacro -Name 'APP.*'` finds it. A macro belongs to a host or a template, or to the whole server: `-Global` in place
  of `-Host` makes `New-ZbxUserMacro`, `Get-ZbxUserMacro`, `Set-ZbxUserMacro` and `Remove-ZbxUserMacro` work on the global macros
  (`New-ZbxUserMacro -Global -Macro 'app.region' -Value 'eu'`).
- **A colour** is six hexadecimal digits, as Zabbix stores it (`1A7C11`). The parameters whose names end in `Color`, such as
  `New-ZbxMapShape -BorderColor`, also take a colour's name (`Red`, sent as `DD0000`). Inside a hashtable, as for `-GraphItem`
  here, write the digits.

### Track progress in a pipeline

Long commands that handle multiple items write to PowerShell's progress stream. Each stage gets
its own activity. For example, `Get-ZbxHost -ProgressAction SilentlyContinue | Get-ZbxItem` hides
the host read's progress and leaves the item read under `$ProgressPreference`. Set that preference
to `'SilentlyContinue'` to suppress progress throughout a script. Use `-ProgressAction Continue`
on one command to show its progress again.

The first update waits at least half a second. Fast commands and previews stay quiet. Counts distinguish
input records, objects written to the pipeline and confirmed changes. Reads exclude the
`-IncludeTotalCount` header. `Send-ZbxData` sends values in frames, and its count rises with each frame the server answers. A name can match several objects and a duplicate target may be handled
once. The activity shows a percentage when the total is known. An open pipeline has no fixed length.

A completed activity means the command finished processing. Check errors for rejected, unsent or
unconfirmed work. After a timeout, check the server before repeating a write. A stopped pipeline can
end without a closing update.

### Change many objects in batches

The commands that change several objects take `-BatchSize`, `-ThrottleLimit` and `-FailurePolicy`: the `New-`, `Set-` and
`Remove-` commands of the API's objects, the commands that change the objects they're given (`Enable-`/`Disable-ZbxHost`,
`Confirm-ZbxProblem`, `Unblock-ZbxUser`, `Reset-ZbxUserTotp`, `Invoke-ZbxUserProvision`, `Clear-ZbxHistory`,
`Invoke-ZbxCheckNow`), and the relationship commands (`Add-`/`Remove-ZbxHostGroupMember`, `Add-`/`Remove-ZbxHostTemplate`,
`Add-`/`Remove-ZbxTag`). The module hands them to the SDK's own batch runner, so a list splits and fails the same way in a
script and in a .NET application.

The three lines below show the pattern. Their host names and CSV files stand for your own: [Exercise 3.1](#try-it) builds such
a file and runs it.

```powershell
Get-ZbxHost -Name 'tmp-*' | Remove-ZbxHost -BatchSize 1 -WhatIf            # one host a call, in order
Import-Csv hosts.csv | Set-ZbxHost -BatchSize 200 -ThrottleLimit 3 -PassThru | Export-Csv done.csv   # columns Name or HostId, and what to set
Import-Csv new-hosts.csv | New-ZbxHost -BatchSize 100                               # 100 hosts a host.create
```

What you can count on, wherever the command sits in the pipeline:

- **Without `-BatchSize`**, nothing changes until the input ends, and then every object goes in one call. A `New-`
  builds each record's request as it arrives, so a record's own values are what it creates, and a single record is
  created as one object, as before.
- **With `-BatchSize`**, objects go as they arrive: once `-BatchSize` times `-ThrottleLimit` objects are waiting, a round of
  batches is sent, and the rest go when the input ends. `-PassThru` output flows on after each round, so the next command starts
  before the input ends.
- **`-ThrottleLimit`** (default 1, as on `ForEach-Object -Parallel`) sends up to that many batches of a round at once. The results, the
  error records and their order are the same as with one batch after another. It's a dynamic parameter that `-BatchSize` adds:
  without a batch size every object goes in one call, so there's nothing to run at once and the parameter doesn't exist.
- **Each object is confirmed on its own.** `-WhatIf` and `-Confirm` name every object.
- **`-FailurePolicy` follows `-ErrorAction` unless you give it.** Under `-ErrorAction Stop` it's `Stop`: the refused batch is one
  error record naming its objects, nothing in it changed, and no later batch is sent. Otherwise it's `Bisect`: the SDK splits the
  refused batch down to the objects the server refuses, the rest are changed, and each failure is an error record naming the objects
  its call carried. While it splits, each refused call is also a warning that names the API method and the server's answer.
  `-FailurePolicy Continue` or `RetryIndividually` picks the others.
- **`Stop` sends nothing more, in this round or a later one.** With `-FailurePolicy Stop`, every object it didn't send is named in an
  error record (one a round), id ZabbixBatchNotSent (category `OperationStopped`, its target the ids), so a script can send exactly
  those again. Under `-ErrorAction Stop` the refused batch's error ends the command, so that record is the only one.
- **An early stop downstream** (`Select-Object -First 1`) ends the run. Objects that hadn't been sent yet aren't changed.

## Preview a change

| Commands | ConfirmImpact | What happens |
| --- | --- | --- |
| `New-`, `Set-`, `Remove-ZbxTag`, `Remove-ZbxHostGroupMember`, `Remove-ZbxHostTemplate`, `Import-ZbxConfiguration` | Medium | No prompt by default. `-WhatIf` previews, and `-Confirm` asks. An import whose rules delete what the document leaves out (`DeleteMissing`) asks once more unless you pass `-Confirm:$false` or `-Force`. |
| Every other `Remove-` (it deletes objects), and `Clear-ZbxHistory` (it deletes an item's values) | High | PowerShell asks unless you pass `-Confirm:$false` or `-Force`. `-Force` never overrides `-WhatIf`. |

## Handle errors

A failed API call is a non-terminating error whose `FullyQualifiedErrorId` starts with `ZabbixApi.<Kind>`, such as
`ZabbixApi.Validation` or `ZabbixApi.PermissionOrNotFound`, and ends with the command's class, named for the command
(`Community.Zabbix.PowerShell.Commands.GetZbxHostCommand`). Branch on the kind, not the message. `Get-ZbxError` lists the recent
ones.

### Retry a failed call

```powershell
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -Trapper zabbix.example:10051 -MaximumRetryCount 3 -RetryIntervalSec 2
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
- Agent and proxy sessions keep retrying on policies of their own until you stop them. See [6. Agents](06-agents.md#agent-sessions).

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

Each row binds by its column names, and makes one host. A column that matches no parameter is ignored, without a warning. To
send such a field, build the hashtable for `-AdditionalProperty` from the row yourself:
`Import-Csv ./hosts.csv | ForEach-Object { New-ZbxHost -Name $_.Name -Group $_.Group -AdditionalProperty @{ ipmi_username = $_.ipmi_username } }`.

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

## Clean up

The exercises' *Lab* group and hosts stay: chapters 4 and 5 use them. Remove what the chapter's own samples created:

```powershell
Remove-ZbxHost -Id $lessonWeb1.HostId, $lessonShop.HostId -Confirm:$false
Remove-ZbxHostGroup -Id $lessonGroup.GroupId, $databaseGroup.GroupId -Confirm:$false
```

## Check yourself

- You preview a change with `-WhatIf` before you make it.
- You can say why `Remove-ZbxHost` asks before it deletes, and how a script skips the question.
- You know when a yes-or-no parameter is a switch and when it takes `$true` or `$false`.
- You know what happens to the other objects of a batch when the server refuses one.
- You branch on an error's `FullyQualifiedErrorId`, not on its message.

## Next

[4. Administration tasks](04-admin-tasks.md): maintenance, problems, users, templates, and configuration kept in files.
