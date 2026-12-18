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
| Open an object's page in the web frontend | [Open an object in the frontend](#open-an-object-in-the-frontend) |
| Find commands, examples and concept help without leaving the shell | [Get help](#get-help) |

## Start here

Three PowerShell modules, for PowerShell 7.6 and 7.7, put the SDK in a shell.

```powershell
Install-PSResource Community.Zabbix -Prerelease
Install-PSResource Community.Zabbix.Agent -Prerelease      # agent sessions (optional)
Install-PSResource Community.Zabbix.Proxy -Prerelease      # proxy sessions, proxy protocol builders, the connector stream (optional)
```

```powershell
Import-Module Community.Zabbix
$token = Read-Host -AsSecureString 'API token'
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token
Get-ZbxHost -Name 'web-*' | Format-Table HostName, VisibleName, Status
Get-ZbxHost -Name web-01 | Show-ZbxPage                  # the host's page in the web frontend
```

## Choose a module

| Module | Commands | What it holds |
| --- | --- | --- |
| `Community.Zabbix` | 268 | The per-runspace context, the generated object commands, the admin, `Send-ZbxData`, `Get-ZbxAgentItem`, history, watch, and configuration commands, and `Show-ZbxPage` |
| `Community.Zabbix.Agent` | 19 | Active and passive agent sessions, scriptblock item handlers, and agent-host provisioning |
| `Community.Zabbix.Proxy` | 22 | Active and passive proxy sessions, the proxy protocol's builders, and the connector stream |

- Importing a sibling imports `Community.Zabbix` first, and both share its connections and sessions.
- A session that only manages a server never loads the hosting and listener libraries.
- The SDK's types, and the `Microsoft.Extensions.*` 10.0, Polly and BouncyCastle assemblies they use, load into the
  default load context that every module shares, so the import fails if a module loaded an older copy first. The OTLP
  export loads in a context of the module's own. [Known limitations](../reference/known-limitations.md#powershell) describes the cases.

## Connect to a server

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
| `-TimeoutSec` | How long one try of an API request may take. The default is 10 seconds. |

- `Set-ZbxContext` makes another connection the current server, by its name or by the connection object.
- Each runspace has its own context. A job, a `ForEach-Object -Parallel` branch, or another runspace starts unconnected. Pass the connection in
  with `$using:` rather than connecting again in each branch:

  ```powershell
  $zbx = Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -PassThru
  Get-ZbxHost -Name 'web-*' | ForEach-Object -Parallel { Get-ZbxItem -Host $_ -Connection $using:zbx } -ThrottleLimit 8
  $job = Start-ThreadJob { Get-ZbxProblem -Connection $using:zbx }
  ```
- `Disconnect-ZbxServer` closes one connection, given as every command's `-Connection` takes it: the object or its name. `-Name` closes one by its name and writes a non-terminating error when no connection has it, so a cleanup can silence it with `-ErrorAction SilentlyContinue`. When it closes the current one, no other becomes current until `Set-ZbxContext` names one. Closing the runspace or `Remove-Module Community.Zabbix` closes them all and stops the runspace's
  sessions.
- `Get-ZbxApiInfo` and `Get-ZbxServerInfo` say what a connection talks to: its name, endpoint, and authentication, and the server's API version.

## Get objects

Every API object has generated `Get-`, `New-`, `Set-`, and `Remove-` commands, such as `Get-ZbxHost` and `New-ZbxItem`.

```powershell
Get-ZbxHost -Name 'web-0?' -Include Interfaces                       # * and ? are wildcards; [ and ] are literal
Get-ZbxHostGroup -Filter @{ with_hosts = $true }                    # -Filter takes the typed *GetParameters
Get-ZbxItem -Host web-01 -Key 'system.cpu.load[all,avg1]'             # a key exactly; -Search finds part of one
Get-ZbxItem -Host web-01 -Search @{ key_ = 'system.cpu' } -CountOutput
```

- Results are typed records with the SDK's property names. A host's technical name (the API's `host`) is `HostName`, and its visible name
  (`name`) is `VisibleName`. A field the server sends that a record doesn't model still reads as a property.
- The default table and list show what you read: the name first, then the fields you scan for, such as an item's key and last value.
  Ids, hashes, and secrets aren't shown, but every record keeps them: `Select-Object HostId, HostName` or `Format-List *` shows
  them, and the pipeline passes them to the next command.
- A `Get-` selects by `-Id`, by `-Name` (a name exactly, as Zabbix stores it, or a pattern with `*` or `?`, which ignores case; a backtick escapes `*` and `?`), by a reference such as `-Host` or `-Group` (a name, an id, or
  an object), or by `-Filter`. An item, a discovery rule and their prototypes are also selected by `-Key`, each key exactly.
- `-Filter` takes the object's whole `.get` parameters, as the typed record or a hashtable keyed by wire or C# names. A key that names a field of the
  object goes into the API's `filter`. A key the record doesn't know is refused, never dropped.
- `-Search`, `-SortField`, `-CountOutput`, and `-Include` work with any selection. A few `Get-` commands read
  something else than an object's `.get` and take none of these, nor `-Filter`: `Get-ZbxHttpTest`, `Get-ZbxTrend`,
  `Get-ZbxSli`, `Get-ZbxGraphItem`, `Get-ZbxTask` and `Get-ZbxHANode`.
- A `Get-` writes its objects to the pipeline as they arrive. A large read comes 5,000 at a time (the SDK's
  `EnumerateAsync`), so the first objects reach the next command before the last are read, memory stays at a page, and
  `Get-ZbxItem | Select-Object -First 10` stops reading after the page it needs.
- `-Include` names the related objects to return with every field: `Get-ZbxHost -Include Interfaces, Tags`. Tab
  completes the names, and a name the `.get` has no select for fails at binding. A field list goes through `-Filter`
  (`-Filter @{ SelectParentTemplates = @('templateid', 'name') }`), and a field the select doesn't take is refused before
  anything is sent.
- Every `Get-` that reads a list pages with PowerShell's `-First`, `-Skip` and `-IncludeTotalCount`. `-First` is the
  most the command writes over the whole pipeline, so `'web-*', 'db-*' | Get-ZbxHost -First 5` writes five hosts in all,
  and the server is asked for no more than `-First` and `-Skip` still need. `Get-ZbxQueue -Details -First 10` lists the
  ten most overdue items.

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

The concept topics are `about_Community.Zabbix`, `about_Community.Zabbix_Sessions`, `about_Community.Zabbix_Filters`, `about_Community.Zabbix_Pipeline`,
`about_Community.Zabbix_Properties`, `about_Community.Zabbix_ErrorHandling`, and `about_Community.Zabbix.Agent`. `Get-Command -Module Community.Zabbix.Proxy` lists a
module's commands.

The command reference has one page per command, the text `Get-Help -Full` shows: [Community.Zabbix](../reference/Community.Zabbix/README.md),
[Community.Zabbix.Agent](../reference/Community.Zabbix.Agent/README.md), and [Community.Zabbix.Proxy](../reference/Community.Zabbix.Proxy/README.md).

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

## Check yourself

- Your token is never a plain string in a script or your history.
- You can find a command's name, its parameters and an example without leaving the shell.
- You know that a host's technical name is `HostName`, and its visible name is `VisibleName`.
- You can select objects with a wildcard, a related object, or `-Filter`, and say which matches exactly.

## Next

[3. Manage objects](03-manage-objects.md): create, change and remove objects through the pipeline, safely.
