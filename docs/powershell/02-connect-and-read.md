<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 2. Connect and read

**The PowerShell path** · Chapter 2 of 8 · Before this: [1. Your first commands](01-quickstart.md)

## Why it's included

Every task in the modules starts with a connection and a read: find the hosts in a group, the items on a host or the
problems of the last hour. The modules turn each API object into `Get-` commands that return typed objects, stream large
results page by page, and support the usual PowerShell selection: wildcards, `-First`, `-Skip`, and the pipeline. This
chapter covers connecting to one or several servers and reading anything the API has.

## What it can do

| Task | Where |
| --- | --- |
| Pick the module you need | [Choose a module](#choose-a-module) |
| Connect to one or several servers, and switch between them | [Connect to a server](#connect-to-a-server) |
| Read any object by name, id, related object or filter, page by page | [Get objects](#get-objects) |
| Sort and count what a read returns | [Sort and count](#sort-and-count) |
| Work with typed ids, named codes and intervals in what a read returns | [What the objects hold](#what-the-objects-hold) |
| Open an object's page in the web frontend | [Open an object in the frontend](#open-an-object-in-the-frontend) |
| Find commands, examples and concept help without leaving the shell | [Get help](#get-help) |

## Start here

Three PowerShell modules, for PowerShell 7.6 and 7.7, put the SDK in a shell.

> [!IMPORTANT]
> No release has been published yet, so the PowerShell Gallery doesn't have the modules. Until 1.0.0-rc.1 is published,
> [build them from source](../start/install.md#from-source). From that release on, install them from the Gallery:

```powershell
Install-PSResource Community.Zabbix -Prerelease
Install-PSResource Community.Zabbix.Agent -Prerelease      # agent sessions (optional)
Install-PSResource Community.Zabbix.Proxy -Prerelease      # proxy sessions, proxy protocol builders, the connector stream (optional)
```

Import the module and connect. Replace `https://zabbix.example/` with your server's address. On the
[lab server](../start/lab.md) it is `http://localhost:8080/`.

```powershell
Import-Module Community.Zabbix
$token = Read-Host -AsSecureString 'API token'
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token
```

### Set up for this chapter

Chapter 1 removed what it created. The samples in this chapter read a host group, two hosts and two items, which this
block creates. [Clean up](#clean-up) removes them again.

```powershell
$lessonGroup = New-ZbxHostGroup -Name 'Web servers' -ErrorAction Stop
$lessonWeb1 = New-ZbxHost -Name 'web-01' -Group $lessonGroup -InterfaceType Agent -InterfaceIP '10.0.0.11' -Description 'prod web server' -ErrorAction Stop
$lessonWeb2 = New-ZbxHost -Name 'web-02' -Group $lessonGroup -InterfaceType Agent -InterfaceIP '10.0.0.12' -Description 'test web server' -ErrorAction Stop
$web = Get-ZbxHost -Name 'web-01'
$web | New-ZbxItem -Name 'CPU load' -Key 'system.cpu.load[all,avg1]' -Type Zabbix -ValueType Float -Delay 1m | Out-Null
$web | New-ZbxItem -Name 'CPU count' -Key 'system.cpu.num' -Type Zabbix -ValueType Unsigned -Delay 1h | Out-Null
```

No agent runs at those addresses, so the items collect nothing. They are there to be read.

```powershell
Get-ZbxHost -Name 'web-*' | Format-Table HostName, VisibleName, Status
Get-ZbxHost -Name web-01 | Show-ZbxPage                  # the host's page in the web frontend
```

```text
HostName VisibleName  Status
-------- -----------  ------
web-01   web-01      Enabled
web-02   web-02      Enabled
```

Where no browser can open, as in an SSH session, `Show-ZbxPage` warns and writes the page's address instead.

## Choose a module

| Module | Commands | What it holds |
| --- | --- | --- |
| `Community.Zabbix` | 325 | The per-runspace context, the generated object commands and the helpers that build their parts, the commands every session shares, the admin, `Send-ZbxData`, `Get-ZbxAgentItem`, history, watch, and configuration commands, and `Show-ZbxPage` |
| `Community.Zabbix.Agent` | 9 | Active and passive agent sessions, scriptblock item handlers, and agent-host provisioning |
| `Community.Zabbix.Proxy` | 21 | Active and passive proxy sessions, their data providers and handlers, the proxy protocol's builders, and the connector stream |

- Importing a sibling imports `Community.Zabbix` first, and both share its connections and sessions.
- A session that only manages a server never loads the hosting and listener libraries.
- The SDK's types, and the `Microsoft.Extensions.*` 10.0, Polly and BouncyCastle assemblies they use, load into the
  default load context that every module shares, so the import fails if a module loaded an older copy first. The OTLP
  export loads in a context of the module's own. [Known limitations](../reference/known-limitations.md#powershell) describes the cases.

## Connect to a server

The sample below adds a second server, `zabbix-dr.example`, with a token of its own in `$drToken`. It shows the commands
for several servers: with one server, read it and go on.

```powershell
Connect-ZbxServer -Uri https://zabbix-dr.example/ -ApiToken $drToken -Name dr -NoDefault
Get-ZbxHost -Name web-01 -Connection dr        # one call against another server
Set-ZbxContext dr                              # dr is now the current server
Get-ZbxContext                                 # the connections, the current one, the running sessions
```

`Connect-ZbxServer` takes the frontend URL or the API endpoint, asks the server for its API version, proves the credential with one
authenticated read, and adds the connection. A refused token or password ends the command with an error and adds nothing.

| Parameter | What it does |
| --- | --- |
| `-ApiToken`, `-Credential` | The credential: a `SecureString` or a `PSCredential`, never a plain or positional string. |
| `-Name` | The connection's name. The default is the endpoint's host and port. |
| `-NoDefault` | Adds the server without making it the current one. A first server always becomes current. |
| `-AllowUnencryptedCredential` | Sends the credential in clear: over plain `http` to any host, and to a trapper without TLS. Without it, both reach a loopback host only. |
| `-Trapper` | The trapper for the commands that speak the server's own protocol. Without it, they ask the API for the active HA node. |
| `-FrontendUri` | The frontend, when it isn't the endpoint's folder. |
| `-MaximumRetryCount`, `-RetryIntervalSec` | How many times an API request that failed is sent again, and how many seconds apart, as `Invoke-RestMethod` takes them. See [Retry a failed call](03-manage-objects.md#retry-a-failed-call). |
| `-TimeoutSec` | How long one try of any API request may take. Without it, a read has 10 seconds, a change 100 seconds, and a history or trend read, an import, an export and a mass change up to 300 seconds. |

- `Set-ZbxContext` makes another connection the current server, by its name or by the connection object.
- Each runspace has its own context. A job, a `ForEach-Object -Parallel` branch, or another runspace starts unconnected. Pass
  the connection in with `$using:` rather than connecting again in each branch:

  ```powershell
  $zbx = Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -PassThru
  Get-ZbxHost -Name 'web-*' | ForEach-Object -Parallel { Get-ZbxItem -Host $_ -Connection $using:zbx } -ThrottleLimit 8
  $job = Start-ThreadJob { Get-ZbxProblem -Connection $using:zbx }
  ```
- `Disconnect-ZbxServer` closes one connection, given as every command's `-Connection` takes it: the object or its name. `-Name`
  closes one by its name and writes a non-terminating error when no connection has it, so a cleanup can silence it with
  `-ErrorAction SilentlyContinue`. When it closes the current one, no other becomes current until `Set-ZbxContext` names one.
  Closing the runspace or `Remove-Module Community.Zabbix` closes them all and stops the runspace's sessions.
- `Get-ZbxApiInfo` says what a connection talks to: its name, endpoint, trapper and authentication, and the server's API version,
  read from the server (`(Get-ZbxApiInfo).Version`).

## Get objects

Every API object has generated `Get-`, `New-`, `Set-`, and `Remove-` commands, such as `Get-ZbxHost` and `New-ZbxItem`.

```powershell
Get-ZbxHost -Name 'web-0?' -Include Interfaces                       # * and ? are wildcards; [ and ] are literal
Get-ZbxHostGroup -Filter @{ with_hosts = $true }                    # -Filter takes the typed *GetParameters
Get-ZbxItem -Host web-01 -Key 'system.cpu.load[all,avg1]'             # a key exactly; brackets are literal
Get-ZbxItem -Host web-01 -Key 'system.cpu.*' -IncludeTotalCount        # a pattern; the count comes first
Get-ZbxHost -Description '*prod*' -IP 10.0.*                           # each searchable field is a parameter
```

The last three lines write:

```text
Name     Hosts  Key                       LastValue LastClock Status
----     -----  ---                       --------- --------- ------
CPU load web-01 system.cpu.load[all,avg1] 0                   Active

Estimated total count: 2

Name      Hosts  Key                       LastValue LastClock Status
----      -----  ---                       --------- --------- ------
CPU load  web-01 system.cpu.load[all,avg1] 0                   Active
CPU count web-01 system.cpu.num            0                   Active

HostName VisibleName Status  ActiveAvailability MaintenanceStatus Description
-------- ----------- ------  ------------------ ----------------- -----------
web-01   web-01      Enabled Unknown            Off               prod web server
```

- Results are typed records with the SDK's property names. A host's technical name (the API's `host`) is `HostName`, and its
  visible name (`name`) is `VisibleName`. A field the server sends that a record doesn't model still reads as a property.
- The default table and list show what you read: the name first, then the fields you scan for, such as an item's key and last value
  with its units. A record that belongs to another object names it: an item, a trigger and a problem show their host, and a
  history value its host and item.
  Ids, hashes, and secrets aren't shown, but every record keeps them: `Select-Object HostId, HostName` or `Format-List *` shows
  them, and the pipeline passes them to the next command.
- A `Get-` selects by `-Id`, by `-Name` (a name exactly, as Zabbix stores it, or a pattern with `*` or `?`, which ignores case;
  a backtick escapes `*` and `?`), by a reference such as `-Host` or `-Group` (a name, an id, or an object), or by `-Filter`. An
  item, a discovery rule and their prototypes are also selected by `-Key`: a key exactly, or a pattern with `*` or `?`.
- A name without a wildcard that matches nothing is an error (`ZabbixNameNotFound`, category `ObjectNotFound`), as
  `Get-Process -Name` and `Get-Service -Name` report a name they don't find: a name written out is a claim that the object
  exists. A pattern that matches nothing writes nothing. To create an object only where it's missing, ask without the error:
  `if (-not (Get-ZbxHostGroup -Name 'Web servers' -ErrorAction Ignore)) { New-ZbxHostGroup -Name 'Web servers' }`.
- A `Get-` takes names and objects from the pipeline (`'web-01' | Get-ZbxHost`, `Get-ZbxHost -Name web-01 | Get-ZbxItem`). For hosts,
  `$web.HostId | Get-ZbxHost` works with a typed host id, an unsigned number, decimal text, or an object with a
  `HostId` property. A string piped as an id must contain only decimal digits. Use `-Name` for a numeric host
  name and `-Id` to request an id explicitly. Other commands accept the inputs listed in their help.
- Every field the API searches is a parameter of its own, such as `Get-ZbxHost -Description` or `-IP`. It takes one or more
  patterns and matches them as `-like` does: the whole value, ignoring case, with `*` and `?` as wildcards.
- `-Status` and `-State` keep the objects with one of the values you name, on every `Get-` whose objects have one: `Get-ZbxHost -Status
  Disabled`, `Get-ZbxItem -State NotSupported`. `Get-ZbxProblem -Acknowledged:$false` returns the problems nobody has acknowledged, and
  `-Acknowledged` the others; `Get-ZbxEvent` takes it too.
- `-Filter` takes the object's whole `.get` parameters, as the typed record or a hashtable keyed by property names or the API's
  names. A key that names a field of the object is a condition in the API's `filter`, and takes an enumeration's member names:
  `Get-ZbxHost -Filter @{ MaintenanceStatus = 'Maintenance'; Limit = 20 }`, `Get-ZbxAuditLog -Filter @{ Action = 'LoginFailed' }`.
  A key that names nothing is refused, never dropped, and so is a filter on a field Zabbix doesn't compare (a long text such as
  a trigger's `Description`, which it would skip and answer with every trigger): search it with its own parameter.
- The search parameters, `-SortField`, `-Include` and `-IncludeTotalCount` work with any selection. A few `Get-` commands read
  something else than an object's `.get` and take no search parameters, no `-SortField` and no `-Filter`:
  `Get-ZbxTrend`, `Get-ZbxSli`, `Get-ZbxGraphItem`, `Get-ZbxTask` and `Get-ZbxHANode`. They still page with `-First`, `-Skip` and
  `-IncludeTotalCount`, except `Get-ZbxSli`.
- A `Get-` writes its objects to the pipeline as they arrive. A large read comes 5,000 at a time, so the first
  objects reach the next command before the last are read, memory stays at a page, and `Get-ZbxItem | Select-Object -First 10`
  stops reading after the page it needs.
- `-Include` names the related objects to return with every field: `Get-ZbxHost -Include Interfaces, Tags`. Tab
  completes the names, and a name the `.get` has no select for fails at binding. A field list goes through `-Filter`
  (`-Filter @{ SelectParentTemplates = @('templateid', 'name') }`), and a field the select doesn't take is refused before
  anything is sent.
- Every `Get-` that reads a list pages with PowerShell's `-First`, `-Skip` and `-IncludeTotalCount`. `-First` is the
  most the command writes over the whole pipeline, so `'web-*', 'db-*' | Get-ZbxHost -First 5` writes five hosts in all,
  and the server is asked for no more than `-First` and `-Skip` still need. `Get-ZbxQueue -Details -First 10` lists the
  ten most overdue items.

## Sort and count

```powershell
Get-ZbxHost -Name 'web-*' -SortField HostName -SortOrder Descending | Select-Object HostId, HostName
Get-ZbxHost -Name 'web-*' -IncludeTotalCount -First 0
```

```text
HostId HostName
------ --------
10777  web-02
10776  web-01

Total count: 2
```

- `-SortField` sorts on the server, before `-First` and `-Skip` cut the result. It takes the record's property names, such as
  `HostName`, not the API's field names, and tab completes them. A name the object can't be sorted by is refused with the names it can:
  `Get-ZbxHost -SortField name` answers `The argument "name" does not belong to the set "DisplayName,HostId,HostName,Status,VisibleName"`.
- `-SortField` takes several names, in order, and `-SortOrder` is `Ascending` or `Descending`.
- `-IncludeTotalCount` writes the count before the objects, and `-First 0` leaves only the count.
- `Sort-Object` sorts in the shell what the server can't sort by, after everything has been read.

## What the objects hold

A record's properties are typed, so the shell compares, sorts and converts them without the API's numeric codes.

```powershell
$web = Get-ZbxHost -Name 'web-01'
$web.HostId.GetType().FullName
$web.HostId -gt 10000                 # an id compares with a number
$web.HostId.Value                     # the number itself, a UInt64
Get-ZbxItem -HostId $web.HostId | Format-Table ItemId, HostId, Name, Type, ValueType, Delay, Status
Get-ZbxHost -Name 'web-*' | Where-Object Status -eq 'Enabled' | Select-Object HostName, Status
```

```text
Community.Zabbix.ZabbixHostId
True
10776

ItemId HostId Name        Type ValueType Delay Status
------ ------ ----        ---- --------- ----- ------
51981  10776  CPU load  Zabbix     Float 1m    Active
51982  10776  CPU count Zabbix  Unsigned 1h    Active

HostName  Status
--------  ------
web-01   Enabled
web-02   Enabled
```

- **An id is an object of its own type**, such as `ZabbixHostId` or `ZabbixItemId`, not a number or a string. It prints as its
  number, compares with a number (`-eq`, `-gt`), sorts, and survives `Export-Csv` and `Import-Csv`. Every `-Id` and reference
  parameter takes it as it is, so `Get-ZbxItem -HostId $web.HostId` needs no conversion. Where a script needs the number, read
  `.Value`: a cast such as `[int]$web.HostId` is refused.
- **A code is a name.** `Status` is `Enabled` or `Disabled`, an item's `Type` is `Zabbix` or `Trapper`, and a problem's
  `Severity` is `High`. Compare with the name (`Where-Object Status -eq 'Enabled'`), and give the name to a parameter
  (`-Status Disabled`). Tab completes the names. The API's number still binds, for scripts that already hold it.
- **An interval or a period is written as Zabbix writes it**: `1m`, `1h`, `31d`. A parameter for one takes that text, a number of
  seconds, or a `[timespan]`. [Chapter 3](03-manage-objects.md#names-switches-and-durations) shows them on `New-` and `Set-` commands.
- **A date is a date.** `Clock`, `ActiveSince` and the like are `DateTimeOffset` values in UTC, printed in your session's
  culture, and the date parameters take a `[datetime]`.

The ids and the clocks in this path's output are from one lab server. Yours differ.

## Open an object in the frontend

`Show-ZbxPage` opens the frontend page of any object piped from a `Get-` command, such as a host, a trigger, a problem, or a dashboard.

- `-View` picks another of its pages, such as `Latest` for a host's latest data. `-PassThru` writes the address instead.
- Where no browser can open, as in an SSH session, it warns and writes the address.
- The frontend is the endpoint's folder, unless `Connect-ZbxServer -FrontendUri` names another.

## Get help

```powershell
Get-Help Get-ZbxHost -Examples          # worked examples for every command
Get-Help Get-ZbxHost -Full              # every parameter set and type
Get-Help Get-ZbxHost -Online            # the command's reference page on the documentation site
Get-Help about_Community.Zabbix         # the module in one page
```

- Every example that `-Examples` shows runs as printed. Where the examples need more than a connection, the help starts with
  "Before you run the examples", which names the objects they use and prints the commands that create them, and where they
  leave something behind it ends with "Clean up". `Get-Help about_Community.Zabbix_Examples` explains both, and has the script
  that creates the objects every example names.
- Each module has a topic of its own: `about_Community.Zabbix`, `about_Community.Zabbix.Agent` and `about_Community.Zabbix.Proxy`.
  The concept topics are `about_Community.Zabbix_Sessions`, `about_Community.Zabbix_Filters`, `about_Community.Zabbix_Pipeline`,
  `about_Community.Zabbix_Properties`, `about_Community.Zabbix_ErrorHandling` and `about_Community.Zabbix_Examples`.
- `Get-Command -Module Community.Zabbix.Proxy` lists a module's commands by name. The command reference lists them by task, with
  one page per command, the text `Get-Help -Full` shows: [Community.Zabbix](../reference/Community.Zabbix/README.md),
  [Community.Zabbix.Agent](../reference/Community.Zabbix.Agent/README.md) and
  [Community.Zabbix.Proxy](../reference/Community.Zabbix.Proxy/README.md).

## Try it

**Exercise 2.1: Look around your server.** List the hosts in the *Zabbix servers* group as a table of their names and status. Then open
one host's latest data in the frontend.

<details>
<summary>Solution</summary>

```powershell
Get-ZbxHost -Group 'Zabbix servers' | Format-Table HostName, VisibleName, Status
Get-ZbxHost -Name 'Zabbix server' | Show-ZbxPage -View Latest
```

`-Group` takes a group's name, id, or object. In an SSH session, where no browser can open, `Show-ZbxPage` writes the address instead.

</details>

**Exercise 2.2: Find a command and learn it.** Find the commands that work with maintenance periods, and read how to create one.

<details>
<summary>Solution</summary>

```powershell
Get-Command -Module Community.Zabbix -Noun *Maintenance*
Get-Help New-ZbxMaintenance -Examples
```

Every API object has `Get-`, `New-`, `Set-`, and `Remove-` commands named after it. The
[command reference](../reference/Community.Zabbix/README.md) has the same help on the web.

</details>

## Clean up

Chapter 3 sets up its own objects, so remove this chapter's:

```powershell
Remove-ZbxHost -Id $lessonWeb1.HostId, $lessonWeb2.HostId -Confirm:$false
Remove-ZbxHostGroup -Id $lessonGroup.GroupId -Confirm:$false
```

## Check yourself

- Your token is never a plain string in a script or your history.
- You can find a command's name, its parameters and an example without leaving the shell.
- You know that a host's technical name is `HostName`, and its visible name is `VisibleName`.
- You can select objects with a wildcard, a related object, or `-Filter`, and say which matches exactly.
- You can sort a read on the server, and count without reading.
- You know that an id is a typed value, and where to find its number.

**Scenario check 1:** `Get-ZbxHost -Name 'missing'` writes an error, while `Get-ZbxHost -Name 'missing*'` writes nothing and succeeds. Why?

<details>
<summary>Answer</summary>

An exact name without wildcards is treated as a claim that the object exists, so a miss emits `ZabbixNameNotFound` (matching `Get-Process` and `Get-Service`). A wildcard pattern asks for any matches, so zero matches is a valid empty result.

</details>

**Scenario check 2:** A host is literally named `'10084'`. What happens if you pipe `'10084' | Get-ZbxHost`, and how do you select it by name instead?

<details>
<summary>Answer</summary>

A piped string containing only decimal digits is routed to `-Id` for hosts. Pass `-Name '10084'` explicitly when selecting a numeric host name.

</details>

## Next

[3. Manage objects](03-manage-objects.md): create, change and remove objects through the pipeline, safely.
