<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Changelog

All notable changes to Community Zabbix, the .NET SDK and the PowerShell modules, are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed

- **Breaking: more fields are typed.** Codes are enums: a correlation's operation `Type` (`CepRuleOperationType`) and
  `ExecuteWhen` (`CepRuleOperationTrigger`) and its filter conditions' `Type` (`CepRuleOperationConditionType`), a
  message template's `Recovery`, a user group's `GuiAccess` in MFA and user directory mappings, a proxy host's
  `IpmiPrivilege`, `Triggers.Where(t => t.MinSeverity ...)`, and a trigger's last event `Source`, `Object`, `Value` and
  `Severity`. Switches are `bool`: a map's `MarkElements` (`-MarkElements $true`) and a script action's
  `NotifyIfCanceled`. Seconds are `TimeSpan`: dashboard and page `DisplayPeriod`, a media type's `AccessExpiresIn`,
  `ServerCheckInterval`, a task's `Ttl` and an SLA schedule's `PeriodFrom`/`PeriodTo`; the modules' `-DisplayPeriod 30`
  and `-AccessExpiresIn 3600` still mean seconds.
- **Breaking: importing a redacted document is refused.** `ImportDocumentAsync` throws `ArgumentException` for a document
  that holds a secret redacted to `***REDACTED***`, which used to overwrite the real passwords and SNMP communities on
  import; pass rules and `allowRedacted: true` to import the placeholders anyway. `Import-ZbxConfiguration` refuses one in
  JSON, XML or YAML (`ZabbixConfigurationRedacted`) unless `-AllowRedacted` is given. `ZabbixConfigurationDocument.SecretCount`
  (and `Test-ZbxConfiguration`'s `PlaintextSecretCount`) no longer counts a placeholder; `RedactedSecretCount` does.
- **Breaking: on Zabbix 8.0, the host and template group mass updates are the removed methods' again.**
  `HostGroups.MassUpdateAsync` and `TemplateGroups.MassUpdateAsync` leave discovered hosts alone and refuse a group, host
  or template that doesn't exist or isn't editable, as 7.x did, instead of skipping it; each call makes one more read.
- **Breaking: a PSK identity is at most 128 characters**, the limit Zabbix documents: `ZabbixTlsOptions.PskIdentity`, a
  listener's allowed identities, and the modules' `-PskIdentity` and `-TrapperPskIdentity` refuse a longer one (512 bytes
  of UTF-8 stays the byte bound).
- **Breaking: plugins and the .NET agent follow their docs.** On Linux and macOS a plugin is refused when a file of it,
  its folder or a folder above it is owned by an account other than root and the agent's own (only the group and other
  write bits were checked). `AddPlugins(options, configuration)` throws when the options list no plugins but the
  section's `Assemblies` is a comma-separated list, which a binder leaves out. `dotnet.app.running` answers 1 for a
  running application the `Applications` filter leaves out, and its other keys say the filter leaves it out.
- **Breaking: the agents check what Zabbix checks, and answer as its agent does.** The active agent refuses to start
  with a `HostName` Zabbix would refuse (empty, over 128 characters, or characters other than letters, digits, spaces,
  `.`, `_` and `-`) or a `RefreshInterval` that isn't whole seconds from 1 to 86400, naming the setting. `system.uname`
  answers uname()'s fields (`Linux web-01 6.8.0-45-generic #45-Ubuntu SMP x86_64`), and on Windows Zabbix's Windows line,
  instead of the distribution's name.
- **Breaking: `FakeZabbixServer.Refuse` answers as a server answers an unknown host**: a sender's values of that host are
  counted failed in a success reply, its agent's data is answered success with nothing taken, and only its active checks
  fail. An agent's value of another host's item is taken by item id.
- **Breaking: a passive proxy takes the server's requests from its server only.** `proxy config`, `proxy data` and
  `proxy tasks` are answered to the addresses `ZabbixProxyOptions.Server` names (Zabbix's `Server=` line for a passive
  proxy), which a passive proxy now requires: the builders' `AllowServer` adds one, `Start-ZbxPassiveProxy` takes them as
  `-AllowedServer` (mandatory, position 1), and the listener admits them beside its allowed peers. Anyone else asking is
  answered `failed` (event 7035). An agent or sender the trapper admitted could pull the history and answer `success`,
  deleting it before the server saw it, or push an empty configuration. `-AllowedPeer` is now optional: the agents and
  senders that report to the proxy.
- **The documentation is one site with two learning paths** ([ADR 0035](docs/adr/0035-documentation-structure.md)). The
  guides become numbered chapters: 16 on [the .NET path](docs/sdk/README.md), from the API client to testing, and 8 on
  [the PowerShell path](docs/powershell/README.md), from a first session to automation. Each chapter says why its part is
  included and what it can do, and ends with exercises and a self-check. Shared pages sit under `docs/start/`, lookup
  pages under `docs/reference/`. The README keeps a quickstart per language, and the wiki is generated from `toc.yml` as
  a map of the site. Links into `docs/guides/`, `docs/learn/` and `docs/GETTING-STARTED.md` move to the chapters.
- **The documentation site has its own look**: the project's logo, Zabbix's red and frontend blue, light and dark themes,
  and a home page that leads to each path's quickstart. Its layout matches the Community NetBrain site, and each
  path has its own sidebar. The feature list moves from the overview to its own page, `docs/reference/features.md`.
- **The README, the wiki and the site each have one job** ([ADR 0036](docs/adr/0036-readme-wiki-site.md)). The README says
  what the project is and how to start. The wiki holds recipes, a cheat sheet, a guide from Zabbix's own tools, version
  notes, common fixes and an FAQ, kept in `docs/wiki/` and checked like the other pages. The site teaches and holds the
  reference.
- **A query's id filters take the object's id type** ([ADR 0034](docs/adr/0034-typed-ids.md)). `Where(h => h.HostId == hostId)`
  takes the `ZabbixHostId` that `CreateAsync` returned, as the id lists (`h.GroupId.In(groupId)`) already did; a number still
  converts. 118 filter fields across the gets change from `ulong`; polymorphic ids stay `ulong`. The lambda filter records
  match: `q.Filter.HostId = [hostId]` takes `ZabbixHostId` too (117 members). Found in beta testing.
- **Every id is typed, across every package and the PowerShell modules** ([ADR 0034](docs/adr/0034-typed-ids.md)). 34 parts
  that Zabbix keys by their own id get id types (`ZabbixActionOperationId`, `ZabbixDashboardPageId`, `ZabbixMapElementId`,
  …), and the remaining references are typed (`assigned_proxyid`, `creator_userid`, a user group's rights, an event id
  range in `Where`). The id types move to `Community.Zabbix.Abstractions`, so the wire, agent and proxy libraries use them:
  the proxy configuration's dictionaries, history, task, discovery and connector records, queue and status entries, and
  item assignments. Those protocols still write ids as JSON numbers. In PowerShell, `-Id` and every id parameter take
  the object's id type; numbers, text, CSV columns and piped records bind as before. A test now fails the build when a
  raw `ulong` id appears in a public surface; the ids whose object another field names (`objectid`, `resourceid`,
  `elementid`) are listed there and stay `ulong`. Beside them, typed accessors read the id by its kind:
  `ZabbixEvent.TriggerId`, `ItemId`, `DiscoveryRuleId`, `ServiceId`, `DiscoveredHostId` and `DiscoveredServiceId` (and the
  first four on `ZabbixProblem`), and `ZabbixMapElement.ElementHostId`, `ElementMapId`, `ElementTriggerId`,
  `ElementHostGroupId` and `ElementImageId`; each is `null` when the object is another kind.
- **An enum name the API doesn't know is refused with the names that would do**: `'Equals' is not a
  ZabbixMaintenanceTagOperator: use Equal, NotEqual, Like, NotLike, or the member's number.`
- **A new logo**: a gauge with its needle in Zabbix red, on the project navy. It replaces the C ring in `assets/logo.svg`
  (site header, favicon, README and wiki) and in `assets/icon.png`, the packages' icon.
- **Every PowerShell sample in the documentation is checked.** A test fails when a sample names a parameter the command
  doesn't have or an enum value that doesn't exist.
- **The learning paths are checked against live servers.** Every chapter's samples and commands ran against Zabbix 7.0,
  and the version-specific claims against 7.4 and 8.0. The samples that didn't work as written are fixed, the setup each
  exercise needs is stated, and every exercise has a solution. The lab adds a Zabbix agent at `localhost:10060`, and lets
  the wire client read the server's statistics and queue.

### Fixed

- **The .NET quickstart didn't compile when its watch was added to the program**: the watch declared a second `stop`.
  It is now `watchFor`.
- **`New-ZbxMaintenance`'s tag example named an operator that doesn't exist** (`Equals`) and passed a bare number: it now
  writes `operator = 'Equal'` and lists the four names.
- **The wire client, again.** The server's own requests (status, queue, item tests) no longer keep going to a dead
  configured node after a send was redirected to a proxy: the failed node moves behind the other configured nodes.
  `TLSCRLFile` uses, for each issuer, the list that is current with the latest thisUpdate, as OpenSSL does, and ignores
  delta lists: an older list no longer hides a newer revocation, nor an expired one refuses every peer. Subject and
  issuer pins match names with attributes such as telephoneNumber, unstructuredName, role, mail or uid, printed by
  OpenSSL's short names instead of `OID=#hex`. A failed or cancelled later frame of a multi-frame send hands its values
  back in `ZabbixSenderIncompleteException` whatever their keys, instead of throwing `FormatException`. A passive check
  whose `CheckTimeout` outlasts the Request pipeline's 30-second total is no longer cut short. On .NET 10 a compressed
  frame asking for a zlib preset dictionary is refused with `InvalidDataException`, as on .NET 11.
- **The API client, again.** `RenameHost`, `RenameTemplate`, `Copy-ZbxHost` and `Copy-ZbxTemplate` rewrite only a trigger
  expression's item queries, not the same text in an item key's parameters or a string (`last(/nginx/vfs.file.exists[/etc/nginx/nginx.conf])`).
  On 8.0 the emulated interface update and delete refuse a missing interface with Zabbix's own code (-32500). A batch
  holding `user.logout` no longer logs in again for an expired session, and a generated logout forgets the session the
  server ended. A watcher's read window never starts later than the client's clock, so one value stamped ahead hides no
  other item's values. Redaction keeps a secret written as a user macro with a spaced or regex context, or as an LLD macro.
- **Agents, again.** The active agent runs each check on its own, up to `MaxConcurrentChecks` at once, so a slow check
  no longer delays the other items; an item list the server repeats no longer cancels the checks in progress (unchanged
  items keep their schedule and running check, new or changed ones are collected at once, and a removed item's value in
  progress is not sent). A passive agent keeps the connection open for as long as each key's own timeout (1 to 600 s)
  needs, past the listener's `Timeout` (`ZabbixPassiveCheckResponder.Conversation`). `system.hw.macaddr` keeps an
  interface name with a space whole (`[Ethernet 2] …`). The active agent sends where its host's passive agent listens
  with active checks (`ListenAddress`, `ListenPort`, an agent file's `ListenIP` and `ListenPort`), so autoregistration
  takes that address and port.
- **The .NET agent, the stores and the test fakes.** A .NET application that restarts as a new process is found again by
  the next scan, at most one interval later, instead of its tombstone answering "exited" for up to an hour. The Entity
  Framework store keeps every write of one record instance as its own row and sequence (writing one instance twice
  before a commit stored one row, and lost one write at a restart). DropNewest is refused only while the Entity Framework
  store is the one chosen, and a proxy on it is refused at Build instead of at start. `FakeZabbixApi.Calls` records
  every call of a batch a `ReplyStatus` status answers.
- **Proxies, again.** An idle active proxy with a provider registered (every PowerShell session has one) still sends its
  page every data interval, so the server's tasks reach it. The active checks it answers carry each key with its macros
  expanded (user macros, `{HOST.HOST}`, `{HOST.NAME}`), as the protocol defines the key. A `trapper_hosts` entry the
  resolver refuses outright (longer than 255 characters, as a macro holding a list resolves to) admits no one instead of
  ending the configuration loop. A trapped row whose clock is outside Zabbix's uint31 range fails alone, as the server
  fails it. A synchronous `Dispose()` cancels a running task as `DisposeAsync()` does; a remote command past its time to
  live is reported expired without running (event 7021); tasks the server sends as the proxy stops are logged (event
  7022). In a PowerShell active proxy session, the task handler runs on a runspace of its own, so a long command holds
  no provider.
- **The modules, again.** `-Connection $null` is refused instead of taken as the current server. A reference filter
  written with `$null`, an empty name or `0` (`Get-ZbxItem -Host $h.HostId` for a host that was not found) is refused
  (`ZabbixReferenceEmpty`) instead of read as no filter, which read every object; `Get-ZbxTrend` and `Get-ZbxHttpTest`
  refuse a piped row whose id names nothing. A `Set-` sends a scalar reference given `0` (`Set-ZbxProxy -ProxyGroup 0`,
  `-Proxy 0` for the server, `-IconMap 0`), which clears it, instead of dropping it. An agent host stays usable after
  `Connect-ZbxServer` reaches its server again. A batched YAML export keeps the empty lines of a literal block. The
  value table's `Host` column shows the host. `Get-ZbxHttpTest` takes `-Name` by position and a piped id or
  `HttpTestId`. An empty Clock cell in a row piped to `Send-ZbxData` stamps the value now. `Export-ZbxAgentHost` takes
  its format from `-Path`'s extension unless `-Format` names it, and refuses a mismatch, as `Export-ZbxConfiguration`
  does. `New-ZbxHost`'s interface shorthand gives an SNMP interface its SNMPv2c details (`{$SNMP_COMMUNITY}`), which
  Zabbix requires, and an IPMI or JMX interface its own default port (623, 12345). `Compare-ZbxConfiguration`'s missing
  objects are named by their name again, not an empty user name.
- **Known limitation stated.** A proxy in a proxy group doesn't redirect an agent or a sender to the group's proxy for
  its host ([known limitations](docs/reference/known-limitations.md)).
- **`CustomProxy.ps1 -Server`, the PowerShellProxy sample, failed at once** with "Unable to find type": its data provider
  builds the proxy library's pages before any command has loaded that library. `Community.Zabbix.Proxy` now loads it at
  the import.
- **The `Host` column of a watch's values was empty** in PowerShell: the view read a property `ZabbixValue` doesn't have.
  A test now checks that every column of the modules' own views reads a property its type has.

## [1.0.0-rc.1] - 2026-12-18

The release candidate for 1.0.0: the public API is complete, and until 1.0.0 it changes only to fix what the candidate
shows. What changed since 1.0.0-alpha.1, the repository's first commit; its own notes are the section below, kept as
they were written. An entry that starts **Breaking:** changes something
1.0.0-alpha.1 had so that code or a script written for it needs a change; what 1.0.0-alpha.1 had and the SDK no longer
has is under Removed, with what replaces it.

### Added

- **`Enable-ZbxTelemetry`, `Disable-ZbxTelemetry` and `Get-ZbxTelemetry`** ([Telemetry](docs/sdk/15-telemetry.md)). Turn
  OTLP export on (`-Endpoint`, `-Protocol`, `-Headers`, `-ServiceName`) and off from a script, for the connections and
  sessions opened after them, instead of setting `OTEL_EXPORTER_OTLP_ENDPOINT` before `Import-Module`, which still works.
  A connection says whether it exports (`ExportsTelemetry`).
- **`WithPsk(key)`**: a pre-shared key whose identity is the component's name, such as a proxy's. A listener refuses its
  own identity allowed again by `AllowPsk` with another key, which a peer could never reach.
- **Batch sizes for every call over several objects** ([Split a call over many objects into
  batches](docs/sdk/04-api-at-scale.md#split-a-call-over-many-objects-into-batches)). `ZabbixBatchOptions` (`BatchSize`,
  `MaxDegreeOfParallelism`, `FailurePolicy`) splits a list `CreateAsync`, `UpdateAsync`, `DeleteAsync` or other ids call, and every typed query
  action, into calls of at most that many objects, that many calls at once; `BatchSize = 1` goes one at a time. Set it for the client
  (`WithBatchSize`, `WithMaxDegreeOfParallelism`, `Batch:BatchSize`), for a query (`WithBatchSize`, `WithMaxDegreeOfParallelism`, `WithBatchOptions(o => ...)`), or for one call (an
  options object or a lambda). `FailurePolicy` says what follows a refused batch: `Stop` (the default), `Continue`, `Bisect`
  (halves sent again down to the refused objects, as AWS Lambda's `BisectBatchOnFunctionError`) or `RetryIndividually`; both
  splitting policies use the position Zabbix's validator names when it names one. Any failure throws `ZabbixBatchException<T>`,
  which names what succeeded, what failed (with each failure) and what wasn't sent.
- **`-BatchSize`, `-ThrottleLimit` and `-FailurePolicy` on `Set-` and `Remove-`** ([Change many objects in
  batches](docs/powershell/03-manage-objects.md#change-many-objects-in-batches)). Piped objects go in calls of `-BatchSize` as they
  arrive, up to `-ThrottleLimit` at once, through the SDK's batch runner. `-FailurePolicy` defaults to `Stop` under
  `-ErrorAction Stop` and `Bisect` otherwise, so a refused call now bisects down to the refused objects instead of retrying
  every object on its own. Without `-BatchSize`, every object goes in one call when the input ends. `Enable-`/`Disable-ZbxHost`,
  `Unblock-ZbxUser`, `Reset-ZbxUserTotp`, `Invoke-ZbxUserProvision`, `Clear-ZbxHistory` and `Invoke-ZbxCheckNow` take the same three
  and behave the same way, so one object the server refuses no longer fails all the others. A `Stop` run sends nothing more in a
  later round either, and names every object it didn't send in a `ZabbixBatchNotSent` error, one a round. `-ThrottleLimit` is a
  dynamic parameter that `-BatchSize` adds: without a batch size every object goes in one call, so the parameter does not exist.
- **Breaking: `New-` creates the pipeline's records together**, in one `.create` when the input ends (or a round of
  `-BatchSize` as it arrives), and takes `-BatchSize`, `-ThrottleLimit` and `-FailurePolicy` as `Set-` and `Remove-` do.
  `Import-Csv hosts.csv | New-ZbxHost` of 1,000 rows is now two calls instead of 2,000; a refused call is bisected down to
  the rows the server refuses, each its own error. The created objects are written when their call returns, in the order of
  the records, not one by one as each record arrives. `Add-`/`Remove-ZbxHostGroupMember`, `Add-`/`Remove-ZbxHostTemplate`,
  `Add-`/`Remove-ZbxTag` and `Confirm-ZbxProblem` take the same three parameters and bisect a refused call the same way,
  instead of failing every object for one.
- **Batched mass add and remove, and batched `event.acknowledge`, on the clients.** `zabbix.Hosts.MassAddAsync(request,
  o => o.BatchSize = 100)` (and `MassRemoveAsync`, on hosts, templates and their groups) splits the request's records into
  batches, each the rest of the request with its part of the list; `Events.AcknowledgeAsync(request, options)` and
  `Problems.AcknowledgeAsync(request, options)` split the event ids the same way.
- **`await foreach` over a typed query pages** ([ADR 0033](docs/adr/0033-enumerate-by-ids.md)). A query's
  `await foreach`, `AsAsyncEnumerable` and a projection's read go through the client's `EnumerateAsync`: one get for
  5,000 or fewer, page by page past that, and nothing more once the loop is left.
- **A typed LINQ query on every get** ([ADR 0032](docs/adr/0032-typed-linq-query.md), [Query with
  LINQ](docs/sdk/03-linq-queries.md)). `zabbix.Problems.Where(p => p.Severity.In(...) && !p.Acknowledged).OrderBy(...)
  .Take(50).ToListAsync()` sends one get with the parameters each condition stands for: filter, search, ranges, id
  lists, switches, flags, tags and the APM attribute filters. What a get can't send is a `CS0619` compile error that says
  what to write instead. `Select` sets `output`, and `Include` a `select` option. The query also acts on what it selects:
  `DeleteAsync`, `UpdateAsync(set)` (one `*.update` with the same change for each record), `MassAddAsync` and
  `MassRemoveAsync` on hosts, templates and their groups (one `*.massadd` or `*.massremove`), the user actions,
  `AcknowledgeAsync` on events and problems, and `CountByObjectAsync` (`groupBy`) on events. An action on a query with
  no `Where` is refused before any call.
  The wire client's queue has the same query: `wire.Queue.Where(q => q.Delay >= TimeSpan.FromMinutes(5)).CountAsync()`
  sends `zabbix.stats` with `from`/`to`, `Take(n).ToListAsync()` sends `queue.get` details, and `CountByAsync(q => q.Proxy)`
  sends the overview by proxy.
- **`Get-Zbx*` commands stream** ([ADR 0033](docs/adr/0033-enumerate-by-ids.md)). The 50 generated `Get-` commands whose
  client has `EnumerateAsync` write each page's objects to the pipeline as it arrives, so a large read holds one page and
  `Select-Object -First` stops the next page. A read of 5,000 or fewer is still one call.
- **`EnumerateAsync` on every list get with ids** ([ADR 0033](docs/adr/0033-enumerate-by-ids.md)). 48 more clients
  (items, triggers, hosts, templates and the rest) read page by page as `IAsyncEnumerable<T>`: a first page of 5,000,
  and when it is full the rest by their ids, 5,000 a page, in the parameters' sort. A read that fits is one call.
- **A door on the host builder for every component** ([ADR 0017](docs/adr/0017-host-entry-points.md)).
  `builder.AddZabbixClient("prod")`, `AddZabbixWireClient`, `AddZabbixPushAgent`, `AddZabbixActiveAgent`,
  `AddZabbixPassiveAgent`, `AddZabbixActiveProxy`, `AddZabbixPassiveProxy`, `AddZabbixListener` and `AddZabbixConnector`
  extend `IHostApplicationBuilder` and return the same builder as their `Services` forms. Each binds its row of the
  `Zabbix` document, then `ConnectionStrings:{name}` where it connects to one server, then the verbs you chain; a
  component left with no server fails at start, naming both places. `builder.AddZabbixClient()` and
  `builder.AddZabbixWireClient()` register the unnamed client, injected as plain `ZabbixClient` or `ZabbixWireClient`,
  from `Zabbix:Client` or `Zabbix:WireClient` and then `ConnectionStrings:Zabbix` or `ConnectionStrings:ZabbixWire`; a
  named client stays keyed. `AddZabbixClients()`, `AddZabbixWireClients()`, `AddZabbixAgents()` and `AddZabbixProxies()`
  register every row of their sections through these doors, and `ZabbixConfigurationSections` names each section
  (`Client`, `Clients`, `WireClient`, `WireClients`, `Listeners`, `Connector`, `Connectors`). `Bind` takes a section
  path of the host's configuration, `Bind("Zabbix:PushAgents:web-01")`, bound so a reload reaches the options monitor;
  on a standalone builder, whose container has no configuration, it throws `InvalidOperationException` at the call. No
  health check or telemetry is added. `Community.Zabbix.Sdk` and `Community.Zabbix.Wire` reference
  `Microsoft.Extensions.Hosting.Abstractions`.
- **A Zabbix agent's configuration file is a configuration source** ([ADR
  0026](docs/adr/0026-agent-configuration-file-source.md)). `AddZabbixAgentFile(path, name)`, with `AddIniFile`'s
  `optional` and `reloadOnChange` overloads, an `IFileProvider` overload, one that sets up
  `ZabbixAgentFileConfigurationSource` by hand, and `AddZabbixAgentStream(stream, name)`, reads a `zabbix_agentd.conf`
  or `zabbix_agent2.conf` as Zabbix's agents read it (comments, `Include` with its wildcard, `${VAR}` values, the last
  of a repeated parameter, their error messages) into the `Zabbix:ActiveAgents:{name}` and `Zabbix:PassiveAgents:{name}`
  rows. The agents guide's table lists every parameter: the key it's read into, or why it isn't read.
  `Community.Zabbix.Agent` depends on `Microsoft.Extensions.Configuration.FileExtensions`, as `AddIniFile` does, and the
  ActiveAgent sample starts from the file `ZABBIX_AGENT_CONF` names.
- **Health checks where the host's checks are.** `services.AddHealthChecks().AddZabbixClient("prod")`,
  `AddZabbixPushAgent`, `AddZabbixActiveAgent`, `AddZabbixPassiveAgent`, `AddZabbixActiveProxy`, `AddZabbixPassiveProxy`
  and `AddZabbixListener` each take the component's name, then `name`, `failureStatus`, `tags` and `timeout`, as
  `AddCheck` does, and `configure` where the check has thresholds, and report `failureStatus` when they fail. The API
  client's check answers from the client's own calls of the last 30 seconds, probes an idle client with
  `apiinfo.version` (which sends no credential and prolongs no session), and fails while the newest call's credential
  was refused (an unknown, expired or terminated token or session, a refused login, a login that needs a second factor)
  until a call with the credential succeeds. A listener's check is healthy while it accepts connections and names every
  endpoint. An active agent's check reports Degraded until its first item list, and an active proxy's until its first
  configuration; a proxy's check reads its listener or trapper too. `Community.Zabbix.Sdk` references
  `Microsoft.Extensions.Diagnostics.HealthChecks`.
- **The API client's HTTP connection on its builder.** `WithProxy`, `WithClientCertificate` and
  `ConfigureSocketsHttpHandler` change the client's own `SocketsHttpHandler` after its settings, so the pooled
  connection lifetime, the redirect rule and the connection cap stay; a primary handler given through
  `ConfigureHttpClientBuilder` takes over connection lifetime and DNS. Every request names the SDK in its `User-Agent`,
  `Community.Zabbix/<version> (.NET <version>; <OS>)`, and `WithApplicationName` or
  `ZabbixClientOptions.ApplicationName` puts the application's name first. A login can come from configuration:
  `ZabbixClientOptions.UserName` and `Password`, or `UserName=…;Password=…` in a connection string, log in as
  `WithLogin` does. The string endpoint parameters carry `[StringSyntax(Uri)]`.
- **What the server refused, as data.** `ZabbixApiException.ParameterPath` and `Reason` are read from the validator's
  `Invalid parameter "/2/interfaces/1/ip": …`, and `Error` is the error object as the server sent it, its `debug`
  included. A login that needs multi-factor authentication throws `ZabbixMfaRequiredException`, an
  `AuthenticationException`. An HTTP 500 with no body says what it usually is, the frontend's PHP stopping on
  `memory_limit` or `max_execution_time`.
- **Typed values where the API takes text** ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md), [ADR
  0018](docs/adr/0018-typed-values.md)). `ZabbixField<TRecord>` names a field of a record, and a `Zabbix*Fields` class
  holds the fields of every record an output, a select or a sort names (`ZabbixHostFields.HostId`);
  `ZabbixOutput<TRecord>` is a get's output or select (`ZabbixOutput.Extend` fits every one), and `ZabbixSort<TRecord>`
  a field and its direction (`ZabbixHostFields.VisibleName.Descending()`). `ZabbixInterval` is an update interval, from
  a `TimeSpan` or a macro, with flexible and scheduling intervals (`GetNextCheck` answers when an agent checks it);
  `ZabbixDuration` a length of time (`TimeSpan.FromDays(90)` sends `90d`); `ZabbixPort` a port, from an `int` or a
  macro; `ZabbixPeer` an allowed host, from an `IPAddress`, an `IPNetwork`, a DNS name or a macro. Each reads back what
  the server sends. These, `ZabbixItemKey` and `ZabbixApiMethod` implement `IParsable<T>`, `ISpanParsable<T>`,
  `ISpanFormattable`, `IUtf8SpanParsable<T>` and `IUtf8SpanFormattable`, and have the public `TryFormat` and span
  `Parse` and `TryParse` members `IPAddress` has; a default value of each says what it is.
- **A select's field list is checked against what the server takes.** A `Select*` option given a field the select
  doesn't take throws `ArgumentException` before anything is sent, naming the field and the fields it takes; where the
  list differs between versions, the server's version is read first. `ZabbixApiMethods.TryGetOutputFields` returns the
  list, and each `Select*` member and `-Select*` switch documents it.
- **Obsolete members have their own warning ids.** A field Zabbix deprecates is `[Obsolete]` with `ZBX1001` and names
  the member to use instead; a renamed member's old name has `ZBX1002`. Each id links to its page, so code that must
  keep a deprecated field can switch off that id alone.
- **Writes take a lambda, as reads do.** A create from the fields it requires also takes one for the rest,
  `zabbix.Hosts.CreateAsync("web-02", [groupId], h => h.Tags = [("env", "prod")])`, and every node of an object the API
  updates, by name or by id, has `UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled)`, which fills in the object's
  id. A request's required fields are `required` members its constructor takes, and its other fields have setters.
  Nested values need no `new`: a tag or a user macro converts from a pair, and `ZabbixInterface.Agent`, `Snmp`, `Ipmi`
  and `Jmx` make a host's interfaces from an `IPAddress` or a DNS name, the first of each type the main one. A link
  request whose one field is an object's id takes the read record too (`h.Templates = [new(template)]`), and throws
  `ArgumentException` for a record read without its id. An item is created under a host node,
  `zabbix.Hosts["web-01"].Items.CreateAsync(key, ZabbixItemType.Trapper)`, named by its key and typed by the key's type.
- **More of the tree.** `zabbix.HostGroups["Linux"]` reads, updates and deletes the group and reaches its hosts by name
  or id; `zabbix.Hosts[10084]` is the node `zabbix.Hosts["web-01"]` is; `Templates`, `Proxies`, `ProxyGroups` and
  `Users` open by name (`zabbix.Templates["Linux by Zabbix agent"]`), the first read being one get filtered by the name.
  Every node has `ExistsAsync`; every `Get…Async` throws `ZabbixNotFoundException` when there's nothing to return, and a
  `Find…Async` beside it returns `null`. `ZabbixItemNode` has `UpdateAsync` and `DeleteAsync`.
  `ZabbixWatcher.LastPollFailure` keeps the exception the latest tick failed with.
- **Copies and configuration documents.** `ZabbixConfigurationDocument` is a JSON configuration export kept as its text:
  `Parse`, `Merge`, `Redact` (every password, passphrase, key, token and SNMP community, with `SecretCount` and
  `SecretFields`; a value that is only a user macro is kept),
  `RenameHost` and `RenameTemplate` (the object, its references and, for a template, its parts' UUIDs).
  `ZabbixConfigurationClient.ExportDocumentAsync` exports hosts and templates in batches into one document, and
  `ImportDocumentAsync` imports one, creating what is missing and updating what exists, or under the rules given.
  `zabbix.Hosts["web-01"].CopyAsync("web-02")` and `ZabbixTemplateClient.CopyAsync` copy a host or a template on the
  same server and read the copy back; `CopyRules` and `OverwriteCopyRules` are the rules they import under.
- **`EnumerateAsync` reads events, problems, alerts and the audit log page by page** ([ADR
  0018](docs/adr/0018-typed-values.md)), 5,000 rows a request on the API's moving filter, from a lambda or a parameters
  record: a caller's bounds on that field start and end the read, `Limit` caps the total, and setting `Sort` throws
  `ArgumentException`.
- **`History.PushAsync` takes values.** `PushAsync(IEnumerable<ZabbixValue>)` sends each value as its host, key, text
  value and clock, and `PushAsync(hostName, key, value)` one value of a typed key, stamped by the client's
  `TimeProvider`; a refused value keeps its `Error` in `ZabbixHistoryPushResult.Values` and doesn't throw.
- **The raw door takes JSON text**, `ZabbixClient.SendAsync(method, string parameters)`, checked to be one JSON value.
  `ZabbixClient.GetTrapperNodesAsync` answers the server's trapper as the API names it, the active HA node's address and
  port from `hanode.get`.
- **Connection policies on Polly** ([ADR 0014](docs/adr/0014-connection-resilience.md)). Every connection the wire
  client, the push and active agents and the active proxy make to a server retries on a Polly pipeline of its role,
  registered with `AddResiliencePipeline` under a `ZabbixPipelineKey` (the component, its name, the role and the
  destination): `Request` for the wire client's calls (three retries from 2 seconds, within 30 seconds), `Config` for
  `active checks` and `proxy config` (until the server answers, from 2 to 60 seconds), and `Upload` for `sender data`,
  `agent data` and `proxy data` (until delivered, from 0.5 to 30 seconds). The HA node walk stays inside each attempt. A
  request no node received is retried, and a committed one only when it's a read or the server drops the repeat, so a
  `sender data` frame, an `alert.send` or an `item.test` the server may have received is never sent twice; a refused TLS
  handshake isn't retried on `Request`. `ConfigureResilience` tunes the pipelines through `ZabbixResilienceOptions` (a
  `ZabbixPipelineOptions` for each role: Polly's `RetryStrategyOptions` and a `TotalTimeout`), which `Bind` reads and
  which reloads while the component runs, and `AddResilience` adds a strategy inside the retry; both are on every
  `IZabbixResilienceBuilder`, and a caller's `ShouldHandle` narrows the gate and never widens it. On the API client the
  same verbs narrow its read-only gate and add a strategy inside the standard handler, and a write that never left (a
  name resolution, connection or TLS failure) is retried. Polly logs the retries at `Debug` and counts them on its
  meter. `Community.Zabbix.Wire` takes `Polly.Core` and `Polly.Extensions`.
- **One set of connection verbs** ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). The builders of the
  wire client, the push, active and passive agents, the listener and the active and passive proxies, standalone and
  registered, are an `IZabbixConnectionBuilder`, and `ZabbixConnectionBuilderExtensions` writes their verbs once:
  `WithPsk(identity, key)` with the key as bytes, `WithCertificate` with PEM files or with an `X509Certificate2` and the
  authorities to trust, `WithPeerCertificateIssuer`, `WithPeerCertificateSubject`, `WithTimeout` and `WithCompression`.
  An active proxy connects to its server with them, and a passive proxy's trapper and a passive agent's listener take
  connections with them.
- **Kestrel's `Listen` verbs on every builder that accepts connections** ([ADR 0019](docs/adr/0019-listening.md)). The
  listener's, the passive agent's, both proxies' and a push agent's trapper's builders have `Listen(IPEndPoint)`,
  `Listen(IPAddress, int)`, `ListenLocalhost(int)` and `ListenAnyIP(int)`, beside `AllowPeer` and `AllowPsk`
  (`IZabbixPeersBuilder`). Each call adds an endpoint, a socket of its own; `ListenLocalhost` binds `127.0.0.1` and
  `::1` and logs a Warning (event 6010) for one it can't bind, and `ListenAnyIP` binds `[::]`, which takes IPv4 peers
  too, or `0.0.0.0` on a host without IPv6. `ZabbixListenerOptions.EndPoints` holds what the verbs add and
  `GetEndPoints()` is what the listener binds; `Address` takes a comma-delimited list, as Zabbix's `ListenIP` does. An
  IPv4-mapped peer is checked as its IPv4 address. A push agent's trapper has a builder of its own, `WithTrapper(t =>
  t.ListenAnyIP(10051).AllowPeer(…).AllowPsk(…))`, an `IZabbixTrapperBuilder` that takes the connection verbs too.
- **A listener as a hosted service.** `AddZabbixListener("edge")` registers a listener and returns an
  `IZabbixListenerBuilder` with the verbs `ZabbixListener.CreateBuilder()` has: `OnRequest` for one frame in and one
  out, and `OnConnection` for a conversation.
- **Handlers take a service.** `OnTask`, `OnStatistics`, `OnQueue`, `OnConfiguration`, `OnRequest`, `OnConnection` and
  `AddProvider` take a delegate whose first parameter is a service from the container, resolved per call in a scope that
  ends when the handler returns; a missing service fails the start, naming the service and the verb.
  `ZabbixProxyTaskResult.Completed(task, output)` and `Failed(task, error)` answer a task with the result of its kind.
- **The connector, registered.** `services.AddZabbixConnector(…)` and `builder.AddZabbixConnector()` or
  `AddZabbixConnector(name)` register a connector's options, named and reloadable, from code or the rows
  `Zabbix:Connector` and `Zabbix:Connectors:{name}`, and `MapZabbixConnector` reads them for each request, so a rotated
  token needs no restart; mapping without the registration throws, naming it. Inside `AddZabbixConnector(options => …)`,
  `AllowPeer` writes what a listener's does. `MapZabbixConnector` takes a handler, `(records, ct) => …` or `(TService
  service, records, ct) => …`, and answers 200 once it returns and 503 when it throws (event 6304).
- **A start that can wait for the server** ([ADR 0020](docs/adr/0020-start-without-the-server.md)).
  `WaitForServerAtStart` on `ZabbixActiveAgentOptions` and `ZabbixProxyOptions` makes `StartAsync` wait for the server's
  first answer to `active checks` or `proxy config`, an item list, a configuration or a refusal; only no answer at all
  keeps it waiting, bounded by the host's `StartupTimeout` and the token. Off by default.
  `ZabbixComponentStatus.LastConfigured` says when the server last answered, and `LastRefusal` holds what it said when
  it refused.
- **Your application's metrics, in full** ([ADR 0015](docs/adr/0015-dotnet-measures-as-items.md)). The push and the
  active agent are `IMetricsListener`s named after themselves: `AddMeter("Orders", "Microsoft.AspNetCore.Hosting")` adds
  Microsoft's metrics rules for the agent, and `EnableMetrics`, `DisableMetrics` and the `Metrics` configuration section
  add and remove meters. A histogram gives its `.count` and `.sum`, its interval's `.min`, `.max`, `.p50`, `.p95` and
  `.p99`, interpolated within its buckets as Zabbix's `bucket_percentile` does, and with `Buckets` each bucket's running
  count. A push agent sends every `Meters.Interval` (30 s) and once more when it stops, and an active agent answers from
  its last interval after the keys its `Items` holds. `dotnet.meter.discovery[<meter>,<instrument>,<rows>]` answers a
  row per series for discovery rules. An instrument makes at most `MaxSeriesPerInstrument` series (100);
  `ConfigureMeters` and a `Meters` section set the options (`ZabbixMeterOptions`, `ZabbixInstrumentOptions`), and
  `zabbix.agent.meter.dropped` counts the measurements an agent drops. Events 3011 to 3019.
- **The host's .NET applications** (`Community.Zabbix.Agent.DotNet`, [ADR
  0016](docs/adr/0016-dotnet-application-monitoring.md)). `AddDotNetApplications("orders-*")` on an active or passive
  agent's builder answers for the other .NET processes on its host, from .NET 6, and its own, with no code in them:
  `dotnet.app.discovery` finds each by its diagnostics port and names it by its `OTEL_SERVICE_NAME`, else its entry
  assembly; `dotnet.app.metrics[app]` gives every instrument and series as one JSON document; `dotnet.app.info[app]` the
  process, its runtime and its GC settings; `dotnet.app.running[app]` whether it runs;
  `dotnet.app.get[apps,excluded,meter…]` every matching application with its instruments as one JSON array;
  `dotnet.metric[app,instrument,tag…]` one value; and `dotnet.metric.discovery[app,instrument,rows]` the series' rows.
  The agent reads the runtime's measures, ASP.NET Core's and HttpClient's meters and the meters `MeterNames` adds,
  through a session shared with dotnet-counters and dotnet-monitor when their settings match.
  `ConfigureDotNetApplications` and `AddDotNetApplications(section)` set `ZabbixDotNetApplicationOptions`. Read-only and
  local: a socket or a Windows pipe is used only when the process its name gives serves it (event 8007), a pipe is
  opened at the identification level, a session keeps at most `MaxTimeSeries` series and as many instruments (event
  8205), and Microsoft's diagnostics client is a banned symbol. Not AOT-compatible (TraceEvent). Events 8000 to 8205.
- **Zabbix templates for .NET applications and ASP.NET Core** (`templates/dotnet-applications/`,
  `templates/aspnetcore/`, [ADR 0016](docs/adr/0016-dotnet-application-monitoring.md)), in Zabbix's 7.0 export format,
  which 7.0, 7.4 and 8.0 import, attached to each release and generated from the package's keys by
  `tools/regenerate-templates.sh`. ".NET applications by SDK agent" and its active twin discover each application and
  give it CPU, memory, GC, thread pool, lock, exception, JIT and assembly items, its facts, its state and its health
  checks, with triggers whose thresholds are `{$DOTNET.*}` macros and a dashboard. "ASP.NET Core by SDK agent" and its
  active twin, for ASP.NET Core 8 and later, discover applications and their routes from one `dotnet.app.get` master:
  requests, 5xx responses, requests in progress and durations, Kestrel's connections, queues and rejections, triggers on
  `{$ASPNETCORE.*}` macros, and a dashboard.
- **The application's health checks as items** ([ADR 0024](docs/adr/0024-health-reports-and-telemetry.md)).
  `AddHealthReports()` on every agent's builder (`AddHealthReports(predicate)` to choose the checks): a push agent sends
  each report the host's health check publisher hands it, and an active or passive agent answers from the last report.
  The keys are `dotnet.health.status` (`HealthStatus`'s own 0, 1, 2), `dotnet.health.status[name]`,
  `dotnet.health.duration[name]`, `dotnet.health.report` and `dotnet.health.discovery`; no description or exception text
  reaches an item.
- **Discovery data** (`ZabbixDiscovery`, in `Community.Zabbix.Abstractions`): rows of LLD macros written as Zabbix reads
  them, a macro's name checked, read back from the array or the `{"data":[…]}` form, and answered by a typed key,
  `ZabbixItemKey<ZabbixDiscovery>`.
- **`ZabbixAgentAnswer.NotSupportedOn`** answers a key only other systems answer in the words the bundled items use
  ("Answered on Windows only; this agent runs on Linux (x64)."). A bundled key a system can't answer says the same, and
  the six libraries that need sockets, listeners, files or processes carry `[assembly:
  UnsupportedOSPlatform("browser")]`.
- **`Community.Zabbix.Testing`** ([ADR 0022](docs/adr/0022-testing.md)): fakes for testing code that uses the SDK, with
  no Zabbix server and no test framework. `FakeZabbixApi` answers the API client by method (`Reply`, `ReplyError` with a
  message or a `ZabbixApiErrorKind`, `ReplyStatus`) and records every call (`Calls`, `ZabbixApiCall.ParametersAs<T>()`);
  `UseFakeApi(api)` on a client's builder puts it where the connection would be. `FakeZabbixServer` answers `sender
  data`, `agent data` and `active checks` on a loopback port, records what it takes (`Received`), refuses a host
  (`Refuse`) and runs on a `TimeProvider` of yours. [Test code that uses the SDK](docs/sdk/16-testing.md) shows the
  fakes, replacing a client by subclass and controlling time and telemetry, and `samples/ClientTests` holds every
  snippet as a test.
- **Telemetry names as constants, and Kestrel's listener instruments.** `ZabbixTelemetryNames` has `Instruments`,
  `Tags`, `Events` and `Spans`, so a dashboard, a view or a test names them instead of spelling them. The listener
  counts `zabbix.listener.queued_connections` and `zabbix.listener.active_tls_handshakes` and times
  `zabbix.listener.tls_handshake.duration`, mirroring Kestrel's, and its connection instruments carry `network.type`
  and, on certificate connections, `tls.protocol.version`. Every activity source and meter carries its library's
  version. The clients, nodes, builders, components and fakes show in the debugger by their name, endpoint or id, never
  a secret.
- **In the `Community.Zabbix` module:** `Set-ZbxContext` makes a connected server the current one; `-MaximumRetryCount`
  and `-RetryIntervalSec` on `Connect-ZbxServer` and every command that calls a server once over a Zabbix protocol (0
  retries by default, at a constant interval, within what the SDK's gates allow);
  `[Community.Zabbix.PowerShell.ZabbixReference[...]]` casts from a name, an id, the object or a row
  (`ZabbixReferenceConverter`); read records have a default key property, their name or else their id; `-Template`
  beside `-Host` on the generated `New-` commands that create on a host or a template; `Get-ZbxItem -Key` (and on
  `Get-ZbxItemPrototype`, `Get-ZbxDiscoveryRule` and `Get-ZbxDiscoveryRulePrototype`), each key matched exactly; an
  item, a discovery rule or a prototype created on a host without `-Interface` takes the host's main interface of the
  type it needs; `New-ZbxHost`, `New-ZbxHostPrototype` and `New-ZbxTemplate` take `-Name` also as `HostName` and
  `-DisplayName` as `VisibleName`, so a row exported from `Get-ZbxHost` binds; `-MaxItems`, `-RefreshInterval` and
  `-AllowedLateness` on `Start-ZbxWatch`.
- **In the agent and proxy modules:** `Unregister-ZbxAgentHandler` gives a key back the answer its scriptblock replaced;
  `Start-ZbxActiveAgent` and `Start-ZbxPassiveAgent` take `-Handler`, the bindings `New-ZbxAgentHandler` builds, and
  answer their keys from the first check; every `Register-*` command and `New-ZbxAgentHandler` take `-ArgumentList`;
  `Start-ZbxActiveAgent` and `Start-ZbxActiveProxy` wait for the server's first answer up to `-Timeout` (30 seconds by
  default, then an OperationTimeout error), or return at once with `-NoWait`, and a refusal returns the session with a
  warning in the server's words; every `-Session` takes the session from the pipeline; agent and proxy sessions read as
  their name; and `New-ZbxProxyHistoryItem -NotSupported` builds a not-supported row whose value is the reason.
- **Samples** ([samples](samples/README.md)). `MinimalApi`, `PushWorker` and `ProxyHost` register their components
  through the host builder's doors; `AppMetrics` answers an application's histogram and its discovery rows in active
  checks; `ClientTests` tests code that uses the clients without a server; `PerfCounters`, `WindowsServices` (which
  restarts a listed service as a remote command, with an audit line per command) and `WmiQueries` answer Windows' own
  sources; `LdapDirectory` answers a directory's searches; `CustomProxy` is an active proxy that discovers sites from an
  inventory of its own, and `PowerShellProxy` the same proxy as a PowerShell session. The Windows samples build on every
  system, their types marked `[SupportedOSPlatform("windows")]`.
- **Guides for the new parts:** [.NET applications](docs/sdk/10-dotnet-applications.md) and
  [testing](docs/sdk/16-testing.md). The README starts with the shortest path: install, five lines that read a host,
  then the four ways in (the constructor, `CreateBuilder`, `services.AddZabbix…` and `builder.AddZabbix…`).
  [FEATURES](docs/start/overview.md) and each package's readme say what is trimming- and native-AOT-compatible.
- **Supported versions and release gates.** .NET 10 and 11 and PowerShell 7.6 LTS and 7.7 are supported
  ([INSTALL](docs/start/install.md)), and a CI job runs the three modules in pwsh 7.7 on .NET 11. Before publishing,
  `tools/Test-ZbxPackages.ps1` builds against the packed packages from a local feed and checks each holds its readme,
  icon, notices and SBOM, and the PowerShell Gallery's checks (`Test-ModuleManifest`, PSScriptAnalyzer's PSGallery
  rules) run on the staged modules. Every push and pull request builds on three systems and runs a live smoke against
  Zabbix 8.0, and the full live matrix runs nightly. `FileVersion` rises within a version prefix (alpha.N is N, beta.N
  1000+N, rc.N 2000+N, a release 9999), and `PublicAPI.Shipped.txt` keeps the shipped surface from 1.0.0 on.
- **A watch can hold its first read for its first reader.** With `ZabbixWatchPlan.StartsOnFirstReader`, the watcher
  makes its first read only when the first reader has attached, so that reader gets the first read's values and
  every value after, each once. `Start-ZbxWatch` sets it: its job's output starts with the values the watch read
  first, whatever the timing between the read and the job.
- **Each package that binds rows of the `Zabbix` document ships a configuration schema**
  ([Configuration](docs/sdk/13-configuration.md#complete-the-keys-in-an-editor)). `Community.Zabbix.Sdk`, `Wire`, `Agent`,
  `Proxy`, `Agent.Plugins` and `Agent.DotNet` carry a `ConfigurationSchema.json` with each key of their rows: its type, the
  names an enum takes, its default and its option's summary. Each adds it to a referencing project as a `JsonSchemaSegment`,
  as Aspire's integrations do, so Visual Studio completes the keys in `appsettings.json`; another editor can be pointed at
  the file in the package. The build writes it from the options types and their documentation.
- **`AllowKey` and `DenyKey` on the active and the passive agent's builders.** Each adds one of Zabbix's `AllowKey=` and
  `DenyKey=` lines to the agent's `KeyRules`, after the lines before it, from a key pattern's text (`"vfs.file.*"`) or from a
  `ZabbixItemKey` (`ZabbixItemKeys.File.Contents("*").Key`), and throws `ArgumentException` at the call for a pattern that
  isn't one item key. `KeyRules` keeps Zabbix's lines, so a document's rules and `Configure` work beside the verbs.
- **A listener and a trapper source without a transport.** `new ZabbixListener(options, handler)` and
  `new ZabbixListener(options, conversation)`, and `new ZabbixTrapperSource(options)`, each also with your logging, clock
  and meters, bind on Kestrel's socket transport, as `CreateBuilder` does. The constructors that take an
  `IConnectionListenerFactory` stay, for a transport of your own.
- **Samples of a passive proxy and a relay in a worker service.** `PassiveProxyHost` registers a passive proxy with
  `builder.AddZabbixPassiveProxy`, keeps its values in SQLite with `UseEntityFrameworkStore`, and answers the server's
  tasks from a scoped service with `OnTask`. `RelayHost` relays senders' values through a push agent's trapper
  (`WithTrapper`), set up from `appsettings.json`.
- **Tab completes `Show-ZbxWatch -Name`** with the names of the runspace's running watches, as it completes an agent's or a
  proxy's session name, and offers no file names.
- **The modules' OTLP export loads in a load context of its own** ([ADR 0028](docs/adr/0028-module-load-context.md)).
  `Community.Zabbix` carries its OTLP export (`Community.Zabbix.PowerShell.Otlp`), the OpenTelemetry SDK and the two
  Microsoft.Extensions packages only they use in `dependencies/` beside the module, and loads them in a context named
  `Community.Zabbix`. Another module's OpenTelemetry, older or newer under the one assembly version every 1.x release has,
  no longer makes `Import-Module Community.Zabbix` refuse or the first exporting command fail; each module keeps its own
  copy. The export still loads only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- **A JSON-RPC batch on the API client.** `ZabbixClient.CreateBatch()` returns a `ZabbixBatch`. `Add(z => z.HostGroups.GetAsync(…))`
  runs a call of any typed client at once, with its argument checks and version gate, on a client whose requests the batch holds,
  and returns a `ZabbixBatchCall<TResult>`; `SendAsync` sends the held requests as one JSON-RPC array in one HTTP request. Each call
  then has the outcome it would have had alone, its answer matched by id (Zabbix 8.0 answers the calls it refuses first): `Value`
  is its result or throws its own exception, and `Exception` is that exception. One call's refusal doesn't fail the others, a batch
  that holds a write is never sent twice, and `apiinfo.version` and the login methods go on their own ([ADR 0027](docs/adr/0027-json-rpc-batch.md)).
- **`FakeZabbixApi` answers a batch** as the version it fakes does: 7.0 and 7.4 in the order of the calls, 8.0 the calls it has no
  answer for first. Each call of the batch is in `Calls`.
- **Every package builds for .NET 11 as well as .NET 10**, the newest STS and the newest LTS release
  ([ADR 0029](docs/adr/0029-target-frameworks.md)). Each `Community.Zabbix.*` package carries a `net10.0` and a `net11.0`
  build with the same public API, and an application gets the one for its runtime. The `net11.0` build asks for none of the
  nine Microsoft.Extensions libraries .NET 11 carries in its shared framework, compiles its async methods for the runtime's
  own async (2.4% fewer bytes allocated per API call, smaller assemblies), compresses and inflates frames with the
  streamless zlib encoder and decoder (144 bytes allocated instead of 16.6 KB to write a 99 KB batch, and no copy of a
  body that arrives in segments; the same bytes on the wire), and looks up a .NET application's process without an
  exception when it has exited. [Features](docs/reference/features.md#what-the-net-11-build-adds) lists it.
- **Learning paths** ([ADR 0030](docs/adr/0030-learning-paths.md)). [docs/learn/](docs/README.md) takes a reader from
  the basics to the most advanced, a level at a time: six levels for .NET developers and five for PowerShell administrators,
  each with what to read in order, exercises with a hint or a solution, and a list to check yourself against. Both start from
  a page of Zabbix concepts with no code and a lab server; the PowerShell path sends a reader to no C#.
- **A codespace for the learning paths** ([ADR 0030](docs/adr/0030-learning-paths.md)). `.devcontainer/` opens the repository in
  GitHub Codespaces with the .NET SDK, PowerShell 7.6, the three modules installed by name, and a Zabbix 7.0 LTS lab server at
  `http://localhost:8080/`, the addresses the paths use, with an API token made and `ZABBIX_URL`, `ZABBIX_SERVER` and
  `ZABBIX_API_TOKEN` set. [Run a lab server](docs/start/lab.md#use-a-codespace) opens it.
- **Single-file samples.** `samples/SingleFile/` holds four programs of one C# file each, which `dotnet run` builds with no
  project: list hosts, send a value, watch a group, and answer a key as an active agent. CI builds each from its own lock file.
- **An active agent registers by the value of one of its own items, Zabbix's `HostMetadataItem`.**
  `ZabbixActiveAgentOptions.HostMetadataItem` and the builder's `WithHostMetadataItem(ZabbixItemKey)` name the item: the agent asks
  it of its own items before each `active checks` request when `HostMetadata` is unset, whatever its key rules say, cuts the value
  at 65,535 characters, and `agent.hostmetadata` answers it. While the item gives no value the agent doesn't ask for its checks,
  as Zabbix's agent 2 doesn't, and its refresh loop's fault names the item. The agent file source writes it from the file.
- **`AddZabbixPassiveAgents` registers every passive agent of `Zabbix:PassiveAgents`**, on the host builder and on
  `IServiceCollection`, beside `AddZabbixAgents` for the push and active rows. With an agent's file, the two calls start the
  agents of the rows the file wrote and no other; `AddZabbixProxies` calls it.
- **`UseEntityFrameworkStore((provider, db) => …)` takes the database from the component's container**, as EF Core's
  `AddDbContext` takes the provider first: a data source, a connection string or an interceptor the container holds.
- **`new ZabbixWireClient(params ReadOnlySpan<DnsEndPoint>)` and `new ZabbixWireClient(params ReadOnlySpan<EndPoint>)`** name the
  server's nodes as `WithServer` does, the second taking an `IPEndPoint` such as a listener's `LocalEndPoints[0]`.
- **`Community.Zabbix.Testing` and `Community.Zabbix.Testing.Server`** ([ADR 0022](docs/adr/0022-testing.md)): fakes for
  testing code that uses the SDK, with no Zabbix server and no test framework. `FakeZabbixApi`, in
  `Community.Zabbix.Testing`, answers the API client by method (`Reply`, `ReplyError` with a message or a
  `ZabbixApiErrorKind`, `ReplyStatus`) and records every call (`Calls`, `ZabbixApiCall.ParametersAs<T>()`); `UseFakeApi(api)`
  on a client's builder puts it where the connection would be. The package takes the API client alone, so a test of code
  that calls the API restores what the application does and runs on .NET's shared framework. `FakeZabbixServer`, in
  `Community.Zabbix.Testing.Server`, which is made of the listener, answers `sender data`, `agent data` and `active checks`
  on a loopback port, records what it takes (`Received`), refuses a host (`Refuse`) and runs on a `TimeProvider` of yours.
  [Test code that uses the SDK](docs/sdk/16-testing.md) shows the fakes, replacing a client by subclass and controlling time
  and telemetry, and `samples/ClientTests` holds every snippet as a test. (Replaces the Unreleased bullet for
  `Community.Zabbix.Testing`.)
- **The package smoke runs a console application and a worker service at the declared floors.** Beside the probe that
  takes every package, `tools/Test-ZbxPackages.ps1` builds, from the packed packages, a console application that takes
  `Community.Zabbix.Sdk` and `Community.Zabbix.Testing` and a worker service that takes `Community.Zabbix.Agent` with the
  generic host at 10.0.0. Each must run on .NET's shared framework alone with every dependency at the version the packages
  ask for, and runs on each target: on `net10.0` every Microsoft.Extensions assembly comes from its package at the floor, on
  `net11.0` the nine .NET 11 carries come from the runtime ([ADR 0029](docs/adr/0029-target-frameworks.md), amendment).
- **A batch is disposable, lists its calls, and shows what it carries.** `ZabbixBatch` implements `IDisposable` and
  `IAsyncDisposable` (`await using`): a batch disposed before it was sent sends nothing, ends each of its calls as
  cancelled, and releases their registrations on their tokens, which a batch dropped unsent kept for as long as a
  long-lived token such as a worker's `stoppingToken` lived; `DisposeAsync` returns once every call has its outcome.
  Disposed after `SendAsync`, it changes nothing, and `Add` and `SendAsync` after disposal throw `ObjectDisposedException`.
  `ZabbixBatch.Calls` lists the calls in the order they were added, so one loop reads every outcome. `ZabbixHttp.BatchMethods`
  carries a batch's methods, in order, on a batch's request only, for a handler or a resilience strategy. A batched call's
  span carries `zabbix.api.batch.size` (`ZabbixTelemetryNames.Tags.ApiBatchSize`), the number of calls its request carried,
  since its duration is the whole batch's; the duration sample doesn't, so batching adds no series
  ([ADR 0027](docs/adr/0027-json-rpc-batch.md), amendment).
- **A sibling module refuses a `Community.Zabbix` of another build.** `Import-Module Community.Zabbix.Agent` and
  `Import-Module Community.Zabbix.Proxy` compare their build with the loaded `Community.Zabbix`'s (the file version,
  which tells every prerelease apart) before they use anything of its internals, and refuse another build with a
  `FileLoadException` that names both and the `Install-PSResource` command for the matching one. A prerelease's manifest
  can only name `Community.Zabbix`, so a sibling updated alone loaded beside any build and failed later.
- **`Disconnect-ZbxServer` takes the connection as every command's `-Connection` does.** The object
  `Connect-ZbxServer -PassThru` wrote, given or piped, closes that connection (and not one opened under its name since);
  a name closes the connection of that name. `-Name` stays for closing by name, and a name no connection has is still a
  non-terminating error there, which `-ErrorAction SilentlyContinue` silences.

### Changed

- **Breaking:** no builder verb takes Zabbix's `;`- or `,`-joined server text; each call takes one node, and the verbs are
  named for Zabbix's keys. A wire client's or active proxy's `WithServer("zbx-1").WithServer("zbx-2")` adds the next HA
  node of its one server (`Server=`), the first call replacing one configuration set. An agent's `AddServer` is
  `AddServerActive` (`ServerActive=`): `AddServerActive("proxy-b")` adds a destination, and
  `AddServerActive(cluster => cluster.AddNode("zbx-1").AddNode("zbx-2"))` one HA cluster. Configuration and the
  `ZabbixWireClient` constructors keep Zabbix's spelling.
- **Breaking:** `Set-ZbxHost` and `Set-ZbxTemplate` unlink templates with `-UnlinkTemplate`, which keeps what the
  templates created on the object, and `-TemplatesClear` is gone. `-Clear`, a dynamic parameter that exists only beside
  `-UnlinkTemplate`, deletes it too, and asks first unless `-Force` or `-Confirm:$false` is given:
  `Set-ZbxHost web-01 -UnlinkTemplate 'Web App' -Clear`. Both are sent in one `host.massremove`
  (`template.massremove`) after the update.

- **Breaking:** every PowerShell `Get-` pages with the engine's `-First` and `-Skip` (and `-IncludeTotalCount`), and
  `-Limit` is gone. `-First` counts what the command writes over the whole pipeline, where `-Limit` counted per piped
  record: `'web-*', 'db-*' | Get-ZbxHost -First 1` writes one host, and sends no query once `-First` is reached. The
  server's `limit` is what `-First` and `-Skip` still need. `Get-ZbxTrend`, `Get-ZbxHttpTest`, `Get-ZbxGraphItem`,
  `Get-ZbxTask`, `Get-ZbxHANode` and `Get-ZbxQueue` take them too (`Get-ZbxQueue -Details -First 10` lists the ten
  most overdue items). For the API's own `limit`, use `-Filter @{ limit = N }`.
- **Breaking:** the 248 `-Select*` switches of the PowerShell `Get-` commands are one `-Include` parameter that names
  the related objects to return, completed by Tab: `Get-ZbxHost -Include Interfaces, Tags` replaces
  `Get-ZbxHost -SelectInterfaces -SelectTags`. A name that is not one of the get's select options fails at binding.

- **Breaking: an id says which object it names** ([ADR 0034](docs/adr/0034-typed-ids.md)). Each API object has its
  id type, `ZabbixHostId`, `ZabbixHostGroupId`, `ZabbixItemId` and the rest, a `readonly record struct` over the
  number. Records, requests, gets, the clients' verbs (`FindAsync`, `DeleteAsync`, `CreateAsync`'s result), the indexers
  and the tree's nodes use it, so a group's id no longer compiles where a host's belongs. A `ulong` converts to an id
  implicitly (`zabbix.Hosts[10084]`), and an id to a `ulong` only explicitly (`.Value`). On the wire nothing changes.
  The PowerShell module's ids stay numbers.
- **Breaking: one name for each API object, without `Record`.** `ZabbixAuditLogRecord` is `ZabbixAuditLogEntry`,
  `ZabbixMfaRecord` is `ZabbixMfaMethod`, and `ZabbixCorrelationRecord`, `ZabbixMaintenanceRecord`, `ZabbixServiceRecord`,
  `ZabbixSettingsRecord`, `ZabbixSlaRecord` and `ZabbixServerInfoRecord` drop the suffix, as do their nested types
  (`ZabbixMaintenanceTimePeriod`, `ZabbixSlaSchedule`, …). `ZabbixHistoryRecord` and `ZabbixTrendRecord` keep it, as a
  row of history is a record, and so does `ZabbixTaskRecord`, whose nested types would meet the task requests' names.
  `ZabbixClient.Mfas` is `ZabbixClient.MfaMethods`.
- **Breaking: selects say what they add.** `SelectDServices` is `SelectDiscoveredServices`, `SelectDHosts` is
  `SelectDiscoveredHosts`, and a user's `SelectMediatypes` is `SelectMediaTypes`, as an alert's is; the cmdlets'
  switches follow.
- **Breaking: one verb for a last value.** `ZabbixItemNode.GetLastValueAsync` and `FindLastValueAsync` are
  `GetLastAsync` and `FindLastAsync`, as on a host (`host.GetLastAsync(key)`).
- Every node reads its history over a window (`node.GetHistoryAsync(TimeSpan.FromHours(1))`), as a host's typed read
  already did.
- **Clearer documentation.** The API reference has a landing page that finds the right type by task, and explains how API
  objects map to types. Three new [samples](samples/README.md) cover everyday API work: `ProvisionHosts` creates
  hosts from a CSV file, `MaintenanceWindow` puts a group in maintenance, and
  `TriageProblems` lists and acknowledges problems. Every sample has a README that says what it
  shows, how to run it, and what to read next. The .NET learning path has a solution for each exercise of levels 1 to 3
  and for exercise 5.3. A [glossary](docs/reference/glossary.md) defines the Zabbix, SDK and module terms; the agents,
  stores and proxies guides have diagrams; the Zabbix concepts link the Zabbix manual; and the README shows the warranty
  notice once.
- **Every enum value is described.** Each member of the generated enums (all 178) now has a sentence of its own in the
  API reference and IntelliSense, in place of its Zabbix define name; the documentation ratchet holds the count of
  undescribed members at zero. The PowerShell command reference lists one parameter a line in its syntax blocks, as
  Microsoft Learn does, so a long parameter set reads down the page instead of off its edge.

- **The generated API reference says what each call does.** Every generated client method's summary now starts with
  what it does to which objects ("Reads the hosts that the parameters select, as one reply."), then names the API method
  it calls. Each call links its page in the Zabbix manual, for the newest version that has the method, and `GetAsync`,
  `CountAsync`, `FindAsync`, `EnumerateAsync` and the one-id `DeleteAsync` carry a short example. Every enum has a
  sentence of its own in place of a pointer to `defines.inc.php`, and 383 more enum values have one, which the
  modules' help pages show too.

- **The modules' default output is for a person** ([ADR 0031](docs/adr/0031-human-centred-views.md)). No table, list or
  wide view shows an id, a list of ids, a uuid, a hash, a secret or raw JSON; the objects keep them all, for
  `Select-Object`, `Format-List *` and scripts. A read record's table leads with its name, and its columns are chosen
  record by record, the description included where the record has one: `Get-ZbxHost` shows `HostName`, `VisibleName`,
  `Status`, `ActiveAvailability`, `MaintenanceStatus` and `Description`, `Get-ZbxItem` shows `Name`, `Key`, `LastValue`,
  `Units`, `LastClock` and `Status`, and `Get-ZbxTemplate` shows its vendor, version and description, with no `HostId`,
  `ItemId` or `TemplateId`. A connector's, a media type's or a script's list view no longer prints its password or token. A
  settings document (`Get-ZbxSetting`, `Get-ZbxAuthentication`, `Get-ZbxHousekeeping`) is a list. A nested record with
  no name prints as the fields its table shows, so a host's interfaces read `{192.0.2.10 10050}`, not their ids.
  `Get-ZbxQueue -ByProxy` and `Get-ZbxServerStatus` name each proxy (`Proxy`), and `Get-ZbxQueue -Details` names each
  overdue item and its host (`Item`, `Host`), beside the ids. Every type the three modules' commands write now has a view,
  among them `Get-ZbxApiInfo`'s, an agent's answer, an expression's result, a media type test's result, the agent host
  status, the connector stream's values and events, and the proxy protocol's history, discovery, autoregistration and
  task rows. Scripts that read properties are unaffected; a script that parsed the default table's text may need a change.
- **The modules' gallery tags** add `Observability`, and `Community.Zabbix` adds `API`.
- **Zabbix 7.0.32, 7.4.16 and 8.0.0.** The API model is extracted from the release tags 7.0.32, 7.4.16 and 8.0.0
  (`tools/zabbix-sources.lock`), 8.0 from the 8.0.0 tag instead of 8.0.0rc1, and the live tests run against those three
  releases' images. 7.0.32 and 7.4.16 change nothing in the model. What 8.0.0 changes from 8.0.0rc1:
  - 8.0 keeps only `hostinterface.get` of the host interface methods. On 8.0 the client makes the same changes with
    `host.update`, `host.massadd` and `host.massremove`, between reads of the hosts' interface ids (not atomic), so
    `HostInterfaces` and `New-`, `Set-` and `Remove-ZbxHostInterface` work on every version.
  - A discovery rule and a discovery rule prototype can be telemetry query rules (`ZabbixDiscoveryRuleQuery`,
    `ZabbixDiscoveryRuleQueryRequest`, their columns, filters and conditions), also as parameters of `New-` and
    `Set-ZbxDiscoveryRule` and `New-` and `Set-ZbxDiscoveryRulePrototype`.
  - A user group carries APM filters (`ZabbixUserGroupApmFilter`, `ZabbixSignalType`), `-ApmFilter` on `New-` and
    `Set-ZbxUserGroup` and `-SelectApmFilters` on `Get-ZbxUserGroup`.
  - An event processing rule's operation acts on a scope of events (`ZabbixCepRuleScope`,
    `ZabbixCepRuleOperationScopeFilterRequest`), and an APM trace says whether its root span is stored.
  - **Breaking:** the APM objects' attribute filters take the tag evaluation types and operators
    (`ZabbixTagEvaluationType`, `ZabbixTagOperator`) instead of the condition ones.
  - A trigger's and a trigger prototype's operational data takes up to 2048 characters; 7.x takes 255.
- **Breaking: the API client has one builder shape** ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)).
  `ZabbixClient.CreateBuilder()` starts a client, and the verbs are written once for it and for the registration
  (`ZabbixClientBuilderExtensions`): `WithLogging` is `UseLogging`, `WithTimeProvider` is `UseTimeProvider` (and
  `UseMeterFactory` is new), `WithMaxConnections` is `WithMaxConnectionsPerServer`, `WithMaxResponseSize` is
  `WithMaxResponseContentBytes`, and `ConfigureHttpClient` is `ConfigureHttpClientBuilder`. `services.AddZabbix(name)`
  is `AddZabbixClient(name)`, which returns an `IZabbixClientBuilder` in place of `IZabbixBuilder`, and its class is
  `ZabbixClientServiceCollectionExtensions`. `ZabbixOptions` is `ZabbixClientOptions`, and the constructors that took
  options, a logger factory or a clock are gone for the builder. `IZabbixClientFactory.Create` and `TryCreate` are
  `CreateClient` and `TryCreateClient`. A client from the container or the factory is the container's: disposing it
  where it's used leaves it running. The API clients' section is `Zabbix:Clients`, not `Zabbix:Servers`
  (`ZabbixConfigurationSections.Clients`), and the parameter that takes the configuration is `configuration`
  (`AddZabbixClients`, `AddZabbixAgents`, `AddZabbixProxies`), where it was `document`.
- **Breaking: an API method is a `ZabbixApiMethod`, as an HTTP method is an `HttpMethod`.**
  `ZabbixApiMethod.ConfigurationImport` names each method the model knows, `new ZabbixApiMethod("acme.ping")`,
  `ZabbixApiMethod.Parse` or `TryParse` another, equal in any case. `ZabbixClient.SendAsync`, `WithTimeout` and
  `ZabbixApiMethods` take one where they took a `string`. What 1.0.0-alpha.1 called a `ZabbixApiMethod` (a method's
  facts) is `ZabbixApiMethodInfo`, whose traits are one `[Flags] ZabbixApiMethodTraits` value (`Read`, `Idempotent`,
  `RequiresAuthentication`); it and `ZabbixApiField` are nominal records with `required` `init` properties and no
  positional constructor. `ZabbixApiField` carries the version a field came in (`Since`), and its `RemovedIn` is
  nullable. `ZabbixHttp.IsIdempotent` is `ZabbixApiMethods.IsIdempotent`.
- **Breaking: the API model's names.** Names are spelled out and a two-letter acronym is written in capitals
  (`ZabbixEvaluationType`, `ZabbixLowLevelDiscoveryLifetimeType`, `ZabbixHANode`, `ZabbixHostInterfaceUseIP`,
  `ZabbixSnmpAuthenticationProtocol`, `ZabbixUserMacroConfiguration`, `UserName`, `IP`); a host's technical name is
  `HostName` on every record, request, node and value; and a member is named for what its type says rather than its wire
  name. `zabbix.HaNodes` is `HANodes`, `ZabbixClient.LogOutAsync` is `LogOffAsync`, and `Users.LoginAsync` and
  `LogoutAsync` are `LogOnAsync` and `LogOffAsync`. `ZabbixTlsConnectMode` moved to `Community.Zabbix.Abstractions`, the
  same type for the API's `tls_connect` and the wire's TLS mode.
- **Breaking: requests are in `Community.Zabbix.Requests`** ([ADR 0021](docs/adr/0021-namespaces.md)). Every generated
  request, the records nested in one, and every get's parameters, filter and search are in this namespace; what a server
  returns stays in `Community.Zabbix`. A call through a lambda or a target-typed `new()` compiles unchanged; code that
  names a request adds `using Community.Zabbix.Requests;`, and a PowerShell cast takes the full name.
- **Breaking: requests and gets take typed values.** A get's `Output` and `Select*` options are a
  `ZabbixOutput<TRecord>` of the record they return, and its `SortField` and `SortOrder` are one `Sort`, a list of
  `ZabbixSort<TRecord>`; a get's parameters leave out what would change its reply's shape (`countOutput`, `groupCount`,
  `groupBy`, `preservekeys`, a select's `count`), and `CountAsync` counts. An update interval is a `ZabbixInterval`,
  every length of time a `ZabbixDuration`, every port a `ZabbixPort`, an item key a `ZabbixItemKey`, and a trapper
  item's allowed hosts a list of `ZabbixPeer`, where each was text; a reply keyed by ids is keyed by `ulong`. The days
  and months a maintenance period or a report runs on are `ZabbixWeekdays?` and `ZabbixMonths?` flags, not `int?` bit
  masks; a scheduled report's dates are `ZabbixOptional<DateOnly>`, so `Null` clears them; an export's and an import's
  `Format` is a `ZabbixConfigurationFormat`. A filter field set to an empty list throws `ArgumentException`, a `Limit`
  below 1 throws `ArgumentOutOfRangeException`, and a `.get` switch the server treats as on whenever it is present is
  sent only when `true`. `ZabbixTagFilter.Tag`, a discovery check's `Type` and a replaced interface's `Type` are
  required.
- **Breaking: every call the API answers with a record built by hand answers a record**, where it answered a
  `JsonElement`: `Scripts.ExecuteAsync` a `ZabbixScriptExecuteResult` with a webhook's log, `Slas.GetSliAsync` a
  `ZabbixSliReport`, `Tokens.GenerateAsync` the `ZabbixGeneratedToken`s, `Configuration.ImportCompareAsync` a
  `ZabbixConfigurationComparison`, and `Users.CheckAuthenticationAsync` and `LogOnAsync` a `ZabbixAuthenticatedUser`. A
  call the API answers with `true` returns a `Task` (`Autoregistration.UpdateAsync`), and a singleton's update answers
  the names of the parameters it changed. A generated method whose request was optional takes one.
- **Breaking: a Zabbix version is a `System.Version` everywhere.** `ApiInfo.GetVersionAsync` returned the server's text
  and a proxy's `Version` was Zabbix's packed number; `ZabbixComponentVersion` is gone for `Version`.
- **Breaking: the version gate knows both edges.** A field carries the version it came in as well as the one that
  removed it, so a field newer than the server throws `ZabbixVersionException` before anything is sent, where an older
  server dropped it and widened the read; the get options 7.4 removed but ignores are gated too.
- **Breaking: the tree and the watcher.** `Watch` returns the abstract class `ZabbixWatcher` in place of the interface
  `IZabbixWatcher`, whose `SucceededPolls` and `FailedPolls` are `SucceededPollCount` and `FailedPollCount`, and
  `ZabbixWatchPlan.WhenFull` is `FullMode`. `GetLatestAsync`, `GetHistoryAsync` and `Watch` are virtual members of
  `ZabbixNode` and `ZabbixClient`. A host's items are `host.Items["system.uptime"]` in place of `Item(key)`, its name is
  `HostName`, a scope's hosts and groups are indexers, an item node's host is `Host`, and an object node that the API
  updates is a `ZabbixUpdatableObjectNode<T, TUpdate>` in place of `ZabbixDeletableObjectNode<T>`.
  `ZabbixObjectNode<T>.Id` is a `ulong?` beside a `Name`: a node reached by name has no id until a read returns the
  record. `GetLastValueAsync` throws `ZabbixNotFoundException` where it returned `null`, which `FindLastValueAsync`
  returns, and reads the newest history row when `item.get` has none. `AllHosts` reads hosts' items only, not
  templates'. Through `zabbix.HostGroups["Linux"].Hosts["web-01"]`, a host that is not in the group is not found and
  never changed or deleted, where any host of that name was.
- **Breaking: exceptions take their message first, and their data through factories.**
  `ZabbixNotFoundException(objectType, name)` and `(objectType, id)` are `ZabbixNotFoundException.ForName` and `ForId`;
  the wire's, the agents' and the proxies' data constructors are `ZabbixServerRefusedException.ForRequest`,
  `ZabbixTrapperRefusedException.ForResponse`, `ZabbixAgentRefusedException.ForKey`,
  `ZabbixItemNotSupportedException.ForKey`, `ZabbixSenderCanceledException.ForBatch`,
  `ZabbixSenderIncompleteException.ForBatch` and `ZabbixProxyRefusedException.ForRequest`; and the standard constructors
  take a nullable message and inner exception, as `System.Exception`'s do. `ZabbixVersionException` takes `(message,
  serverVersion, innerException)` and has public constructors with its data. An agent's reason is `Error` on
  `ZabbixAgentRefusedException` (was `Info`) and `ZabbixItemNotSupportedException` (was `Reason`). A `ZabbixClient`
  constructor refuses an endpoint its credential can't be sent to with `ArgumentException`, and
  `ZabbixListener.StartAsync` throws `InvalidOperationException` for options that don't validate, as every component's
  start does.
- **Breaking: overloads, not default arguments.** A public member takes no default argument but its `CancellationToken`:
  `GetHistoryAsync`, `UriFor`, the wire client's queue, alert and compression members, the item-key catalogue's
  factories (`ZabbixItemKeys.Cpu.Load()`, `Load(scope)`, `Load(scope, window)`, so a call that named a later argument
  passes the earlier ones) and the bundled items' constructors (`ZabbixSystemItems()` and `ZabbixSystemItems(time)`).
  Source that passes every argument compiles unchanged; a compiled caller rebuilds.
- **Breaking: records declare their properties.** A public record's constructor parameters are camelCase and it has no
  `Deconstruct` (`ZabbixValue`, `ZabbixAgentAnswer`, the wire's replies, the proxy's rows and pages); build one with its
  constructor or an object initializer. `ZabbixTokenRequestContext` is a `sealed class`. The module records
  `ZabbixApiInfo`, `ZabbixSessionLogEntry`, `ZabbixAgentHostStatus`, `ZabbixAgentHostItemStatus` and
  `ZabbixAgentHandlerBinding` are nominal too.
- **Breaking: an instant of Zabbix's is `Clock`, any other `Timestamp`, and a host is `HostName`.** `ZabbixValue.Time`
  and `ZabbixSample<T>.Time` are `Clock`, `ZabbixValue.Host` is `HostName`, `ZabbixSendProgress.At` and
  `ZabbixStoreEntry<T>.Stored` are `Timestamp`, and `ZabbixSessionCredential.Username` is `UserName`.
- **Breaking: the item-key catalogue.** Its choices are enums of their own in `Community.Zabbix` (`ZabbixCpuLoadScope`,
  `ZabbixAverageWindow` for the sample and load windows, `ZabbixFileTypes`, `ZabbixHostNameKind`, `ZabbixDnsRecordType`,
  `ZabbixTcpService`, `ZabbixUdpSocketState`, `ZabbixProcessState` and the other process enums), not nested in
  `ZabbixItemKeys`; two-letter acronyms are capitals (`Host.OSName`, `Cpu.IOWaitPercent`, `Agent.HostName`). A key's
  `Parse` and `Format` of a value are `ParseValue` and `FormatValue`, and `ZabbixItemKey.ToString(string?,
  IFormatProvider?)` is an explicit interface member, as `IPAddress` has it.
- **Breaking: the frontend's pages.** `UriFor` takes an `IZabbixFrontendPage`, which every record with a page and
  `ZabbixPageTarget` implement, with an overload that takes a `ZabbixPageView`; `ZabbixPageTarget`, `ZabbixPageKind` and
  `ZabbixPageContext` are in `Community.Zabbix.Api`'s assembly.
- **Breaking: the API client's telemetry follows the OpenTelemetry JSON-RPC conventions, v1.45.0** ([ADR
  0024](docs/adr/0024-health-reports-and-telemetry.md)). `rpc.response.status_code` is `rpc.status_code`; a method the
  catalogue doesn't know is `rpc.method` = `_OTHER`, its span is named `jsonrpc` and carries the caller's name as
  `rpc.method_original`; the span gains `jsonrpc.protocol.version` and `jsonrpc.request.id`. A server-wire request the
  protocol doesn't know is `_OTHER` the same way. A history page's row count, a proxy's page count and its server's
  address are on spans only, not on the duration histograms. `ZabbixTelemetryNames` is in `Community.Zabbix`, not
  `.Diagnostics`, and `AddZabbixRedaction` is `SetZabbixRedactors` on the application's own redaction builder,
  `services.AddRedaction(r => r.SetZabbixRedactors())`. The telemetry guide lists every old name beside its new one.
- **The API client's other edges.** An application's `ConfigureHttpClientDefaults(b =>
  b.AddStandardResilienceHandler())` no longer wraps the client's pipeline, so a write is never sent again outside its
  gate; a non-2xx reply that isn't the call's envelope keeps its HTTP status; a credential handed to the client stays
  the caller's; the SDK's named `HttpClient` is `Community.Zabbix`; a refused login is the credential's own failure,
  logged and counted once; a `ZabbixSessionCredential` shared by clients of two servers keeps a session for each; the
  server's words reach the logs only as classified detail; `ZabbixClientOptions.MaxResponseContentBytes` validates up to
  `int.MaxValue`; and a misspelt method in `Timeouts` fails validation. **Breaking:** `IZabbixTransport` is registered
  only under a client's name; resolve `ZabbixClient`.
- **Breaking: the wire client** ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). The builder's
  `AddServer` is `WithServer`, the one server or HA cluster, which a later call replaces, and its `WithPsk`,
  `WithCertificate`, `WithTimeout` and `WithCompression` are the shared connection verbs. `ZabbixWireOptions` is
  `ZabbixWireClientOptions`, with `Token` in place of `SessionId`, and `ZabbixTlsMode` is `ZabbixTlsConnectMode`
  (`PreSharedKey` is `Psk`). A server's replies are records: `GetStatusAsync` answers a `ZabbixServerStatus`,
  `GetStatsAsync` is `GetStatisticsAsync` and answers a `ZabbixServerStatistics`, `TestItemAsync` takes a
  `ZabbixItemTestRequest` and answers a `ZabbixItemTestResult`, `TestReportAsync` takes a `ZabbixReportTestRequest`, and
  `SendAlertAsync` answers a `ZabbixAlertSendResult` with the webhook's log; `RequestAsync` is `SendRequestAsync`, and
  `ZabbixWireJson.Options` reads and writes the wire's records. `IZabbixWireClientFactory.Create` and `TryCreate` are
  `CreateClient` and `TryCreateClient`, and `ZabbixEndPoint.Parse` throws `FormatException`. A client with a `Token`
  refuses to send it over an unencrypted link to a host that isn't loopback unless `AllowUnencryptedCredentials()` is
  set. `AddZabbixWireClient` and `AddZabbixListener` call `AddLogging()` and `AddMetrics()`, so they count on the
  container's meters, and `Community.Zabbix.Wire` references `Microsoft.Extensions.Logging` and
  `Microsoft.Extensions.Diagnostics`.
- **Breaking: the types a caller names are in `Community.Zabbix`** ([ADR 0021](docs/adr/0021-namespaces.md)). The
  `Hosting`, `Storage`, `Protocol`, `Listening`, `Connector` and `Diagnostics` namespaces no longer hold a public type:
  the stores, the send loop's context, progress and outcome, `DrainAsync`, the health check, the listener and its
  request and conversation, the trapper, the connector's options and records, and `ZabbixTelemetryNames` moved to
  `Community.Zabbix`, and so did the proxy's configuration, data page, rows, tasks, statistics and refusal;
  `Community.Zabbix.Proxy` keeps the uplink and the protocol's own requests and responses. The EF Core store's builder
  extensions are in `Community.Zabbix` too. One `using Community.Zabbix;` reaches every `CreateBuilder`, handler and
  store, and a PowerShell cast takes the new full name.
- **Breaking: agents.** `AddHealthCheck` on the builders is gone for the health checks builder's `AddZabbixPushAgent`,
  `AddZabbixActiveAgent`, `AddZabbixPassiveAgent`, `AddZabbixActiveProxy` and `AddZabbixPassiveProxy`, and
  `ZabbixAgentHealthCheck` is `ZabbixComponentHealthCheck`. `ZabbixAgentStatus` is `ZabbixComponentStatus`, whose
  counters are `DeliveredCount`, `RejectedCount` and `AbandonedCount`, as a trapper's are `ReceivedCount` and
  `FailedCount`. On the options, `Hostname` is `HostName`, `Overflow` is `FullMode` (the channel's own
  `BoundedChannelFullMode`), `BundledItems` is `IncludeBundledItems`, and `ZabbixSendOptions`' retry delays are gone for
  `Resilience.Upload`. `ZabbixItemDelay` is `ZabbixInterval`, with `GetNextCheck` as an extension, and
  `ZabbixItemAssignment.Mtime` is `ModifiedTime`. `ZabbixSendLoopOptions` is `ZabbixSendLoopContext` and
  `ZabbixDelivery` is `ZabbixSendOutcome`. A store takes `(policy, loggers, time, meters)`, its name in
  `ZabbixStorePolicy<T>.Name`, in place of `ZabbixStoreServices`; `ExpiryOf` and `RefusalOf` are `GetExpiryReason` and
  `GetRefusalReason`, a durable store counts what the server took with `OnAcknowledged`, and `DisposeStoreAsync` is the
  protected `DisposeAsyncCore`. `ZabbixPluginOptions.Load` is `Assemblies`, and its `Settings` are gone for
  `AddPlugins(options, configuration)`.
- **Breaking: meters** ([ADR 0015](docs/adr/0015-dotnet-measures-as-items.md)). `AddMeter` adds Microsoft's metrics
  rule: a name matches as a prefix, ignoring case, with at most one `*`, where it matched one name exactly, and a rule
  that names no listener (`Metrics:EnabledMetrics`) reaches the agents too. An instrument's key parameters follow its
  tags in one fixed order (the order `Meters.Instruments` declares, Microsoft's documented order, or the names sorted),
  a missing tag empty, where they followed the sorted names of the tags each measurement carried. A push agent sends a
  histogram, which it left out (event 3010 is retired). An instrument makes at most 100 series, and one whose keys
  another meter's instrument already makes is left out (events 3012, 3014).
- **Breaking: a start doesn't wait for the Zabbix server** ([ADR 0020](docs/adr/0020-start-without-the-server.md)). An
  active agent's and an active proxy's `StartAsync` return once their loops run; the first `active checks` or `proxy
  config` is the loop's first turn, retried on the `Config` pipeline. Code that needs the first item list or
  configuration right after the start sets `WaitForServerAtStart`. An active proxy's trapper, when it has one, opens
  with its start, and answers "failed" until a configuration is admitted.
- **Breaking: where a component listens** ([ADR 0019](docs/adr/0019-listening.md)). `UseSocketTransport(endPoint)` is
  `Listen(endPoint)` and `UseSocketTransport(port)` is `ListenAnyIP(port)`, which listens on IPv6 too. A push agent's
  `AddTrapper` is `WithTrapper(t => t.ListenAnyIP(port))` (`WithTrapper(port)` and `WithTrapper(section)` stay as
  shorthands). A proxy's `AddTrapper(port, configure)` is gone for the `Listen` verbs on its builder, and an active
  proxy opens no trapper unless a `Listen` verb or `"UseTrapper": true` asks for one (`ZabbixProxyOptions.UseTrapper`);
  a passive proxy always opens its own. `ZabbixListener.LocalEndPoint` is `LocalEndPoints`,
  `ZabbixListenerOptions.ToEndPoint()` is `GetEndPoints()`, and `PreSharedKeys` is `AllowedPsks`. The listener builder's
  `OnRequest(conversation)` is `OnConnection`, `AllowPeer` and `AllowPsk` are on `ZabbixPeersBuilderExtensions`, and
  `ParseAllowedPeers()` returns `ZabbixPeer`s. The listener's and the trapper source's lifecycle phases are the
  `IHostedLifecycleService` interface's, implemented explicitly.
- **Breaking: proxies.** An active proxy's `AddServer` is `WithServer`, and its and the passive proxy's `WithPsk` are
  the shared connection verbs. `OnConfig` is `OnConfiguration`, answered with a `ZabbixProxyConfigurationVerdict`;
  `OnStats` is `OnStatistics`, given a `ZabbixProxyStatisticsRequest` and answering a `ZabbixServerStatistics`, on the
  active proxy too; `OnTask`'s handler answers a `ZabbixProxyTaskResult?`, and `null` uploads nothing.
  `ZabbixProxyConfig` is `ZabbixProxyConfiguration` (`ConfigRevision` is `ConfigurationRevision`), its rows
  `ZabbixProxyConfigurationHost` and `ZabbixProxyConfigurationItem`; a proxy's `Config` is `Configuration`,
  `ConfigInterval` is `ConfigurationInterval`, an active proxy's `Uplink` and `Trapper` are `Session` and `Listener`,
  and `ZabbixProxyUplink.GetConfigAsync` is `GetConfigurationAsync`. `ZabbixProxyUplink` takes `(exchange, proxyName,
  options, loggers, time, meters)`, its session and version in a `ZabbixProxyUplinkOptions`, and `UploadAsync(page,
  backlog, proxyDelay)` a `ZabbixProxyBacklog` and a `TimeSpan`. The records take the API's enums (`ZabbixHostStatus`,
  `ZabbixItemStatus`, `ZabbixItemType`, `ZabbixItemValueType`) in place of their own, and their fixed vocabularies are
  enums of their own (`ZabbixProxyStatisticsType`, `ZabbixProxyTaskResultStatus`,
  `ZabbixProxyAutoregistrationConnection`, `ZabbixItemState`); an address is an `IPAddress`, a time a `DateTimeOffset`,
  a TLS mode a `ZabbixTlsConnectMode`, and names are spelled out (`NetworkDiscoveryRuleId`, `HostName`, `UserName`); a
  configuration row's `Mode` key, not `ZabbixProxyOptions.Mode`, chooses an active or a passive proxy.
- **Breaking: the connector.** `MapZabbixConnector` moved from `ZabbixConnectorFeed` to
  `ZabbixConnectorEndpointRouteBuilderExtensions` and returns a sealed `ZabbixConnectorEndpointConventionBuilder`; it
  needs `AddZabbixConnector`. A record's value is the text `history.get` answers, and `ZabbixConnectorHost.Host` is
  `HostName`.
- **Proxies keep more of the protocol.** A proxy session's history ids rise through the session, so the server no longer
  drops a data provider's rows; a proxy's `Store` takes a value for any enabled item of a monitored host, so the values
  of checks the proxy runs itself reach the server; an active proxy's `proxy config` gets 600 seconds once connected;
  `trapper_hosts` names are looked up again at each pull; an unknown agent is offered to autoregistration; and a
  throwing `OnConfiguration` handler answers "failed" and keeps the held configuration.
- **Agents answer as Zabbix's agent does.** A passive agent answers a key without a value as `{"value":null}`, where it
  wrote `{}`, which a server reads as a network error that deactivates the host's agent interface. `web.page.get` and
  `web.page.regexp` read at most 16 MiB of body and answer not supported past it. A push agent whose start fails partway
  releases what it built. A bundled key a system can't answer says which systems answer it.
- **Logs and events.** A failure handed back to the caller is Debug, a refusal Warning, a failure retried on the next
  turn Warning, and one that loses work or stops a component Error. A peer's words reach the logs only as classified
  `PeerText`. **Breaking:** a proxy task result the store drops is event 7019 (was 7021), and the statistics provider's
  failure 7033 (was 7019).
- **Breaking: the modules' commands are told which objects as `Get-` is** ([ADR
  0023](docs/adr/0023-powershell-round-2.md)). Every generated `Set-` and `Remove-`, and the hand-written commands that
  act on objects (`Enable-` and `Disable-ZbxHost`, `Copy-ZbxHost`, `Copy-ZbxTemplate`, `Clear-ZbxHistory`,
  `Invoke-ZbxCheckNow`, `Invoke-ZbxHostGroupPropagation`, `Invoke-ZbxTemplateGroupPropagation`,
  `Invoke-ZbxUserProvision`, `Reset-ZbxUserTotp`, `Unblock-ZbxUser`, `Sync-ZbxProxyConfig`, `Set-ZbxHttpTest`,
  `Remove-ZbxHttpTest`), take `-Name` at position 0 (exact names), `-Id` (ids only), or the pipeline, where they took
  `-InputObject`: `Remove-ZbxHost -InputObject 'web-02'` is `Remove-ZbxHost -Name 'web-02'`, and `Remove-ZbxHost 10084`
  is refused at binding, pointing at `-Id`. A `Set-` renames with `-NewName`, where the name field was `-Name` at
  position 1. A pipeline beside `-Name` or `-Id` is `ZabbixTargetConflict`, no objects is `ZabbixTargetMissing`, and a
  piped object that names nothing is `InputObjectNotBound`; `-Name` on every `Get-` refuses a number.
  `Confirm-ZbxProblem` takes `-Id`. The six commands that relate hosts to something else name them `-Member` or `-Host`,
  and no longer read a tag's name or value off any piped record. `Set-` and `Remove-` send one call, else one per
  object, and every command that confirms takes `-Force`.
- **Breaking: the modules' parameters.** A field the server requires is a mandatory parameter of every generated `New-`,
  with `-AdditionalProperty` a parameter set of its own. An id of an object a name identifies takes the object as a
  name, an id or the object and is named for it, the id's name kept as an alias (`-Proxy`, `-ProxyGroup`, `-Role`,
  `-Dashboard`, `-UserDirectory`, `-Mfa` and the rest); a `New-`'s owner is `-Host` or `-Template` in place of `-HostId`
  (and `Set-ZbxHostInterface -Host`); an item's interface is `-Interface`, with `-InterfaceId` its alias; a dashboard's,
  a map's and a report's owner is `-Owner`. A parameter in one of Zabbix's grammars is the SDK's type for it (`-Delay`
  `ZabbixInterval`, `-History` and `-Trends` `ZabbixDuration`, `-Port` `ZabbixPort`, `-Key` `ZabbixItemKey`,
  `-TrapperHosts` `ZabbixPeer[]`), bound from the text as the script wrote it; `-Tls` is a `ZabbixTlsConnectMode`. The
  days and months parameters take names or the number. `-SPPrivateKey` takes a `SecureString`. `-SortOrder` takes
  `ListSortDirection` in place of `ZabbixSortOrder`. `New-ZbxNetworkDiscoveryCheck` writes a hashtable that `-Check`
  takes, its `-Key` and `-SnmpOid` are one `-CheckKey`, its `-Snmp…` parameters are `-Snmpv3…`, and the SNMP
  community and the SNMPv3 passphrases are `New-` and `Set-ZbxNetworkDiscoveryRule`'s `SecureString` parameters, not
  the check's: `-SnmpCommunity` goes to the rule's SNMPv1 and SNMPv2c checks, the passphrases to its SNMPv3 checks.
- **Breaking: the modules' commands that were renamed.** `Watch-ZbxItem` is `Start-ZbxWatch`, which writes a
  `ZabbixWatchJob`, a `Job2` that `Get-Job`, `Receive-Job`, `Stop-Job` and `Remove-Job` act on, with `-Host` and
  `-HostGroup` in place of `-HostName` and `-Group`. `Get-ZbxHaNode` is spelled `Get-ZbxHANode`. In the agent module,
  `Clear-ZbxAgentHost` is `Unpublish-ZbxAgentHost` (which also takes `Publish-ZbxAgentHost -RemoveStale`'s place as
  `-Stale`), `Export-ZbxAgentTemplate` is `Export-ZbxAgentHost`, `Get-ZbxActiveAgentStatus` and
  `Get-ZbxPassiveAgentStatus` are `Get-ZbxActiveAgent` and `Get-ZbxPassiveAgent`, and the handler's `-Key` is
  `-KeyName`. In the proxy module, `Get-ZbxActiveProxyStatus` and `Get-ZbxPassiveProxyStatus` are `Get-ZbxActiveProxy`
  and `Get-ZbxPassiveProxy`, `Send-ZbxPassiveProxyHistory` is `Write-ZbxPassiveProxyHistory`, `New-ZbxHistoryValue` and
  `New-ZbxHistoryDataEntry` are one `New-ZbxProxyHistoryItem`, and `New-ZbxProxyData -Session` is `-SessionToken`. The
  old names have no alias.
- **Breaking: agent and proxy sessions.** The commands that act on a session take `-Session`, typed as the session and
  bound from the object `Get-` or `-PassThru` writes or a running session's name, where they took `-Name`; a stopped or
  unknown session fails the binding. `Start-ZbxPassiveAgent -AllowedPeer` is mandatory, and `-Address` takes several
  `IPAddress`es. The PowerShell active proxy session hosts the SDK's `ZabbixActiveProxy` (`Configuration`, `Status` and
  `IsHeld` in place of `ConfigurationRevision`, `LastPulledAt` and `Fault`). An agent session's `Kind` is
  `ZabbixAgentKind`, and `ZabbixAgentHostItemStatus.Key` is a `ZabbixItemKey`.
- **Breaking: the modules' types.** Generated command classes are
  `Community.Zabbix.PowerShell.Commands.<Verb>Zbx<Noun>Command`, and error ids change with them. `ZabbixContext`,
  `ZabbixConnection` and the session objects have no public `Dispose()`; their commands close them. The cmdlet base
  classes' constructors and members are `private protected`. The module's `ZabbixConfigurationFormat` is replaced by the
  model's `Community.Zabbix.ZabbixConfigurationFormat`. A `ZabbixReferenceAmbiguous` error carries a
  `ZabbixParameterException`, and a `ZabbixVersionException`'s error category is `NotImplemented`.
- **The modules read and change only what they were given.** A piped record that selects nothing is
  `InputObjectNotBound` and reads nothing, where it read every object; `-First` counts what the command writes across
  every query; each piped record's bound parameters are its own. `Export-ZbxConfiguration` exports only a piped record's
  own object and writes one document. A name is matched exactly, as Zabbix stores it, and names, completion and
  read-backs go through the typed clients, so the version gate refuses a method the server lacks. A CSV row's yes-or-no
  columns bind (`True`, `False`, `1`, `0`), and a `[datetime]` without a kind is local time everywhere.
- **The modules keep secrets and values.** The configuration commands find every secret an export holds (every field the
  API description marks as one, read from the parsed JSON, XML or YAML) and refuse to write a document whose secrets
  they cannot find (`ZabbixConfigurationUnredactable`) unless `-Unredacted` is given; **Breaking:** `Export-` and
  `Compare-ZbxConfiguration` no longer ask whether to include plaintext secrets. A value given no clock takes its
  instant to the 100 ns tick, so values of one item in one second no longer collide. `Send-ZbxData` reports the frames
  taken before a later one failed. `Get-ZbxQueue`, `Get-ZbxServerStatus` and the `Test-Zbx*` wire commands send the
  trapper's token only over TLS unless `Connect-ZbxServer -AllowUnencryptedCredential` was given.
- **`ConfirmImpact` follows the change.** `Remove-ZbxTag`, `Remove-ZbxHostGroupMember`, `Remove-ZbxHostTemplate` and
  `Import-ZbxConfiguration` are Medium, so they no longer ask at the default `$ConfirmPreference`; High stays where a
  change deletes objects or data. `Publish-ZbxAgentHost` never deletes, and `Copy-ZbxHost` and `Copy-ZbxTemplate` copy
  one source per `-NewName`. The help leaves out the parameters a command hides, and its examples pass dates and lengths
  as the parameters take them.
- **The proxy module loads the agent library** (`Community.Zabbix.Agent.dll`) when it is imported, so a data provider
  can call `[Community.Zabbix.ZabbixIntervalExtensions]::GetNextCheck` without `Add-Type`.
- **The packages accept older dependencies; the modules still carry the current ones.** Each dependency's lowest version
  is now the lowest release that restores with no known advisory, builds and passes both suites
  (`docs/design/decisions.md`, "Dependency floors move for a reason"), so an application can resolve older releases than
  1.0.0-alpha.1 asked for. The runtime's Microsoft.Extensions packages and `Microsoft.Extensions.Diagnostics.HealthChecks`
  go from 10.0.12 to 10.0.0, dotnet/extensions' (`Microsoft.Extensions.Compliance.*`,
  `Microsoft.Extensions.Http.Resilience`, `Microsoft.Extensions.Telemetry.*`) from 10.10.0 to 10.0.0,
  `Microsoft.EntityFrameworkCore.Relational` from 10.0.12 to 10.0.0, `BouncyCastle.Cryptography` from 2.7.0 to 2.3.1 and
  `Microsoft.Diagnostics.Tracing.TraceEvent` from 4.0.2 to 4.0.0, in `Community.Zabbix.Abstractions`, `.Wire`, `.Sdk`,
  `.Agent`, `.Agent.DotNet` and `.Agent.Storage.EntityFrameworkCore`; `Polly.Core` and `Polly.Extensions` stay at 8.4.2.
  The modules still ship the current release of every package in their folders (Microsoft.Extensions 10.0.12,
  dotnet/extensions 10.10.0, BouncyCastle 2.7.0, OpenTelemetry 1.19.1, `System.Threading.RateLimiting` 10.0.12), from a
  `Directory.Packages.props` of their own, and are built against PowerShell 7.6.8 (from 7.6.9).
- **For contributors.** Every asynchronous member takes an optional cancellation token last, so the libraries suppress
  RS0026 and RS0027 with that reason, and conformance tests hold the rest of what the two rules held: no other parameter
  of an overload is optional unless it's on the longest one, a public constructor takes no default argument, a public
  parameter is camelCase, and no builder declares a connection verb of its own. Platform attributes are checked (CA1416,
  CA1418 and CA1422 are errors). Tests are marked `Scope=Repository`, `Category=Slow` and `Category=Process`, and
  `-p:ZabbixInnerLoop=true` leaves out the slow ones and those that start a process; each suite's floor is the number it
  executes on each system. A documentation test checks every SDK name a guide puts in backticks against the public API,
  and the decisions register and ADR 0004 record the 41 `InternalsVisibleTo` pairs.
- **A read that a downstream command stops gives its connection back before the command returns.** When
  `Select-Object -First` ends a `Get-` early, the command now waits for its read to return the connection (at most
  five seconds), so a `Disconnect-ZbxServer` right after logs out as it says. Before, the connection could still be
  held by the stopped read, and the disconnect closed it without logging out.
- **`zabbix.listener.rejected_connections` carries the refused connection's local endpoint.** Beside
  `zabbix.listener.rejection`, each refusal is tagged `network.transport`, `network.type`, `server.address` and
  `server.port`, as Kestrel's `kestrel.rejected_connections` is, so a listener on several endpoints shows which one refuses.
  A query grouped by every tag gets a series per endpoint.
- **Known limitations drop the additions they listed for after 1.0**, which are now built: the key rule verbs, the
  constructors without a transport, the hosted samples, the watch name's completion and the refusals' endpoint tags.
- **Known limitations no longer list the modules' load context as after 1.0.** ADR 0028 decides what can load apart: only
  what the module's own code references. The SDK's types, which scripts name and the commands take, and everything the
  SDK's assemblies reference (Microsoft.Extensions, Polly, BouncyCastle) stay in the default load context, where a script's
  type names resolve. The measured conflicts on them stand on PowerShell 7.6 and are listed with what to do; on 7.7 the
  nine Microsoft.Extensions abstractions that .NET 11 ships are the runtime's own and don't conflict.
- **Troubleshooting has a section for the PowerShell modules**: the `FileLoadException` at `Import-Module` when another
  module loaded an older copy first, the import's refusal of an older release under the same assembly version, and another
  module's "Assembly with same name is already loaded".
- **Known limitations no longer list a JSON-RPC batch:** the API client sends one ([ADR 0027](docs/adr/0027-json-rpc-batch.md)).
- **Building the repository takes the .NET 11 SDK.** `global.json` pins 11.0.101, the analyzer catalogue moves to 11.0 with
  it, and the tests' `net10.0` builds also need the .NET 10 runtimes. Both suites run on `net10.0` and `net11.0`, the module
  suite hosting PowerShell 7.6.8 on one and 7.7.0 on the other; every CI job installs both runtimes, the Native AOT smoke
  publishes for each target, the live suites run the C# classes on both, and `tests/lab/linux.sh` takes the 11.0.101 SDK
  image. The modules, the samples and the help task stay on `net10.0`: PowerShell 7.6 runs on .NET 10, and 7.7 loads the same
  build.
- **The modules carry the current release of each dependency built for .NET 10**: Microsoft.Extensions and
  System.Threading.RateLimiting 10.0.16, dotnet/extensions 11.1.0 (whose .NET 10 build asks for 10.0.16), Polly 8.9.1,
  OpenTelemetry 1.20.0 and the ASP.NET Core runtime packs 10.0.16. OpenTelemetry 1.21.0 isn't taken: its .NET 10 build
  needs .NET 11's System.Diagnostics.DiagnosticSource, which PowerShell 7.6 can't load beside its own.
- **`Start-ZbxActiveAgent` and `Start-ZbxActiveProxy` end at `-Timeout` with their OperationTimeout error, whatever
  ended the wait.** When the last exchange's own deadline fell at the same moment as `-Timeout`, as it does with
  `-Timeout 10` and the connection's 10-second deadline, the retry pipeline returned that exchange's `TimeoutException`
  and the command wrote it as a non-terminating `Zabbix.Timeout` error. Either one is the start timeout the help describes.
- **`Unpublish-ZbxAgentHost` deletes only the items the session created.** `Initialize-` and `Publish-ZbxAgentHost` reuse
  an item the host already has for a key, its own or a linked template's, and no longer count it as the session's, so
  `Unpublish-ZbxAgentHost`, with or without `-Stale`, leaves it alone. It deleted an item of the host's own that had one
  of the session's keys, and on a host linked to a template with the agent's built-in keys, such as *Linux by Zabbix agent
  active*, it failed: the server refuses with "cannot delete inherited item". A second `Initialize-ZbxAgentHost` of the
  same session keeps owning what the first created, so `Unpublish-ZbxAgentHost` still deletes the host it created.
- **A proxy runs the server's tasks apart from the exchange that brought them**, as upstream's task manager does: one at a
  time, in the order they came, under the proxy's stopping token, each result uploaded with a later page or `proxy tasks`
  pull. A remote command that runs for minutes no longer holds an active proxy's uploads for as long, and a passive
  proxy's no longer outlasts the server connection's deadline and loses its result. A stopping proxy cancels the task
  running and drops those queued.
- **Task results go up while the server holds history.** A proxy whose server answered `upload: disabled` sends its task
  results with the probe it asks with, as Zabbix's data sender does, so a remote command's result no longer waits for the
  server's history cache to drain.
- **Breaking: an agent's default host name is the machine's whole host name**, as Zabbix's agent registers
  (`system.hostname`): `ZabbixActiveAgentOptions.HostName`, `ZabbixPassiveAgentOptions.HostName` and the agent module's
  `-HostName` default to `web01.example.com` on Linux and macOS, not `Environment.MachineName`'s `web01`. On Windows it
  stays the NetBIOS name. A host registered under the short name needs `HostName` set to it.
- **Breaking: the agent file source computes the host name of a file without `Hostname`, as Zabbix's agents do.** Both rows'
  `HostName` is what `HostnameItem` gives, `system.hostname` by default, answered as the bundled item answers it when the
  configuration loads and cut at 128 characters: the machine's host name, where it was the rows' name. A `HostnameItem` other than
  `system.hostname` is refused, naming the line, since only an agent's own items could answer it: set `Hostname`.
- **Breaking: `ZabbixTrapper.ValuesInstrument` and `ZabbixTrapper.OutcomeTag` are removed.** The names are
  `ZabbixTelemetryNames.Instruments.ListenerTrapperValues` and `ZabbixTelemetryNames.Tags.ListenerTrapperOutcome`, and a test holds
  that no public constant outside `ZabbixTelemetryNames` holds a `zabbix.` name.
- **The ProxyHost sample sends what its listener took through the send loop**, `DrainAsync`: a batch the server didn't answer is
  sent again, and a value it refused is counted without losing the rest, where the sample's own loop lost a batch on a failure.
- **The configuration guide names `ConfigureAll` and `PostConfigureAll`** for setting an option of every component of one kind.
- **Known limitations record** the .NET 11 build's pooled buffer for a compressed frame (measured: none allocated after the first
  frame of a size, a buffer as long as the payload kept by the pool), a wire client's token as text, the standalone builders'
  `Object` members, `AddPlugins` taking its options as an instance or a section, and why the builders' capabilities have
  internal members.
- **The targets follow .NET's support.** The packages build for every .NET release in support on the day a release ships:
  .NET 12 adds `net12.0` beside `net10.0` and `net11.0` instead of replacing `net10.0`, and a target leaves in the first
  release after its .NET's end of support (November 14, 2028 for both), a minor version, since no supported application
  loses its build. The modules, the help task and the samples build for the runtime of the oldest PowerShell in support
  (`ZabbixModuleTargetFramework`, PowerShell 7.6's .NET 10). `tools/Test-ZbxReleaseVersion.ps1` holds each target's end of
  support and the PowerShell built on it, and refuses a tagged release (`-ReleaseDate`, today by default) that builds for
  another set or whose manifests ask for another PowerShell ([ADR 0029](docs/adr/0029-target-frameworks.md), amendment).
- **The EF Core store's tests run on EF Core 11 on `net11.0`.** EF Core 11 ships `net11.0` only, so an application on
  .NET 11 that takes it anywhere binds the store's `net11.0` build to it: `Zabbix.Tests` takes EF Core's SQLite provider
  11.0.1 and Npgsql's 11.0.0 on that target, and the store's SQLite and PostgreSQL tests pass there and on EF Core 10 on
  `net10.0`. The store's floor stays EF Core 10.0.0.
- **A batch's deadline is the sum of its calls' deadlines.** Zabbix runs a batch's calls one after another, so each call
  brings the deadline `WithTimeout(method, …)` gives its method, or the configured attempt and total timeouts, and a batch
  whose every method has one carries the sum as `ZabbixHttp.Deadline`. It was the longest of them, so a batch of reads could
  time out, and be sent again whole, where each read alone answered in time ([ADR 0027](docs/adr/0027-json-rpc-batch.md),
  amendment).
- **A batch whose version read fails isn't sent.** When its calls wait on the server's version and reading it fails,
  every call fails with that exception and `SendAsync` throws it. `SendAsync` returned normally before, and sent the calls
  that didn't wait to the server that had just not answered.
- **Known limitations say what the batch, maintenance periods and the tree leave out:** a call made on another client inside
  `ZabbixBatch.Add` is sent on its own at once, and nothing warns at compile time; a maintenance period has no factories;
  a typed trends read on the tree needs a sample type of its own.
- **Breaking:** `Disconnect-ZbxServer`'s positional argument is `-Connection`, the object or its name. A name no
  connection has, given that way, is a binding error, as it is for every command's `-Connection`; `-Name` keeps the
  non-terminating `ZabbixConnectionNotFound`. Before, `Disconnect-ZbxServer $zbx` bound the object's text as a name and
  failed.
- **Breaking:** `Invoke-ZbxApi -Method` is a `ZabbixApiMethod`, checked when it binds: a malformed method is one
  `ParameterArgumentTransformationError` before anything runs or is sent, not a `ZabbixApiMethodInvalid` error per piped
  body. `Get-Command` reports the type.
- **A report's `-ActiveSince` and `-ActiveTill` read text in the invariant culture.** The `DateOnly` parameters of
  `New-ZbxReport` and `Set-ZbxReport` were read with the session's culture, so `'03/04/2026'` was the fourth of March
  under en-US and the third of April under de-DE, where a maintenance's `-ActiveSince` read it as March under both. A
  date and time (`Get-Date`) binds as its own day.
- **The import refuses an older copy of a shipped assembly at a lower assembly version too.** Another module's copy of
  an assembly `Community.Zabbix` ships, loaded first at a lower assembly version, can be neither used nor loaded beside;
  `Import-Module Community.Zabbix` names both versions and what to do, where the first command that reached the assembly
  failed in the runtime's words. An assembly the module's own exported types use still fails in the runtime's words,
  in PowerShell's scan of the module, before the module's code runs.
- **A release pins `Community.Zabbix` by its GUID as well as its version.** A release build writes
  `@{ ModuleName = 'Community.Zabbix'; GUID = '…'; RequiredVersion = '…' }` into each sibling's manifest, so the
  dependency is that module and no other of the name.
- **A proxy's stop waits for a task handler no longer than the stop's token allows.** The stop cancels a running
  `OnTask` handler and drops the queued tasks; a handler that didn't return once cancelled held the host's stop, and the
  active proxy's drain after it, without end. Now the stop goes on when its token fires, and the handler is left to finish.

### Removed

- **`IZabbixNode`, `IZabbixReadable` and `IZabbixWatchable`.** No public member took them; code that took any node takes
  a `ZabbixNode`.
- **`ZabbixHistoryClient` and `ZabbixTrendClient`'s `FindAsync(id)` and id indexer.** History and trend rows share their
  item's id; read them with `GetAsync`.
- **`ZabbixItemType.Snmpv1`, `Snmpv2c`, `Snmpv3` and `Aggregate`.** No supported version takes or returns them.
- **`AddMeter(meterName, interval)`.** Every meter is read every `Meters.Interval`, which `ConfigureMeters` and a
  `Meters` section set.
- **`ZabbixPoll`**, a polling helper (an agent's `AddPoll` polls), **`ZabbixStoreServices`**, which a store's
  constructor arguments replace, and **`ZabbixAllowedPeers`**, which `ZabbixPeer` replaces.
- **`ZabbixWireException`** as a public type (catch the wire's specific exceptions), and **`ZabbixWireClient.Options`**:
  a client keeps its own copy of the options it's built with.
- **The proxy's own vocabularies**, `ZabbixProxyHostStatus`, `ZabbixProxyItemStatus`, `ZabbixProxyItemType`,
  `ZabbixProxyRole` and `ZabbixConnectorValueType`, replaced by the API's enums, a configuration row's `Mode` and the
  connector's text value; and `ZabbixProxyResponseTasks`, replaced by `ZabbixProxyResponse.Tasks`.
- **In the modules:** `Get-ZbxWatch`, `Receive-ZbxWatch` and `Stop-ZbxWatch`, replaced by `Get-Job`, `Receive-Job` and
  `Stop-Job` on the watch job, and `Start-ZbxWatch -PassThru`; `Register-ZbxActiveAgentHandler` and
  `Register-ZbxPassiveAgentHandler`, replaced by `Register-ZbxAgentHandler`, which takes an agent of either kind, with
  their base class `ZabbixRegisterAgentHandlerCommand`; and the protected `ZabbixServerCmdlet.ListAsync` and
  `ZabbixCmdlet.WriteAll` members.

### Fixed

- **The wire client.** A sender redirected to a proxy of a proxy group no longer sends the server's own requests
  (`status.get`, `queue.get`, `item.test`, `alert.send`), which carry the session token, to that proxy: they stay on the
  configured nodes. A passive check of `system.run` is never retried once the agent may have received it, so a timeout
  doesn't run the command twice. A check given `CheckTimeout` after a slow connect still has its whole timeout. A failed
  TLS handshake releases its native context at once. A stale redirect no longer moves the node list, as upstream.
- **Agents.** A service check (`net.tcp.service`, `net.udp.service`, `net.tcp.port`, `net.dns`) that gets no answer
  within the check's timeout answers 0, as Zabbix's agent does, instead of not supported: a handler's token now fires a
  moment before the check's deadline. An active agent numbers its values in the order they reach its buffer, so the
  server no longer drops values of a busy agent as already seen. A scheduling interval whose next check is more than about
  49 days away (`md31`) no longer stops the check loop. Disposing a persistent store commits every record written before
  it, not the first 2048. `system.hostname` and `system.hostname[host]` answer the whole host name on Linux and macOS,
  not the part before the first dot. `zabbix.stats[…,queue]` answers the queue's count beside `response`, as Zabbix's agent
  passes the server's reply on.
- **Proxies.** An idle active proxy sends a page every data interval, empty when it holds nothing, so the server's tasks
  (remote commands) reach it. Two values of one item in one trapped frame with no clock (or no `ns`) get distinct
  timestamps, so the server keeps both. A passive proxy's `proxy config` conversation takes up to 600 seconds, as the
  active proxy's does, instead of the listener's 30. A proxy answers `zabbix.stats` for the queue with the count beside
  `response`, as the server's trapper does. A passive proxy's `proxy tasks` pull no longer takes the task results of a
  refused page that is being taken apart, whose acknowledgement settled them before they were sent.
- **An SNMP community is kept like a secret.** No view shows an interface's or a discovery check's community, a
  record's, filter's or search's text form prints it as `***` (`ZabbixItemTestSnmpDetails` too), and a configuration
  export redacts it unless `-Unredacted`. A secret whose value is only a user macro (`{$SNMP_COMMUNITY}`) is no longer
  redacted: the macro's name discloses nothing, and an import needs it.
- **The API client.** An event or problem enumeration capped at a multiple of 5,000 no longer ends with a page of
  `limit: 0`, which the server refuses. Logging off a session the server already ended no longer logs in again only to log
  out, and forgets the dead session. The raw `SendAsync` text form takes JSON that holds U+FFFD. The "no value" message
  names the item's key without its parameters, which may hold a secret. A `float` item value is written as the float
  (`0.1`), not its `double` widening. An interface built from an IPv6 address drops its scope id, which Zabbix refuses. A
  watcher refuses an interval longer than a timer takes (about 49 days) instead of stopping at its first tick.
- **The modules.** A `Get-Zbx*` given piped ids or names and a written `-Id`, `-Name` or `-Filter` refuses the
  combination (`ZabbixTargetConflict`) instead of dropping the written selector. A piped record of another object no
  longer selects by a same-named id (an item's `TemplateId` as a template's id, a discovery rule's `ItemId` as an item
  prototype's): a record of a reference filter's own object fills that filter, so `Get-ZbxDiscoveryRule |
  Get-ZbxItemPrototype` reads the rule's prototypes. `-Limit` counts per piped pattern. `Get-`, `Publish-` and
  `Unpublish-ZbxAgentHost` refuse a connection other than the one the host was provisioned through, whose ids would name
  other objects. `Export-ZbxConfiguration` writes nothing when none of the objects of a kind it was given is found,
  instead of an empty export over `-Path`. `Connect-ZbxServer` ends the command on any failure, as the help says, so a
  script's `catch` sees it and never goes on against the previous server. An empty CSV cell for a reference parameter is
  not given, as an empty switch cell is. `Confirm-ZbxProblem` refuses piped text that is not an id, since no name
  identifies a problem. A tag written as `@{ Name = 'env'; Value = 'prod' }` is one tag. Every view hides a nested record
  made only of ids (an action operation's message groups), and `Test-ZbxUserDirectory`'s result is named by its user
  name. A generated record's `ToString()` prints a raw JSON member as its kind, not its text, which may hold a password.
- **The live matrix.** The learning path's runner ends with exit 0 when every exercise passed, and so does the help
  examples' runner: the `learn` suite read the exit 1 of the exercise whose script must fail, and failed `live.sh` on
  every server.
- **Help and documentation.** The generated help no longer offers `-Id` where a command has none (`Get-ZbxAuditLog`), and
  `Get-ZbxHost -Severity` says what it filters. Corrected: the handler runspace's commands, two examples' property names
  (`UploadDisabled`, `HostGroups`), the package count and a local build's version in INSTALL, which `Get-` commands take
  the common selection parameters, what the agent and proxy modules run, `Register-ZbxAgentHandler -KeyName`, which keys
  a provisioned host gets items for, and the Unreleased known limitations.

### Known limitations

The main ones; [docs/KNOWN-LIMITATIONS.md](docs/reference/known-limitations.md) lists them all and explains each.

- Zabbix's Windows-only sources (registry, performance counters, services, WMI, event logs), its log file keys and a few
  keys with no source in the framework are not bundled; a template that uses them gets those keys' reasons
  (`docs/guides/bundled-items.md`).
- Periods of the week stay seconds (an SLA schedule's periods); Zabbix's `0` for "not yet" reads as
  `DateTimeOffset.UnixEpoch`, not `null`.
- Eighteen API fields stay untyped `JsonElement?` (free-form JSON whose shape Zabbix does not
  fix, and an entity in `configuration.importcompare`'s answer, a piece of the import format);
  `zabbix.stats`' parts that differ between components and versions are kept as the server sent them.
- Version gating is at run time only (`ZabbixVersionException`); there is no compile-time version analyzer.
- The 8.0 emulations of the removed mass-update and host interface methods are not atomic (reads, then a write).
- The proxy answers every `active checks` request in full; proxy and agent sessions are in memory and do not survive a
  restart.
- A wire client's call that fails is retried for up to 30 seconds by default; the modules' commands try once unless
  `-MaximumRetryCount` is given, and then retry at a constant interval, without backoff.
- A durable store's `TryWrite` is accepted, not committed: `WriteAsync` waits for the commit, which the store's own loop
  makes asynchronously, batching what was written meanwhile ([KNOWN-LIMITATIONS](docs/reference/known-limitations.md)).
- The tree has no trends read (`TrendsAsync`) and no template or proxy nodes.
- `Copy-ZbxHost` retargets graph items and trigger expressions, but not a calculated item's formula that names the
  source host.
- The modules' TLS parameters take certificate, key, CA and CRL files only, not an `X509Certificate2` or a
  certificate store.
- Requires .NET 10 or .NET 11 (`net10.0` and `net11.0`; the modules and samples stay on `net10.0`) and PowerShell 7.6
  or later.
- The APM objects (`apmlog`, `apmmetric`, `apmspan`, `apmtrace`) have SDK clients and no cmdlets.

## [1.0.0-alpha.1] - 2026-11-10

The first release of the SDK and the modules: a .NET 10 SDK and three PowerShell 7.6 modules for Zabbix 7.0, 7.4
and 8.0. The packages are published as `Community.Zabbix.*`, community software for Zabbix; each assembly is named after
its package (`Community.Zabbix.Sdk.dll`), and the namespaces and telemetry names are `Community.Zabbix.*`.

### Added

- **The API client** (`Community.Zabbix.Sdk`). `new ZabbixClient("https://zabbix.example/", token)`, with one generated
  client per API object (`zabbix.Hosts`, `zabbix.Items`, …), or named clients registered with `AddZabbix`
  (`IZabbixClientFactory`); the JSON-RPC transport over `IHttpClientFactory` and the standard resilience handler (a read
  is retried on a transient failure, a write never is); API tokens or a session login that renews itself;
  `ZabbixApiException` with a classified `Kind`.
- **A per-version API model** (`Community.Zabbix.Api`). Every object record, enum, parameter set and request, generated at build
  time from a description extracted from the Zabbix 7.0, 7.4 and 8.0 sources. A member carries the versions that have
  it, and a call the connected server's version does not support throws `ZabbixVersionException` before anything is
  sent. On 8.0 the removed `*.massupdate` methods and `hostinterface.replacehostinterfaces` are emulated.
- **Typed items** ([ADR 0012](docs/adr/0012-typed-bcl-fluent-api.md)). `ZabbixItemKey<T>` declares a key with its type, and
  `ZabbixItemKeys` is the typed catalogue of Zabbix's own keys. Sends, reads, polls and agents' answers take them.
- **A fluent API** ([ADR 0012](docs/adr/0012-typed-bcl-fluent-api.md)). `zabbix.Hosts.GetAsync(q => q.Search.VisibleName = "web")`,
  `zabbix.Hosts.CreateAsync("web-02", [groupId])`, `zabbix.Items[id].DeleteAsync()` and `zabbix.Hosts["web-01"].GetAsync()`, with
  `ZabbixClientBuilder` for a client with much to set. Public signatures use BCL types: `ulong` ids,
  `DateTimeOffset` times, `DnsEndPoint` nodes, `Func` callbacks, and `NetworkCredential` for a login.
- **The tree and the watcher.** `zabbix.Hosts["web-01"].Item("key")` and host groups answer `GetLatestAsync`,
  `GetHistoryAsync` and `Watch`; `IZabbixWatcher` streams the history collected since its last read.
- **The framed-TCP wire** (`Community.Zabbix.Wire`, a package of its own: an API consumer takes no TLS stack). `ZabbixWireClient`
  sends values, reads an item from an agent and asks a server, with PSK and certificate TLS and the HA node walk.
  `new ZabbixWireClient("zbx-server-01")` takes a server; `ZabbixWireClient.CreateBuilder()` sets more (`AddServer`, `WithToken`,
  `WithPsk` with the key as bytes, `UseLogging`) and validates it in `Build()`; and `AddZabbixWireClient("prod")` registers a named
  client with the same verbs, written once for both builders, which `IZabbixWireClientFactory` returns
  ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). `ZabbixWireLink` is
  the connection beneath it, a node list and its TLS shared across clients, whose exchange a caller can wrap or use for a request no
  client models (accepting large replies for a proxy's configuration). A call that can be cancelled has an overload with
  a token and one without, and the clients' virtual members let an application fake them in
  its tests.
- **Agents** (`Community.Zabbix.Agent`, and `ZabbixPassiveAgent` in `Community.Zabbix.Proxy`)
  ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). `ZabbixPushAgent.CreateBuilder("web-01")`,
  `ZabbixActiveAgent.CreateBuilder("web-01")` and `ZabbixPassiveAgent.CreateBuilder("web-01")` build an agent on a container of
  its own, validated in `Build()`, and `AddZabbixPushAgent("web-01")`, `AddZabbixActiveAgent("web-01")` and
  `AddZabbixPassiveAgent("web-01")` register the same classes as hosted services and return a builder with the same verbs,
  written once for both. The name is the agent's identity and its host name unless `Configure` or `Bind` sets another.
  `AddServer` adds a destination, the nodes of one call (`"zbx-1;zbx-2"`, or `DnsEndPoint`s) being one HA cluster;
  `AddPoll(key, interval, read)` and `AddItem(key, answer)` take a delegate whose shape says what it needs (a value at hand,
  the key's parameters, a read that waits on I/O, or a service from the agent's container, resolved in a scope of its own), the
  key's type fixing the value's; `AllowPeer` takes an `IPAddress`, an `IPNetwork` or a DNS name; `UseStore`,
  `UseMemoryStore` and `UseEntityFrameworkStore` choose the store; `AddHealthCheck` is on all three. `UseLogging`,
  `UseTimeProvider` and `UseMeterFactory` are on the standalone builders. An active and a passive agent of one name answer
  the same items. A send loop with a store between collection and delivery, Zabbix's `ServerActive` grammar with HA
  failover, flexible and scheduling item intervals (`ZabbixItemDelay`). The classes keep the `()`, `(options)` and
  `(options, loggers, time, meters)` constructors for an application that sets the options itself.
- **Listeners** (`Community.Zabbix.Proxy`) on Kestrel's socket transport: the trapper, the passive agent
  (`ZabbixPassiveAgent`), the active and passive proxy (`ZabbixActiveProxy`, `ZabbixPassiveProxy`), and the connector
  endpoint (`MapZabbixConnector`). Every listener requires an explicit `AllowedPeers` list.
  `ZabbixListener.CreateBuilder()` builds a listener of your own on the socket transport (`UseSocketTransport(port)` or an
  `IPEndPoint`), with `OnRequest` for a handler or a conversation, and validates it in `Build()`; its constructors take a
  transport of your own.
- **Proxies** ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). `ZabbixActiveProxy.CreateBuilder("proxy-01")` and
  `ZabbixPassiveProxy.CreateBuilder("dmz-proxy")` build a proxy on a container of its own, validated in `Build()`, and
  `AddZabbixActiveProxy("proxy-01")` and `AddZabbixPassiveProxy("dmz-proxy")` register the same classes and return a builder
  with the same verbs. `AddServer` names the one server or HA cluster an active proxy reports to, as Zabbix's `Server` does
  (`ZabbixProxyOptions.Server`, Zabbix's spelling: a second `AddServer` is refused, as Zabbix refuses a comma); `WithVersion`
  sets the version announced, which a passive proxy requires; `WithPsk` sets the proxy's own key as bytes; `OnTask`,
  `OnConfig` and `OnStats` set what answers the server, and `AddProvider` adds a page of the application's own values;
  `AddHealthCheck` checks either proxy. The verbs a passive agent, a push agent or a listener has mean the same on a proxy and
  are written once for all of them: `AllowPeer` and `AllowPsk` on every builder of a listener, `UseStore`, `UseMemoryStore` and
  `UseEntityFrameworkStore` on a push agent's and a proxy's, and `AddTrapper(port, configure)` taking `ZabbixListenerOptions`
  on both; a push agent's trapper intake holds the agent's `MaxItems`. The proxies keep the `()`, `(options)` and
  `(options, loggers, time, meters)` constructors for an application that sets the options itself. `ZabbixTrapper` and
  `ZabbixTrapperSource` take `(…, loggers, time, meters)`, and the listener's and the trapper source's lifecycle methods take
  an optional token.
- **Every entry point without a container** ([ADR 0007](docs/adr/0007-container-free-runners.md),
  [ADR 0010](docs/adr/0010-agent-proxy-client-classes.md)).
  `new ZabbixClient("https://zabbix.example/", token)` takes the frontend's address
  (`ZabbixOptions.GetApiEndpoint` appends `api_jsonrpc.php`, in `AddZabbix` and a bound configuration too), and an
  overload takes a logger factory and a clock; a `NetworkCredential` logs in with a session.
  `ZabbixWireClient`, and the agents' and the active proxy's `AddServer` read `host` or
  `host:port`. Every agent and proxy derives from `ZabbixComponent`, one lifetime with no host: `StartAsync`, `StopAsync`,
  `RunAsync`, `DisposeAsync` and `StopTimeout`. A constructor only captures and `Options` is read at start, where
  `StartAsync` throws `InvalidOperationException` saying what to set; the `(options, loggers, time, meters)` constructor
  takes the application's logging, clock and meters. An agent's builder starts what its container hosts, such as a
  trapper, after the agent and stops it before. The PowerShell modules' agent sessions build the same classes with their
  builders.
- **Your application's metrics.** `AddMeter` sends what a `System.Diagnostics.Metrics` meter records: an instrument's name is the item
  key, a counter sends its running total, and a gauge and an observable instrument send what they last said.
- **Item providers and plugins** ([ADR 0008](docs/adr/0008-item-providers-and-plugins.md),
  [ADR 0010](docs/adr/0010-agent-proxy-client-classes.md)). `ZabbixItemProvider` in
  `Community.Zabbix.Abstractions` lists a set of keys and answers them, so a library implements keys against the
  contracts alone. The active and the passive agent each own one table of keys, `Items`, a `ZabbixItemDictionary`: `Add`
  takes an answer that gives text or a number, a typed key's delegate, or a provider, and refuses a name held; the indexer
  replaces; and at start the built-in keys fill the names left free. `Items.Add`, `Items.Register` and `Items.AddPlugins`
  return `Items`. A key name is one provider's. The builders' `AddItem` and `AddItems` register the same, written once for
  both agents over `IZabbixItemsBuilder`, and `AddItem` replaces a provider's key. `Community.Zabbix.Agent.Plugins` loads providers
  from a folder the configuration names (`AddPlugins`): only listed plugins, each in a load context of its own,
  refused when another account can write its files; the agent module's sessions take `-Plugin`, `-PluginPath` and
  `-PluginSetting`. `ZabbixItemDictionary.AnswerAsync` answers a key as an agent would, without a server, as
  `Test-ZbxAgentItem` does.
- **Bundled items** ([ADR 0009](docs/adr/0009-bundled-items.md)). Every active and passive agent answers Zabbix's own
  keys with Zabbix's parameters and values, from the .NET libraries, on Linux the kernel's own files, and a short
  list of operating system calls: the system's names, time, processors, memory, swap and kernel limits, processes, file
  systems, their inodes and block devices, files, their owners and types, and directories, network interfaces, sockets
  and service checks, DNS queries of any record type to any server, `zabbix.stats`, web pages and
  `web.certificate.get`, in public providers by family (`Community.Zabbix.Items`), below every other key
  ([docs/guides/bundled-items.md](docs/reference/bundled-items.md) lists each key's platforms). `system.cpu.util`,
  `proc.cpu.util` and the per-second `vfs.dev` types are sampled once a second, from a key's first request until it goes
  unrequested. `KeyRules` on both agents'
  options are Zabbix's `AllowKey` and `DenyKey` lines (`ZabbixKeyRules`), `system.run` denied unless allowed, and
  `BundledItems = false` leaves the bundled keys out; the agent module's sessions take `-KeyRule` and `-NoBundledItems`.
- **Stores** (`Community.Zabbix.Agent`). `ZabbixStore<T>` is a `ChannelWriter<T>` and an `IAsyncEnumerable<T>` with an
  acknowledged face; `ZabbixMemoryStore<T>`, and `ZabbixEntityFrameworkStore<T>` on EF Core (`Community.Zabbix.Agent.Storage.EntityFrameworkCore`, tested on
  SQLite and PostgreSQL, and chosen with `UseEntityFrameworkStore`), which keeps a leased batch until the server acknowledges
  it. `DrainAsync` and `ZabbixSendLoop.RunAsync` run the send loop without an agent, each with an overload with a token and
  one without.
- **Configuration.** `AddZabbixClients`, `AddZabbixAgents` and `AddZabbixProxies` bind servers, agents and
  listeners from any configuration source.
- **Telemetry.** Activity sources and meters named under `Community.Zabbix.` (one subscription, `Community.Zabbix.*`), durations in
  seconds, the OpenTelemetry RPC conventions; every log event a `[LoggerMessage]` with a fixed id; secrets and item keys
  (whose parameters can carry a credential, `ZabbixDataClassifications.ItemKey`) classified for `AddZabbixRedaction`.
- **The `Community.Zabbix` module.** 267 cmdlets over `Community.Zabbix.Sdk` and `Community.Zabbix.Wire`: a per-runspace connection context (`Connect-ZbxServer`,
  `Get-ZbxContext`), generated `Get-`/`New-`/`Set-`/`Remove-` cmdlets for every API object, `-Filter` taking the typed
  `.get` parameters, `-AdditionalProperty` on every `New-`/`Set-`, hashtables that bind to any request record, name wildcards,
  `ShouldProcess` on every change, the `Send-ZbxData`, `Get-ZbxAgentItem`, history, watch, export and import commands, format views, and
  help with examples and six `about_` topics (and `about_Community.Zabbix.Agent` in the agent module). The
  modules program against the SDK's public API, as an application does; beyond it they share only the telemetry and
  error-type plumbing of `Community.Zabbix.Diagnostics`.
- **Frontend page links.** `ZabbixFrontend` (`client.GetFrontendAsync()`) gives the web frontend's page of any API
  object (`UriFor(host)`, `UriFor(item, ZabbixPageView.Graph)`, `UriFor(new ZabbixPageTarget(kind, id))`) by the
  routes of the server's own version, read from the 7.0, 7.4 and 8.0 frontend sources and opened in each version's
  frontend by a live test; `ZabbixOptions.FrontendUri` names a frontend that is not at the API's address.
  `Show-ZbxPage` opens the page of each piped object in the browser, or writes its address (`-PassThru`).
- **A model with a pinned provenance.** `tools/zabbix-sources.lock` pins the Zabbix commits the API model is extracted
  from (the tags 7.0.31, 7.4.15 and 8.0.0rc1, the latest 8.0 tag when the model was extracted); `tools/regenerate-schema.sh`
  reproduces `schema/zabbix-api.json` from them byte for byte, and the `schema-drift` workflow checks it weekly and on
  every pull request that changes the model, the extractor or the pin.
- **TLS on every wire command.** `Send-ZbxData`, `Get-ZbxAgentItem`, `Get-ZbxQueue`, `Get-ZbxServerStatus`,
  `Test-ZbxItem`, `Test-ZbxExpression`, `Test-ZbxMediaType`, `Send-ZbxProxyData`, `Receive-ZbxProxyConfig`,
  `Start-ZbxActiveProxy` and `Start-ZbxActiveAgent` take one parameter set named after Zabbix's
  configuration: `-Tls` (`TLSConnect`), `-PskIdentity`, `-Psk` (a `SecureString` or a key file), `-Certificate`,
  `-CertificateKey`, `-CertificateAuthority`, `-CertificateRevocationList`, `-ServerIssuer` and `-ServerSubject`; the
  listeners `Start-ZbxPassiveAgent` and `Start-ZbxPassiveProxy` take the same credentials with `-TlsAccept`, which
  defaults to the kinds the credentials given allow. `Connect-ZbxServer` takes the same set for its trapper
  (`-TrapperTls`, `-TrapperPsk`, …), used by every command that reaches the trapper and is given none.
- **`Disconnect-ZbxServer` logs a login session out** (`user.logout`) before it returns.
- **The `Community.Zabbix.Agent` module** (requires the same version of `Community.Zabbix`): active and passive agent sessions with scriptblock
  item handlers, and agent-host provisioning.
- **The `Community.Zabbix.Proxy` module** (requires the same version of `Community.Zabbix`): active and passive proxy sessions, the proxy protocol
  builders and `Read-ZbxConnectorStream`. Both listener modules carry Kestrel's socket transport for every platform pwsh
  7.6 is released for (Windows, Linux and macOS on x64, x86 and Arm), so their listeners start on each.
- **Property-based tests.** The item key, the frame header, `ServerActive`, the update interval, `ZabbixClock`, the
  JSON records and the PSK reader are held to their round-trip and ordering laws over generated inputs (CsCheck), and
  the frame reader is fuzzed with mutated frames and random bytes (`docs/TESTING.md`, "Property tests").
- **No continuation callbacks.** `ContinueWith` (every overload on `Task` and `Task<TResult>`) is a banned symbol in
  library code: a continuation is an `await` in an async method, so it never runs on `TaskScheduler.Current` and its
  fault is observed.
- **Tests wait on signals.** The test projects have their own banned-symbol list (no sleeps, no polling delays, no
  local-clock reads), and both suites run under a hang dump.
- **Build gates.** RS0026 (optional parameters on several overloads) is an error in every library: the generator
  answers it on each generated client overload with its reason, and no hand-written member is exempt: where one name
  has several overloads (the `ZabbixWireClient` constructors, `SendAsync`, `GetAgentItemAsync`,
  `ZabbixClient.SendAsync`, the `ZabbixListener` constructors, `AddHealthCheck`, `DrainAsync`,
  `ZabbixSendLoop.RunAsync`), the shorter constructor forms are overloads of their own that call the longest, and an
  asynchronous overload takes its cancellation token as a required last parameter (only a member that is alone under
  its name, or strictly the longest, keeps `= default`).
  CA1000, CA1720 and CA1812 are errors, answered by a `[SuppressMessage]` with its reason on each symbol a
  framework instantiates or Zabbix names; CA1307 is an error, and the CA1806/IDE0051/IDE0052 results rule covers every
  package.
  `Task.Run` and `BlockingCollection<T>` are banned in every library (RS0030); the module's recorded cmdlet and
  completer bridges and the session login are the only suppressions, each pointing at its decision.
- **A Native AOT publish gate.** CI publishes a console that composes the API client, an agent with a trapper
  listener and the wire client, constructed, registered and built, with `PublishAot` and fails on any trim or AOT warning,
  then runs it.
- **Three operating systems in CI.** CI's `build` job builds the solution and runs both test suites on Linux, Windows
  and macOS.
- **A complexity limit.** `CodeMetricsConfig.txt` sets CA1502 to 15, and the rule is an error in the files of
  `ZabbixProxyConfig.Merge`, `ZabbixItemKey.TryParse` and `ZabbixListenerOptions`'s validation, which are kept below it.
- **A reproducible build.** `global.json` pins the SDK exactly (10.0.403, no roll-forward: the lock files record the SDK's implicit packages, so CI's locked restore needs the very same patch), `LangVersion` is 14 and
  `AnalysisLevel` is `10.0-all`, and the Kestrel files the listener modules carry come from the runtime packs of one
  pinned version (`Directory.Packages.props`), so a newer SDK cannot change what a tagged commit builds to.
- **A compatibility policy for the generated surface** (`docs/design/decisions.md`): what adding or dropping a Zabbix
  version, a `words.json` rename or an enum change costs in SemVer after 1.0.
- **A major-only `AssemblyVersion`** (1.0.0.0 for every 1.x, the full version in `FileVersion`), so modules built
  against different MINORs bind the one copy PowerShell loads; the assemblies are not strong-named (net10.0 only).
- **A dependency floor policy**: a floor moves only for a fix or an API the code uses, never for a newer patch alone.
- **Supply-chain gates.** Every project restores into a committed `packages.lock.json` and CI restores in locked
  mode; `nuget.config` clears machine sources and maps every package to nuget.org; NuGet audit covers transitive
  packages at the lowest severity.
  Every workflow action is pinned to a commit SHA; the release builds with read-only permissions in one job and
  publishes from another, with a build-provenance attestation per package and module zip and nuget.org Trusted
  Publishing instead of a stored API key.
  Each package carries an SPDX 2.2 SBOM (`Microsoft.Sbom.Targets`), and the release attaches it beside the package
  under the same attestation; transitive packages are locked, not pinned (`docs/design/decisions.md`).
  The package-validation baseline restores from nuget.org: `ZabbixPackageValidationBaseline` names the release to
  diff against from the first change after one is published.
- **Trademark and licence notices.** Every package README and description, every module manifest's description,
  `about_Community.Zabbix`, the README, CONTRIBUTING, SECURITY and the documentation site's footer carry Zabbix's trademark
  sentence and the affiliation statement, worded identically (`DesignConformanceTrademarkTests`).
  `THIRD-PARTY-NOTICES.md`, packed into every package and copied into every module folder, credits the Zabbix sources
  the API model is extracted from and reproduces the licences of BouncyCastle, the Microsoft libraries, OpenTelemetry
  and Polly, which the modules redistribute. The model's source notes cite the Zabbix files by line in the project's
  own words instead of quoting their PHP. `docs/design/decisions.md` ("Zabbix's trademark and licences") records the
  position and the decisions on the names and the icon.

### Known limitations

- Zabbix's Windows-only sources (registry, performance counters, services, WMI, event logs), its log file keys and a few
  keys with no source in the framework are not bundled; a template that uses them gets those keys' reasons
  (`docs/guides/bundled-items.md`).
The main ones; [docs/KNOWN-LIMITATIONS.md](docs/reference/known-limitations.md) lists them all and explains each.

- Periods of the week stay seconds (an SLA schedule's periods); Zabbix's `0` for "not
  yet" reads as `ZabbixClock.UnixEpoch`.
- Fourteen API fields stay untyped `JsonElement?` (free-form JSON whose shape Zabbix does not
  fix); `ZabbixWireClient.GetStatsAsync`/`GetStatusAsync` also answer `JsonElement`.
- Version gating is at run time only (`ZabbixVersionException`); there is no compile-time version analyzer.
- The 8.0 emulation of the removed mass-update methods is not atomic (reads, then one batched write).
- The passive proxy answers every `active checks` request in full; agent sessions are in memory and do not survive a
  restart.
- A durable store's `TryWrite` is accepted, not committed: `WriteAsync` waits for the commit, which the store's own loop
  makes asynchronously, batching what was written meanwhile ([KNOWN-LIMITATIONS](docs/reference/known-limitations.md)).
- The tree has no trends read (`TrendsAsync`) and no template or proxy nodes.
- `Copy-ZbxHost` retargets graph items and trigger expressions, but not a calculated item's formula that names the
  source host.
- The modules' TLS parameters take certificate, key, CA and CRL files only, not an `X509Certificate2` or a
  certificate store.
- Requires .NET 10 (`net10.0` only) and PowerShell 7.6 or later.
- The 8.0 model is extracted from Zabbix's 8.0.0rc1 release (the latest 8.0 tag when it was extracted) and verified live against a
  master build with that API.
- The APM objects (`apmlog`, `apmmetric`, `apmspan`, `apmtrace`) have SDK clients and no cmdlets.

[Unreleased]: https://github.com/schroeder247/community-zabbix/compare/v1.0.0-rc.1...main
[1.0.0-rc.1]: https://github.com/schroeder247/community-zabbix/releases/tag/v1.0.0-rc.1
[1.0.0-alpha.1]: https://github.com/schroeder247/community-zabbix/commit/8dc56caeb24e70241a0440438f09ca7068cdb6f8
