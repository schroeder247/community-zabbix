<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Known limitations

These are the known gaps and deliberate limits of the release candidate, before 1.0.0.

## Platform

- **.NET 10 or .NET 11, and PowerShell 7.6 or later.** The libraries target `net10.0` and `net11.0`, the newest LTS and
  the newest STS release; an application on an older .NET can't take them ([ADR 0029](../adr/0029-target-frameworks.md)).
  The modules are built for .NET 10 and need pwsh 7.6, the first PowerShell on .NET 10; pwsh 7.7, on .NET 11, loads the same
  build. Windows PowerShell 5.1 is not supported.
- **Zabbix 7.0, 7.4 and 8.0.** The API model is extracted from these three versions' sources, at the release tags
  `tools/zabbix-sources.lock` pins: 7.0.32, 7.4.16 and 8.0.0. The live tests run against the same three releases
  ([TESTING.md](../TESTING.md)), and the weekly `schema-drift` workflow reports any API change when a pin moves to a later
  release. Older servers are not supported.
- **Not in a browser.** `Community.Zabbix.Wire`, `.Agent`, `.Proxy`, `.Agent.DotNet`, `.Agent.Plugins` and
  `.Agent.Storage.EntityFrameworkCore` need sockets, listeners, files or processes, which a browser sandbox doesn't have, and
  say so (`[assembly: UnsupportedOSPlatform("browser")]`): a Blazor WebAssembly app that checks the browser platform gets
  CA1416 at the call. The libraries are tested on Windows, Linux and macOS.
- **Certificate mode on macOS needs an RSA certificate.** .NET on macOS stops at TLS 1.2, and Zabbix's default TLS 1.2 ciphers
  are RSA only, so an ECDSA certificate fails the handshake there. Zabbix accepts one over TLS 1.3, which .NET uses on Linux and Windows.

## The API model

- **Periods of the week are seconds.** Every instant is a `DateTimeOffset` and every time of day (a maintenance period's
  and a report's `start_time`) a `TimeOnly`, but an SLA schedule's `period_from`/`period_to` (seconds of the
  week) and a time-unit text (`delay`, `history`, `ttl`) keep the API's form. Zabbix writes `0` for an instant that has
  not happened (an item's `lastclock` before its first value, a token's `expires_at` that never comes): that reads as
  `DateTimeOffset.UnixEpoch`, not as `null`.
- **Times round to 100 ns.** Zabbix stores nanoseconds and a `DateTimeOffset` holds 100 ns ticks, so a public time, a
  PowerShell `-Clock` and `-Ns` round to that. The SDK keeps the exact instant when it reads history, watches, and forwards a value.
- **Eighteen fields are untyped JSON.** Fields whose shape Zabbix does not fix (for example free-form parameter bags and
  fields whose content depends on another field's value) are `JsonElement?`; they are the fields marked
  `"kind": "json"` in `schema/zabbix-api.json`. Two of them hold an entity of `configuration.importcompare`'s answer
  (`ZabbixConfigurationChange.Before` and `After`): it is a piece of the import format, not an API object.
- **Some statistics stay as the server sent them.** `ZabbixServerStatistics` types what a server and a proxy of every
  supported version answer alike. A server's HA nodes and proxies, its values-per-second limit and trend cache, and a
  proxy's buffer are in its `AdditionalFields`, because they come whole from another component or change between
  versions.
- **The wire's requests number the API's enumerations.** `Community.Zabbix.Wire` doesn't reference the API's records, so
  `ZabbixItemTestItem.ItemType`, `ZabbixReportTestRequest.Period` and their kind are the numbers Zabbix uses:
  `(int)ZabbixItemType.Calculated`.
- **Version gating is at run time.** A method or get option that the connected server's version does not have, and a
  request field that version refuses, throws `ZabbixVersionException` before the request is sent. There is no analyzer
  that reports such a call at compile time, and the exception is not counted in the API's metrics, because no request
  was made.
- **A read record names what its get returns.** A column of the object's table that the get never returns for that
  object (a host's write-only pre-shared key, the hosts table's host-only columns on a template) is not a member; a
  field the server sends that a record does not name is still readable through its `AdditionalFields`.
- **No database view.** The SDK reads Zabbix through the API and the wire only. A read-only database model
  (`Community.Zabbix.Data`, generated from the server's schema) is designed and not built
  ([ADR 0006](../adr/0006-protocol-split.md)).
- **A maintenance period is written field by field.** `ZabbixMaintenanceTimePeriodRequest` has no factories for the common
  windows, as `ZabbixInterface` has for interfaces: a one-time window sets `TimePeriodType`, `StartDate` and `Period`, and a
  weekly one `TimePeriodType`, `DayOfWeek`, `StartTime` and `Period`. Factories that make each kind of window in one call
  are an addition that changes no existing call.
- **A record is only as immutable as its lists.** The generated records compare their lists, dictionaries and JSON by
  content, and their list members are `IReadOnlyList<T>`: a record built over a list its caller keeps and changes
  (`HostGroups = groups`, then `groups.Add(…)`) changes with it, its equality and hash included. Build a record over a
  list nobody changes afterwards (a collection expression copies), or copy it in.

## Bundled items

- **Not every Zabbix key is answered.** Windows' registry, performance counter, service, WMI and event log keys, the log
  file keys, and a few with no source in the framework are not supported unless a handler, a provider or a plugin answers
  them, so a Zabbix template that uses them gets those keys' reasons. [The bundled items reference](bundled-items.md)
  lists them, and each key's platforms.
- **Windows reports processor use only in total.** `system.cpu.util` answers `all` and `system` there, and
  `system.cpu.load` is not answered.
- **Remote commands reach a passive agent only.** Zabbix 7.0 and later can hand an active agent a remote command in its
  active checks; the SDK's active agent doesn't run them. A command reaches an SDK agent as a passive `system.run` check,
  which its `KeyRules` must allow ([decisions](../design/decisions.md#documented-divergences-to-be-closed)).
- **A handler that blocks its thread cannot be cut off.** An agent stops waiting for a handler at the check's deadline
  when the handler awaits something; one that never returns from a synchronous call holds that check until it does.

## Behaviour

- **A server can drop a proxied value for a brand-new item.** A proxy can receive an item before the server's configuration cache
  holds it. Until the cache's next `CacheUpdateFrequency` refresh, the server drops values for that item and answers `success`, so
  the proxy can't tell or send them again. Measured on 7.0.31, 7.4.15 and the lab's 8.0 build
  ([details](../sdk/11-proxies.md)).
- **The 8.0 emulations are not atomic.** Zabbix 8.0 removed `host.massupdate`, `template.massupdate`,
  `hostgroup.massupdate`, `templategroup.massupdate` and every `hostinterface` method but `hostinterface.get`. The SDK
  emulates the mass updates with reads followed by one batched write, so a concurrent change between the read and the
  write can be overwritten; `replacehostinterfaces` is one `host.update` followed by a read of the interfaces' ids.
  Interface updates and deletes are one `host.update` naming every interface each host keeps, after a read of the hosts'
  interfaces: an interface someone else adds to one of those hosts between the read and the write is deleted. Creates
  are one `host.massadd` for each host, and a mass add or a mass remove is one `host.massadd` or `host.massremove`,
  between reads of the hosts' interface ids; a create fails, after its write, when another change to the host's
  interfaces lands between those reads. A batch is checked whole, as 7.x checks it, except that creates on several hosts
  are separate writes: a host the server refuses leaves the interfaces of the hosts before it created.
- **The tree has no trends read.** `ZabbixHostNode` and `ZabbixItemNode` read latest values and history, not trends;
  call `client.Trends.GetAsync` directly. There are no template or proxy nodes. A typed read beside
  `GetHistoryAsync<T>` needs a sample of its own (an hour's count, least, average and greatest value) and holds only for
  numeric items; it is an addition that changes no call.
- **A batch can't see a call made on another client.** `ZabbixBatch.Add` hands its lambda the client to call on. A call made
  on another, such as `batch.Add(_ => zabbix.Hosts.GetAsync())` with the outer client, compiles and is sent on its own at
  once, and the batch sends one call fewer. A warning at compile time needs an analyzer shipped in the package, which the SDK
  doesn't have ([ADR 0027](../adr/0027-json-rpc-batch.md)).
- **Certificate files are read once.** A wire client reads its CA, certificate, key and CRL files at its first request to
  each peer, and a listener, an agent or a proxy when it starts, as upstream reads them at start; a renewed certificate or
  CRL needs a new one. The private key
  read from the key file lives as long as that object and is released when it is disposed; a PowerShell wire command
  releases it when its call ends, and an active proxy session when it stops.
- **TLS checks what upstream checks.** No host-name check and no online revocation in certificate mode
  ([SECURITY.md](../../SECURITY.md)).
- **Node deadlines are per node.** A framed-TCP request to an HA pair applies its timeout to each node it tries, so one
  attempt's worst case is the number of nodes times `ZabbixConnectionOptions.Timeout`. A wire client's call retries within
  its `Resilience.Request.TotalTimeout` (30 seconds); a module's wire command has no total, so each of its tries keeps its
  deadline; an agent's and an active proxy's loops have no total, and retry until they're stopped.
- **A reply is capped at 16 MiB.** A wire client or an active agent reads a reply of at most
  `ZabbixConnectionOptions.DefaultMaxPayloadBytes` (16 MiB, the listeners' own default), declared or inflated, where upstream
  reads up to 1 GiB; a proxy's configuration keeps upstream's 16 GiB. The SDK runs inside an application, so a peer
  that declares a gigabyte would cost the application that much memory. Set `MaxPayloadBytes` to 1073741824 for upstream's
  bound.
- **On .NET 11 a compressed frame deflates into a pooled buffer as long as its payload.** It allocates nothing for a frame
  after the first of its size, where the .NET 10 build allocates about twice the compressed size for every frame, but the
  shared `ArrayPool` keeps that buffer until it trims: a 64 MiB payload that compresses tenfold rents 64 MiB once, where
  .NET 10 allocates 16 MiB each time. The frames the SDK writes are bounded by their batch, 250 values by default
  (`ZabbixSendOptions.BatchSize`) and 1000 a proxy's page (`PageSize`), so this matters only where a batch is raised until a
  frame holds megabytes; deflating a large payload in bounded pieces through the encoder's incremental form changes no call
  and waits for such a need.
- **A poll's unread records go with it.** At stop, records a poll collected and its reader never took are dropped,
  counted and logged (event 3007); the value the agent's pump holds and what a trapper's edge still holds when the drain
  window closes are counted abandoned (event 3008).
- **A trapper is handed a writer that says what it kept.** The trapper answers `failed` for a value its writer did not
  keep. A store says so, and so does a channel in `Wait` mode (full is `false`); a channel in a drop mode answers `true`
  for a value it drops, so a trapper over one would report a lost value as processed.
- **A durable store's `TryWrite` means accepted, not committed.** `ZabbixPersistentStore<T>` (and so `ZabbixEntityFrameworkStore<T>`) makes every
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
- **A refusal a peer can repeat is logged once an hour.** A listener logs a refused connection (6003) once per peer and
  reason, a failed one (6002) once per peer and failure kind, and a proxy a refused value (7020) once per host, key and
  reason, each per hour (past 1,024 or 4,096 distinct ones, at the 1st, 10th, 100th, …); every occurrence is still counted
  on `zabbix.listener.rejected_connections` (a failed connection on `zabbix.listener.connection.duration`, by its
  `error.type`) and `zabbix.proxy.values`. A dashboard on the counters sees all of them; the
  log shows each distinct problem.
- **Item keys are kept out of logs by default.** A logged item key is `ZabbixDataClassifications.ItemKey`: a plain logger
  drops it, and the SDK's redactor (`SetZabbixRedactors`) keeps its name and masks its parameters (`web.page.get[***]`)
  until the application sets another redactor for that class (a pass-through on a trusted sink); a key's bare name
  (event 3211) is not classified. `SetZabbixRedactors` is in `Community.Zabbix.Abstractions`, so every package's
  application sets it the same way, and it reads a value with the logger's discriminator on or off.
- **A peer's text is marked, not shown.** A server's, proxy's or agent's own explanation (an API error's `data`, a
  refusal's `info`) is `ZabbixDataClassifications.PeerText`, because Zabbix echoes the request into it: under
  `SetZabbixRedactors` it reads `[redacted]` (`ZabbixPeerTextRedactor`). A pass-through redactor for the class shows it
  on a trusted sink.
- **A listener refuses credentials it would not use.** A pre-shared key or certificate set on a listener whose `TlsAccept`
  does not include it fails validation at start, which upstream allows when `TLSAccept` is present.
- **One `ZabbixEntityFrameworkStore<T>` per table.** Two stores (or two processes) on one table lease the same rows, and one's
  acknowledgement removes rows the other still holds: a store owns its table.
- **A memory store's cap counts what is not yet leased.** `ZabbixMemoryStore<T>`'s bound is its channel's, so a leased page
  that is not yet acknowledged is held on top of `MaxItems`; a durable store counts it.
- **A login session ends on `LogOffAsync` or an asynchronous disposal.** A `ZabbixClient` with a
  `ZabbixSessionCredential` sends `user.logout` from `LogOffAsync` (a failure is thrown) and from `DisposeAsync` (best
  effort: a failure is logged at Debug, event 4007). The synchronous `Dispose` sends nothing, and the session stays on
  the server until its idle timeout ends it. A client from a container is the container's: its session ends when the
  container is disposed.
- **Proxy and agent sessions are in memory.** The proxy answers every `active checks` request in full instead of
  tracking each agent's configuration revision (upstream answers an unchanged revision with an empty reply), and the
  agent sessions of the proxy and of the active agent do not survive a restart: each `ZabbixActiveAgent` starts a
  new random session id, so a restart starts a new session on the server. A passive proxy requires
  `ZabbixProxyOptions.Version`, because the server never tells a passive proxy its own version.
- **A proxy's autoregistration rows say less than upstream's.** An agent the configuration doesn't know is offered to the
  server's autoregistration with its host name, `host_metadata`, address (its `ip`, or the connection's) and port, at most once
  every 120 seconds unless one of them changes, as Zabbix's proxy offers it. The row carries no DNS name (upstream looks the
  address up), no `HostInterface` and no TLS state, since the listener doesn't hand a handler the connection's; the proxy doesn't
  check the server's TLS settings for autoregistration either. An agent's `active check heartbeat` is taken without a reply and
  not forwarded, so the server doesn't see an active agent's availability through an SDK proxy.
- **A proxy forwards raw values.** The proxies carry what agents and senders send them to the server as it arrived:
  they do no preprocessing, poll nothing themselves (no interface checks, low-level discovery or web scenarios), and
  keep a value's item, time, value and state only. A log item's read position is not kept (an agent's active checks
  are answered with `lastlogsize` and `mtime` 0, so an agent that reconnects reads its log from the start), and a log
  value's metadata (its source, severity and event id) is not forwarded.
- **A proxy in a proxy group doesn't redirect.** Zabbix 7.0 and later can put proxies in a group and spread the group's
  hosts across them, sending each proxy the group's host map. An SDK proxy keeps only the map's revision: an agent or a
  sender that reaches it for a host another proxy of the group monitors is answered as for a host it doesn't know (the
  agent is offered to autoregistration, the sender's values fail) instead of being redirected to that proxy.
- **No rate limiter, and one interval per watch.** Nothing in front of the API limits the request rate per endpoint;
  an application that needs one adds it to the server's pipeline (`AddZabbixClient(...).ConfigureHttpClientBuilder(...)`). The
  standard resilience handler's concurrency limiter admits 1,000 calls at once and queues none: the next call fails at
  once with an `HttpRequestException` whose inner exception is Polly's `RateLimiterRejectedException`
  (`ConfigureResilience(r => r.RateLimiter.DefaultRateLimiterOptions.QueueLimit = …)` changes it). A watch
  plan's interval applies to every node it watches; a node cannot poll at its own interval.
- **An agent's meters are read on its interval.** A push agent sends the values a meter recorded since its last interval when
  the next one closes, or when it stops; a measurement recorded after the stop's close isn't sent. A series, once made, stays until
  its instrument is released, so an instrument whose tags take ever new values reaches its series limit. A key carries the
  instrument's name and not its meter's, so the first instrument to make a key keeps it. The passive agent doesn't answer
  meters, and an agent you construct with `new` has none: `Meters` applies to a builder's or a host's agent.
- **A proxy uplink learns the server's version from `proxy config`.** A refused `proxy data` carries no version, so a
  `ZabbixActiveProxy` pulls configuration first; `Send-ZbxProxyData -Version` sets the version for a one-off send.
- **A plugin shares the agent's process and stays loaded.** `Community.Zabbix.Agent.Plugins` loads each plugin into the
  agent's process, with its account, as Zabbix's loadable modules are: a handler that throws answers not supported,
  but a crash on a thread of the plugin's own ends the process. A plugin is not unloaded; replacing one means
  restarting the process. The check that refuses a plugin other accounts can write or own reads the file mode and owner, so it
  runs on Linux and macOS; on Windows the folder's access list is what keeps it the agent's. Plugins as processes of their own,
  and command items (Zabbix's `UserParameter`), are not provided. Loading plugins rules out native AOT
  ([items.md](../sdk/08-custom-items.md#load-keys-from-plugins)).
- **An attached .NET application gives what its runtime aggregates.** `Community.Zabbix.Agent.DotNet` reads another process
  through its runtime, which gives a histogram's percentiles and, from .NET 8, its count and sum, but not its least, its
  greatest, or its buckets; only the agent's own process, read in-process, gives those. A synchronous up-down counter's level
  counts from the session's start, so work in flight then isn't counted, and a level can read low or below zero. .NET 6 and 7
  give no up-down counters, no histogram count or sum, and no meter prefixes, and let one tool read meters at a time. Before
  .NET 9 the runtime's event counters stand in for its meter, renamed, and a counter's running total starts at the attach,
  not at the process's start. A runtime aggregates for one set of settings, so beside dotnet-counters or dotnet-monitor with
  other settings the agent reads at that tool's pace ([.NET applications](../sdk/10-dotnet-applications.md)).
- **The agent finds .NET applications through its own temporary directory.** It sees the processes whose ports are in its
  `TMPDIR` (on macOS, each user has one) or among the pipes, and only those its account may open. It doesn't reach into other
  containers' file systems through `/proc`, and a runtime configured to connect out to a tool, or behind `dotnet-dsrouter`, isn't
  read. Every connection is the package's own, and a Windows pipe is opened at the identification level only: a pipe's server
  can't act as the agent, and the package speaks only the commands it needs (process information, environment, a session's
  start and stop), so the commands Microsoft's diagnostics client offers beyond them aren't there. The options are read when
  the agent is built; a reload doesn't reach running sessions. The package parses the runtime's event stream with TraceEvent,
  so it isn't AOT-compatible.
- **The .NET applications templates are in Zabbix's 7.0 format.** 7.4 and 8.0 import them as they import any 7.0 export,
  but a 7.0 document can't carry what came after: the Host Wizard's fields (so the templates aren't in 7.4's and 8.0's
  wizard), nested discovery, or 8.0's JSON type of information (the masters are Text, and keep no history). Exported from 7.4
  or 8.0, a template comes out in that version's format, which 7.0 can't import. Zabbix 7.0 gives a discovered application no
  dashboard of its own: the template's dashboard shows every application of the host, a line or a row of graphs each. Before
  .NET 9 the CPU comes from the runtime's `cpu-usage` counter and before .NET 8 the GC pause time from `time-in-gc`, by
  override on the runtime's version, so an application on .NET 9 or later that another tool's session leaves the agent
  reading from its counters has neither. "GC heap has grown for 6 hours" needs six hourly values, so it can't fire in an
  application's first six hours ([.NET applications](../sdk/10-dotnet-applications.md#link-the-template)).
- **The ASP.NET Core templates show what the runtime tracks.** They read ASP.NET Core 8 and later, whose meters they are. An
  attached application's runtime tracks `MaxHistograms` histogram series for the agent, 20 by default, across every histogram
  of every meter it reads, first come first served and never freed: a busy application shows its first few routes until the
  limit is raised, at a cost in its memory and to sharing the runtime's aggregation with other tools. A route's p95 is its
  slowest series' (an upper bound for the route's), a route is a row only once it has served a request in the agent's session,
  and the active requests, connections and queues of an attached application count from the attach, so no trigger reads them.
  One master reads every application, so the template stops whole when the master does, and Zabbix's 29,999 dependent items
  of one master bound it to about 110 routes for each of 50 applications ([.NET applications](../sdk/10-dotnet-applications.md#aspnet-core)).
- **Additions that change no existing call (after 1.0).** Each is a new member beside what exists, so it waits for a measured
  need. A wire client's token is text (`WithToken(string)`, `ZabbixWireClientOptions.Token`), read when the client is built: a
  rotated token needs a new client until a form that asks for the token at each request is added. The standalone builders
  show `Equals`, `GetHashCode` and `ToString` beside their verbs, as Microsoft's host builders do, where EF Core's options
  builders hide them with `[EditorBrowsable]`, which an attribute can do later. `AddPlugins` takes `ZabbixPluginOptions` as an
  instance or a section, read while the agent's registration runs, as an Aspire integration reads its settings; an
  `Action<ZabbixPluginOptions>` form would make them options, which the SDK validates with an `IValidateOptions` of their own, so
  the two come together.
- **The builders' capabilities can be implemented only by the SDK's packages.** `IZabbixConnectionBuilder`,
  `IZabbixResilienceBuilder`, `IZabbixMeterBuilder`, `IZabbixStoreBuilder` and `IZabbixPeersBuilder` each have an internal
  member, which `Community.Zabbix.Proxy` and `Community.Zabbix.Agent` reach through `InternalsVisibleTo` from the packages that
  declare them. Another library can call their verbs on the SDK's builders, but can't implement them or write a verb that
  sets what the internal member sets. It keeps a door open: an interface no one else implements can gain a member after 1.0
  without breaking anyone, and making the member public then changes no call.

## PowerShell

- **`Copy-ZbxHost` does not rewrite a calculated item's formula.** The copy is a configuration export and import under
  the new name; its graph items and trigger expressions are retargeted, but a calculated item whose formula names the
  source host (`last(/web-01/key)`) still names it.
- **An export's secrets are found by their field's name.** `Export-ZbxConfiguration`, `Export-ZbxAgentHost` and
  `Compare-ZbxConfiguration` redact every field the API description marks as a secret (passwords, SNMPv3 passphrases,
  client secrets, tokens). A secret kept in another field is written as the server wrote it: a webhook's or a script
  item's parameter value, or a text macro's value (a secret macro's never is: the API does not return it). YAML is read
  by its block structure, as Zabbix writes it, so a secret field inside a flow collection (`{password: x}`) is refused
  rather than redacted.
- **A few enumeration-like parameters are numbers.** The model keeps these fields as integers, so their parameters
  take the number and their help lists the values: `-AuthenticationType` on items, item prototypes, discovery rules and their
  prototypes (Zabbix gives one number two meanings, by item type: 0 password or 1 public key for SSH, 0 none to 4
  digest for HTTP), `New-`/`Set-ZbxConnector -ItemValueType` and `New-`/`Set-ZbxMediaType -TokensStatus` (bit sets no
  define names bit by bit) and `New-`/`Set-ZbxItem -InventoryLink` (the number of a host inventory field).
- **No commands for the APM objects.** `apmlog.get`, `apmmetric.get`, `apmspan.get` and `apmtrace.get` (8.0) have
  SDK clients (`client.ApmLogs`, …) and no cmdlets: a log record and a metric point carry no id, and a span's or
  trace's id is a hexadecimal OpenTelemetry id, not the decimal id the commands' `-Id` takes.
- **Audit records and HA nodes have CUID ids, not numbers.** Zabbix keys `auditlog` and `ha_node` by 25-character
  CUID strings (`ZBX_TYPE_CUID`), so the model types `AuditId`, `RecordSetId` and `HANodeId` as `string`.
  `Get-ZbxHANode -Id` takes those strings. `Get-ZbxAuditLog` has no `-Id`: it selects by `-User`, `-From`/`-Till` and
  `-Filter` (`-Filter @{ auditids = @('ckr8jg5sa0000k6y5q11vcd2h') }` reads one record).
- **A web scenario's name is unique on its host only.** `Set-` and `Remove-ZbxHttpTest -Name` take a name as every
  `Set-` and `Remove-` does, but two hosts (or a template and the hosts it is linked to) can each have a scenario of that
  name, and such a name is refused as ambiguous: pipe the scenario from `Get-ZbxHttpTest -Host`, or give `-Id`.
  `httptest.get` has no `searchWildcardsEnabled`, so a name is found by a search the command narrows to the exact name.
- **A command retries only as `Invoke-RestMethod` does.** `Connect-ZbxServer` and each command that speaks a Zabbix
  protocol try a call once unless `-MaximumRetryCount` is given, and then wait the same `-RetryIntervalSec` before each
  retry, with no backoff or jitter. What may go again is still the SDK's decision: a write the server may have taken, the
  server's refusal and a refused TLS handshake are never retried, whatever the count.
- **Sessions retry as the SDK does.** An agent or proxy session (`Start-ZbxActiveAgent`, `Start-ZbxActiveProxy`, …)
  retries its configuration and its uploads on the SDK's `Config` and `Upload` pipelines, until it's stopped; no
  parameter tunes them.
- **TLS credentials are files.** The wire commands' `-Certificate`, `-CertificateKey`, `-CertificateAuthority` and
  `-CertificateRevocationList` take PEM files, as Zabbix's own `TLSCertFile`/`TLSKeyFile`/`TLSCAFile`/`TLSCRLFile` do;
  an `X509Certificate2` or a certificate store is not taken: only the SDK's builders take a certificate object, through
  `WithCertificate`. A key given as `-Psk` is held as text by the connection's options for as long as the connection (or
  session) lives.
- **`-AdditionalProperty` with a `$null` value takes the field out of the request**, whatever a named parameter set it to; it
  never sends the API's `null`.
- **A piped hashtable binds nothing.** PowerShell binds by property name from an object's properties, and a
  hashtable's keys are not properties: `@{ Name = 'h1' } | New-ZbxHost` is refused (`InputObjectNotBound`); pipe
  `[pscustomobject]@{ Name = 'h1' }`, or splat the hashtable (`New-ZbxHost @h`).
- **`-Name` brackets are literal.** `Get-* -Name` takes `*` and `?` wildcards; `[` and `]` match themselves, because
  Zabbix names (item keys, `Proxy [name]` triggers) contain them.
- **Dependency conflicts with other modules.** The SDK's types, which scripts name and the commands take, load into the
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
- **The agent commands don't read an agent's configuration file.** `Start-ZbxActiveAgent` and `Start-ZbxPassiveAgent`
  take each setting as a parameter (`-Server`, `-HostName`, the TLS set), so the settings of a `zabbix_agentd.conf` or
  `zabbix_agent2.conf` are typed again in the shell. A C# program reads such a file with `AddZabbixAgentFile`
  ([ADR 0026](../adr/0026-agent-configuration-file-source.md)). A `-Path` on the two commands is a parameter set of its own,
  with a rule for how the file's values and the parameters given beside it combine, and is left for a later release.
- **Only the OTLP export loads in a context of the module's own.** The export and the OpenTelemetry SDK load from the
  module folder's `dependencies/` in a load context of the module's own, so another module's OpenTelemetry, older or newer,
  doesn't conflict with them. Nothing else can move there: a script's type names resolve in the default context only, and
  everything the SDK's types reference is bound where they are ([ADR 0028](../adr/0028-module-load-context.md)).

### Shared assemblies across modules, measured

Measured in `pwsh -NoProfile` 7.6.9 (.NET 10) and 7.7.0 (.NET 11) with the three modules staged by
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
