<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Known limitations

These are the known gaps and deliberate limits of the release candidate, before 1.0.0.

Each entry says what kind it is:

- *Platform limit*: .NET, PowerShell or the operating system sets it.
- *Zabbix's behaviour*: the server, its API or its protocol works this way.
- *Deliberate limit*: the SDK or a module is built this way, for the reason given.
- *Later addition*: it can come after 1.0 without changing a call you already make.

## Platform

- **.NET 10 or .NET 11, and PowerShell 7.6 or later.** *Deliberate limit.*
  The libraries target `net10.0` and `net11.0`, the newest LTS and
  the newest STS release; an application on an older .NET can't take them ([ADR 0029](../adr/0029-target-frameworks.md)).
  The modules are built for .NET 10 and need pwsh 7.6, the first PowerShell on .NET 10; pwsh 7.7, on .NET 11, loads the same
  build. Windows PowerShell 5.1 is not supported.
- **Zabbix 7.0, 7.4 and 8.0.** *Deliberate limit.*
  The API model is extracted from these three versions' sources, at the release tags
  `tools/zabbix-sources.lock` pins: 7.0.33, 7.4.17 and 8.0.1. The live tests run against the same three releases
  ([TESTING.md](../TESTING.md)), and the weekly `schema-drift` workflow reports any API change when a pin moves to a later
  release. Older servers are not supported.
- **Not in a browser.** *Platform limit.*
  `Community.Zabbix.Wire`, `.Agent`, `.Proxy`, `.Agent.DotNet`, `.Agent.Plugins` and
  `.Agent.Storage.EntityFrameworkCore` need sockets, listeners, files or processes, which a browser sandbox doesn't have, and
  say so (`[assembly: UnsupportedOSPlatform("browser")]`): a Blazor WebAssembly app that checks the browser platform gets
  CA1416 at the call. The libraries are tested on Windows, Linux and macOS.
- **Certificate mode on macOS needs an RSA certificate.** *Platform limit.*
  .NET on macOS stops at TLS 1.2, and Zabbix's default TLS 1.2 ciphers
  are RSA only, so an ECDSA certificate fails the handshake there. Zabbix accepts one over TLS 1.3, which .NET uses on Linux and Windows.

## The API model

- **Credentials depend on the method.** *Zabbix's behaviour.*
  The model marks `apiinfo.version`, `device.onboard`, `serverinfo.get`,
  `user.checkauthentication` and `user.login` as anonymous. The SDK omits the client's authorization header for
  these calls. A method can still require credentials or a session in its parameters. Header acceptance is
  a separate server rule.
- **Elasticsearch counts depend on the Zabbix release.** *Zabbix's behaviour.*
  With character history in Elasticsearch,
  Zabbix 7.0.33 and 7.4.17 can return a page of rows for `history.get` with `countOutput`.
  The SDK throws `InvalidDataException` and `Get-ZbxHistory -IncludeTotalCount` reports an error
  because the page length can understate the total. Use bounded reads without requesting a total.
  Zabbix 8.0.1 returned an accurate count in the same test.
- **Mobile enrollment needs a configured bridge.** *Zabbix's behaviour.*
  The `device.init` response can carry the
  adapter's public key as an object. `BridgeAdapterEncryptionKey` exposes that object as JSON
  text. Treat enrollment tokens and device tokens as credentials.
- **Field lengths vary by version.** *Zabbix's behaviour.*
  Role rule string values and trigger `opdata` allow 255 characters in
  7.0 and 7.4 and 2,048 in 8.0. The model carries the newer limits. A 7.x server can reject a longer value.

- **Periods of the week are seconds.** *Deliberate limit.*
  Every instant is a `DateTimeOffset` and every time of day (a maintenance period's
  and a report's `start_time`) a `TimeOnly`, but an SLA schedule's `period_from`/`period_to` (seconds of the
  week) and a time-unit text (`delay`, `history`, `ttl`) keep the API's form.
- **An instant that is `null` was not asked for, or does not exist.** *Zabbix's behaviour.*
  Zabbix writes `0` for an instant that has not
  happened (an item's `lastclock` before its first value, a token's `expires_at` that never comes, a problem's `r_clock`
  while it is open): those fields read `0` as `null`, the value a field left out of `output` also has. Name the field in
  `output` (or take every field) to tell the two apart. On a request, `ExpiresAt` of a token and `SuppressUntil` of an
  acknowledgement are `ZabbixOptional<DateTimeOffset>`: left alone they are not sent, and
  `ZabbixOptional<DateTimeOffset>.Null` says "never" or "indefinitely", which Zabbix takes as `0`.
- **Times round to 100 ns.** *Platform limit.*
  Zabbix stores nanoseconds and a `DateTimeOffset` holds 100 ns ticks, so a public time, a
  PowerShell `-Clock` and `-Ns` round to that. The SDK keeps the exact instant when it reads history, watches, and forwards a value.
- **Eighteen fields are untyped JSON.** *Zabbix's behaviour.*
  Fields whose shape Zabbix does not fix (for example free-form parameter bags and
  fields whose content depends on another field's value) are `JsonElement?`; they are the fields marked
  `"kind": "json"` in `schema/zabbix-api.json`. Two of them hold an entity of `configuration.importcompare`'s answer
  (`ZabbixConfigurationChange.Before` and `After`). The other sixteen, using the model's record names, are
  `CepRuleFilter.EvalFormula`, `CepRuleFilter.Conditions`, `CepRuleOperation.Filter`, `CepRuleOperation.ScopeFilter`,
  `Event.RelatedObject`, `HistoryPushRequest.Value`, `HostMassRemoveRequest.Interfaces`, `HttpTestStep.Posts`,
  `HttpTestStepRequest.Posts`, `HttpTestUpdateStepRequest.Posts`, `Module.Config`, `ModuleCreateRequest.Config`,
  `ModuleUpdateRequest.Config`, `Role.Rules`, `Service.StatusTimeline` and `TaskRecord.Result`.
- **Some statistics stay as the server sent them.** *Deliberate limit.*
  `ZabbixServerStatistics` types what a server and a proxy of every
  supported version answer alike. A server's HA nodes and proxies, its values-per-second limit and trend cache, and a
  proxy's buffer are in its `AdditionalFields`, because they come whole from another component or change between
  versions.
- **Version gating is at run time.** *Deliberate limit.*
  A method or get option that the connected server's version does not have, and a
  request field that version refuses, throws `ZabbixVersionException` before the request is sent. A project that
  names its server's version in the `<ZabbixServerVersion>` property gets a warning where such a member is used
  ([ZBX2001 and ZBX2002](../analyzer-diagnostics.md)). The exception is not counted in the API's metrics, because no
  request was made.
- **Filter and search depend on the operation.** *Zabbix's behaviour.*
  Known version checks cover nested names such as
  `search.tls_issuer` on proxies. Use the same dotted path with `ZabbixApiMethods.SupportsField`. This checks
  version availability only. Raw calls through `Invoke-ZbxApi` and arbitrary extension fields can bypass client
  checks. An API success alone does not prove the server used a condition.
- **Some returned fields cannot select records.** *Zabbix's behaviour.*
  The SDK rejects known ineffective predicates before reads,
  counts and LINQ actions. These include item history fields, exact item or discovery rule errors, template link
  type, script command equality, image data search and the user `provisioned` filter. Select a bounded set by
  supported fields and match the records locally. For PowerShell use `Get-ZbxItem -LastValue` or
  `-PreviousValue` and `Get-ZbxImage -ImageData` for local matching. These may read many records. For these three patterns,
  `-IncludeTotalCount` scans the matches once and buffers the requested page until it can emit an exact total.
  To bound memory, set `-First`. Other wildcard name searches can still produce estimated totals. Include the
  fields being matched when projecting output. Use `GlobalMacro = true` for a global macro ID, and select log
  history for log-only fields. Event `rowscount` sorting requires a grouped count. Tasks have no explicit sort.
- **A read record names what its get returns.** *Deliberate limit.*
  A column of the object's table that the get never returns for that
  object (a host's write-only pre-shared key, the hosts table's host-only columns on a template) is not a member; a
  field the server sends that a record does not name is still readable through its `AdditionalFields`.
- **No database view.** *Later addition.*
  The SDK reads Zabbix through the API and the wire only. A read-only database model
  (`Community.Zabbix.Data`, generated from the server's schema) is designed and not built, so there's no such package to install
  ([ADR 0006](../adr/0006-protocol-split.md)).
- **A record is only as immutable as its lists.** *Deliberate limit.*
  The generated records compare their lists, dictionaries and JSON by
  content, and their list members are `IReadOnlyList<T>`: a record built over a list its caller keeps and changes
  (`HostGroups = groups`, then `groups.Add(…)`) changes with it, its equality and hash included. Build a record over a
  list nobody changes afterwards (a collection expression copies), or copy it in.

## Bundled items

- **Not every Zabbix key is answered.** *Deliberate limit.*
  Windows' registry, performance counter, service, WMI and event log keys, the log
  file keys, and a few with no source in the framework are not supported unless a handler, a provider or a plugin answers
  them, so a Zabbix template that uses them gets those keys' reasons. [The bundled items reference](bundled-items.md)
  lists them, and each key's platforms.
- **Windows reports processor use only in total.** *Deliberate limit.*
  `system.cpu.util` answers `all` and `system` there, and
  `system.cpu.load` is not answered.
- **A handler that blocks its thread cannot be cut off.** *Platform limit.*
  An agent stops waiting for a handler at the check's deadline
  when the handler awaits something; one that never returns from a synchronous call holds that check until it does.

## Behaviour

- **A server can drop a proxied value for a brand-new item.** *Zabbix's behaviour.*
  A proxy can receive an item before the server's configuration cache
  holds it. Until the cache's next `CacheUpdateFrequency` refresh, the server drops values for that item and answers `success`, so
  the proxy can't tell or send them again. Measured on 7.0.31, 7.4.15 and the lab's 8.0 build
  ([details](../sdk/11-proxies.md)).
- **The 8.0 emulations are not atomic.** *Zabbix's behaviour.*
  Zabbix 8.0 removed `host.massupdate`, `template.massupdate`,
  `hostgroup.massupdate`, `templategroup.massupdate` and every `hostinterface` method but `hostinterface.get`. The SDK
  recomputes group membership from reads and sends a batched `host.update` or `template.update`.
  A concurrent change between the reads and the write can be overwritten.
  `hostinterface.replacehostinterfaces` is one `host.update` followed by a read of the interfaces' ids.
  Interface updates and deletes are one `host.update` naming every interface each host keeps, after a read of the hosts'
  interfaces: an interface someone else adds to one of those hosts between the read and the write is deleted. Creates
  are one `host.massadd` for each host, and a mass add or a mass remove is one `host.massadd` or `host.massremove`,
  between reads of the hosts' interface ids; a create fails, after its write, when another change to the host's
  interfaces lands between those reads. A batch is checked whole, as 7.x checks it, except that creates on several hosts
  are separate writes: a host the server refuses leaves the interfaces of the hosts before it created.
- **The tree has no template or proxy nodes.** *Deliberate limit.*
  Hosts, host groups and items are what it reads latest values, history and
  trends of; a template and a proxy have none of their own. `client.Templates` and `client.Proxies` read them.
- **A batch can't stop a call made on another client.** *Deliberate limit.*
  `ZabbixBatch.Add` hands its lambda the client to call on. A call made
  on another, such as `batch.Add(_ => zabbix.Hosts.ListAsync())` with the outer client, is sent on its own at once. The
  analyzer the package ships warns where it is written ([ZBX2005](../analyzer-diagnostics.md#zbx2005)), but a call one of
  your own methods makes on another client goes unseen.
- **Certificate files are read once.** *Deliberate limit.*
  A wire client reads its CA, certificate, key and CRL files at its first request to
  each peer, and a listener, an agent or a proxy when it starts, as upstream reads them at start; a renewed certificate or
  CRL needs a new one. The private key
  read from the key file lives as long as that object and is released when it is disposed; a PowerShell wire command
  releases it when its call ends, and an active proxy session when it stops.
- **TLS checks what upstream checks.** *Deliberate limit.*
  No host-name check and no online revocation in certificate mode
  ([SECURITY.md](../../SECURITY.md)).
- **Node deadlines are per node.** *Deliberate limit.*
  A framed-TCP request to an HA pair applies its timeout to each node it tries, so one
  attempt's worst case is the number of nodes times `ZabbixConnectionOptions.Timeout`. A wire client's call retries within
  its `Resilience.Request.TotalTimeout` (30 seconds); a module's wire command has no total, so each of its tries keeps its
  deadline; an agent's and an active proxy's loops have no total, and retry until they're stopped.
- **Every reply defaults to 16 MiB.** *Deliberate limit.*
  A wire client, active agent or active proxy reads a reply of at most
  `ZabbixConnectionOptions.DefaultMaxPayloadBytes` (16 MiB), declared or inflated, including a large-framed proxy
  configuration. A passive proxy applies its listener's `MaxPayloadBytes` to the configuration pushed on the same
  connection. Upstream reads ordinary replies up to 1 GiB and allows 16 GiB for large frames. The SDK runs inside an
  application and materializes a reply in one array, so a peer that declares or inflates a gigabyte would cost the
  application that much memory. Set the connection or listener's `MaxPayloadBytes` higher when a legitimate configuration
  requires it; 2,147,483,591 bytes (`Array.MaxLength`) remains the absolute ceiling.
- **On .NET 11 a compressed frame deflates into a pooled buffer as long as its payload.** *Deliberate limit.*
  It allocates nothing for a frame
  after the first of its size, where the .NET 10 build allocates about twice the compressed size for every frame, but the
  shared `ArrayPool` keeps that buffer until it trims: a 64 MiB payload that compresses tenfold rents 64 MiB once, where
  .NET 10 allocates 16 MiB each time. The frames the SDK writes are bounded by their batch, 250 values by default
  (`ZabbixSendOptions.BatchSize`) and 1000 a proxy's page (`PageSize`), so this matters only where a batch is raised until a
  frame holds megabytes; deflating a large payload in bounded pieces through the encoder's incremental form changes no call
  and waits for such a need.
- **A poll's unread records go with it.** *Deliberate limit.*
  At stop, records a poll collected and its reader never took are dropped,
  counted and logged (event 3007); the value the agent's pump holds and what a trapper's edge still holds when the drain
  window closes are counted abandoned (event 3008).
- **A trapper is handed a writer that says what it kept.** *Platform limit.*
  The trapper answers `failed` for a value its writer did not
  keep. A store says so, and so does a channel in `Wait` mode (full is `false`); a channel in a drop mode answers `true`
  for a value it drops, so a trapper over one would report a lost value as processed.
- **An agent can be sent a value twice, never zero times.** *Deliberate limit.*
  `agent data` with a value the trapper's writer could not store
  (no room under `Wait` or `DropWrite`, a failed commit) is answered `failed`, and the agent sends the frame again; Zabbix's
  own trapper waits for room instead. The agent's session moves over the values before the first that was not stored, so
  those are not stored twice. The exceptions: a durable store that committed a later value of the same frame, and an agent
  that names no session (before 4.4, or over a `ZabbixTrapper` that holds no proxy configuration), whose whole frame is
  taken again. A writer that is not a store says only "not taken", which the trapper reads as "no room".
- **A durable store's `TryWrite` means accepted, not committed.** *Deliberate limit.*
  `ZabbixPersistentStore<T>` (and so `ZabbixEntityFrameworkStore<T>`) makes every
  backend call on its own loop, never on a caller's thread or under a lock, and commits what was written meanwhile as
  one transaction. `WriteAsync` returns when the record is committed and throws the backend's fault; `TryWrite`
  (synchronous by the `ChannelWriter<T>` contract) returns once the policy accepted the record, and one whose commit then
  fails is dropped and counted `faulted`. A proxy's trapper writes durably: it answers `processed` only for committed values. A push agent's trapper
  (`WithTrapper`) writes to an in-memory intake buffer first, so it can answer `processed` for a value a crash then loses.
  An acknowledgement leaves the count at once and the table on the loop's next turn, so one acknowledged just before a
  crash is leased again by the next process. A proxy's upload carries ids the server de-duplicates by `last_id`; an
  agent's sender values carry none, so the server may receive that value twice. After a restart the lease face
  is empty until the loop has opened the table and loaded ahead of the cursor (`WaitToLeaseAsync` waits for it), and
  `Count` counts only this process's writes until then.
- **A refusal a peer can repeat is logged once an hour.** *Deliberate limit.*
  A listener logs a refused connection (6003) once per peer and
  reason, a failed one (6002) once per peer and failure kind, and a proxy a refused value (7020) once per host, key and
  reason, each per hour (past 1,024 or 4,096 distinct ones, at the 1st, 10th, 100th, …); every occurrence is still counted
  on `zabbix.listener.rejected_connections` (a failed connection on `zabbix.listener.connection.duration`, by its
  `error.type`) and `zabbix.proxy.values`. A dashboard on the counters sees all of them; the
  log shows each distinct problem.
- **Item keys are kept out of logs by default.** *Deliberate limit.*
  A logged item key is `ZabbixDataClassifications.ItemKey`: a plain logger
  drops it, and the SDK's redactor (`SetZabbixRedactors`) keeps its name and masks its parameters (`web.page.get[***]`)
  until the application sets another redactor for that class (a pass-through on a trusted sink); a key's bare name
  (event 3211) is not classified. `SetZabbixRedactors` is in `Community.Zabbix.Abstractions`, so every package's
  application sets it the same way, and it reads a value with the logger's discriminator on or off.
- **A peer's text is marked, not shown.** *Deliberate limit.*
  A server's, proxy's or agent's own explanation (an API error's `data`, a
  refusal's `info`) is `ZabbixDataClassifications.PeerText`, because Zabbix echoes the request into it: under
  `SetZabbixRedactors` it reads `[redacted]` (`ZabbixPeerTextRedactor`). A pass-through redactor for the class shows it
  on a trusted sink.
- **A listener refuses credentials it would not use.** *Deliberate limit.*
  A pre-shared key or certificate set on a listener whose `TlsAccept`
  does not include it fails validation at start, which upstream allows when `TLSAccept` is present.
- **One `ZabbixEntityFrameworkStore<T>` per table.** *Deliberate limit.*
  Two stores (or two processes) on one table lease the same rows, and one's
  acknowledgement removes rows the other still holds: a store owns its table.
- **A hybrid store answers for memory.** *Deliberate limit.*
  `ZabbixHybridStore<T>` reports a record kept once memory holds it, so a proxy's trapper
  answers `processed` for a value a killed process then loses, as Zabbix's proxy does with `ProxyBufferMode=hybrid`. A clean stop
  saves it. A batch being sent from memory when the process is killed is lost too, until the store has spilled and committed it. While a move to disk is under way,
  memory can hold up to one batch more than `MemoryBufferSize`, which is an estimate of the values' size and not a measurement.
- **One `ZabbixFileStore` per directory, on a local disk.** *Deliberate limit.*
  A lock file keeps a second store out. It flushes each commit to the
  disk; a file system that doesn't honour the flush or the lock, as some network ones don't, takes those promises with it.
- **A memory store's cap counts what is not yet leased.** *Deliberate limit.*
  `ZabbixMemoryStore<T>`'s bound is its channel's, so a leased page
  that is not yet acknowledged is held on top of `MaxItems`; a durable store counts it.
- **A login session ends on `LogOffAsync` or an asynchronous disposal.** *Deliberate limit.*
  A `ZabbixClient` with a
  `ZabbixSessionCredential` sends `user.logout` from `LogOffAsync` (a failure is thrown) and from `DisposeAsync` (best
  effort: a failure is logged at Debug, event 4007). The synchronous `Dispose` sends nothing, and the session stays on
  the server until its idle timeout ends it. A client from a container is the container's: its session ends when the
  container is disposed.
- **Proxy and agent sessions are in memory.** *Deliberate limit.*
  What a proxy holds of its agents (the values each session delivered, the
  configuration revision each was told, a log position that came without a value, who sent a heartbeat) doesn't survive a
  restart, as upstream's doesn't: the next request of each agent is answered in full. Each `ZabbixActiveAgent` starts a
  new random session id, so a restart starts a new session on the server. A passive proxy requires
  `ZabbixProxyOptions.Version`, because the server never tells a passive proxy its own version.
- **A restarted proxy or active agent knows no items until the server answers.** *Deliberate limit.*
  The configuration a server gives is kept in memory
  only, where Zabbix's own proxy keeps it in its database. What a disk or hybrid store holds stays, and is sent when the server is
  back. But a proxy that starts while the server is away refuses new history, with an error from `Write-ZbxProxyHistory` and
  `false` from `TryWrite`, and an active agent that starts then collects nothing. To keep collecting through an outage, leave the
  process running.
- **Only a proxy knows its hosts' keys.** *Deliberate limit.*
  A proxy accepts each host with the pre-shared key the server configured for it. A push
  agent's trapper and a `ZabbixTrapper` of your own have no host configuration, so they admit by the listener's rules alone
  ([SECURITY.md](../../SECURITY.md)).
- **A proxy resolves an item key's macros as the server does, with two differences.** *Deliberate limit.*
  `{HOST.PORT}` is resolved for
  every server version, where a 7.0 server leaves it as written. And vault macros need the server to send their secrets, its
  default: with "Zabbix server and proxy" set as what resolves them, a proxy fetches them itself, which an SDK proxy doesn't,
  and they read `*UNKNOWN*`. `{{$MACRO}.fmttime()}` writes a time in the proxy's own time zone, as Zabbix's proxy does.
- **A proxy hands remote commands to its task handler only.** *Deliberate limit.*
  A command the server sends for an active agent behind an SDK
  proxy reaches the proxy's `OnTask` handler, and the proxy doesn't pass it on to the agent. An agent that talks to the
  server itself runs its commands.
- **A listener reads framed requests only.** *Deliberate limit.*
  A request without the `ZBXD` header is refused, where Zabbix's daemons read it
  as plain text: `echo agent.ping | nc host 10050` gets no answer from a passive agent here. `zabbix_get` and every Zabbix
  component send the header.
- **A proxy forwards raw values.** *Deliberate limit.*
  The proxies carry what agents and senders send them to the server as it arrived:
  they do no preprocessing, and poll nothing themselves (no interface checks, low-level discovery or web scenarios). A log
  value keeps its entry's time, source, severity, event id and position (`ZabbixValue.Log`).
- **No rate limiter, and one interval per watch.** *Deliberate limit.*
  Nothing in front of the API limits the request rate per endpoint;
  an application that needs one adds it to the server's pipeline (`AddZabbixClient(...).ConfigureHttpClientBuilder(...)`). The
  standard resilience handler's concurrency limiter admits 1,000 calls at once and queues none: the next call fails at
  once with an `HttpRequestException` whose inner exception is Polly's `RateLimiterRejectedException`
  (`ConfigureResilience(r => r.RateLimiter.DefaultRateLimiterOptions.QueueLimit = …)` changes it). A watch
  plan's interval applies to every resource it watches; a resource cannot poll at its own interval.
- **An agent's meters are read on its interval.** *Deliberate limit.*
  A push agent sends the values a meter recorded since its last interval when
  the next one closes, or when it stops; a measurement recorded after the stop's close isn't sent. A series, once made, stays until
  its instrument is released, so an instrument whose tags take ever new values reaches its series limit. A key carries the
  instrument's name and not its meter's, so the first instrument to make a key keeps it. The passive agent doesn't answer
  meters, and an agent you construct with `new` has none: `Meters` applies to a builder's or a host's agent.
- **A proxy uplink learns the server's version from `proxy config`.** *Zabbix's behaviour.*
  A refused `proxy data` carries no version, so a
  `ZabbixActiveProxy` pulls configuration first; `Send-ZbxProxyData -Version` sets the version for a one-off send.
- **A plugin shares the agent's process and stays loaded.** *Deliberate limit.*
  `Community.Zabbix.Agent.Plugins` loads each plugin into the
  agent's process, with its account, as Zabbix's loadable modules are: a handler that throws answers not supported,
  but a crash on a thread of the plugin's own ends the process. A plugin is not unloaded; replacing one means
  restarting the process. The check that refuses a plugin other accounts can write or own reads the file mode and owner, so it
  runs on Linux and macOS; on Windows the folder's access list is what keeps it the agent's. Plugins as processes of their own,
  and command items (Zabbix's `UserParameter`), are not provided. Loading plugins rules out native AOT
  ([Load keys from plugins](../sdk/08-custom-items.md#load-keys-from-plugins)).
- **An attached .NET application gives what its runtime aggregates.** *Platform limit.*
  `Community.Zabbix.Agent.DotNet` reads another process
  through its runtime, which gives a histogram's percentiles and, from .NET 8, its count and sum, but not its least, its
  greatest, or its buckets; only the agent's own process, read in-process, gives those. A synchronous up-down counter's level
  counts from the session's start, so work in flight then isn't counted, and a level can read low or below zero. .NET 6 and 7
  give no up-down counters, no histogram count or sum, and no meter prefixes, and let one tool read meters at a time. Before
  .NET 9 the runtime's event counters stand in for its meter, renamed, and a counter's running total starts at the attach,
  not at the process's start. A runtime aggregates for one set of settings, so beside dotnet-counters or dotnet-monitor with
  other settings the agent reads at that tool's pace ([.NET applications](../sdk/10-dotnet-applications.md)).
- **The agent finds .NET applications through its own temporary directory.** *Deliberate limit.*
  It sees the processes whose ports are in its
  `TMPDIR` (on macOS, each user has one) or among the pipes, and only those its account may open. It doesn't reach into other
  containers' file systems through `/proc`, and a runtime configured to connect out to a tool, or behind `dotnet-dsrouter`, isn't
  read. Every connection is the package's own, and a Windows pipe is opened at the identification level only: a pipe's server
  can't act as the agent, and the package speaks only the commands it needs (process information, environment, a session's
  start and stop), so the commands Microsoft's diagnostics client offers beyond them aren't there. The options are read when
  the agent is built; a reload doesn't reach running sessions. The package parses the runtime's event stream with TraceEvent,
  so it isn't AOT-compatible.
- **The .NET applications templates are in Zabbix's 7.0 format.** *Zabbix's behaviour.*
  7.4 and 8.0 import them as they import any 7.0 export,
  but a 7.0 document can't carry what came after: the Host Wizard's fields (so the templates aren't in 7.4's and 8.0's
  wizard), nested discovery, or 8.0's JSON type of information (the masters are Text, and keep no history). Exported from 7.4
  or 8.0, a template comes out in that version's format, which 7.0 can't import. Zabbix 7.0 gives a discovered application no
  dashboard of its own: the template's dashboard shows every application of the host, a line or a row of graphs each. Before
  .NET 9 the CPU comes from the runtime's `cpu-usage` counter and before .NET 8 the GC pause time from `time-in-gc`, by
  override on the runtime's version, so an application on .NET 9 or later that another tool's session leaves the agent
  reading from its counters has neither. "GC heap has grown for 6 hours" needs six hourly values, so it can't fire in an
  application's first six hours ([.NET applications](../sdk/10-dotnet-applications.md#link-the-template)).
- **The ASP.NET Core templates show what the runtime tracks.** *Platform limit.*
  They read ASP.NET Core 8 and later, whose meters they are. An
  attached application's runtime tracks `MaxHistograms` histogram series for the agent, 20 by default, across every histogram
  of every meter it reads, first come first served and never freed: a busy application shows its first few routes until the
  limit is raised, at a cost in its memory and to sharing the runtime's aggregation with other tools. A route's p95 is its
  slowest series' (an upper bound for the route's), a route is a row only once it has served a request in the agent's session,
  and the active requests, connections and queues of an attached application count from the attach, so no trigger reads them.
  One master reads every application, so the template stops whole when the master does, and Zabbix's 29,999 dependent items
  of one master bound it to about 110 routes for each of 50 applications ([.NET applications](../sdk/10-dotnet-applications.md#aspnet-core)).
- **Additions that change no existing call (after 1.0).** *Later addition.*
  Each is a new member beside what exists, so it waits for a measured
  need. A wire client's token is text (`WithToken(string)`, `ZabbixWireClientOptions.Token`), read when the client is built: a
  rotated token needs a new client until a form that asks for the token at each request is added. The standalone builders
  show `Equals`, `GetHashCode` and `ToString` beside their verbs, as Microsoft's host builders do, where EF Core's options
  builders hide them with `[EditorBrowsable]`, which an attribute can do later. `AddPlugins` takes `ZabbixPluginOptions` as an
  instance or a section, read while the agent's registration runs, as an Aspire integration reads its settings; an
  `Action<ZabbixPluginOptions>` form would make them options, which the SDK validates with an `IValidateOptions` of their own, so
  the two come together.
- **The builders' capabilities can be implemented only by the SDK's packages.** *Deliberate limit.*
  `IZabbixConnectionBuilder`,
  `IZabbixResilienceBuilder`, `IZabbixMeterBuilder`, `IZabbixStoreBuilder` and `IZabbixPeersBuilder` each have an internal
  member, which `Community.Zabbix.Proxy` and `Community.Zabbix.Agent` reach through `InternalsVisibleTo` from the packages that
  declare them. Another library can call their verbs on the SDK's builders, but can't implement them or write a verb that
  sets what the internal member sets. It keeps a door open: an interface no one else implements can gain a member after 1.0
  without breaking anyone, and making the member public then changes no call.

## PowerShell

- **Twelve API methods have no command.** *Deliberate limit.*
  The .NET client has each of them, and `Invoke-ZbxApi` calls them by name:

  | Method | Instead, where there is something |
  | --- | --- |
  | `user.checkauthentication` | The session keeps itself signed in |
  | `template.massadd` | `Add-ZbxHostTemplate` links templates from the host's side, and `Set-ZbxTemplate` changes a template |
  | `templategroup.massadd`, `templategroup.massremove` | |
  | `discoveryrule.copy` (7.0 only) | |
  | `script.getscriptsbyevents`, `script.getscriptsbyhosts` | |
  | `serverinfo.get` (8.0) | |
  | `ceprule.resettimewindows` (8.0) | |
  | `device.init`, `device.onboard`, `device.offboard` (8.0) | |

- **An export's secrets are found by name.** *Deliberate limit.*
  `Export-ZbxConfiguration` and
  `Compare-ZbxConfiguration` redact every field the API description marks as a secret (passwords, SNMPv3 passphrases,
  client secrets, tokens), and the value of a webhook parameter, a header or a text macro whose own name ends in a word for
  a secret (`slack_token`, `api_key`, `{$DB.PASSWORD}`, `Authorization`). A secret under a name that doesn't say so, or
  written into a script or a URL, is written as the server wrote it: nothing in the export tells it from other text. Keep
  such a value in a secret macro, which the API never returns. YAML is read
  by its block structure, as Zabbix writes it, so a secret field inside a flow collection (`{password: x}`) is refused
  rather than redacted.
- **`-AuthenticationType` of an item is a number.** *Zabbix's behaviour.*
  Zabbix gives one number two meanings, by item type (0 password or 1 public
  key for SSH, 0 none to 4 digest for HTTP), so the parameter of items, item prototypes, discovery rules and their
  prototypes takes the number, and its help lists both. An item test's `ZabbixItemTestItem.AuthenticationType` is the
  same field.
- **Audit records and HA nodes have CUID ids, not numbers.** *Zabbix's behaviour.*
  Zabbix keys `auditlog` and `ha_node` by 25-character
  CUID strings (`ZBX_TYPE_CUID`), so the model types `AuditId`, `RecordSetId` and `HANodeId` as `string`.
  `Get-ZbxHANode -Id` and `Get-ZbxAuditLog -Id` take those strings.
- **A web scenario's name is unique on its host only.** *Zabbix's behaviour.*
  `Set-` and `Remove-ZbxHttpTest -Name` take a name as every
  `Set-` and `Remove-` does, but two hosts (or a template and the hosts it is linked to) can each have a scenario of that
  name, and such a name is refused as ambiguous: pipe the scenario from `Get-ZbxHttpTest -Host`, or give `-Id`.
  `httptest.get` supports `searchWildcardsEnabled` on all three supported versions. A wildcard search can match several hosts.
- **A command retries only as `Invoke-RestMethod` does.** *Deliberate limit.*
  `Connect-ZbxServer` and each command that speaks a Zabbix
  protocol try a call once unless `-MaximumRetryCount` is given, and then wait the same `-RetryIntervalSec` before each
  retry, with no backoff or jitter. What may go again is still the SDK's decision: a write the server may have taken, the
  server's refusal and a refused TLS handshake are never retried, whatever the count.
- **Sessions retry as the SDK does.** *Deliberate limit.*
  An agent or proxy session (`Start-ZbxActiveAgent`, `Start-ZbxActiveProxy`, …)
  retries its configuration and its uploads on the SDK's `Config` and `Upload` pipelines, until it's stopped; no
  parameter tunes them.
- **TLS credentials are files.** *Deliberate limit.*
  The wire commands' `-Certificate`, `-CertificateKey`, `-CertificateAuthority` and
  `-CertificateRevocationList` take PEM files, as Zabbix's own `TLSCertFile`/`TLSKeyFile`/`TLSCAFile`/`TLSCRLFile` do;
  an `X509Certificate2` or a certificate store is not taken: only the SDK's builders take a certificate object, through
  `WithCertificate`. A key given as `-Psk` is held as text by the connection's options for as long as the connection (or
  session) lives.
- **`-AdditionalProperty` with a `$null` value takes the field out of the request**, whatever a named parameter set it to; it
  never sends the API's `null`. *Deliberate limit.*
- **A piped hashtable binds nothing.** *Platform limit.*
  PowerShell binds by property name from an object's properties, and a
  hashtable's keys are not properties: `@{ Name = 'h1' } | New-ZbxHost` is refused (`InputObjectNotBound`); pipe
  `[pscustomobject]@{ Name = 'h1' }`, or splat the hashtable (`New-ZbxHost @h`).
- **`-Name` brackets are literal.** *Deliberate limit.*
  `Get-* -Name` takes `*` and `?` wildcards; `[` and `]` match themselves, because
  Zabbix names (item keys, `Proxy [name]` triggers) contain them.
- **Dependency conflicts with other modules.** *Platform limit.*
  The SDK's types, which scripts name and the commands take, load into the
  default load context that PowerShell and every module share, and so does every assembly they reference:
  `Microsoft.Extensions.*` 10.0, Polly and BouncyCastle among them. If another module has already loaded an older copy
  of one of them in the same session, `Import-Module Community.Zabbix` fails with a `FileLoadException`: in the runtime's
  words for an assembly the module's own types use, which PowerShell's scan of the module reaches before the module's
  code runs, and otherwise as the import's refusal naming both copies, at a lower assembly version or an older release
  under the same one. On PowerShell 7.7 (.NET 11) the nine Microsoft.Extensions
  libraries that .NET 11 ships in its shared framework are the runtime's own, so those don't conflict there. Importing
  `Community.Zabbix` first helps a module that only *references* the older version, not one that loads its own copy by
  path; see "Shared assemblies across modules, measured" below. Otherwise use a separate session
  ([Troubleshooting](troubleshooting.md#the-powershell-modules)).
- **Only the OTLP export loads in a context of the module's own.** *Platform limit.*
  The export and the OpenTelemetry SDK load from the
  module folder's `dependencies/` in a load context of the module's own, so another module's OpenTelemetry, older or newer,
  doesn't conflict with them. Nothing else can move there: a script's type names resolve in the default context only, and
  everything the SDK's types reference is bound where they are ([ADR 0028](../adr/0028-module-load-context.md)).

### Shared assemblies across modules, measured

*Platform limit.* Measured in `pwsh -NoProfile` 7.6.9 (.NET 10) and 7.7.0 (.NET 11) with the three modules staged by
`tools/Stage-ZbxModules.ps1` and found through `PSModulePath`; each row is a test in
`tests/Zabbix.PowerShell.Tests/ProcessTests.cs`. The older copy is `Microsoft.Extensions.Logging.Abstractions` from the
8.0.2 package (assembly version 8.0.0.0); the module carries 10.0.0.0, and .NET 11 ships 11.0.0.0 with the runtime.

| Scenario | Outcome |
| --- | --- |
| The older copy loaded first (`Add-Type -Path`), then `Import-Module Community.Zabbix` | 7.6 fails: `FileLoadException: Could not load file or assembly 'Microsoft.Extensions.Logging.Abstractions, Version=10.0.0.0, …'. The located assembly's manifest definition does not match the assembly reference.` PowerShell's scan of the module's exported types reaches the reference before the module's initializer runs, so the failure is in the runtime's words, not the import's refusal an assembly the scan doesn't reach gets (`The module needs … or newer, but the session already loaded …`). Every `Zabbix` command then reports that the module could not be loaded. 7.7 works: the older copy's load is answered with the runtime's 11.0.0.0, which the module binds to as well. |
| `Import-Module Community.Zabbix`, then an assembly compiled against 8.0.0.0 | Works: its reference to 8.0.0.0 binds to the copy already loaded, the module's 10.0.0.0 on 7.6 and the runtime's 11.0.0.0 on 7.7. |
| `Import-Module Community.Zabbix`, then the older copy loaded by path (`Add-Type -Path`, as a module's `RequiredAssemblies` does) | 7.6 fails: `FileLoadException: … Version=8.0.0.0 …. Assembly with same name is already loaded`. The default load context holds one copy of a name, whatever the versions. 7.7 answers the load with the runtime's copy. |
| An older BouncyCastle 2.x (2.4.0) loaded first, then `Import-Module Community.Zabbix` | Refused: `FileLoadException: The module needs BouncyCastle.Cryptography 2.7.0 or newer, but the session already loaded BouncyCastle.Cryptography 2.4.0 under the same assembly version 2.0.0.0. …`. Every BouncyCastle 2.x is assembly version 2.0.0.0, so without the check the runtime would bind the module to the older release and fail later on a member it lacks. The import compares file versions of every assembly the module ships that is already loaded under the same assembly version; a patch-level difference is accepted. |
| Another module's older (1.17.0) or newer (1.21.0) `OpenTelemetry.Api` loaded first, then `Import-Module Community.Zabbix` with `OTEL_EXPORTER_OTLP_ENDPOINT` set, and an exporting command | Works: the export binds the module's own copy in the module's load context, and the other module keeps its copy, which a script's type names still find. Every 1.x release is assembly version 1.0.0.0: before the export had a context of its own, the older copy made the import refuse and the newer one made the first exporting command fail. |
| A script's casts to the SDK's types after a command (`[Community.Zabbix.Requests.ZabbixHostGetParameters]@{ … }`) | Work: the SDK's types, and the third-party types their public members take (`Microsoft.Extensions.Logging.LogLevel`, `Polly.ResiliencePipelineBuilder`, `HttpStandardResilienceOptions`), are in the default context. |
| `Import-Module Community.Zabbix.Agent` (or `Community.Zabbix.Proxy`) without importing `Community.Zabbix` | Works: `RequiredModules` imports `Community.Zabbix` first, and the sibling's references to the shared assemblies resolve from the `Zabbix` folder. |
| `Import-Module Community.Zabbix.Agent` (or `Community.Zabbix.Proxy`) beside a `Community.Zabbix` of another build, as when one module was updated alone | Refused: `FileLoadException: Community.Zabbix.Agent 1.0.0-alpha1 needs the Community.Zabbix it was built with (file version 1.0.0.1), but this session loaded Community.Zabbix file version 1.0.0.2 from … Install Community.Zabbix at the same version (Install-PSResource -Name Community.Zabbix -Version 1.0.0-alpha1 -Prerelease), or both modules at one version, then start a new session.` A sibling compiles against `Community.Zabbix`'s internals, and every build is assembly version 1.0.0.0, so without the check it would load and fail later. A release's manifest pins `Community.Zabbix` by name, GUID and version; a prerelease's can only name it, so the import compares the two builds' file versions. |
| `Community.Zabbix.Agent` and `Community.Zabbix.Proxy` in one session | Works: both import over the one `Community.Zabbix`, and each runs its commands. `Community.Zabbix.Proxy` loads the agent library from its own folder at its import (`RequiredAssemblies`, a load by path); when the agent module has loaded its copy first, the same build's file, the runtime answers that load with the loaded copy. |
| `Remove-Module Community.Zabbix` with a sibling imported | Refused, as a non-terminating error `Modules_ModuleIsRequired`; nothing is removed and the sibling's sessions keep running. |
| `Remove-Module Community.Zabbix -Force` with a sibling imported | `Community.Zabbix` is removed and its context closed, which stops the sibling's sessions too; the sibling stays imported, and `Import-Module Community.Zabbix` afterwards gives it a fresh context. |

The `Resolving` handler `Community.Zabbix` registers for its siblings is process-wide, so it also sees other modules' unresolved
references. It answers only for an assembly of its own closure (`Community.Zabbix.PowerShell.deps.json`) and only at a version at
least the one requested: a module built against a newer copy than `Community.Zabbix` ships is not handed the older one. Of the
`dependencies/` folder it answers only the module's own export; another module's request for the OpenTelemetry SDK gets no
answer, so that module loads its own copy.
