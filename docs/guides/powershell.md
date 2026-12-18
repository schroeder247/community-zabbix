<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# The PowerShell modules

Three PowerShell modules, for 7.6 and 7.7, put the SDK in a shell. This guide is the overview. To learn them step by step, follow
[Get started with the PowerShell module](../../src/Zabbix.PowerShell/GETTING-STARTED.md) first.

```powershell
Install-PSResource Community.Zabbix
Install-PSResource Community.Zabbix.Agent      # agent sessions (optional)
Install-PSResource Community.Zabbix.Proxy      # proxy sessions, proxy protocol builders, the connector stream (optional)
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
  export loads in a context of the module's own. [Known limitations](../KNOWN-LIMITATIONS.md#powershell) describes the cases.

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
| `-MaximumRetryCount`, `-RetryIntervalSec` | How many times an API request that failed is sent again, and how many seconds apart, as `Invoke-RestMethod` takes them. See [Retry a failed call](#retry-a-failed-call). |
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

## Create and change objects

```powershell
New-ZbxHost -Name web-02 -Group 'Linux servers' -InterfaceType Agent -InterfaceIP '10.0.0.12' -Tag @{ env = 'prod' }
Get-ZbxHost -Group 'Linux servers' | New-ZbxItem -Name Uptime -Key system.uptime -Type Zabbix -ValueType Unsigned -Delay 1m
Get-ZbxHost -Name 'web-*' | Set-ZbxHost -Description 'web tier' -PassThru
Set-ZbxHostGroup -Name 'Databases' -NewName 'SQL servers'
Remove-ZbxHost -Id 10084
```

- `New-` writes the object as the server stored it. `Set-` writes nothing unless you pass `-PassThru`.
- `Set-` and `Remove-` take their objects by `-Name` (exact names, no wildcards), by `-Id`, or from the pipeline (objects, ids, or names), one of
  the three: a pipeline beside `-Name` or `-Id` is refused. They resolve them all, and change them in one call when the pipeline ends, unless you pass `-BatchSize` (below).
- `Set-` renames with `-NewName`. `-Name` takes names only: an id goes to `-Id` (`Remove-ZbxHost 10084` is refused; `'10084'` quoted is a name).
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
`MaxDegreeOfParallelism` and `FailurePolicy` ([Split a call over many objects into batches](api-client.md#split-a-call-over-many-objects-into-batches)).
The module hands them to the SDK's own batch runner, so a list splits and fails the same way in both:

```powershell
Get-ZbxHost -Name 'tmp-*' | Remove-ZbxHost -BatchSize 1 -Confirm:$false            # one host a call, in order
Import-Csv hosts.csv | Set-ZbxHost -BatchSize 200 -ThrottleLimit 3 -PassThru | Export-Csv done.csv
Import-Csv new-hosts.csv | New-ZbxHost -BatchSize 100                               # 100 hosts a host.create
```

What you can count on, wherever the command sits in the pipeline:

- **Without `-BatchSize`**, nothing changes until the input ends, and then every object goes in one call. A `New-`
  builds each record's request as it arrives, so a record's own values are what it creates, and a single record is
  created as one object, as before.
- **With `-BatchSize`**, objects go as they arrive: once `-BatchSize` times `-ThrottleLimit` objects are waiting, a round of batches is sent,
  and the rest go when the input ends. `-PassThru` output flows on after each round, so the next command starts before the input ends.
- **`-ThrottleLimit`** (default 1, as on `ForEach-Object -Parallel`) sends up to that many batches of a round at once. The results, the
  error records and their order are the same as with one batch after another. It needs `-BatchSize`: without one, every object
  goes in one call, so `-ThrottleLimit` alone is refused (error id ZabbixThrottleNeedsBatchSize) before anything is sent.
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
- Agent and proxy sessions keep retrying on the SDK's own policies until you stop them. See [Agents](zabbix-agents.md#tune-how-an-agent-retries).

## Run other API methods and admin tasks

`Invoke-ZbxApi` calls any method. A `.get` passes without the confirmation gate, and every other method is gated as a change. The API's other methods,
and the tasks a server administrator scripts, have commands of their own:

| Area | Commands |
| --- | --- |
| Hosts and templates | `Add-` and `Remove-ZbxHostGroupMember`, `Add-` and `Remove-ZbxHostTemplate` (link and unlink), `Remove-ZbxTag` (one tag, the others kept), `Enable-ZbxHost`, `Copy-ZbxHost` and `Copy-ZbxTemplate` (one source to another name), `Copy-ZbxItem` (onto other hosts), `Wait-ZbxHost` (until a host exists) |
| Problems and checks | `Confirm-ZbxProblem` (acknowledge, with a message, a severity, suppression, or closing), `Invoke-ZbxCheckNow`, `Invoke-ZbxScript` (on a host or for an event), `Test-ZbxExpression`, `Clear-ZbxHistory` |
| Server settings | `Get-` and `Set-ZbxSetting`, `Get-` and `Set-ZbxAuthentication`, `Get-` and `Set-ZbxAutoregistration`, `Get-` and `Set-ZbxHousekeeping` |
| Users and permissions | `Unblock-ZbxUser`, `Reset-ZbxUserTotp`, `Invoke-ZbxUserProvision`, `Test-ZbxUserDirectory`, `Invoke-ZbxHostGroupPropagation`, `Invoke-ZbxTemplateGroupPropagation` |
| The server and its proxies | `Get-ZbxHANode`, `Get-ZbxTask` and `New-ZbxTask`, `Invoke-ZbxDiagnostic`, `Sync-ZbxProxyConfig`, `Resolve-ZbxTrapperEndpoint` (the trapper a host's values go to), `Test-ZbxMediaType` |
| Parts of other objects | `New-ZbxNetworkDiscoveryCheck` (a check for a discovery rule), `Publish-ZbxDashboard` (a dashboard from a document), `Get-ZbxGraphItem`, `Get-ZbxSli` |

## Send, read, and watch values

```powershell
$watch = Start-ZbxWatch -Name cpu -Host 'web-01' -Key 'system.cpu.load'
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
apply to every command that uses the trapper. See [TLS and PSK](tls-and-psk.md).

Each tries its request once, unless `-MaximumRetryCount` asks for retries, and a write the server may have received, such as
`Send-ZbxData`'s values, is never sent twice. See [Retry a failed call](#retry-a-failed-call).

## Open an object in the frontend

`Show-ZbxPage` opens the frontend page of any object piped from a `Get-` command, such as a host, a trigger, a problem, or a dashboard.

- `-View` picks another of its pages, such as `Latest` for a host's latest data. `-PassThru` writes the address instead.
- Where no browser can open, as in an SSH session, it warns and writes the address.
- The frontend is the endpoint's folder, unless `Connect-ZbxServer -FrontendUri` names another.

## Run agent and proxy sessions

A `Start-` command of a sibling module starts a session that keeps running after it returns, in the background of the runspace, under its `-Name`. The other
commands find it by that name: as `-Name` when the session is what they act on (`Stop-`, `Get-`), and as `-Session` when they act on something in
it (`Register-`, `Initialize-ZbxAgentHost`). Both also take the session object that `Get-` or `-PassThru` writes, from the pipeline too
(`Get-ZbxPassiveAgent web-agent | Register-ZbxAgentHandler -KeyName app.health -ScriptBlock { 'ok' }`), and Tab offers the names of the running
sessions of the kind. A handler is registered under a key's name, `-KeyName`, without parameters: it answers the key with any parameters.

```powershell
Import-Module Community.Zabbix.Agent
Start-ZbxPassiveAgent -Name web-agent -HostName web-02 -AllowedPeer '127.0.0.1', '10.0.0.0/24' -Port 30150
Register-ZbxAgentHandler -Session web-agent -KeyName 'app.queue' -ScriptBlock { param($key) "depth of $($key.Parameters[0])" }
Get-ZbxAgentItem -Agent '127.0.0.1:30150' -Key 'app.queue[orders]', 'agent.version'
Initialize-ZbxAgentHost -Session web-agent -HostGroup 'Web servers' -InterfaceAddress '10.0.0.7'
```

- `Get-ZbxActiveAgent`, `Get-ZbxPassiveAgent`, `Get-ZbxActiveProxy` and `Get-ZbxPassiveProxy` list the sessions, every one or those a name or a
  wildcard selects (`Get-ZbxPassiveAgent web-*`). `Get-Zbx*Log` and `Clear-Zbx*Log` read and empty each one's log buffer.
- `Stop-` ends a session, as `Remove-Module` and a closing runspace do.
- The next command writes any warnings a session logged while no command ran.

### Start an agent

- `Start-ZbxActiveAgent` asks the server for its host's active checks and pushes their values. It needs no open port.
- `Start-ZbxPassiveAgent` listens on `-Port` (10050) and answers only `-AllowedPeer`, which it requires, as Zabbix's own agent requires `Server=`.
- Both answer `agent.ping`, `agent.version`, `agent.hostname`, and `system.uname`, and the [bundled keys](bundled-items.md) unless you pass `-NoBundledItems`.
- Both load [plugins](plugins.md): `-Plugin` names them, `-PluginPath` is their folder, and `-PluginSetting` is each one's settings. A plugin that can't be
  loaded fails the start.

### Answer a key with a scriptblock

`Register-ZbxAgentHandler` adds a scriptblock for a key on an active or a passive agent, and `Unregister-ZbxAgentHandler`
removes it. `Test-ZbxAgentItem` answers a key without a server.

- The first argument is the parsed key, and the last output, as text, is the value.
- A handler that throws makes the key not supported until it answers again.
- A handler registered after the start answers from then on, and a check that runs before it is sent as not supported. To answer from the first check, give
  the `Start-` command the handlers as `-Handler`, which takes `New-ZbxAgentHandler`'s bindings.
- A handler runs in the session's own runspace, with `Community.Zabbix` and the agent module imported, but not your variables, functions, or connections.
  `$script:` variables persist between calls, and a session's handlers run one at a time.
- The scriptblocks go into the agent's `Items`, the same table a C# agent answers from (see [Items](items.md)). Each replaces a plugin's key or a built-in key of
  the same name, which answers again once the scriptblock is unregistered.

### Provision the host

`Initialize-ZbxAgentHost` creates or reuses the host, its interface, and one item per key the session answers of its own: its built-in keys, its plugins' keys and its scriptblock handlers' keys, not the bundled Zabbix keys, which a template asks for. `Publish-ZbxAgentHost` adds items for later handlers.
`Unpublish-ZbxAgentHost` deletes only what the session created; with `-Stale`, only the items of keys the session no longer answers, asking for each.

### Start a proxy

- `Start-ZbxActiveProxy` runs the SDK's active proxy without a trapper. It pulls the configuration every `-RefreshInterval` (60 s), and uploads what
  `Register-ZbxActiveProxyDataProvider` scriptblocks return, every second, retrying both as the SDK does; a server that disables uploads holds
  them. `Register-ZbxActiveProxyTaskHandler` runs the server's tasks. `Set-ZbxActiveProxy` changes the interval from the next pull.
- `Start-ZbxPassiveProxy` listens for the server, and requires `-AllowedPeer` and `-Version` (the server's major.minor). `Write-ZbxPassiveProxyHistory` queues values
  for it to pull.
- `Receive-ZbxProxyConfig` and `Send-ZbxProxyData` speak the protocol once, with no session. `New-ZbxProxyHistoryItem` and `New-ZbxProxyData`
  build what they send.

### Read a connector stream

`Read-ZbxConnectorStream` parses a connector's newline-delimited JSON, piped or from a file, into item values and events. It isn't an HTTP listener.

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

## See also

- [TLS and PSK](tls-and-psk.md): the TLS parameters in full.
- [Telemetry](telemetry.md): the modules' streams and OTLP export.
- [Agents](zabbix-agents.md) and [Proxies](proxies.md): the classes the sessions run on.
- [Known limitations](../KNOWN-LIMITATIONS.md#powershell): the modules' known gaps.
