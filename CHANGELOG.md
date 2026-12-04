<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Changelog

All notable changes to Community Zabbix, the .NET SDK and the PowerShell modules, are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

The first release of the SDK and the modules: a .NET 10 SDK and three PowerShell 7.6 modules for Zabbix 7.0, 7.4
and 8.0. The packages are published as `Community.Zabbix.*`, community software for Zabbix; each assembly is named after
its package (`Community.Zabbix.Sdk.dll`), and the namespaces and telemetry names are `Community.Zabbix.*`.

### Added

- **The API client** (`Community.Zabbix.Sdk`) ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)).
  `new ZabbixClient("https://zabbix.example/", token)` takes an address and a token, a `NetworkCredential` or a
  `ZabbixCredential`; `ZabbixClient.CreateBuilder()` sets more (`WithEndpoint`, `WithToken`, `WithLogin`, `WithCredential`,
  `WithTimeout`, `ConfigureResilience`, `AddResilience`, `ConfigureHttpClientBuilder`, `Configure`, `Bind`, `UseLogging`, `UseTimeProvider`,
  `UseMeterFactory`) and validates it in `Build()`; and `AddZabbixClient("prod")` registers a named client and returns an
  `IZabbixClientBuilder` with the same verbs, written once for both builders, which `IZabbixClientFactory` returns. A client from the container or the
  factory is the container's: disposing it where it's used leaves it running, and the container disposes it. The
  constructors, the builder and the registration build the client through one registration, so its HTTP pipeline and
  resilience are the same whichever way it's made. One generated client per API
  object (`zabbix.Hosts`, `zabbix.Items`, …); the JSON-RPC transport over `IHttpClientFactory` and the standard resilience
  handler (a read is retried on a transient failure, a write only when it never left); API tokens or a session login that renews itself,
  which `LogOffAsync` ends (`user.logout`, as `Users.LogOffAsync`; `user.login` is `Users.LogOnAsync`, which answers a
  `ZabbixAuthenticatedUser`); every call the API answers with a record built by hand answers a record too
  (`Scripts.ExecuteAsync` a `ZabbixScriptExecuteResult` with a webhook's log, `Slas.GetSliAsync` a `ZabbixSliReport`,
  `Tokens.GenerateAsync` the `ZabbixGeneratedToken`s, `Configuration.ImportCompareAsync` a `ZabbixConfigurationComparison`,
  `Users.CheckAuthenticationAsync` a `ZabbixAuthenticatedUser`), a call the API answers with `true` returns a `Task`
  (`Autoregistration.UpdateAsync`, `Users.LogOffAsync`), and a singleton's update answers the names of the parameters it
  changed; `SendAsync(ZabbixApiMethod, JsonElement)` stays the raw path for a call the model doesn't type; the client's options
  are `ZabbixClientOptions`, and a verb and the option it sets share a name (`WithMaxConnectionsPerServer`,
  `WithMaxResponseContentBytes`);
  `ZabbixApiException` with a classified `Kind`.
- **A per-version API model** (`Community.Zabbix.Api`). Every object record, enum, parameter set and request, generated at build
  time from a description extracted from the Zabbix 7.0, 7.4 and 8.0 sources. A member carries the versions that have
  it, and a call the connected server's version does not support throws `ZabbixVersionException` before anything is
  sent. On 8.0 the removed `*.massupdate` methods and `hostinterface.replacehostinterfaces` are emulated. A method is a
  `ZabbixApiMethod`, as an HTTP method is an `HttpMethod`: `ZabbixApiMethod.ConfigurationImport` for each method the model
  knows and `new ZabbixApiMethod("acme.ping")` or `ZabbixApiMethod.Parse` for another, equal in any case;
  `ZabbixApiMethods.Supports(method, version)` and `IsIdempotent(method)` answer for it, and
  `WithTimeout(ZabbixApiMethod.ConfigurationImport, TimeSpan.FromMinutes(5))` sets its timeout. Names are spelled out and a
  two-letter acronym is written in capitals (`EvaluationType`, `LowLevelDiscoveryMacroPaths`, `UserName`, `IP`, `HANodes`,
  `OSFull`); a host's technical name is `HostName` on every record, node and value, and a member is named for what its type
  says rather than its wire name (a host's `DiscoveryKind`, history.get's `ValueType`, a trigger's `Severity`). Every simple
  enum has a zero value, `None` where the API defines none (the server refuses it), and a flags enum's zero is `None`.
- **Typed items** ([ADR 0012](docs/adr/0012-typed-bcl-fluent-api.md)). `ZabbixItemKey<T>` declares a key with its type, and
  reads and writes a value of it as Zabbix carries it (`ParseValue`, `FormatValue`), while `ZabbixItemKey.Parse` reads a key.
  `ZabbixItemKeys` is the typed catalogue of Zabbix's own keys, whose choices are enums of their own (`ZabbixAverageWindow`,
  `ZabbixCpuLoadScope`, `ZabbixFileTypes`, `ZabbixProcessState`, `ZabbixTcpService`, `ZabbixDnsRecordType`, …), with a two-letter
  acronym in capitals (`Host.OSName`, `Cpu.IOWaitPercent`, `ZabbixDnsRecordType.IPv6Address`), siblings' parameters in one order
  and under one name (`Network.IsTcpPortOpen(address, port)`, `Web.Certificate(host)`), and a file system's sizes and inode counts
  as `long`. Sends, reads,
  polls and agents' answers take them, as `key`, and so does `item.create`:
  `zabbix.Items.CreateAsync(hostId, new ZabbixItemKey<ulong>("orders.pending"), ZabbixItemType.Trapper)` creates the item,
  named by its key unless a lambda names it, with the value type the key's type gives (the integer types, `bool` and
  `DateTimeOffset` unsigned, `double`, `decimal` and `TimeSpan` float, text and the rest text). Zabbix refuses a negative value
  for an unsigned item when it arrives, so a key whose values can be negative passes `ZabbixItemValueType.Float`.
- **A fluent API** ([ADR 0012](docs/adr/0012-typed-bcl-fluent-api.md)). `zabbix.Hosts.GetAsync(q => q.Search.VisibleName = "web")`,
  `zabbix.Hosts.CreateAsync("web-02", [groupId])`, `zabbix.Items[id].DeleteAsync()`, `zabbix.Hosts["web-01"].GetAsync()` and
  `zabbix.HostGroups["Linux"].Hosts["web-01"]`. Writes take a lambda, as reads do
  ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)): a create from the fields it requires also takes one for the
  rest, `zabbix.Hosts.CreateAsync("web-02", [groupId], h => h.Tags = [("env", "prod")])`, and every node of an object the API
  updates, by name or by id, has `UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled)`, which fills in the object's id. A
  host's and a host group's node is one type whether its id or its name reached it (`zabbix.Hosts[10084]`,
  `zabbix.Hosts["web-01"]`). A
  request's required fields are `required` members, which its constructor takes, so `CreateAsync(new("web-02", [groupId]) { … })`
  works too, and its other fields have setters; an update's id is required, `graph.update`'s and `graphprototype.update`'s
  included. Nested values need no `new`: a tag or a user macro converts from a pair, and `ZabbixInterface.Agent`, `Snmp`, `Ipmi`
  and `Jmx` make a host's interfaces from an `IPAddress` or a DNS name, the first of each type the main one.
  `zabbix.HostInterfaces.CreateAsync(hostId, ZabbixInterface.Snmp(address))` adds one to a host that exists. Every
  asynchronous member takes an optional `CancellationToken` last, on every overload: `zabbix.Hosts.GetAsync()`,
  `GetAsync(stoppingToken)` and `GetAsync(q => q.Limit = 10, stoppingToken)`
  ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). Public signatures use BCL types: `ulong` ids,
  `DateTimeOffset` times, `DnsEndPoint` nodes, `Func` callbacks, and `NetworkCredential` for a login.
- **Typed values where the API takes text** ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). A get's `Output`, its `Select*`
  options and its `Sort` take the fields of the record they return, a `ZabbixField<TRecord>`, so
  `q.Output = [ZabbixHostFields.HostId]` doesn't compile in an item's query; `ZabbixOutput.Extend` fits every output and
  select, `new ZabbixField<ZabbixHost>("a_new_field")` names a field the SDK doesn't know, and a
  `Zabbix*Fields` class holds the fields of every record an output, a select or a sort names. The sort is one list, each field
  ascending unless it says otherwise, `q.Sort = [ZabbixHostFields.VisibleName.Descending(), ZabbixHostFields.HostId]`, sent as
  `sortfield` and `sortorder`. A get's reply is always its records: its parameters leave out what would change its shape
  (`countOutput`, `groupCount`, `groupBy`, `preservekeys`, a select's `count`), and `CountAsync` counts. An item's, an item
  prototype's and a discovery rule's update interval is a `ZabbixInterval`,
  which converts from a `TimeSpan` (`Delay = TimeSpan.FromMinutes(5)` sends `5m`) and parses macros and flexible and
  scheduling intervals; so is the interval an active agent is assigned (`ZabbixItemAssignment.Delay`) and the one a proxy's
  configuration holds (`ZabbixProxyConfigurationItem.Delay`), and `GetNextCheck` answers when an agent checks it. Every length of time
  the API takes is a `ZabbixDuration`, from a `TimeSpan` (`History = TimeSpan.FromDays(90)` sends `90d`) or a macro: an
  item's history, trends and timeout, a discovery rule's lifetimes, an action's escalation period, a web scenario's and a
  network discovery rule's interval, a proxy's and the settings' timeouts, the housekeeper's periods and the rest. Every port
  is a `ZabbixPort`, from an `int` or a macro: an interface's, a proxy's, a script's, a user directory's and a media type's
  SMTP port. An item's key is a `ZabbixItemKey` on every record that holds one, and a reply keyed by the ids it was asked
  about is keyed by `ulong` (`zabbix.Scripts.GetByHostAsync`). A trapper item's allowed hosts are
  a list of `ZabbixPeer`, each from an `IPAddress`, an `IPNetwork`, a DNS name or a macro, sent as Zabbix's comma-separated
  text, and `ZabbixListenerOptions.ParseAllowedPeers()` reads a listener's list as the same entries. Each reads back what the
  server sends. The PowerShell modules' parameters of these grammars are these types (`-Delay 5m`, `-History 90d`,
  `-InterfacePort 10050`, `-TrapperHosts '10.0.0.0/8,::1'`), bound from the text as the script wrote it, unquoted too;
  a `TimeSpan`, a typed value or a list (`-TrapperHosts '10.0.0.0/8','::1'`) binds as the type.
- **The tree and the watcher.** A host, `zabbix.Hosts["web-01"]` or `zabbix.Hosts[10084]`, its items,
  `host.Items["system.uptime"]`, and host groups answer `GetLatestAsync`, `GetHistoryAsync` and `Watch`; a group's node
  (`zabbix.HostGroups["Linux"]`) also reads, updates and deletes the group, and reaches its hosts by name; a typed read takes
  its key, `host.GetLastAsync(ZabbixItemKeys.Cpu.Load())`; every `Get…Async` throws `ZabbixNotFoundException` when there's
  nothing to return, and its `Find…Async` returns `null`; the `ZabbixWatcher` that `Watch` returns streams the history collected since its last read, and counts its reads as `SucceededPollCount` and
  `FailedPollCount` and what a slow reader lost as `DroppedCount`.
  A client finds a record by id only where the record has an id of its own: history and trends, whose rows share their
  item's id, are read with `GetAsync`.
- **The framed-TCP wire** (`Community.Zabbix.Wire`, a package of its own: an API consumer takes no TLS stack). `ZabbixWireClient`
  sends values, reads an item from an agent and asks a server, with PSK and certificate TLS and the HA node walk.
  `new ZabbixWireClient("zbx-server-01")` takes a server; `ZabbixWireClient.CreateBuilder()` sets more (`WithServer` for the one
  server or HA cluster, which a later call replaces, `WithToken`, which sets `ZabbixWireClientOptions.Token`, the connection
  verbs, `UseLogging`, `UseTimeProvider`, `UseMeterFactory`) and validates it in `Build()`; and `AddZabbixWireClient("prod")`
  registers a named client with the same verbs, written once for both builders, which `IZabbixWireClientFactory` returns, on the
  container's logging, clock and meters ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). The constructors take
  `()`, a server, `(options)` and `(options, loggers, time, meters)`, and a client keeps its own copy of the options it's built
  with. An agent is named by text or by a `DnsEndPoint` (`GetAgentItemAsync(new DnsEndPoint("web-01", 10050), key)`), and
  `ZabbixEndPoint.TryParse(text, out endPoint)` reads a node on the trapper port as `Parse(text)` does. A client from the
  container or the factory is the container's: disposing it where it's used leaves it running, and the container disposes it. `ZabbixWireLink` is
  the connection beneath it, a node list and its TLS shared across clients, whose exchange a caller can wrap or use for a request no
  client models (`AsExchange(ZabbixExchangeOptions.AcceptLargeReplies)` for a proxy's configuration). An agent's reason for a
  refusal is `Error`, on `ZabbixAgentRefusedException` and `ZabbixItemNotSupportedException` as on `ZabbixAgentAnswer`, and
  `ZabbixItemKey.Parse("app.disk.free[/]")` reads a key. Every call takes an optional token last, and the clients' virtual
  members let an application fake them in its tests. A server's replies are records
  ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md), section 5): `GetStatusAsync` answers a `ZabbixServerStatus`
  (the System information counts, the whole installation's and each proxy's), `GetStatisticsAsync` a `ZabbixServerStatistics`
  (`zabbix.stats`: uptime, caches, queues and each process type's utilization, with what differs between a server and a
  proxy kept as the server sent it), `TestItemAsync` takes a `ZabbixItemTestRequest` and answers a `ZabbixItemTestResult`,
  `TestReportAsync` takes a `ZabbixReportTestRequest` and answers each recipient, and `SendAlertAsync` answers a webhook's value
  and log. `SendRequestAsync` sends a request the client has no method for and hands back the raw reply, and
  `ZabbixWireJson.Options` reads and writes the wire's records as the client does.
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
  `UseMemoryStore` and `UseEntityFrameworkStore` choose the store; the connection verbs protect and time the push and the
  active agent's connection and the passive agent's listener. `UseLogging`,
  `UseTimeProvider` and `UseMeterFactory` are on the standalone builders. A health check is added where the host's
  checks are: `services.AddHealthChecks().AddZabbixPushAgent("web-01")`, and `AddZabbixActiveAgent`,
  `AddZabbixPassiveAgent`, `AddZabbixActiveProxy` and `AddZabbixPassiveProxy` for the others, each with the
  `(name, failureStatus, tags)` that Microsoft's own checks take. Every agent and proxy has a `Status`, a
  `ZabbixComponentStatus` whose counters are `DeliveredCount`, `RejectedCount` and `AbandonedCount`, as the trapper's are
  `ReceivedCount` and `FailedCount`. An active and a passive agent of one name answer
  the same items. A send loop with a store between collection and delivery, Zabbix's `ServerActive` grammar with HA
  failover, flexible and scheduling item intervals (`ZabbixInterval`). The classes keep the `()`, `(options)` and
  `(options, loggers, time, meters)` constructors for an application that sets the options itself.
- **Listeners** (`Community.Zabbix.Proxy`) on Kestrel's socket transport: the trapper, the passive agent
  (`ZabbixPassiveAgent`), the active and passive proxy (`ZabbixActiveProxy`, `ZabbixPassiveProxy`), and the connector
  endpoint (`MapZabbixConnector`). Every listener requires an explicit `AllowedPeers` list.
  `ZabbixListener.CreateBuilder()` builds a listener of your own on the socket transport (`ListenAnyIP(port)` or
  `Listen(endPoint)`), with `OnRequest` for a handler and `OnConnection` for a conversation, and validates it in `Build()`; `AddZabbixListener("edge")`
  registers one as a hosted service and returns an `IZabbixListenerBuilder` with the same verbs, written once for both. A
  listener's builder and a passive agent's take the connection verbs (`WithPsk`, `WithCertificate`, `WithTimeout`,
  `WithCompression`), which set the listener's options. `StartAsync` binds the port and accepts, and `StopAsync` stops; the
  host's lifecycle phases are the `IHostedLifecycleService` interface's, implemented explicitly. Its constructors take a
  transport of your own.
- **Proxies** ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). `ZabbixActiveProxy.CreateBuilder("proxy-01")` and
  `ZabbixPassiveProxy.CreateBuilder("dmz-proxy")` build a proxy on a container of its own, validated in `Build()`, and
  `AddZabbixActiveProxy("proxy-01")` and `AddZabbixPassiveProxy("dmz-proxy")` register the same classes and return a builder
  with the same verbs. `WithServer` sets the one server or HA cluster an active proxy reports to, as Zabbix's `Server` does
  (`ZabbixProxyOptions.Server`, Zabbix's spelling): a later call replaces it, and a comma is refused, as Zabbix refuses one;
  `WithVersion` sets the version announced, a `System.Version` or Zabbix's spelling (`"8.0.0rc1"`), which a passive proxy
  requires; `WithPsk` sets the proxy's own key as bytes, and the other connection verbs its certificate and deadline: an active
  proxy connects to its server with them, and a passive proxy's trapper takes its server's connections with them; `OnTask`,
  `OnConfiguration` (a `ZabbixProxyConfigurationVerdict` accepts or refuses a configuration) and `OnStatistics` (given a
  `ZabbixProxyStatisticsRequest`) set what answers the server, and `AddProvider` adds a page of the application's own values.
  The verbs a passive agent, a push agent or a listener has mean the same on a proxy and are written once for all of them:
  `AllowPeer` and `AllowPsk` on every builder of a listener (`IZabbixPeersBuilder`), `UseStore`, `UseMemoryStore` and
  `UseEntityFrameworkStore` on a push agent's and a proxy's; a push agent's trapper is `WithTrapper(t => t.ListenAnyIP(10051))`
  and a proxy's opens with the `Listen…` verbs on its builder; a push agent's trapper intake holds the agent's `MaxItems`. Both proxies
  have `Status`, `IsHeld` and `Store`, and an active proxy its `Session` and `Listener`. The proxies keep the `()`,
  `(options)` and `(options, loggers, time, meters)` constructors for an application that sets the options itself. `ZabbixTrapper` and
  `ZabbixTrapperSource` take `(…, loggers, time, meters)`, `ZabbixPassiveCheckResponder` takes `(items, options, loggers,
  time)`, and `ZabbixProxyUplink` takes `(exchange, proxyName, options, loggers, time, meters)`, its session and version in a
  `ZabbixProxyUplinkOptions`, and asks for the configuration after the one held with `GetConfigurationAsync`; the
  listener's and the trapper source's lifecycle methods take an optional token. A proxy's records take the API's enums
  (`ZabbixHostStatus`, `ZabbixItemStatus`, `ZabbixItemType`, `ZabbixItemValueType`, `ZabbixSeverity`,
  `ZabbixAvailability`), and a configuration row's `Mode` chooses an active or a passive proxy. Each record declares its
  properties, takes a constructor of camelCase parameters, and types what it carries: a time is a `DateTimeOffset`, a
  length of time a `TimeSpan` or a `ZabbixDuration` (`ZabbixProxyConfiguration.AgentTimeout`), an address an
  `IPAddress` (an auto-registration's `IP`), a TLS mode a `ZabbixTlsConnectMode`, and a backlog a `ZabbixProxyBacklog`
  (`ZabbixProxyDataRequest.More`). A server's reply carries its tasks as `ZabbixProxyResponse.Tasks`, and a connector's
  value is the text `history.get` answers. `ZabbixProxyUplink.UploadAsync(page, backlog, proxyDelay)` takes a
  `ZabbixProxyBacklog` and a `TimeSpan`, and a `ZabbixProxyDataPage` takes its values, all five lists, or an initializer.
- **One set of connection verbs** ([ADR 0013](docs/adr/0013-builders-verbs-and-typed-values.md)). The builders of the wire
  client, the push, active and passive agents, the listener and the active and passive proxies, standalone and registered,
  are an `IZabbixConnectionBuilder`, and `ZabbixConnectionBuilderExtensions` writes their verbs once: `WithPsk(identity, key)` with the
  key as bytes, `WithCertificate` with PEM files or with an `X509Certificate2` and the authorities to trust, which `SslStream`
  presents and trusts as it does the files' (the application keeps owning the certificate), `WithPeerCertificateIssuer` and
  `WithPeerCertificateSubject`, `WithTimeout` and `WithCompression`. One TLS mode, `ZabbixTlsConnectMode` in
  `Community.Zabbix.Abstractions`, is the API's `tls_connect` and the wire's `ZabbixTlsOptions.Mode`; `Psk` is the one spelling
  of a pre-shared key (`WithPsk`, `AllowPsk`, `ZabbixTlsConnectMode.Psk`, `ZabbixTlsAcceptModes.Psk`, and a listener's
  `AllowedPsks`).
- **Connection policies on Polly** ([ADR 0014](docs/adr/0014-connection-resilience.md)). Every connection the wire client,
  the push and active agents and the active proxy make to a server retries on a Polly pipeline of its role, registered with
  `AddResiliencePipeline` under a `ZabbixPipelineKey` (the component, its name, the role and the destination): `Request`
  for the wire client's calls (three retries from 2 seconds, within 30 seconds), `Config` for `active checks` and
  `proxy config` (until the server answers, from 2 to 60 seconds, as Zabbix's agent backs off, instead of at the next
  tick), and `Upload` for `sender data`, `agent data` and `proxy data` (until delivered, from 0.5 to 30 seconds). The HA
  node walk stays inside each attempt. A request no node received is retried, and a committed one only when it's a read or
  the server drops the repeat, so a `sender data` frame, an `alert.send` or an `item.test` the server may have received is
  never sent twice; a TLS handshake either end refused (a certificate, a pin or a pre-shared key that doesn't match, an
  `AuthenticationException`) isn't retried on `Request`, where the next attempt would meet the same refusal.
  `ConfigureResilience` tunes the pipelines through `ZabbixResilienceOptions` (a `ZabbixPipelineOptions`
  for each role: Polly's `RetryStrategyOptions` and a `TotalTimeout`), the component's `Resilience`, which `Bind` reads and
  which reloads while the component runs; `AddResilience` adds a strategy inside the retry; both are on every builder that is an
  `IZabbixResilienceBuilder`, and a caller's `ShouldHandle` narrows the gate and never widens it. `Build()` builds each
  pipeline once. `ZabbixSendOptions` carries no retry settings: a send loop retries on `Resilience.Upload`, which
  `ZabbixSendLoopContext.Resilience` carries, and drops a batch its retries run out on (event 3108). An active proxy's pull
  has 600 seconds once connected. The API client's gate is the same join: a `Retry.ShouldHandle` given to its
  `ConfigureResilience` narrows the read-only gate instead of replacing it, a write that never left (a name resolution,
  connection or TLS failure) is retried, and its `AddResilience` adds a strategy inside the standard handler. Polly logs
  these pipelines' retries at `Debug`, under `{component}.{role}` names, and counts them on its meter, `Polly`.
  `Community.Zabbix.Wire` takes `Polly.Core` and `Polly.Extensions`, and `Community.Zabbix.Agent` no longer takes
  `Microsoft.Extensions.Resilience`.
- **Every entry point without a container** ([ADR 0007](docs/adr/0007-container-free-runners.md),
  [ADR 0010](docs/adr/0010-agent-proxy-client-classes.md)).
  `new ZabbixClient("https://zabbix.example/", token)` takes the frontend's address
  (`ZabbixClientOptions.GetApiEndpoint` appends `api_jsonrpc.php`, in `AddZabbixClient` and a bound configuration too), and
  `ZabbixClient.CreateBuilder()` takes a logger factory and a clock (`UseLogging`, `UseTimeProvider`); a `NetworkCredential`
  logs in with a session.
  `ZabbixWireClient`, the agents' `AddServer`, and the wire client's and the active proxy's `WithServer` read `host` or
  `host:port`. Every agent and proxy derives from `ZabbixComponent`, one lifetime with no host: `StartAsync`, `StopAsync`,
  `RunAsync`, `DisposeAsync` and `StopTimeout`. An agent or a proxy from the container is the container's: a caller's
  `DisposeAsync` leaves it running, and the container stops and disposes it. A constructor only captures and `Options` is read at start, where
  `StartAsync` throws `InvalidOperationException` saying what to set; the `(options, loggers, time, meters)` constructor
  takes the application's logging, clock and meters. An agent's builder starts what its container hosts, such as a
  trapper, after the agent and stops it before. The PowerShell modules' agent sessions build the same classes with their
  builders.
- **Your application's metrics** ([ADR 0015](docs/adr/0015-dotnet-measures-as-items.md)). The push and the active agent are
  `IMetricsListener`s named after themselves: `AddMeter("Orders", "Microsoft.AspNetCore.Hosting")` adds Microsoft's metrics
  rules for the agent, and `EnableMetrics`, `DisableMetrics` and the `Metrics` configuration section add and remove meters.
  An instrument's name is the item key, and its tags are the key's parameters in one order: the order
  `Meters.Instruments` declares, else the one Microsoft documents for its built-in instruments, else the names sorted, a
  missing tag empty. A counter gives its running total, a gauge and an observable instrument what they last said, and a
  histogram its `.count` and `.sum`, its interval's `.min`, `.max`, `.p50`, `.p95` and `.p99`, interpolated within its
  buckets as Zabbix's `bucket_percentile` does, and with `Buckets` each bucket's running count, `.bucket[le,…]`. A push agent
  sends them every `Meters.Interval` (30 s) and once more when it stops, and an active agent answers them from its last
  interval after the keys its `Items` holds. `dotnet.meter.discovery[<meter>,<instrument>,<rows>]` answers a row per
  series for discovery rules, which a push agent sends to trapper rules when the rows change and hourly. An instrument
  makes at most `MaxSeriesPerInstrument` series (100); `ConfigureMeters` and a `Meters` section set the options, and
  `zabbix.agent.meter.dropped` counts the measurements an agent drops. Events 3011 to 3019.
- **The host's .NET applications** (`Community.Zabbix.Agent.DotNet`, [ADR 0016](docs/adr/0016-dotnet-application-monitoring.md)).
  `AddDotNetApplications("orders-*")` on an active or passive agent's builder answers for the other .NET processes on its
  host, from .NET 6, and its own, with no code in them: `dotnet.app.discovery` finds each by its diagnostics port and names it
  by its `OTEL_SERVICE_NAME`, else its entry assembly; `dotnet.app.metrics[app]` gives every instrument and series as one
  JSON document for dependent items' JSONPaths; `dotnet.app.info[app]` the process, its runtime, its GC settings and its
  session; `dotnet.app.running[app]` `1` while an application of that name runs and `0` once it has exited or when the agent
  knows none, without a session; `dotnet.app.get[apps,excluded,meter…]` every application whose name matches the first .NET
  regular expression and not the second, with its instruments of the named meters, as one JSON array, its patterns built once
  and matched within a second, its meters only filtering what the agent reads; `dotnet.metric[app,instrument,tag…]` one value;
  and `dotnet.metric.discovery[app,instrument,rows]` the series' rows. The agent reads the runtime's measures (its event counters before .NET 9, under the .NET 9 instruments' names),
  ASP.NET Core's and HttpClient's meters, and the meters `MeterNames` adds, through a session that starts with the first key
  naming an application and ends when it exits or goes unasked for an hour, shared with dotnet-counters and dotnet-monitor
  from .NET 8 when their settings match. `ConfigureDotNetApplications` and `AddDotNetApplications(section)` set the
  options, `ZabbixDotNetApplicationOptions`, whose `Meters` are the options an agent's own meters take, at 10 s, and whose
  `MaxHistograms` and `MaxTimeSeries` (20 and 1000, validated) are the series an attached runtime tracks for the agent. Read-only
  and local: every command to a port is its own client's (the process's facts, its environment, CollectTracing2 or 3 and
  StopTracing), a Windows pipe is opened at the identification level so its server can't act as the agent, no environment
  variable but `OTEL_SERVICE_NAME` is decoded, and Microsoft's diagnostics client is a banned symbol. Not AOT-compatible
  (TraceEvent). Events 8000 to 8204.
- **Zabbix templates for .NET applications** (`templates/dotnet-applications/`, [ADR 0016](docs/adr/0016-dotnet-application-monitoring.md)):
  ".NET applications by SDK agent" and ".NET applications by SDK agent active", in Zabbix's 7.0 export format, which 7.0, 7.4
  and 8.0 import, and attached to each release. A discovery rule on `dotnet.app.discovery` gives each application its CPU and
  memory, the GC's collections, pause time, heap and allocation rate, the thread pool's threads, queue and throughput, lock
  contentions, exceptions, JIT and assemblies as dependent items of `dotnet.app.metrics`, its facts from `dotnet.app.info`,
  and its State from `dotnet.app.running`; triggers for thread-pool starvation, a high GC pause time, an exception spike, a
  heap that has grown for six hours, a restart and an application that goes, their thresholds `{$DOTNET.*}` macros an
  application's name can give a context; overrides that read .NET 6 to 8's `cpu-usage` and `time-in-gc` counters; and a
  dashboard. Generated from the package's keys by `tools/regenerate-templates.sh`.
- **Zabbix templates for ASP.NET Core** (`templates/aspnetcore/`, [ADR 0016](docs/adr/0016-dotnet-application-monitoring.md)):
  "ASP.NET Core by SDK agent" and "ASP.NET Core by SDK agent active", in the same format, attached to each release, for ASP.NET
  Core 8 and later. One master on `dotnet.app.get` reads every application's ASP.NET Core and Kestrel instruments, and two
  dependent rules discover the applications and their routes from it: each gets its requests and 5xx responses per second, its
  mean requests in progress and a p95 duration, an upper bound for the route's, and each application its active requests and
  Kestrel's connections, queues and rejections; triggers on the 5xx share and the mean duration of each application and route,
  their thresholds `{$ASPNETCORE.*}` macros with the application or `application:route` as context, on Kestrel rejecting
  connections, and on the runtime's limits leaving series unread; and a dashboard. They link beside the .NET applications
  templates on one host, sharing their four `{$DOTNET.*}` macros.
- **Discovery data** (`ZabbixDiscovery`, in `Community.Zabbix.Abstractions`): rows of LLD macros written as Zabbix reads them,
  a macro's name checked, `null` written as an empty string, read back from the array or the `{"data":[…]}` form, and
  answered by a typed key, `ZabbixItemKey<ZabbixDiscovery>`.
- **Item providers and plugins** ([ADR 0008](docs/adr/0008-item-providers-and-plugins.md),
  [ADR 0010](docs/adr/0010-agent-proxy-client-classes.md)). `ZabbixItemProvider` in
  `Community.Zabbix.Abstractions` lists a set of keys and answers them, so a library implements keys against the
  contracts alone. The active and the passive agent each own one table of keys, `Items`, a `ZabbixItemDictionary`: `Add`
  takes an answer that gives text, a typed key's delegate, or a provider, and refuses a name held; the indexer
  replaces; and at start the built-in keys fill the names left free. `Items.Add` and `Items.Register`
  return `Items`, and `Items.Register(items => items.AddPlugins(section))` loads plugins into a running agent. A key name is one provider's. The builders' `AddItem` and `AddItems` register the same, written once for
  both agents over `IZabbixItemsBuilder`, and `AddItem` replaces a provider's key. `Community.Zabbix.Agent.Plugins` loads providers
  from a folder the configuration names (`AddPlugins(section)`, or `AddPlugins(options)` with the plugins' settings beside the
  `ZabbixPluginOptions` that name the folder and the `Assemblies`): only listed plugins, each in a load context of its own,
  refused when another account can write its files; the agent module's sessions take `-Plugin`, `-PluginPath` and
  `-PluginSetting`. `ZabbixItemDictionary.AnswerAsync` answers a key as an agent would, without a server, as
  `Test-ZbxAgentItem` does.
- **Bundled items** ([ADR 0009](docs/adr/0009-bundled-items.md)). Every active and passive agent answers Zabbix's own
  keys with Zabbix's parameters and values, from the .NET libraries, on Linux the kernel's own files, and a short
  list of operating system calls: the system's names, time, processors, memory, swap and kernel limits, processes, file
  systems, their inodes and block devices, files, their owners and types, and directories, network interfaces, sockets
  and service checks, DNS queries of any record type to any server, `zabbix.stats`, web pages and
  `web.certificate.get`, in public providers by family (`Community.Zabbix.Items`), below every other key
  ([docs/guides/bundled-items.md](docs/guides/bundled-items.md) lists each key's platforms). `system.cpu.util`,
  `proc.cpu.util` and the per-second `vfs.dev` types are sampled once a second, from a key's first request until it goes
  unrequested. `KeyRules` on both agents'
  options are Zabbix's `AllowKey` and `DenyKey` lines (`ZabbixKeyRules`), `system.run` denied unless allowed, and
  `IncludeBundledItems = false` leaves the bundled keys out; the agent module's sessions take `-KeyRule` and `-NoBundledItems`.
- **Stores** (`Community.Zabbix.Agent`). `ZabbixStore<T>` is a `ChannelWriter<T>` and an `IAsyncEnumerable<T>` with an
  acknowledged face, which sheds as its policy's `FullMode` says, the channel's own `BoundedChannelFullMode`, as an agent's, a
  proxy's and a watch plan's `FullMode` does; `ZabbixMemoryStore<T>`, and `ZabbixEntityFrameworkStore<T>` on EF Core (`Community.Zabbix.Agent.Storage.EntityFrameworkCore`, tested on
  SQLite and PostgreSQL, and chosen with `UseEntityFrameworkStore`), which keeps a leased batch until the server acknowledges
  it. `DrainAsync` and `ZabbixSendLoop.RunAsync` run the send loop without an agent, each with an optional token. A
  `ZabbixSendOutcome` says what became of a batch, and a `ZabbixStoreDropReason` says why a store didn't keep a
  record, as the `zabbix.store.reason` tag of `zabbix.store.dropped` spells it. A store takes `(policy, loggers, time,
  meters)`, its name in its policy (`ZabbixStorePolicy<T>.Name`), and so does `UseStore`'s delegate; it follows the async
  dispose pattern (`DisposeAsync` calls the protected virtual `DisposeAsyncCore`), and a durable store counts what the server
  took with `OnAcknowledged`. `ZabbixSendLoopContext` carries the send loop's batch options, logger, clock and progress.
- **Configuration.** `AddZabbixClients`, `AddZabbixWireClients`, `AddZabbixAgents` and `AddZabbixProxies` bind API
  clients, wire clients, agents and listeners from any configuration source.
- **Telemetry.** Activity sources and meters named under `Community.Zabbix.` (one subscription, `Community.Zabbix.*`), durations in
  seconds, the OpenTelemetry RPC conventions; every log event a `[LoggerMessage]` with a fixed id; secrets and item keys
  (whose parameters can carry a credential, `ZabbixDataClassifications.ItemKey`) classified, and the SDK's redactor for each
  class set on the application's own redaction builder: `services.AddRedaction(r => r.SetZabbixRedactors())`, which leaves
  `EnableRedaction`, the logger's options and the fallback to the application.
- **The `Community.Zabbix` module.** 265 cmdlets over `Community.Zabbix.Sdk` and `Community.Zabbix.Wire`: a per-runspace connection context (`Connect-ZbxServer`,
  `Get-ZbxContext`), generated `Get-`/`New-`/`Set-`/`Remove-` cmdlets for every API object, the `Set-` and `Remove-` and
  every command that acts on the objects it is given told which objects by `-Name`, by `-Id` or by the pipeline as a
  `Get-` is, the fields the server requires mandatory on a `New-`, another object named by its name, its id or the object
  itself, a user name and password also taken as one `PSCredential` (`-Credential`, `-IpmiCredential`, `-BindCredential`,
  `-HttpCredential`), `-Filter` taking the typed
  `.get` parameters, `-AdditionalProperty` on every `New-`/`Set-`, hashtables that bind to any request record, name wildcards,
  `ShouldProcess` on every change, the `Send-ZbxData`, `Get-ZbxAgentItem`, history, watch, export and import commands, format views, and
  help with examples and six `about_` topics (and `about_Community.Zabbix.Agent` in the agent module). The
  modules program against the SDK's public API, as an application does; beyond it they share only the telemetry and
  error-type plumbing of `Community.Zabbix.Diagnostics`.
- **Frontend page links.** `ZabbixFrontend` (`client.GetFrontendAsync()`) gives the web frontend's page of any API
  object (`UriFor(host)`, `UriFor(item, ZabbixPageView.Graph)`, `UriFor(new ZabbixPageTarget(kind, id))`) by the
  routes of the server's own version, read from the 7.0, 7.4 and 8.0 frontend sources and opened in each version's
  frontend by a live test; every record with a page implements `IZabbixFrontendPage`, which `UriFor` takes;
  `ZabbixClientOptions.FrontendUri` names a frontend that is not at the API's address.
  `Show-ZbxPage` opens the page of each piped object in the browser, or writes its address (`-PassThru`).
- **A model with a pinned provenance.** `tools/zabbix-sources.lock` pins the Zabbix commits the API model is extracted
  from (the release tags 7.0.32, 7.4.16 and 8.0.0); `tools/regenerate-schema.sh`
  reproduces `schema/zabbix-api.json` from them byte for byte, and the `schema-drift` workflow checks it weekly and on
  every pull request that changes the model, the extractor or the pin.
- **TLS on every wire command.** `Send-ZbxData`, `Get-ZbxAgentItem`, `Get-ZbxQueue`, `Get-ZbxServerStatus`,
  `Test-ZbxItem`, `Test-ZbxExpression`, `Test-ZbxMediaType`, `Send-ZbxProxyData`, `Receive-ZbxProxyConfig`,
  `Start-ZbxActiveProxy` and `Start-ZbxActiveAgent` take one parameter set named after Zabbix's
  configuration: `-Tls` (`TLSConnect`, a `ZabbixTlsConnectMode`: `Unencrypted`, `Psk`, `Certificate` or `cert`),
  `-PskIdentity`, `-Psk` (a `SecureString` or a key file), `-Certificate`,
  `-CertificateKey`, `-CertificateAuthority`, `-CertificateRevocationList`, `-ServerIssuer` and `-ServerSubject`; the
  listeners `Start-ZbxPassiveAgent` and `Start-ZbxPassiveProxy` take the same credentials with `-TlsAccept`, which
  defaults to the kinds the credentials given allow. `Connect-ZbxServer` takes the same set for its trapper
  (`-TrapperTls`, `-TrapperPsk`, …), used by every command that reaches the trapper and is given none.
- **Retries as `Invoke-RestMethod` takes them.** `Connect-ZbxServer` and every command that calls a server once over a
  Zabbix protocol (`Send-ZbxData`, `Get-ZbxAgentItem`, `Get-ZbxQueue`, `Get-ZbxServerStatus`, `Test-ZbxItem`,
  `Test-ZbxExpression`, `Test-ZbxMediaType`, `Send-ZbxProxyData`, `Receive-ZbxProxyConfig`) take `-MaximumRetryCount`
  (0 by default: the call is tried once, so a failure is reported at once) and `-RetryIntervalSec` (5 by default, from 1 to
  86400): that many retries at a constant interval, within what the SDK's gates allow, so a write the server may have taken
  is never sent twice. `Connect-ZbxServer`'s apply to the connection's API requests; with them, `-TimeoutSec` bounds each
  try. `-Verbose` shows each try. Agent and proxy sessions keep the SDK's `Config` and `Upload` pipelines.
- **`Disconnect-ZbxServer` logs a login session out** (`user.logout`) before it returns.
- **The `Community.Zabbix.Agent` module** (requires the same version of `Community.Zabbix`): active and passive agent sessions with scriptblock
  item handlers, registered and unregistered while a session runs (`Unregister-ZbxAgentHandler` gives a key back the
  answer its scriptblock replaced), and agent-host provisioning.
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
- **Test tiers** (`docs/TESTING.md`). Tests are marked `Scope=Repository` (they read only the repository, and CI runs them
  once, on Linux), `Category=Slow` and `Category=Process`; `dotnet test --solution Zabbix.slnx -p:ZabbixInnerLoop=true`
  leaves out the slow ones and those that start a process. Each suite's floor is the exact number it executes on each
  system. Every push and pull request builds on three systems (Release on Linux, which packs that build) and runs a live
  smoke against Zabbix 8.0; the full live matrix runs nightly when `main` moved, and on demand.
- **Build gates.** Every asynchronous member takes an optional cancellation token last, on every overload (ADR 0013,
  section 6), so the libraries suppress RS0026 and RS0027 for it, with that reason; the conformance tests hold the rest of
  what the two rules held, generated members and hand-written ones alike: no other parameter of an overload is optional unless
  it's on the one longest overload, and a public constructor takes no default argument, its shorter forms being overloads of
  their own that call the longest. A public parameter of every package below the modules is camelCase, a record's
  constructor's too, so a record declares its properties rather than a positional parameter list, and no builder of a
  connection, a listener's and a passive agent's included, declares a connection verb of its own.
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
  `ZabbixProxyConfiguration.Merge`, `ZabbixItemKey.TryParse` and `ZabbixListenerOptions`'s validation, which are kept below it.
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
- **Samples for Windows' own sources, a directory, and proxies of your own** ([samples](samples/README.md)).
  `PerfCounters` answers a performance counter category's instances as discovery rows, and its counters as one JSON
  document for dependent items. `WindowsServices` answers the services as discovery rows and states, and restarts a listed
  service when Zabbix runs `restart-service <name>` as a remote command: off without a list, exact `AllowKey` lines and a
  fixed grammar, no shell, never under running dependents, its own 60-second budget, one restart at a time, a 5-minute
  cooldown, over the host's pre-shared key, and an audit line per command. `WmiQueries` answers named WMI queries, on this
  machine or another over DCOM. `LdapDirectory` answers a directory's named searches on every system, and Active
  Directory's replication failures on Windows, answering elsewhere which system answers that key. `CustomProxy` is an
  active proxy that discovers sites from an inventory of its own, checks each discovered item on its interval and uploads
  the values, and its `--setup` creates the proxy, the host, the rule and the prototypes through the API;
  `PowerShellProxy` is the same proxy as a PowerShell session. The Windows samples build on every system, their types
  marked `[SupportedOSPlatform("windows")]` behind a check CA1416 holds. Their tests run in `Zabbix.Tests`, on Windows
  for the Windows types, and both proxies run against the lab's servers in the smoke and the nightly.
- **A proxy, a client certificate and the handler itself, on the API client's builder.** `WithProxy`,
  `WithClientCertificate` and `ConfigureSocketsHttpHandler` change the client's own `SocketsHttpHandler` after its
  settings, so the pooled connection lifetime, the redirect rule and the connection cap stay. A primary handler given
  through `ConfigureHttpClientBuilder` takes over connection lifetime and DNS, and its documentation now says so.
- **A health check for the API client.** `services.AddHealthChecks().AddZabbixClient("prod")` answers from the
  client's own calls of the last 30 seconds and probes an idle client with `apiinfo.version`, which sends no
  credential and prolongs no session. A failure reports the registration's `FailureStatus`. `Zabbix.Sdk` references
  `Microsoft.Extensions.Diagnostics.HealthChecks`.
- **What the validator refused, as data.** `ZabbixApiException.ParameterPath` and `Reason` are read from the
  validator's `Invalid parameter "/2/interfaces/1/ip": …`, and `Error` is the error object as the server sent it,
  its `debug` included.
- **`[StringSyntax(Uri)]`** on the API client's string endpoint parameters.
- **`services.AddZabbixConnector(…)`** registers a connector's options, named and reloadable, from code or a
  configuration section. `MapZabbixConnector(pattern, sink)` reads them for each request, so a rotated token needs no
  restart. Mapping without the registration throws, naming it, and options that say no one may post fail at start and
  at mapping.
- **`MapZabbixConnector` takes a handler**, `(records, ct) => …` or `(TService service, records, ct) => …` with a
  service from the request's scope. It answers 200 once the handler returns and 503 when it throws (event 6304).
- **Handlers take a service.** `OnTask`, `OnStatistics`, `OnQueue`, `OnConfiguration`, `OnRequest` and `AddProvider`
  take a delegate whose first parameter is a service from the container, resolved per call in a scope that ends when
  the handler returns. A missing service fails the start, naming the service and the verb.
- **A door on the host builder for every component.** `builder.AddZabbixClient("prod")`, `AddZabbixWireClient`,
  `AddZabbixPushAgent`, `AddZabbixActiveAgent`, `AddZabbixPassiveAgent`, `AddZabbixActiveProxy`,
  `AddZabbixPassiveProxy` and `AddZabbixListener` extend `IHostApplicationBuilder` and return the same builder as
  their `Services` forms. Each binds its row of the `Zabbix` document, then `ConnectionStrings:{name}` where it
  connects to one server, then the verbs you chain. A component left with no server fails at start, naming both
  places. No health check or telemetry is added (ADR 0017).
- **`AddZabbixClients()`, `AddZabbixWireClients()`, `AddZabbixAgents()` and `AddZabbixProxies()` on the host builder**
  register every row of their sections through those doors, so each row's connection string applies.
- **`Bind` takes a section path** of the host's configuration, `Bind("Zabbix:PushAgents:web-01")`, bound so a reload
  reaches the options monitor. `ZabbixConfigurationSections.Listeners` names a `Zabbix:Listeners:{name}` row.
  `Community.Zabbix.Sdk` and `Community.Zabbix.Wire` reference `Microsoft.Extensions.Hosting.Abstractions`.
- **`Set-ZbxContext`** makes a connected server the current one, by name or by the connection object. After
  `Disconnect-ZbxServer` closes the current server no other becomes current, so a command meant for one server never
  reaches another; the `ZabbixNotConnected` message now names the servers still connected and `Set-ZbxContext`.
- **`[Community.Zabbix.PowerShell.ZabbixReference[...]]` casts** from a name, an id, the object or a row carrying the
  id (`ZabbixReferenceConverter`), so a script function can declare the type a command's syntax shows.
- **Read records have a default key property**, their name or else their id, which a bare `Sort-Object`,
  `Group-Object` or `Compare-Object` uses.
- **Samples for the host's doors.** `samples/MinimalApi` reads hosts through a keyed `ZabbixClient` from
  `builder.AddZabbixClient("prod")`, maps a connector whose handler takes a service, and reports the client's health
  at `/healthz`. `samples/PushWorker` registers a push agent with `builder.AddZabbixPushAgent`: it sends a meter and
  an item, and reads its server from a connection string.
- **A sample test project and a testing guide.** `samples/ClientTests` tests code that uses the clients without a
  server: it fakes `ZabbixClient` by subclass, answers its HTTP calls through `ConfigureHttpClientBuilder`, and runs
  `ZabbixWireClient` over an exchange. [Test code that uses the SDK](docs/guides/testing.md) shows the three seams.
- **A listener's health check.** `services.AddHealthChecks().AddZabbixListener("intake")` adds
  `zabbix-listener-{name}`: healthy while the listener accepts connections, and `failureStatus` otherwise. It takes
  `name`, `failureStatus`, `tags` and `timeout`, as the other checks do.
- **Peers verbs on the connector's options.** Inside `AddZabbixConnector(options => …)`, `AllowPeer(IPNetwork)`,
  `AllowPeer(IPAddress)` and `AllowPeer(string hostName)` write what a listener's `AllowPeer` writes.
- **A package smoke before publishing.** `tools/Test-ZbxPackages.ps1` and `tests/probes/Zabbix.PackageSmoke` restore
  and build against the nine packed packages from a local feed, and check that each package holds its readme, icon,
  notices and SBOM. CI and the release run them after the pack.
- **The PowerShell Gallery's checks in CI.** `Test-ModuleManifest` and PSScriptAnalyzer's PSGallery rules run on the
  staged modules, the help scripts, the proxy sample and the tools (`tools/Test-ZbxScriptAnalysis.ps1`).
- **A PowerShell 7.7 job.** The module is staged, imported and run in a fresh pwsh 7.7 on .NET 11. INSTALL.md names
  the supported versions: .NET 10 and 11, PowerShell 7.6 LTS and 7.7.
- **A trimming and native AOT statement** in FEATURES and in each package's readme. The AOT probe roots every
  compatible library whole.
- **A select's field list is checked against what the server takes.** A `Select*` option given a field the select
  doesn't take throws `ArgumentException` before anything is sent, naming the field and the fields it takes. Where
  the list differs between versions, the server's version is read first. `ZabbixApiMethods.TryGetOutputFields`
  returns the list, and each `Select*` member and `-Select*` switch documents it.
- **Obsolete members have their own warning ids.** A field Zabbix deprecates is `[Obsolete]` with `ZBX1001` and
  names the member to use instead; a renamed member's old name has `ZBX1002`. Each id links to its page, so code
  that must keep a deprecated field can switch off that id alone.
- **The values with a text form parse and format as `IPAddress` does.** `ZabbixPort`, `ZabbixDuration`, `ZabbixInterval`,
  `ZabbixPeer`, `ZabbixItemKey` and `ZabbixApiMethod` implement `IParsable<T>`, `ISpanParsable<T>`, `ISpanFormattable`,
  `IUtf8SpanParsable<T>` and `IUtf8SpanFormattable`, and have the public `TryFormat(Span<char>, out int)`,
  `TryFormat(Span<byte>, out int)`, `Parse(ReadOnlySpan<byte>)` and `TryParse(ReadOnlySpan<byte>, out T)` that
  `IPAddress` has. A generic method `where T : ISpanParsable<T>, ISpanFormattable` takes each of them.
- **`ZabbixApiMethod.TryParse` and `Parse(ReadOnlySpan<char>)`.** A method name is read without an exception, and a
  method the SDK describes comes back as its member, spelled as the member is.
- **`ZabbixEndPoint` reads a span of characters.** `Parse(ReadOnlySpan<char>)`, `Parse(ReadOnlySpan<char>, int)` and the
  two `TryParse` twins sit beside the string forms and answer as they do.
- **`History.PushAsync` takes values.** `PushAsync(IEnumerable<ZabbixValue>)` sends each value as its `host`, `key`,
  text `value`, `clock` and `ns`, so a backfill needs no JSON: the value type the sender and the agents use feeds the
  API too. `PushAsync(hostName, key, value)` pushes one value of a typed key, stamped by the client's `TimeProvider`.
  A refused value keeps its `Error` in `ZabbixHistoryPushResult.Values`, in the order sent, and doesn't throw. The
  generated `ZabbixHistoryPushRequest` overloads stay for an item by id or a value as JSON (ADR 0018, section 4).
- **Kestrel's `Listen` verbs on every builder that accepts connections.** The listener's, the passive agent's and both
  proxies' builders have `Listen(IPEndPoint)`, `Listen(IPAddress, int)`, `ListenLocalhost(int)` and `ListenAnyIP(int)`,
  beside `AllowPeer` and `AllowPsk`. Each call adds an endpoint, a socket of its own, as Kestrel's verbs do.
  `ListenLocalhost` binds `127.0.0.1` and `::1` and refuses port 0; `ListenAnyIP` binds `[::]`, which takes IPv4 peers too,
  or `0.0.0.0` on a host without IPv6. On a proxy, a `Listen` verb turns the trapper on.
- **`ZabbixListenerOptions.EndPoints` and `GetEndPoints()`.** `EndPoints` holds what the verbs add; `GetEndPoints()` is
  what the listener binds: those endpoints, or else every address of `Address` at `Port`.
- **`WaitForServerAtStart` on `ZabbixActiveAgentOptions`.** Set it, in code or as `"WaitForServerAtStart": true` in
  configuration, to have `StartAsync` wait for each destination's first item list, as it did before; a failure of that
  turn fails the start, and the host's `StartupTimeout` and the token bound the wait. Off by default.
- **`ZabbixComponentStatus.LastConfigured`.** When the server last answered an active agent's request for its item list;
  `null` before the first answer and for components that ask for none.
- **`-Timeout` and `-NoWait` on `Start-ZbxActiveAgent`.** The command waits for the first item list by default, up to
  `-Timeout` (a time span or Zabbix's time suffix, 30 seconds by default); past it the agent is stopped and the command ends
  with an OperationTimeout error. `-NoWait` returns as soon as the agent runs; the two are in different parameter sets.
- **A testing guide in three parts, and a sample that runs in CI.** `docs/guides/testing.md` now shows how to replace a client
  by subclass, fake the server (an HTTP handler, the wire client's exchange, a push agent against a loopback `ZabbixListener`
  answering as a `ZabbixTrapper`), and control time and read telemetry (`FakeTimeProvider`, `AddFakeLogging()`,
  `MetricCollector<T>` on the SDK's meters). `samples/ClientTests` holds every snippet as an xunit test. No mocking library
  is used, and a conformance test keeps every project under `samples/` and `tests/` free of one.
- **Templates, proxies, proxy groups and users open by name** ([ADR 0018](docs/adr/0018-typed-values.md), section 5).
  `zabbix.Templates["Linux by Zabbix agent"]`, `Proxies["edge-01"]`, `ProxyGroups["site-a"]` and `Users["Admin"]` return
  the node their id returns, by the field that names the object (`host`, `name`, `username`). The indexer makes no
  call; the first read is one get filtered by the name, a missing name throws `ZabbixNotFoundException` there and
  `ExistsAsync` answers `false`, and `UpdateAsync` and `DeleteAsync` read the id first.
- **A read template or host group links a host** (ADR 0018, section 5). `ZabbixHostTemplateRequest(ZabbixTemplate)` and
  `ZabbixHostGroupRequest(ZabbixHostGroup)` take the record, so `h.Templates = [new(template)]` needs no
  `TemplateId!.Value`; a record read without its id throws `ArgumentException`. The conversions from `ulong` stay.
- **`EnumerateAsync` reads events, problems, alerts and the audit log page by page** (ADR 0018, section 6).
  `zabbix.AuditLogs.EnumerateAsync(q => q.TimeFrom = since)` returns an `IAsyncEnumerable<T>` that reads 5,000 rows a
  request on the API's moving filter: `eventid_from` for events and problems, `time_from` for alerts and the audit log,
  whose page edge reads its second again whole. A caller's lower bound on that field starts the read and its upper bound
  ends it; `Limit` caps the total; setting `Sort` throws `ArgumentException`; cancelling stops the next request.
  `GetAsync` stays one reply, and its remarks name the method.
- **`-Template` beside `-Host` on the generated `New-` commands.** `New-ZbxItem`, `New-ZbxDiscoveryRule`,
  `New-ZbxItemPrototype`, `New-ZbxDiscoveryRulePrototype`, `New-ZbxUserMacro` and `New-ZbxValueMap` take the template
  they create on by name, id or object (`New-ZbxItem -Template 'Web App' ...`), resolved in one `template.get` before the
  create. A piped template binds it by its `TemplateId`; `-TemplateId` is its alias.
- **A push agent's trapper has a builder of its own.** `WithTrapper(t => t.ListenAnyIP(10051).AllowPeer(IPNetwork.Parse("10.0.0.0/8")).AllowPsk("relay", key))`
  hands the delegate an `IZabbixTrapperBuilder`, with the agent's name and container. The trapper now takes the verbs a
  listener takes: `Listen…`, `AllowPeer`, `AllowPsk`, and the connection verbs `WithPsk`, `WithCertificate` and
  `WithTimeout`, which set what it presents to a sender and leave the agent's own connection alone.
- **A loopback address the listener can't bind is logged.** When `ListenLocalhost` leaves out `::1` on a host without
  IPv6, the listener writes one Warning, event 6010, that names the address and the error, as Kestrel does.
- **`WaitForServerAtStart` on `ZabbixProxyOptions`.** Set it, in code or as `"WaitForServerAtStart": true` in a proxy's
  section, to have an active proxy's `StartAsync` wait for the server's first answer to `proxy config`: a configuration is
  admitted before the start returns, and a refusal ends the wait too, after which the proxy asks again with backoff. No
  answer at all is asked for again until the host's `StartupTimeout` or the token ends the wait. Off by default; a passive
  proxy ignores it.
- **`-Timeout` and `-NoWait` on `Start-ZbxActiveProxy`.** The command waits for the server's first answer by default, up
  to `-Timeout` (a time span or Zabbix's time suffix, 30 seconds by default). A refusal returns the session with one warning
  that carries the server's words; with no answer the proxy is stopped and the command ends with an OperationTimeout error
  (`ZabbixActiveProxyStartTimeout`). `-NoWait` returns as soon as the proxy runs; the two are in different parameter sets.
- **`AddHealthReports()` on every agent's builder makes the application's health checks Zabbix items.** A push agent
  sends each report the host's health check publisher hands it; an active or passive agent answers from the last
  report and runs no check on a poll. The keys are `dotnet.health.status` (the overall status, `HealthStatus`'s own
  0, 1, 2), `dotnet.health.status[name]`, `dotnet.health.duration[name]`, `dotnet.health.report` and
  `dotnet.health.discovery`. One `IHealthCheckPublisher` serves every agent of a container, so
  `HealthCheckPublisherOptions` sets the schedule; before the first report each key is not supported, "no health
  report yet". `AddHealthReports(predicate)` chooses the checks the items show. No description or exception text
  reaches an item (ADR 0024).
  The ".NET applications by SDK agent" templates read `dotnet.health.status`, with a trigger below healthy, and discover
  the checks from `dotnet.health.discovery`, each with its status and duration.
- **The listener counts queued connections and TLS handshakes, as Kestrel does.** `zabbix.listener.queued_connections`
  (`{connection}`) counts a connection waiting for a slot under `MaxConcurrentConnections`;
  `zabbix.listener.active_tls_handshakes` (`{handshake}`) and `zabbix.listener.tls_handshake.duration` (`s`) count and time each
  TLS handshake, tagged `zabbix.tls.accept` and, on failure, `error.type`. They mirror `kestrel.queued_connections`,
  `kestrel.active_tls_handshakes` and `kestrel.tls_handshake.duration`, with the same `network.transport`, `server.address` and
  `server.port` tags.
- **`Community.Zabbix.Testing`**: fakes for testing code that uses the SDK, with no Zabbix server and no test framework.
  `FakeZabbixApi` answers the API client by method (`Reply`, `ReplyError`) and records every call (`Calls`);
  `UseFakeApi(api)` on a client's builder puts it where the connection would be, so the client's serialization, version
  gate, retries and telemetry run and nothing goes to a network. `FakeZabbixServer` answers `sender data`, `agent data` and
  `active checks` on a loopback port and records what it takes (`Received`); an agent reaches it with `AddServer(server.EndPoint)`.
- **`ZabbixConfigurationDocument`**: a configuration export in JSON, kept as its text. `Parse`, `Merge` (the exports of
  several batches as one, each element as the server wrote it), `Redact` (every password, passphrase, key and token
  replaced, `SecretCount` and `SecretFields` say which), `RenameHost` and `RenameTemplate` (the object, its references
  and, for a template, its parts' UUIDs). A C# program exports, merges, redacts and copies as a script does.
- **`ZabbixConfigurationClient.ExportDocumentAsync` and `ImportDocumentAsync`**: export hosts and templates 20 at a time,
  or a batch size given, merged into one document; import one in JSON, creating what is missing and updating what exists
  on every version, or under the rules given.
- **`ZabbixHostNode.CopyAsync`**: `zabbix.Hosts["web-01"].CopyAsync("web-02")` exports the host, renames it and its
  references, imports the copy and reads it back; an overload takes the import rules.
- **`ZabbixClient.GetTrapperNodesAsync`**: the server's trapper as the API names it, the active HA node's address and
  port from `hanode.get`.
- **The unnamed client has a door on the host builder.** `builder.AddZabbixClient()` registers the client injected as plain
  `ZabbixClient`, from the row `Zabbix:Client` and then `ConnectionStrings:Zabbix`; with neither, the host fails at start naming
  both. `AddZabbixClients` registers it too when the document has a `Zabbix:Client` row. A named client stays keyed.
- **A login can come from configuration.** `ZabbixClientOptions.UserName` and `Password`, and `UserName=…;Password=…` in a
  connection string, log in as `WithLogin` does. A token and a login together, or half a login, fail validation.
- **Every request names the SDK in its `User-Agent`**, `Community.Zabbix/<version> (.NET <version>; <OS>)`, and
  `WithApplicationName` or `ApplicationName` puts the application's name first. Clearing the header through
  `ConfigureHttpClientBuilder` sends none.
- **The raw door takes JSON text.** `ZabbixClient.SendAsync(method, string parameters)` checks the text is one JSON value and
  writes it as it is, with no document to dispose.
- **`EnumerateAsync` takes the parameters record** beside its lambda, on events, problems, alerts and the audit log, so a
  stored query enumerates as a written one.
- **A read record links wherever its id would.** Every link request whose one field is an object's id takes the read record
  too (`new ZabbixMaintenanceGroupRequest(group)`, a user's groups, a template's groups, a trigger's dependencies, and the
  rest), and throws `ArgumentException` for a record read without its id.
- **An item is created under a host node.** `zabbix.Hosts["web-01"].Items.CreateAsync(key, ZabbixItemType.Trapper)` reads the
  host's id once and creates the item; a missing host throws `ZabbixNotFoundException` before anything is written.
- **`ZabbixWatcher.LastPollFailure`.** A watcher keeps the exception its latest tick failed with, and clears it when a tick
  succeeds, so a caller tells an expired token (`ZabbixApiException` with `Kind` `TokenExpired`) from a network that is down
  (`HttpRequestException`). It is set before `FailedPollCount` counts the failure. `ZabbixWatchJob.LastPollFailure` shows it
  in PowerShell.
- **`-MaxItems`, `-RefreshInterval` and `-AllowedLateness` on `Start-ZbxWatch`.** They set the watch plan's other members.
  `-MaxItems` also bounds the values the job holds for `Receive-Job` (4096 by default), so a long `Receive-Job -Keep` watch
  can hold more.
- **`ZabbixProxyTaskResult.Completed(task, output)` and `Failed(task, error)`.** An `OnTask` handler answers with the task
  in hand: the result's type is the one that answers the task's kind (`RemoteCommandResult` for a remote command,
  `DataResult` for a data task), and its clock, time to live and parent are the task's. A task of a kind that has no result,
  such as check-now, throws `ArgumentException`.
- **`builder.AddZabbixConnector(name)` on the host builder.** It binds the row `Zabbix:Connectors:{name}` (the new
  `ZabbixConfigurationSections.Connectors`), and `MapZabbixConnector(pattern, name, …)` maps the endpoint over it; a reload
  of the row reaches the next request. The minimal-API sample uses it.
- **Server verbs take an `EndPoint`.** `AddServer(params ReadOnlySpan<EndPoint>)` on the push and active agents and
  `WithServer(params ReadOnlySpan<EndPoint>)` on the active proxy and the wire client take a `DnsEndPoint` or an
  `IPEndPoint`, such as a listener's `LocalEndPoints[0]`, and throw `ArgumentException` for another kind. A `DnsEndPoint`
  argument still binds to its own overload.
- **`ZabbixTemplateClient.CopyAsync` copies a template by its id** to a new technical name on the same server: it
  exports the template, renames it, its references and its UUIDs, imports the copy and reads it back, as
  `ZabbixHostNode.CopyAsync` does for a host. `ZabbixTemplateClient.CopyRules` and `OverwriteCopyRules`, and
  `ZabbixHostNode.CopyRules` and `OverwriteCopyRules`, are the rule sets the copies import under.
- **Every `-Session` takes the session from the pipeline**, by value: `Get-ZbxPassiveAgent web | Register-ZbxAgentHandler
  -KeyName app.health -ScriptBlock { 'ok' }`, `Start-ZbxActiveAgent … -PassThru | Initialize-ZbxAgentHost`, and the same
  on `Unregister-ZbxAgentHandler`, `Get-`, `Publish-`, `Unpublish-` and `Export-ZbxAgentHost`, `Write-ZbxPassiveProxyHistory`
  and the five proxy `Register-` commands. Never by property name, since an active-proxy session's `Session` is its token.
- **`Get-ZbxItem -Key`.** `Get-ZbxItem`, `Get-ZbxItemPrototype`, `Get-ZbxDiscoveryRule` and
  `Get-ZbxDiscoveryRulePrototype` select by item key, each key matched exactly (`filter.key_`), beside `-Host` and the
  other parameters: `Get-ZbxItem -Host web-01 -Key 'system.cpu.load[all,avg1]'`. The parameter is `ZabbixItemKey[]`, so a
  key Zabbix can't read is refused at binding.
- **A polled item takes the host's main interface.** `New-ZbxItem`, `New-ZbxDiscoveryRule` and their prototypes, created
  on a host without `-Interface`, are polled through the host's main interface of the type the item's type needs (agent,
  SNMP, IPMI or JMX), read with one `hostinterface.get` per host, so `Get-ZbxHost -Group x | New-ZbxItem -Type Zabbix …`
  creates the item on every host. A host without one is that host's `ObjectNotFound` error (`ZabbixInterfaceNotFound`);
  an item on a template, or of a type whose interface is optional, takes none.
- **A row named as the read records name a host creates it.** `New-ZbxHost`, `New-ZbxHostPrototype` and
  `New-ZbxTemplate` take `-Name` also as `HostName` and `-DisplayName` as `VisibleName`, the records' own names, so a row
  exported from `Get-ZbxHost` binds both. A `Set-` takes no such alias.
- **Every telemetry name is a public constant.** `ZabbixTelemetryNames` gains four nested classes: `Instruments` (every
  instrument the SDK's meters create, `rpc.client.call.duration` included), `Tags` (every `zabbix.` tag), `Events` (the
  span events) and `Spans` (the spans with a fixed name). A dashboard, a view or a test names them instead of spelling
  them, and the PublicAPI files record each value. The samples and the telemetry guide use them.
- **The listener's connection instruments carry `network.type`, and certificate connections `tls.protocol.version`.** As
  Kestrel's do: `ipv4` or `ipv6` on every connection instrument (an IPv4 peer on `ListenAnyIP`'s dual-stack socket counts
  as `ipv4`), and `1.2` or `1.3` on `zabbix.listener.connection.duration` and `zabbix.listener.tls_handshake.duration`.
- **Every activity source and meter carries its library's version.** The agent's, proxy's, listener's and PowerShell
  module's sources and the store's and trapper's meters now name the release that emitted a span or a measurement, as
  the API's, tree's and wire's already did.
- **The testing package fakes an error by its kind, an HTTP status, a refused host and the server's clock.**
  `FakeZabbixApi.ReplyError(method, kind)` answers with the error the server writes for a `ZabbixApiErrorKind`, so the client
  throws a `ZabbixApiException` of that `Kind`; `ReplyStatus(method, status)` answers with an HTTP status and no body.
  `FakeZabbixServer.Refuse(hostName)` refuses a host as a server refuses one it doesn't know, and
  `new FakeZabbixServer(timeProvider)` runs the server on your clock. `ZabbixApiCall.ParametersAs<T>()` reads a recorded
  call's parameters as the request record.
- **The connector has its doors on the host builder.** `builder.AddZabbixConnector()` binds `Zabbix:Connector` and
  `builder.AddZabbixConnector(name)` binds `Zabbix:Connectors:{name}`, as every other component's door binds its row; the
  constants `ZabbixConfigurationSections.Connector` and `Connectors` name them.
- **The clients, nodes, builders, components and fakes show in the debugger** by their name, endpoint or id, and a client by
  its credential's kind, never its secret.
- **A new sample, ProxyHost**: a worker service with an active proxy, an intake listener and a wire client, each registered
  by its door on the host builder. QueryApi shows the client's builder with `WithProxy`, and the samples index names each
  sample's entry point.
- **The unnamed wire client has a door on the host builder.** `builder.AddZabbixWireClient()` registers the client injected
  as plain `ZabbixWireClient`, from the row `Zabbix:WireClient` and then `ConnectionStrings:ZabbixWire`; with neither, the
  host fails at start naming both. `AddZabbixWireClients` registers it too when the document has a `Zabbix:WireClient` row.
- **A Zabbix agent's configuration file is a configuration source.** `AddZabbixAgentFile(path, name)`, with
  `AddIniFile`'s `optional` and `reloadOnChange` overloads, an `IFileProvider` overload, one that sets up
  `ZabbixAgentFileConfigurationSource` by hand, and `AddZabbixAgentStream(stream, name)`, reads a `zabbix_agentd.conf` or
  `zabbix_agent2.conf` as Zabbix's agents read it (comments, `Include` with its wildcard, `${VAR}` values, the last of a repeated
  parameter, their error messages) into the `Zabbix:ActiveAgents:{name}` and `Zabbix:PassiveAgents:{name}` rows. The agents
  guide's table lists every parameter: the key it's read into, or why it isn't read.

### Changed

- **Zabbix 7.0.32, 7.4.16 and 8.0.0.** The API model is extracted from the release tags 7.0.32, 7.4.16 and 8.0.0
  (`tools/zabbix-sources.lock`), 8.0 from the 8.0.0 tag instead of 8.0.0rc1, and the live tests run against those three
  releases' images; the per-push live smoke runs against 8.0 instead of 7.4. 7.0.32 and 7.4.16 change nothing in the
  model. What 8.0.0 changes from 8.0.0rc1:
  - 8.0 keeps only `hostinterface.get` of the host interface methods: `hostinterface.create`, `update`, `delete`,
    `massadd` and `massremove` are gone, as `replacehostinterfaces` already was, while `host.create`, `host.update`,
    `host.massadd` and `host.massremove` still take interfaces. On 8.0 the client makes the same changes with those host
    methods, between reads of the hosts' interface ids (not atomic), so `HostInterfaces` and `New-`, `Set-` and
    `Remove-ZbxHostInterface` work on every version. A batch goes to the server at once, which checks it whole as 7.x
    does (a swap of the default interface included), and an update sends each changed interface's type and main: 8.0
    checks the default interfaces with the stored values of an interface that names neither.
  - A discovery rule and a discovery rule prototype can be telemetry query rules: `query`, `time_shift`,
    `lookback_limit` and `granularity` on their records and requests (`ZabbixDiscoveryRuleQuery`,
    `ZabbixDiscoveryRuleQueryRequest`, their columns, filters and conditions, the windows as `ZabbixDuration`), and as
    parameters of `New-` and `Set-ZbxDiscoveryRule` and `New-` and `Set-ZbxDiscoveryRulePrototype`.
  - A user group carries APM filters, the resource attributes that limit the APM data its members see: `apm_filters`
    and `selectApmFilters` (`ZabbixUserGroupApmFilter`, `ZabbixSignalType`), `-ApmFilter` on `New-` and
    `Set-ZbxUserGroup` and `-SelectApmFilters` on `Get-ZbxUserGroup`.
  - An event processing rule's operation acts on a scope of events: `scope` (`ZabbixCepRuleScope`) and `scope_filter`
    (`ZabbixCepRuleOperationScopeFilterRequest`).
  - An APM trace says whether its root span is stored (`has_root_span`).
  - **Breaking:** the APM objects' attribute filters take the tag evaluation types and operators
    (`ZabbixTagEvaluationType`, `ZabbixTagOperator`) instead of the condition ones.
  - A trigger's and a trigger prototype's operational data takes up to 2048 characters; 7.x takes 255.
- **Breaking:** an instrument's key parameters follow its tags in one fixed order: the order `Meters.Instruments`
  declares, Microsoft's documented order, or the tag names sorted, and a tag a measurement doesn't carry is an empty
  parameter. They followed the sorted names of the tags each measurement carried.
- **Breaking:** `AddMeter` adds Microsoft's metrics rule for the agent: a name matches as a prefix, ignoring case, with at
  most one `*`, and the `Metrics` section, `EnableMetrics` and `DisableMetrics` add and remove meters. It matched one name
  exactly. A rule that names no listener (`Metrics:EnabledMetrics`) reaches the agents too, so an application that writes
  one for OpenTelemetry also has its push agents send those meters; `Metrics:{agent}:EnabledMetrics:Default` set to
  `false` keeps an agent to its own rules.
- **Breaking:** `AddMeter(meterName, interval)` is removed. Every meter is read every `Meters.Interval`, 30 seconds by
  default, which `ConfigureMeters` and a `Meters` section set.
- **Breaking:** a push agent sends a histogram as `.count`, `.sum`, `.min`, `.max`, `.p50`, `.p95` and `.p99` instead of
  leaving it out; event 3010 is retired.
- **Breaking:** an instrument makes at most 100 series, and a measurement that would make another is dropped (event
  3012); an instrument whose keys another meter's instrument already makes is left out (event 3014).
- **Breaking:** `New-` and `Set-ZbxUserDirectory -SPPrivateKey`, the PEM content of a SAML service provider's private
  key, takes a `SecureString` and no longer binds by property name from a piped object, like every other secret
  parameter: a generated command treats a field whose API name ends in `private_key` as a secret. An SSH check's
  `-PrivateKey` names its key file and stays a string.
- `Remove-ZbxTag`, `Remove-ZbxHostGroupMember`, `Remove-ZbxHostTemplate` and `Import-ZbxConfiguration` are
  `ConfirmImpact` Medium instead of High, so they no longer ask at the default `$ConfirmPreference`; High stays where a
  change deletes objects or data (every other `Remove-`, `Clear-ZbxHistory` and `Unpublish-ZbxAgentHost`). An import whose
  rules delete what the document leaves out (`deleteMissing`) still asks a second question unless `-Force` or
  `-Confirm:$false` is given.
- The modules' help leaves out the parameters a command hides from its user (`DontShow`): the `-InputObject` a `Get-`,
  `New-`, `Set-` or `Remove-` takes piped objects through is no longer in its syntax, its parameter list or its inputs.
- `Get-ZbxHaNode` is spelled `Get-ZbxHANode`, as the SDK's `ZabbixHANode` is. PowerShell finds a command whatever its
  case, so scripts are unaffected; its reference page is now `Get-ZbxHANode.md`.
- **Breaking:** `Watch-ZbxItem` is `Start-ZbxWatch`: it starts a watch, as `Start-Job` starts a job (Learn, "Approved
  Verbs for PowerShell Commands"). Its parameters are unchanged, and the old name has no alias.
- **Breaking:** `Clear-ZbxAgentHost` is `Unpublish-ZbxAgentHost`, the pair of `Publish-ZbxAgentHost`: it deletes what the
  session provisioned, where `Clear` empties what it keeps. Its parameters are unchanged, and the old name has no alias.
- **Breaking:** `Export-ZbxAgentTemplate` is `Export-ZbxAgentHost`: it exports the session's host with its interface and
  items, not a template. Its parameters are unchanged, and the old name has no alias.
- **Breaking:** `Send-ZbxPassiveProxyHistory` is `Write-ZbxPassiveProxyHistory`: it writes a value into the session's own
  store, for the server to pull, and sends nothing itself. The old name has no alias.
- **Breaking:** `New-ZbxHistoryValue` and `New-ZbxHistoryDataEntry`, which built the same entry, are one
  `New-ZbxProxyHistoryItem`, named after the `ZabbixProxyHistoryItem` it writes, with the same parameters: `-Ns` left out
  is the clock's own fraction of a second, so two values built in one second don't collide on history's key. The
  `Community.Zabbix.Proxy` module exports 22 commands. The old names have no alias.
- **Breaking:** the commands that act on something in an agent or proxy session name it with `-Session`, as
  `Initialize-ZbxAgentHost` and `Test-ZbxAgentItem` do, instead of `-Name`: `Register-ZbxAgentHandler`,
  `Register-ZbxActiveProxyDataProvider`, `Register-ZbxActiveProxyTaskHandler`, `Register-ZbxPassiveProxyConfigHandler`,
  `Register-ZbxPassiveProxyDataProvider`, `Register-ZbxPassiveProxyStatsProvider` and `Write-ZbxPassiveProxyHistory`.
  `-Name` stays the session's own name on the commands whose noun is the session (`Start-`, `Stop-` and `Get-`). The
  position is unchanged, so a positional call still works; the session no longer binds from a piped object's `Name`.
- **Breaking:** the generated `Set-` and `Remove-` commands are told which objects as `Get-` is, in three parameter sets:
  `-Name` at position 0 (exact names, case-insensitive, one object per name; patterns go through `Get-… |`), `-Id`
  (`ulong[]`, as on `Get-`), or the pipeline (objects, ids or names, and a row without the object's id by its `Name`
  column), the default. `-InputObject` leaves their syntax and help: the pipeline still binds through it, hidden, as on
  `Get-`, and it is the only parameter that takes a piped object by value, where a `Set-` had two. `-Id` takes ids only,
  where it was an alias of `-InputObject` that also took names, and the positional argument is a name:
  `Remove-ZbxHost -InputObject 'web-02'` is `Remove-ZbxHost -Name 'web-02'` (or `Remove-ZbxHost 'web-02'`),
  `Set-ZbxHost -InputObject $ids` is `Set-ZbxHost -Id $ids`, and `Remove-ZbxHost 10084` is refused at binding, pointing at
  `-Id` (`'10084'`, quoted, is a name). Where no name identifies the object (`Set-` and `Remove-ZbxHostInterface` and
  `-ZbxModule`), `-Id` takes position 0, so `Set-ZbxModule 5` still works.
- **Breaking:** a `Set-` renames with `-NewName`, named only, as `Rename-Item` does: the object's own name field was
  `-Name` at position 1 on 38 commands, `-UserName` on `Set-ZbxUser` and `-Macro` on `Set-ZbxUserMacro`, with the alias
  `-Host` on `Set-ZbxHost`, `Set-ZbxHostPrototype` and `Set-ZbxTemplate`. So
  `Set-ZbxHostGroup 'Web servers' 'Web servers (production)'` is
  `Set-ZbxHostGroup 'Web servers' -NewName 'Web servers (production)'`, and an `Import-Csv` row renames through a
  `NewName` column.
- **Breaking:** one way of saying which objects, not two: a pipeline beside `-Name` or `-Id` is one terminating
  `ZabbixTargetConflict` before anything is read or changed, so `Get-ZbxHostGroup … | Set-ZbxHostGroup -Name 'x'`, which
  renamed every piped group, now says to use `-NewName`. A `Set-` or `Remove-` given no objects at all is a terminating
  `ZabbixTargetMissing` instead of a prompt for `-InputObject`, and a piped object that names no object of the command's
  kind (an item piped to `Remove-ZbxHost`, a hashtable, `0`, `$null`) is the binder's own `InputObjectNotBound`, one
  error for each, instead of an error binding `-InputObject`.
- **Breaking:** `-Name` on every generated `Get-` and on `Get-ZbxHost` refuses a number or an object at binding too, so
  `Get-ZbxHost 10084` points at `-Id` instead of searching for a host named `10084`.
- **Breaking:** the hand-written commands that act on the objects they are given take them as every `Set-` and `Remove-`
  does: `-Name` at position 0, `-Id`, or the pipeline, with the same refusals. That is `Enable-` and `Disable-ZbxHost`,
  `Copy-ZbxHost`, `Copy-ZbxTemplate` (`-NewName` stays at position 1), `Clear-ZbxHistory`, `Invoke-ZbxCheckNow`,
  `Invoke-ZbxHostGroupPropagation`, `Invoke-ZbxTemplateGroupPropagation`, `Invoke-ZbxUserProvision`,
  `Reset-ZbxUserTotp`, `Unblock-ZbxUser`, `Sync-ZbxProxyConfig`, `Set-ZbxHttpTest` and `Remove-ZbxHttpTest`.
  `Confirm-ZbxProblem` takes `-Id` at position 0 and no `-Name`, as no name identifies a problem; a piped event is still
  its problem. So `Disable-ZbxHost -InputObject 'db-01'` is `Disable-ZbxHost -Name 'db-01'`, `Disable-ZbxHost 10084` is
  refused at binding, pointing at `-Id`, and the `Id`, `HostId`, `ItemId` and `EventId` aliases are gone.
- **Breaking:** `Set-` and `Remove-ZbxHttpTest` take a web scenario by name too, and `Set-ZbxHttpTest` renames with
  `-NewName`: its `-Name` was the new name, and its `-Id` was positional and took one scenario; a name two hosts'
  scenarios share is refused as ambiguous. `Set-ZbxHttpTest` changes every piped scenario in one `httptest.update`, and
  writes nothing without `-PassThru`, as before.
- **Breaking:** the six commands that relate hosts to something else name the hosts for what they are, by value at
  position 0, as `Add-LocalGroupMember -Member` does: `Add-` and `Remove-ZbxHostGroupMember -Member`, `Add-` and
  `Remove-ZbxHostTemplate -Host`, and `Add-` and `Remove-ZbxTag -Host` (named), instead of `-InputObject` with the `Id`
  and `HostId` aliases. None of them takes a property of a piped object by its name any more: `Add-ZbxTag`'s `-Name` and
  `-Value` were read off any piped record (`Get-ZbxEvent | Remove-ZbxTag` took the event's name for a tag), so a CSV row
  carrying a host and a tag no longer tags the host; piped tags (`New-ZbxTag`, a host's `.Tags`) bind when no `-Name` is
  given, and a record that is not a tag is refused.
- **Breaking:** a field the server requires is a mandatory parameter of every generated `New-` (`-Name` on
  `New-ZbxHostGroup`; `-HostId`, `-Name`, `-Key`, `-Type` and `-ValueType` on `New-ZbxItem`), so a console asks for it and
  a script that leaves it out is refused at binding (`MissingMandatoryParameter`, or `InputObjectMissingMandatory` for a
  piped row without the column) instead of with `ZabbixRequiredFieldMissing`. `-AdditionalProperty` is a parameter set
  of its own, in which every field parameter is optional and the command still checks the merged request; a requirement
  that depends on another field stays optional.
- **Breaking:** an id field of an object a name identifies on the whole server takes the object as a name, an id or the
  object itself, resolved before the call, and is named for it, with the id's name kept as the alias a piped record
  binds: `-Proxy` and `-ProxyGroup` on `New-` and `Set-ZbxHost`, `-ProxyGroup` on the proxy commands, `-Proxy` on the
  network discovery rule commands and on `New-ZbxTask`, `-Role` on `New-` and `Set-ZbxUser`, `-Dashboard` on the report
  commands, `-IconMap` and `-Background` on the map commands, `-DefaultIcon` on the icon map commands, `-UserDirectory`
  and `-Mfa` on the user group commands, `-Group` and `-UserGroup` on the script commands, `-User` on `New-ZbxToken`,
  `-LdapUserDirectory`, `-DisabledUserGroup` and `-Mfa` on `Set-ZbxAuthentication`, and `-Image` and `-RegExp` on
  `Export-ZbxConfiguration` (`-GlobalRegexId` has no alias). A name that
  matches nothing, or several objects, stops the request. Ids of objects whose names repeat across hosts (`-ValueMapId`,
  `-MasterItemId`, `-InterfaceId`) and the owner a `New-` creates on (`-HostId`) stay ids.
- **Breaking:** a dashboard's, a map's and a scheduled report's owner is `-Owner`, the frontend's label, on their `New-`
  and `Set-` commands, and takes the user as a name, an id or the object, resolved before the call. It was `-UserId`, an
  id, because `-User` is the users they are shared with, or a report is sent to. `UserId` stays the alias a piped record
  binds, so `-UserId 5` still sends the id. The overlay names a reference's parameter where its own name is another
  field's (`cmdlets.objects.<object>.referenceNames`); `New-ZbxToken -User` is unchanged.
- **Breaking:** `Start-ZbxWatch -HostName` is `-Host` and `-Group` is `-HostGroup`, each an id, a name or the object.
- **Breaking:** `Export-ZbxConfiguration` exports only a piped record's own object: an item's `HostId` no longer exports
  its host, a template group's `GroupId` exports the template group rather than a host group of that id, and a piped object
  that names nothing to export is refused (`InputObjectNotBound`).
- **A proxy's history ids rise through its session.** The server drops a history row whose id is not above the last one it
  took in the session, and still answers `success` (`process_history_data_by_itemids`), so a data provider's row numbered
  from the clock hid every later value of the proxy's own store, and two providers' rows with one id lost one. Every proxy
  session (`ZabbixActiveProxy`, `ZabbixPassiveProxy`, `ZabbixProxyUplink`, and the PowerShell sessions over them) now sends
  a row with its own id while that rises above every id the session has sent, and with the next id otherwise; a page sent
  again before the server took one keeps the ids it went with, so the server still drops what it already has.
- **A proxy's store takes the proxy's own checks.** `ZabbixActiveProxy` and `ZabbixPassiveProxy` took a value written to
  `Store` only for a trapper, HTTP agent or active agent item, the types the trapper takes from outside, and dropped any other
  without a word, so the values of an External check the proxy runs itself, as the `CustomProxy` sample does, never reached the
  server. `Store` now takes a value for any enabled item of a monitored host in the configuration, whatever its type
  (`ZabbixProxyAdmission.Knows`). The trapper still checks a value from outside by the item's type and `trapper_hosts` before
  the store: `sender data` for an External item is refused with `item type "10" cannot be used with traps`.
- **Breaking:** `OnTask`'s handler answers a `ZabbixProxyTaskResult?`, and `null` uploads nothing: a check-now task has no
  result in Zabbix's protocol. A handler that throws on a remote command still reports it failed; on any other task the
  failure is logged only. `Register-ZbxActiveProxyTaskHandler` runs a check-now task's scriptblock and reports nothing, and
  its example reads `$task.ParentTaskId`, the server's id of the task.
- **Platform-specific code is annotated, guarded and answered** ([decisions](docs/design/decisions.md)). A bundled key, parameter
  or mode a system can't answer says which systems answer it and what the agent runs on ("Answered on Linux only; this
  agent runs on Windows (x64).") instead of the kernel's build string. The six libraries that need sockets, listeners, files
  or processes carry `[assembly: UnsupportedOSPlatform("browser")]`, so a Blazor WebAssembly app gets CA1416 at the call;
  CA1416, CA1418 and CA1422 are pinned as errors; the C library calls name Linux and macOS; the .NET applications package's
  named-pipe refusal says what runs where. Tests hold every P/Invoke's platforms, the public platform attributes, the
  absence of any suppression, and the bundled items page's platform columns against what each key answers on each system.
- `Community.Zabbix.Proxy` loads the agent library, `Community.Zabbix.Agent.dll`, when it is imported
  (`RequiredAssemblies`): an active proxy session never loads it itself, so a data provider that keeps an item's schedule
  with `[Community.Zabbix.ZabbixIntervalExtensions]::GetNextCheck` had to load it with `Add-Type`, as
  `samples/PowerShellProxy` did. Where `Community.Zabbix.Agent` has loaded its own copy first, the import takes that copy.
- **A group's host node stays in its group.** `zabbix.HostGroups["Linux"].Hosts["web-01"]` read, changed and deleted
  `web-01` wherever it was: `GetAsync`, `FindAsync`, `ExistsAsync`, `UpdateAsync` and `DeleteAsync` asked `host.get` for
  the host without the group, so a delete through a group the host was not in deleted it all the same. Each now asks for
  the host in the group: a group reached by id sends its id as `groupids`, and a group reached by name is read for its
  ids first, since `host.get` takes no group name. Through a group the host is not in, `GetAsync`, `UpdateAsync` and
  `DeleteAsync` throw `ZabbixNotFoundException` naming the host and the group ("The Zabbix host 'web-01' is not in the
  host group 'Linux'.") and nothing is changed; `FindAsync` answers `null` and `ExistsAsync` `false`; and the node's
  item reads say the same where they said the host had no such item. A host that a group's enumeration listed is read in
  the group again before it is changed or deleted.
- **The module's pipelines read and change only what they were given.** A `Get-` read a piped object that named nothing
  as every object, for the next command to change or delete: `$null | Get-ZbxProxy`, a host the server monitors piped to
  `Get-ZbxProxy` (its `ProxyId` is 0), and an item without a value map piped to `Get-ZbxValueMap` each read every object
  of the kind, and so did `Get-ZbxProxy -Id 0`. A piped record that selects nothing (a `$null`, an id of 0, a record
  whose ids are all 0 and that binds no filter of its own) is now a non-terminating `InputObjectNotBound` error, as
  `Set-` and `Remove-` already made it, and no call is made for it; `-Id 0` reads nothing. The engine leaves in
  `BoundParameters` a key an earlier piped record bound, so after a row with a `HostId` a row with only a `Name` read
  every host: each record's bound parameters are now its own. A Zabbix record that bound nothing was read by its `Name`
  (`Get-ZbxProxy proxy-01 | Get-ZbxHost` read the host named `proxy-01`); only a row that is not a Zabbix record is now.
  `-First` was the server's limit for each piped record and was ignored with `-Id` and `-Filter`
  (`Get-ZbxValueMap -Id 13,14,15 -First 1` wrote three); it now counts what the command writes across every query and
  record, the server's limit it sets is what it can still let through, so no later record is cut short, and
  `-IncludeTotalCount` writes its count before the query's objects. `Set-ZbxTrigger` and `Set-ZbxTriggerPrototype` sent `manual_close` in every request once
  one piped record gave `-ManualClose`, `0` where a record left it out; a request now sends it only when its own record
  gave it. `Export-ZbxConfiguration` exported each piped object as a document of its own and wrote `-Path` once per
  object, so the file kept the last; everything the pipeline brings is now one export, one document and one write.
- **Breaking: `New-ZbxNetworkDiscoveryCheck` writes a hashtable, and the rule's commands take the SNMPv3 passphrases.**
  The builder is generated like the others (`cmdlets.builders`): it writes a hashtable keyed by the API's field names,
  which `-Check` takes as it took the typed `ZabbixNetworkDiscoveryCheckRequest`, and its parameters are the check's
  fields: `-Key` for an agent key or an SNMP OID (`-SnmpOid` is gone), `-Ports` (`-Port` is gone), `-Unique 1` (a
  switch before), `-Snmpv3SecurityName`, `-Snmpv3SecurityLevel`, `-Snmpv3AuthenticationProtocol`,
  `-Snmpv3PrivacyProtocol` and `-Snmpv3ContextName` (`-Snmp…` before), and `-HostSource`, `-NameSource` and
  `-AllowRedirect`; `-AdditionalProperty` is gone (add the key to the hashtable). A check held its SNMPv3 passphrases in
  clear for as long as a script kept it. No builder takes a secret now: `New-` and `Set-ZbxNetworkDiscoveryRule` take
  `-Snmpv3AuthenticationPassphrase` and `-Snmpv3PrivacyPassphrase` as `SecureString`, decoded only when the request is
  built and set on every SNMPv3 check of `-Check` that sets none of its own; given with no SNMPv3 check, they are
  refused (`ZabbixSecretUnused`).
- **The configuration commands find every secret an export holds.** `Export-ZbxConfiguration`, `Export-ZbxAgentHost`
  and `Compare-ZbxConfiguration` redacted, and `Test-ZbxConfiguration` counted, only `password`, `ipmi_password` and
  `client_secret`, so an SNMPv3 interface's passphrases, a web scenario's `http_password` and an SSL key's
  `ssl_key_password` were written in clear. The secrets are now every field the API description marks as one (the
  generator emits the set by the rule that makes a parameter a `SecureString`), and the document is read, not scanned:
  JSON and XML are parsed, so a value goes whole however it is written, and YAML is read by its block structure, so a
  multi-line value (`password: |-`) goes whole where the scan replaced its first line and left the rest, and the
  placeholder is quoted (`'***REDACTED***'`), which YAML read as an alias. A document whose secrets cannot be found (one
  that cannot be read, or YAML with a secret inside a flow collection) is not written (`ZabbixConfigurationUnredactable`)
  unless `-Unredacted` takes it as the server wrote it; `Test-ZbxConfiguration` counts 0 for a document it cannot read.
- **Values the modules send are stored once, never dropped.** A value given no clock (`Send-ZbxData`,
  `New-ZbxProxyHistoryItem`, and `Write-ZbxPassiveProxyHistory`, which stamped at the whole second, so values of one
  item in one second collided and the server kept one) now takes its instant, to the 100 ns tick, from one stamp per
  runspace: no two share an instant across calls and commands. `Send-ZbxData` sends in one call, without its progress
  bar; when a later frame fails it writes the answer for the frames taken (`ZabbixSenderIncompleteException.Delivered`),
  then that exception with the values not confirmed (`Unconfirmed`), where it reported one error and a rerun stored the
  frames taken twice.
- **A passive agent answers "no value" as Zabbix's agent does.** A supported key without a value
  (`ZabbixAgentAnswer.Supported(key, null)`: a handler returning `null`, a .NET application's key before its first
  interval, an agent module scriptblock that writes nothing) went out in JSON as `{}`, which a Zabbix server reads as a
  network error that deactivates the host's agent interface, and `GetAgentItemAsync` threw on it; it is now
  `{"value":null}`, as Zabbix's agent writes it. The classic form answers `ZBX_NOTSUPPORTED` with "The key has no value
  yet.", and event 6200 logs what was sent.
- **The Windows and LDAP samples start, and the PowerShell proxy sample runs no code from its inventory.**
  PerfCounters, WindowsServices, WmiQueries and LdapDirectory passed `ZABBIX_SERVER`, or `127.0.0.1` without it, to
  `AllowPeer(string)`, which takes only a DNS name, so each threw at its builder (LdapDirectory on every system). They
  now pass an address as an `IPAddress`, and `IPAddress.Loopback` without one, and a test builds each program's agent.
  PowerShellProxy's provider reads and checks `inventory.json` itself, from `$env:ZABBIX_SITES_INVENTORY`; the file's
  JSON was spliced into its code, where a typographic quote broke the provider or ran code.
- **The .NET applications package checks the ports it reads.** Any account that can write the shared temporary
  directory could plant a socket under a runtime's port name and feed the agent names and values, and a session's state
  grew with every name it was sent. On Linux and macOS a socket is now used only when the process at its other end is the
  one its name gives (on Linux also a container's process by its own id, and a sidecar's application its namespace can't
  see); otherwise the agent sends it nothing and warns once (event 8007). The scan leaves out links and files with
  content. A session keeps at most `MaxTimeSeries` series and as many instruments, and 64 event counters, and drops the
  rest with one warning (event 8205); event 8202 is once per instrument. A Windows pipe's server isn't checked yet.
- **A bundled web page is read to 16 MiB.** `web.page.get` and `web.page.regexp` buffered any page up to 2 GB in the
  host application, a small compressed body inflated whole; they now read at most 16 MiB of body, declared or inflated,
  and past it answer not supported ("The page is larger than this key reads."). Upstream's agent fails past 1 GiB; the
  SDK caps lower because the page lands in the application's memory. `web.page.perf` reads the body to its end and keeps
  none of it, and a body that cannot be read is the key's reason instead of a fault.
- **The wire's token never crosses the network in clear.** A `ZabbixWireClient` with a `Token` sent it unencrypted to any
  server by default. It now refuses its first request to the server, before anything is written, when its own link is
  unencrypted and a node isn't a loopback host, unless `ZabbixWireClientOptions.AllowUnencryptedCredentials` (builder:
  `AllowUnencryptedCredentials()`) is set; a client built on an exchange isn't checked. `Get-ZbxQueue`,
  `Get-ZbxServerStatus` and the `Test-Zbx*` wire commands refuse the same unless the trapper has TLS or
  `Connect-ZbxServer -AllowUnencryptedCredential` was given. `WithToken` and validation refuse a token holding whitespace
  or a control character, as the API's do. The AskServer sample takes the trapper's certificate files.
- **Breaking: `IZabbixTransport` is registered only under a client's name.** The unnamed client's transport was also a
  plain unkeyed service, a second raw door beside `ZabbixClient.SendAsync` (decisions.md, "One raw door"); resolve
  `ZabbixClient`, or the keyed transport a credential is handed. The login's model is the typed one the credentials
  share, and a pre-shared key is decoded into the one array that is zeroed.
- **A reply is read one way.** A non-2xx reply whose JSON body isn't this call's envelope, such as a gateway's 503 or
  429, surfaced as `InvalidDataException` ("does not carry its id") and lost its HTTP status; the status now stands
  (`HttpRequestException` with the status) unless the body is the call's own envelope. A byte order mark or whitespace
  before a reply is read by one helper everywhere, so a -32603 reply that starts with one is retried as any other is,
  and the lone-surrogate check runs before a request is built as a JSON node, as it does for `GetAsync`.
- **Breaking: the version gate knows both edges.** The generated clients refused a field only when a later version had
  removed it and the server refused it, so a field newer than its method went to an older server unchecked: an 8.0-only
  filter (`maintenance.get`'s `triggerids`) was dropped by 7.4 and the read widened, and `history.get`'s `maxValueSize`
  met a server refusal instead of `ZabbixVersionException`. A field now carries the version it came in (`Since`) as well
  as the one that removed it, and the get options 7.4 removed but ignores (`selectGroups` and eight others) are gated
  too; `ZabbixHistoryRead`'s own check is gone. `ZabbixApiField` takes `Since`, and its `RemovedIn` is nullable.
- **The client in DI.** A credential handed to `WithCredential(instance)` or a constructor stays the caller's: the
  container disposed it with the client, and threw for one that implements only `IAsyncDisposable`. The SDK's named
  `HttpClient` is `Community.Zabbix` (and `Community.Zabbix:<name>`), where the bare `Zabbix` merged with an application's
  own client of that name. The SDK is marked unsupported in a browser, which has no `SocketsHttpHandler`; a disposed
  client's sub-clients throw `ObjectDisposedException`; log categories name public types.
- **Breaking: a Zabbix version is a `System.Version` everywhere.** `ApiInfo.GetVersionAsync` returned the server's text,
  and a proxy's `Version` (and the `proxy.get` filter on it) was Zabbix's packed number (70002); they are now `Version`
  (`7.0.2`), the packed form read and written by its own converter, as ADR 0013 §7 has it.
- **A credential's failures are the credential's, and one credential serves one server.** A refused login was logged a
  second time as the outer call's failure (event 4001 for a `host.get` never sent) and counted on that call's span; it is
  now the credential's own. A login that needs multi-factor authentication throws `ZabbixMfaRequiredException`, still an
  `AuthenticationException`, with `error.type` `mfa_required` where telemetry said `tls_handshake_failed`. A
  `ZabbixSessionCredential` shared by clients of two servers keeps a session for each, where it handed each server the
  other's and logged in again on almost every switch.
- **Breaking: a scheduled report's dates can be cleared.** `report.update` couldn't clear `active_since` or
  `active_till`: a null `DateOnly?` was left out, and `AdditionalFields` refused the key. They are now
  `ZabbixOptional<DateOnly>`, whose `Null` writes Zabbix's "not set", `""`.
- **The server's words stay out of the SDK's own logs.** A refusal's message keeps the server's text, for the caller to
  read, but events 4003, 4007 and 5003 logged the whole `ZabbixApiException`, so that text reached the logs unredacted,
  where event 4001 already writes it as `[redacted]`. They now log the refusal's code and kind and a classified detail,
  and a conformance test keeps every SDK log site from logging a refusal object.
- **`Set-`, `New-` and `Remove-` share one shape.** `Set-` and `Remove-` send one call, else one per object, so one
  object the server refuses (a read-only host) no longer fails a whole batch; `New-` names the objects it created when its
  read-back fails, instead of reporting a created object as failed; `New-ZbxHttpTest` resolves its host through the
  typed lookup. Every command that confirms takes `-Force`, and every `Get-` declares the count it writes
  (`[OutputType]` with `long`). Breaking: `Export-` and `Compare-ZbxConfiguration` no longer ask whether to include
  plaintext secrets; they redact with a warning unless `-Unredacted` is given.
- **One id grammar.** Every reader of an id written as text (a write's answer, the 8.0 emulations, the framed protocol,
  a proxy's configuration) uses one parser, digits only, whatever the thread's culture; they accepted a sign or white
  space the API's records already refused, and two parsed with the current culture.
- **The generated clients' edges.** `ZabbixObjectNode<T>` has `ExistsAsync`, as the host and host-group nodes do. A
  client built for mocking throws `InvalidOperationException` for a call it doesn't override, where it threw
  `NullReferenceException`; the generated methods document their exceptions in one block, `TimeoutException` included;
  a doc sentence with an `&` keeps its markup; the emulations' public docs say they aren't atomic; the field-type table
  the generator keeps is checked against the overlay.
- **Breaking: one exception for an invalid argument.** A `ZabbixClient` constructor refuses an endpoint its credential
  can't be sent to with `ArgumentException` naming `endpoint` (the `OptionsValidationException` inside), where it threw
  `OptionsValidationException`; `Build()` still throws `InvalidOperationException`. `Watch(plan)` names `plan` in every
  refusal, a configured `FrontendUri` keeps no user info, and validation messages are sentences that never echo a URI's
  user info.
- **The tree.** `AllHosts` reads hosts' items only (`templated: false`), not templates' too, so watchers stop polling
  template items; the tree's filters are the typed members, not wire names; a watched item whose value type changes is
  read from its new history table; a failed watcher tick or history page reports the transport's `error.type`. New:
  `ZabbixItemNode.DeleteAsync`, and a scope's id indexer (`HostGroups["Linux"].Hosts[10084]`).
- **Breaking: overloads, not default arguments.** A public member takes no default argument but its `CancellationToken`:
  `GetHistoryAsync(from)` and `(from, to)`, `UriFor(page)` and `(page, view)`, the wire client's queue, alert and
  compression members, `ZabbixProxyAdmission.CreateAsync` and `CreateWriter`, and `WithTrapper(port)` are overloads, and
  the generated methods whose request was optional always take one (binary breaking). The item-key catalogue keeps its
  defaults, a recorded divergence.
- **The documents describe the code.** The design documents, the API README (records serialize through the SDK's `ZabbixJson`) and the generated
  docs match the code; `ZabbixTlsAcceptModes.None` says the server refuses it, and the client's messages say "client".
- **Binding: time, item keys and switches.** A `[datetime]` without a kind was UTC in a hashtable (`-Filter`,
  `-AdditionalProperty`, `Invoke-ZbxApi -Body`) but local time on `-From`/`-Till`, so a window shifted by the UTC offset;
  both are now local, as the BCL's `DateTimeOffset(DateTime)` reads it. Every `-Key` that takes an item key is checked
  against the key's grammar at binding and completes no item names, and a bad key among piped rows is that row's one
  error. A switch bound by property name (`New-ZbxHost -UseIP`, `-ManualClose`) reads `True`/`False`/`1`/`0` text, and an
  empty cell isn't given. `Invoke-ZbxDiagnostic` and `Sync-ZbxProxyConfig` write the task they created, `Get-ZbxTask`
  takes a piped id, `Resolve-ZbxTrapperEndpoint` takes host references, and completion quotes a name that needs it.
- **Names and reads go through the typed clients.** A name is matched exactly, as Zabbix stores it, everywhere: a `-Name`
  without a wildcard and every resolution compare it as written (where a `.get`'s filter refuses the name field, as
  `mfa.get`'s and `userdirectory.get`'s do, the name is searched and compared in the module), and a pattern is Zabbix's
  search, which ignores case, as completion does; `Wait-ZbxHost` takes a name as `Get-ZbxHost` does. Names, completion and read-backs go through
  the entity's typed `GetAsync`, so the SDK's version gate refuses a method the server lacks before anything is sent, and
  `Invoke-ZbxApi` tells a read by the SDK's method table. `Publish-ZbxDashboard`'s shorthand refuses a graph name two
  graphs share (`ZabbixReferenceAmbiguous`).
- **Breaking: `Get-ZbxHost` is generated like every `Get-`.** It gains `host.get`'s object filters (`-Proxy`,
  `-ProxyGroup`, `-Template`, `-Interface`, `-Item`, `-Trigger`, `-Maintenance`, `-Graph`, `-DiscoveredService`), so a
  piped proxy reads the hosts behind it; its class is `Commands.Generated.GetHostCommand`. `-SortOrder` takes
  `System.ComponentModel.ListSortDirection[]` (`-SortOrder Descending` still binds), and `ZabbixSortOrder` is gone. A
  nested-record builder's reference parameters take ids and objects only: a name is a binding error, and Tab offers none.
  The singleton `Set-` commands take `-AdditionalProperty`, and `-PasswordCheckRules` and `-TlsAccept` take flags.
- **Breaking: the API model's surface.** `ZabbixApiMethodInfo` carries a method's traits as one `[Flags]
  ZabbixApiMethodTraits` value (`Read`, `Idempotent`, `RequiresAuthentication`) instead of three booleans. A filter or
  search condition set by its wire name, or read from JSON, sets the typed member that holds it (still sent as written
  until the member is set after it). `ZabbixClientOptions.MaxResponseContentBytes` validates up to `int.MaxValue`, the
  most one buffer holds; a larger value passed validation and was silently capped.
- **Breaking: module internals.** `Import-ZbxConfiguration` asks its `deleteMissing` question from the typed rules, not
  serialized text. The wire commands build their `ZabbixWireClient` from its options, so it composes and disposes its own
  connection. The protected `ZabbixServerCmdlet.ListAsync` overloads and
  `ZabbixCmdlet.WriteAll(Func<CancellationToken, IAsyncEnumerable<T>>)` are removed; await the typed call.
- **Breaking: errors and logs.** A method or field the server's version lacks (`ZabbixVersionException`) is
  `NotImplemented`, as the server's `MethodNotFound` is. `ZabbixReferenceAmbiguous` carries a `ZabbixParameterException`
  (an `ArgumentException`) on every path, so `catch [System.Reflection.AmbiguousMatchException]` no longer catches it. A
  session's start and stop failures (14201, 14202), which the command writes as its error, are logged at Debug.
- **One rule for a failure's log level.** A failure handed back to the caller is Debug, a refusal is Warning, a failure
  a loop retries on its next turn is Warning, and one that loses work for good or stops a component is Error
  (`decisions.md`). So the wire's handed-back redirects, stopped sends, unfollowed redirects and failed agent reads
  (1008, 1009, 1111, 1201) are Debug, and the module writes them to the debug stream instead of `-Verbose`. A failed
  watcher tick (5003) is Warning. Breaking: a proxy task result the store drops moves from 7021 to 7019, in the
  history-and-tasks block, and the stats provider's failure from 7019 to 7033.
- **The wire's exchanges.** A read from an agent over the getter's own connection may take the check's timeout and a
  second more once connected, as `zabbix_get` gives it, so a slow check is no longer cut short and asked again. A wire
  client reads certificate mode's files once for every connection, outside its lock, and keeps one getter per agent
  however the agent is spelled (at most 1,024 agents). A failure names, under `Zabbix.Node`, the node it happened on,
  which after a failover isn't the first.
- **Telemetry on the caller's meters.** An agent and a `ZabbixWireLink` record their wire telemetry on the application's
  meter factory and clock, as the rest of their telemetry is, instead of a meter of their own on the system clock
  (`ZabbixWireLink` gains a constructor taking an `IMeterFactory`). A store's `zabbix.store.pending` is one instrument
  per meter, so a disposed store no longer stays reachable through it.
- **A peer's words reach the push plane's logs only as classified detail.** A refusal's `Message` keeps the server's
  or trapper's words, which its caller needs. Every push-plane event a refusal may reach (the send loop's 3100 and
  3108, the passive proxy's 7031) now writes them as classified `PeerText` and leaves the exception object out, as the
  SDK's 4003, 4007 and 5003 already did. The server's `info` that 3201, 3203, 7012 and 7031 carry is classified too.
- **The proxy keeps more of the protocol.** An active proxy's `proxy config` gets upstream's 600 seconds once connected
  (`ZabbixProxyUplink.ConfigurationTimeout`, through the new `ZabbixWireLink.AsExchange(options, exchangeTimeout)`).
  `trapper_hosts` names are looked up again at each pull, keeping the last addresses when a lookup fails. A heartbeat
  gets no reply or warning, `OnStatistics` answers on the active proxy too, an unknown agent is offered to
  autoregistration, and a throwing `OnConfiguration` handler answers "failed" and keeps the held configuration (7034).
- **The .NET application monitor's sessions end cleanly.** A sweep only cancels a stale application's loop, so the
  loop's own `finally` releases its claim and two sessions never overlap on .NET 6 or 7. A session's end awaits its
  reading thread, and a stream that has already ended gets no `StopTracing`. A diagnostics pipe that accepts no
  connection within five seconds fails, saying it's busy or gone; on Windows the agent waited forever. The meter naming
  rules are one piece the agent's meter listener shares.
- **The SDK's own words.** Texts the SDK reproduced from Zabbix are now its own sentences with the same facts: the
  redirect failures, `ServerActive` parse errors, an active agent's invalid-interval and invalid-key reasons, the
  getter's reasons for an agent that gave none, the passive check responder's and the trapper's replies, the proxy's
  `active checks` and allowed-hosts refusals, the TLS acceptor's refusals and several bundled items' reasons. A
  conformance test holds the libraries to a deny-list of Zabbix's messages.
- **The agent's lifecycle.** A push agent whose start fails partway releases what it built: each destination's sender,
  with its connection and key, and its store. A value read from a scoped service ends its scope asynchronously, so a
  service that is only `IAsyncDisposable` works. The source pump is a plain class, and the EF Core store's types sit
  under the `Community.Zabbix` root namespace like the rest of the packages.
- **`ZabbixAgentAnswer.NotSupportedOn`.** A provider author answers a key only other systems answer in the words the
  bundled items use ("Answered on Windows only; this agent runs on Linux (x64)."), as the items guide asks. The samples
  use it, and they're corrected: the custom proxy's scheduler tick doesn't wait for its checks, GettingStarted bounds
  its send, and the Windows services sample reads past a service its account may not open instead of failing the
  whole discovery (`ServiceController` wraps the refusal in an `InvalidOperationException`).
- **Breaking: `ZabbixListener.StartAsync` throws `InvalidOperationException`** for options that don't validate, with
  the `OptionsValidationException` inside, as every component's start does. Every standalone builder's `Build()` runs
  one core, so `ZabbixWireClient.CreateBuilder().Build()` also runs the host's start validators and turns a
  registration it can't build into `InvalidOperationException`. A proxy option out of range is refused once, by its own
  rule (`OfflineBuffer` from 1 to 720 hours), and a push agent on the EF store with `DropNewest` is refused at `Build()`.
- **The package pairs, recorded.** The decisions register and ADR 0004 count 41 `InternalsVisibleTo` pairs, twelve of
  them between separately versioned packages. The three newly recorded are `Zabbix.Abstractions` to the EF store and to
  `Zabbix.Agent.DotNet`, and `Zabbix.Agent` to `Zabbix.Agent.DotNet`. They stay a documented divergence, with the
  family pinned to one version, until the shared pieces go public or into shared source.
- **Breaking: the PowerShell active proxy session hosts the SDK's `ZabbixActiveProxy`**, without a trapper (the new
  `ZabbixProxyOptions.UseTrapper`). Pulls and uploads retry on the SDK's pipelines, `upload: disabled` holds uploads,
  and task results are uploaded until taken. `ZabbixActiveProxySession` trades `ConfigurationRevision`, `LastPulledAt`
  and `Fault` for `Configuration`, `Status` and `IsHeld`. Every `Register-*` command of both modules, and
  `New-ZbxAgentHandler`, takes `-ArgumentList`; `Read-ZbxConnectorStream -Path` dispatches each record as it arrives.
- **The level rule and peer text reach the events left out.** A delivery that threw and is retried (3100) and an accept
  the listener retries (6008) are Warning; a batch dropped when its retries stop (3108) and a handler's failure after
  its deadline (6007) are Error. A drop a store's own policy chose stays Warning (2100, 7019). Every event that takes a
  failure from your own code (a source, a poll, an instrument callback, an item, a delivery or listener handler, a
  proxy's callbacks) writes a refusal only as classified `PeerText`, even inside an `AggregateException`.
- **An active proxy without a trapper needs no trapper options.** With `UseTrapper = false` the proxy no longer
  validates the listener it never opens, so it needs no address, port or allowed peers, and the PowerShell session no
  longer passes a loopback peer to satisfy them. A passive proxy still refuses to run without its trapper.
- **Breaking: a typed push-plane surface.** `OnStatistics` answers a `ZabbixServerStatistics` and `OnQueue` a count.
  The proxy records' fixed vocabularies are enums and addresses: `ZabbixProxyStatisticsType`,
  `ZabbixProxyTaskResultStatus`, `ZabbixProxyAutoregistrationConnection`, `ZabbixItemState`, an `IPAddress` for a
  discovered host, `ZabbixProxyResponse.UploadDisabled`. The modules'
  `Start-` commands take `-Address` as an `IPAddress`, `item.test`'s `TlsConnect` is a `ZabbixTlsConnectMode`, and an
  agent session's `Kind` is `ZabbixAgentKind`.
- **A Windows diagnostics pipe is used only when the named process serves it.** After connecting, the .NET application
  monitor asks Windows which process created the pipe's server end (`GetNamedPipeServerProcessId`) and sends a pipe
  another process serves nothing (event 8007), as it already treats a socket whose peer is another process on Linux
  and macOS. A server id Windows won't give refuses the pipe.
- **Breaking:** `Start-ZbxPassiveAgent -AllowedPeer` is mandatory, as `Start-ZbxPassiveProxy`'s is and as Zabbix's
  agent requires `Server=`. It defaulted to `127.0.0.1` and `::1`; a script that relied on that now names them.
- **Breaking:** `Publish-ZbxAgentHost -RemoveStale` is `Unpublish-ZbxAgentHost -Stale`, which asks for each stale item
  by name at High impact (`-Force` or `-Confirm:$false` skips the prompt, `-WhatIf` lists the items);
  `Publish-ZbxAgentHost` never deletes. The removal ran unprompted at the default `$ConfirmPreference`.
- `Start-ZbxActiveAgent` and `Start-ZbxPassiveAgent` take `-Handler`, the bindings `New-ZbxAgentHandler` builds, and
  answer their keys from the first check; a handler registered after the start could miss it.
- `Initialize-` and `Publish-ZbxAgentHost` create the missing items in one `item.create`, which the server takes or
  refuses whole, without unset `master_itemid`, `url` or `snmp_oid`. A session's host gets items for the four
  built-in keys, its plugins' keys and its registered keys; a host deleted since is `ZabbixNotFoundException`.
- `New-ZbxProxyHistoryItem -NotSupported` builds a not-supported row whose value is the reason.
  `Write-ZbxPassiveProxyHistory` writes an error (`ZabbixProxyValueRefused`) for a value the session's configuration
  doesn't name, which the store dropped silently.
- **One resilience handler decides what the API client sends again.** An application's
  `ConfigureHttpClientDefaults(b => b.AddStandardResilienceHandler())`, which .NET Aspire's service defaults add,
  wrapped the client's pipeline outside the gate that reads the method: a `host.create` that met a 5xx was sent four
  times. The client's registration now removes those handlers, whichever is registered first, and a test runs the
  client under such defaults.
- **Breaking:** `IZabbixClientFactory.Create` and `TryCreate` are `CreateClient` and `TryCreateClient`, as
  `IHttpClientFactory` names its method.
- **Breaking:** `MapZabbixConnector` moved from `Community.Zabbix.Connector.ZabbixConnectorFeed` to
  `ZabbixConnectorEndpointRouteBuilderExtensions` in `Community.Zabbix`, and returns a sealed
  `ZabbixConnectorEndpointConventionBuilder`. Its pattern carries `[StringSyntax("Route")]`, and the endpoint stays
  out of the API description. `ZabbixConnectorFeed` keeps `Parse` and `ReadAsync`.
- **Every health check reports its registration's `failureStatus`** when it fails. It always reported Unhealthy.
- **`zabbix.proxy.operation.duration` carries only bounded tags.** The server's address and port, the configuration
  revision and the page count are on the span only, so the histogram's series no longer grow without bound. The
  count's span tag is `zabbix.proxy.page.values`.
- **A CSV row's yes-or-no columns bind.** On the generated `New-` and `Set-` commands, 116 `bool?` parameters
  (`FollowRedirects`, `VerifyPeer`, `AllowTraps` and the rest) read `True`, `False`, `1` and `0` from a row's text; an
  empty cell leaves the field unchanged, and other text is that row's error. A row's `False` bound nothing, silently.
- **`Start-ZbxWatch -Key` checks the item key when it binds.** A key Zabbix can't read is a
  `ParameterArgumentValidationError` naming `-Key`, where it was a raw `FormatException`.
- **Breaking:** generated command classes are `Community.Zabbix.PowerShell.Commands.<Verb>Zbx<Noun>Command`, as the
  hand-written ones are, and error ids change with them: `ZabbixNotConnected,Community.Zabbix.PowerShell.Commands.GetZbxHostCommand`.
- **Breaking:** `ZabbixContext`, `ZabbixConnection` and the watch, agent and proxy session objects have no public
  `Dispose()` or `DisposeAsync()`; their commands close them. A context disposed through `IDisposable` is replaced by
  the next command.
- The documents show a parallel branch or a thread job using `-Connection $using:zbx` in place of reconnecting.
- **Breaking:** a `.get` switch the server treats as on whenever it is present (`MonitoredHosts`, `WithItems`,
  `ExpandDescription`, `SkipDependent`, `WebItems` and 32 more) is sent only when `true`. `false` means the same as
  unset on 7.0, 7.4 and 8.0; before, it switched the option on.
- `GetLastValueAsync` and `FindLastValueAsync` read the item's newest history row, with one `history.get`, when
  `item.get` has no last value. An item whose newest value is older than the server's history period (24 hours by
  default) was reported as never collected.
- `Events.FindAsync(id)` and `Events[id]` find an event of any source and object: one call for a trigger event, up
  to eight for an id no event has. `Events.FindAsync(id, source, objectType)` takes one call. Before, only a trigger
  event was found.
- **Breaking:** `ZabbixTagFilter.Tag`, a discovery check's `Type` and a replaced interface's `Type` are required, as
  every server requires them. `map.create`'s `Links` is modelled for 7.0 too, which takes it.
- **Breaking:** a filter field set to an empty list throws `ArgumentException`, and a `Limit` below 1 throws
  `ArgumentOutOfRangeException`, before anything is sent. 7.0 answered an empty list with every object where 7.4 and
  8.0 answered none.
- **Breaking:** `ZabbixItemType.Snmpv1`, `Snmpv2c`, `Snmpv3` and `Aggregate` are removed: no version takes or
  returns them.
- **The README starts with the shortest path.** Install, then five lines that read a host, then the four ways in:
  the constructor, `CreateBuilder`, `services.AddZabbix…` and `builder.AddZabbix…`. "Register in a host" uses the
  host builder's doors.
- The API client's guide shows a handler of your own added with `ConfigureHttpClientBuilder`, beside `WithProxy` and
  `WithClientCertificate`, and the listeners guide maps a connector whose handler takes a service.
- **Breaking:** `IZabbixWireClientFactory.Create` and `TryCreate` are `CreateClient` and `TryCreateClient`, the names
  `IZabbixClientFactory` and `IHttpClientFactory` use.
- **The API client's health check reports a refused credential.** When the newest call in its 30-second window was
  refused as `NotAuthorized` or `SessionTerminated`, the check reports `failureStatus` and says which. Other
  refusals stay healthy, and an idle client is still probed with `apiinfo.version`.
- **A proxy's health check reads its listener too.** A passive proxy's check reports the worse of its listener and
  its status, and an active proxy's the worse of its trapper, while it runs, and its status.
- **No "(null)" in log text.** An event whose detail, peer, version or info is missing leaves it out, or says "an
  unknown peer", "unknown" or "none". The structured `Detail` value is then empty, not null.
- **`FileVersion` rises within a version prefix:** alpha.N is N, beta.N is 1000+N, rc.N is 2000+N and a release is
  9999. `AssemblyVersion` stays major-only. A `VersionSuffix` of any other shape stops the build.
- **The public-API freeze keys on a stable release.** `PublicAPI.Shipped.txt` is empty only in a prerelease before
  the first release; after 1.0.0 it keeps the shipped surface through later prereleases.
- **Three mass-update emulations are safe to trim and to compile ahead of time.** Host mass update, template mass
  update and host interface replace called `JsonArray.Add<T>`, which a trimmed or native AOT application warned on.
- **Breaking:** generated `[Obsolete]` members warn as `ZBX1001` or `ZBX1002`, not CS0618. A
  `#pragma warning disable CS0618` or `<NoWarn>CS0618</NoWarn>` around them no longer applies; use the new ids.
- **Breaking: requests are in `Community.Zabbix.Requests`.** Every generated request, the records nested in one, and
  every get's parameters, filter and search (607 types) are in this namespace; what a server returns stays in
  `Community.Zabbix`. A call through a lambda or a target-typed `new()` compiles unchanged, and code that names a
  request adds `using Community.Zabbix.Requests;`.
- **Breaking: a PowerShell cast takes the full name,** `[Community.Zabbix.Requests.ZabbixHistoryGetParameters]@{…}`.
  The modules add no type accelerator on import.
- **Breaking: the listener's entry types are in `Community.Zabbix`.** `ZabbixListener`, `ZabbixListenerBuilder`,
  `ZabbixTrapper`, `ZabbixTrapperSource` and `ZabbixPassiveCheckResponder` moved from `Community.Zabbix.Listening`, so one
  `using Community.Zabbix;` reaches them with every other `CreateBuilder`. `ZabbixRequest` and `ZabbixConversationContext`,
  which a handler receives, stay in `Community.Zabbix.Listening`.
- **Breaking:** `ZabbixPort`, `ZabbixDuration`, `ZabbixInterval` and `ZabbixPeer` are `readonly struct`s, not
  `readonly record struct`s, so a `with` expression on one no longer compiles. Equality is what each documented: two
  values are equal when they're written the same. Their `Equals(object)` is annotated `[NotNullWhen(true)]`.
- **Breaking:** `ZabbixItemKey.ToString(string?, IFormatProvider?)` and its four-argument `TryFormat` are explicit
  interface members, as `IPAddress` has them. Through the interfaces, the empty format is the only one: `"G"` and any
  other format throw `FormatException`. `ZabbixApiMethod.Parse(string)`'s parameter is `s`, as `IParsable<T>` names it.
- **Breaking:** `ZabbixTokenRequestContext` is a `sealed class`, not a record struct: it held three references that were
  null at `default`. Its constructor and its `init` accessors throw `ArgumentNullException` for a null.
- **Every public struct says what `default` is.** The data structs' summaries say a default value is a value of zeros;
  a default `ZabbixPipelineKey` is an invalid key whose `Component` and `Name` are null, and the pipeline registry
  throws `ArgumentException` for it instead of a `NullReferenceException`.
- **Breaking:** `ZabbixApiMethodInfo` and `ZabbixApiField` are nominal records: `required` `init` properties, no
  positional constructor and no `Deconstruct`, so the catalogue can gain a fact without a break. Build one with an
  object initializer (`new ZabbixApiField { Method = …, Field = …, Since = … }`).
- **Breaking:** the module records `ZabbixApiInfo`, `ZabbixSessionLogEntry`, `ZabbixAgentHostStatus`,
  `ZabbixAgentHostItemStatus` and `ZabbixAgentHandlerBinding` are nominal in the same way. Their properties, and the
  format views that bind to them, are unchanged.
- **Breaking: the days and months a maintenance period or a report runs on are flags enums.** `DayOfWeek` and `Month`
  on `ZabbixMaintenanceTimePeriodRequest` and `ZabbixMaintenanceRecordTimePeriod`, and `Weekdays` on `ZabbixReport`,
  `ZabbixReportCreateRequest` and `ZabbixReportUpdateRequest`, are `ZabbixWeekdays?` and `ZabbixMonths?` instead of
  `int?` bit masks: `DayOfWeek = ZabbixWeekdays.Monday | ZabbixWeekdays.Wednesday` sends `5`. The module's
  `-DayOfWeek`, `-Month` and `-Weekdays` take names (`Monday,Friday`) or the number (ADR 0018, section 7).
- **Breaking: `UseSocketTransport` is `Listen`.** `UseSocketTransport(endPoint)` is `Listen(endPoint)`, and
  `UseSocketTransport(port)` is `ListenAnyIP(port)`, which now listens on IPv6 too; `Listen(IPAddress.Any, port)` keeps
  IPv4 alone.
- **Breaking: a proxy's `WithTrapper` is gone.** Every form (`WithTrapper(port)`, `WithTrapper(IPEndPoint)`, their
  `Action<ZabbixListenerOptions>` twins and `WithTrapper(IConfiguration)`) gives way to the `Listen` verbs on the proxy's
  builder: `.ListenAnyIP(10051).AllowPeer(…)`. The trapper's other options are `Configure(o => o.Trapper…)`, and a document
  row's `Trapper` section binds through the proxy's `Bind`. A push agent's `WithTrapper` stays.
- **Breaking: `ZabbixListener.LocalEndPoint` is `LocalEndPoints`.** A listener can hold several sockets, so it names each,
  with the port the platform picked for port 0; the list is empty before start and after stop. The health check names
  every endpoint.
- **Breaking: `ZabbixListenerOptions.ToEndPoint()` is `GetEndPoints()`, and `Address` is a list.** `Address` takes one
  address or a comma-delimited list, as Zabbix's `ListenIP` does, each bound at `Port`. The modules' `-Address` on
  `Start-ZbxPassiveAgent` and `Start-ZbxPassiveProxy` takes several addresses.
- **An IPv4-mapped peer is checked as its IPv4 address.** A peer that reaches a `[::]` socket over IPv4 arrives as
  `::ffff:10.0.0.5`; the allowed list and the per-peer limit read it as `10.0.0.5`.
- **Breaking: the active agent's start no longer waits for the Zabbix server.** `StartingAsync` makes no call, and
  `host.StartAsync()` and `agent.StartAsync()` return once the loops run: the first `active checks` is the refresh loop's
  first turn, retried on the `Config` pipeline like every later one. Code that read `Assignments` right after the start sets
  `WaitForServerAtStart`.
- **The components' health check reports Degraded while an active agent has had no item list since the start**, so a
  readiness probe sees the wait the start no longer shows.
- **Breaking: a watch is a job.** `Start-ZbxWatch` writes a `ZabbixWatchJob` (a `System.Management.Automation.Job`)
  and adds it to the session's job repository, so `Get-Job`, `Receive-Job`, `Wait-Job`, `Stop-Job` and `Remove-Job` act
  on it. `Get-ZbxWatch`, `Receive-ZbxWatch`, `Stop-ZbxWatch` and `Start-ZbxWatch -PassThru` are removed, and
  `ZabbixWatch` is replaced by `ZabbixWatchJob`. `Receive-Job` returns what arrived at once; `-Wait` follows. A watch
  whose connection closes ends Stopped, and `Remove-Module Community.Zabbix` stops and removes the watch jobs.
- **Breaking:** `Get-ZbxActiveAgentStatus`, `Get-ZbxPassiveAgentStatus`, `Get-ZbxActiveProxyStatus` and
  `Get-ZbxPassiveProxyStatus` are `Get-ZbxActiveAgent`, `Get-ZbxPassiveAgent`, `Get-ZbxActiveProxy` and
  `Get-ZbxPassiveProxy`, the nouns `Start-` and `Stop-` use. `-Name` takes several names and wildcards
  (`Get-ZbxPassiveAgent web-*`); a pattern that matches nothing writes nothing, a plain name that matches nothing is
  still an `ObjectNotFound` error.
- **Breaking:** `Register-ZbxActiveAgentHandler` and `Register-ZbxPassiveAgentHandler` are removed:
  `Register-ZbxAgentHandler` registers a handler on an agent of either kind. The public base class
  `ZabbixRegisterAgentHandlerCommand` is gone with them.
- **Breaking:** `-Session` takes the session itself. On `Register-ZbxAgentHandler`, `Unregister-ZbxAgentHandler`,
  `Initialize-`, `Get-`, `Publish-`, `Unpublish-` and `Export-ZbxAgentHost`, `Test-ZbxAgentItem`,
  `Write-ZbxPassiveProxyHistory` and the five proxy `Register-` commands it is typed as the agent's or proxy's session
  and binds the object `Get-` or `-PassThru` writes, or a running session's name. A name no session has, or a session
  that was stopped, now fails the binding (`ParameterArgumentTransformationError`, naming the running sessions) instead
  of writing an `ObjectNotFound` error. Tab after `-Session` and a session command's `-Name` offers the running
  sessions of the kind, not files.
- **Breaking:** `New-ZbxProxyData -Session` is `-SessionToken`: it is the proxy protocol's token, not a session of
  the runspace.
- **Agent and proxy sessions read as their name.** `ZabbixAgentSession`, `ZabbixActiveProxySession` and
  `ZabbixPassiveProxySession` return their name from `ToString()`, so a session piped or given where a name goes binds
  (`Get-ZbxPassiveAgent web-* | Stop-ZbxPassiveAgent`).
- **The exceptions a fake throws can be built with their data.** `ZabbixVersionException(ZabbixApiMethod, Version,
  ZabbixApiMethodInfo)`, `ZabbixVersionException(string?, Version, Exception?)`, `ZabbixVersionException(Version, ZabbixApiField)`
  and `ZabbixNotFoundException.ForName` and `ForId` are public, and check their arguments for null. Conformance tests hold that every
  public exception's get-only data has a public constructor that sets it, and that every type a client returns can be
  created by public code.
- **A waiting start ends with the server's first answer, a refusal included.** With `WaitForServerAtStart`, `StartAsync`
  returns when the server answers the first `active checks`, with an item list or a refusal such as "host not found": the
  server was reached, the agent keeps asking with backoff, and the new `ZabbixComponentStatus.LastRefusal` holds what the
  server said. Only no answer at all keeps the start waiting. `Start-ZbxActiveAgent` likewise returns its session for a host
  the server doesn't know yet, with a warning in the server's words that names `Initialize-ZbxAgentHost`.
- **Breaking:** `ZabbixObjectNode<T>.Id` is a `ulong?`, as `ZabbixHostNode.Id` is, and the node has a `string? Name`.
  A node reached by id has its id and no name. One reached by name has its name, and its `Id` stays `null`: a read
  returns the record with its id. Code that read `zabbix.Items[id].Id` as a `ulong` reads `.Id!.Value`, or keeps the id
  it passed.
- **Breaking: a `New-`'s owner is `-Host`, a name, an id or the object.** The eight generated `New-` commands that create
  on a host or template take `-Host` (property `HostReference`, aliases `Host` and `HostId`) in place of `-HostId`, so
  `New-ZbxItem -Host web-01` sends one `host.get` and then `item.create`; `-HostId 10084` and a piped host bind as
  before. `-Host` and `-Template` are one choice, no longer `Mandatory`: neither given is `ZabbixRequiredFieldMissing`,
  both is `ZabbixOwnerConflict`. `New-ZbxTemplateDashboard -TemplateId` is `-Template` the same way.
- **Breaking: `Set-ZbxHostInterface -HostId` is `-Host`.** It moves an interface to a host given by name, id or object
  (property `HostReference`, aliases `Host` and `HostId`), as every id of a host now is in a `New-` or `Set-` request.
- **Breaking:** a push agent's `WithTrapper(int, Action<ZabbixListenerOptions>)`, `WithTrapper(IPEndPoint)` and
  `WithTrapper(IPEndPoint, Action<ZabbixListenerOptions>)` are gone. Write `WithTrapper(t => t.ListenAnyIP(port).AllowPeer(…))`,
  or `t.Listen(endPoint)` for one address. `WithTrapper(int)` is `WithTrapper(t => t.ListenAnyIP(port))`, so it now
  listens on IPv6 too, and `WithTrapper(IConfiguration)` is unchanged.
- **A second `WithTrapper` adds endpoints.** An agent still has one trapper; a later call applies after the earlier one,
  so its `Listen…` calls add endpoints to the same trapper.
- **Breaking: the active proxy's start no longer waits for the Zabbix server.** `StartingAsync` makes no call, and
  `host.StartAsync()` and `proxy.StartAsync()` return once the loops run: the first `proxy config` is the configuration
  loop's first turn, retried on the `Config` pipeline like every later one. Code that read `Configuration` right after the
  start sets `WaitForServerAtStart`.
- **Breaking: the active proxy's trapper opens with its start**, before the first configuration. Until a configuration is
  admitted, a trapped value is answered "failed" and `active checks` fails for every host, as for a host the server never
  named; senders and agents retry.
- **An active proxy's health check reports Degraded until its first configuration**, and `Status.LastConfigured` says
  when it arrived, so a readiness probe sees the wait the start no longer shows. `Status.LastRefusal` holds the server's
  words when it refuses `proxy config`, as an active agent's does for its item list, until a configuration is admitted.
- **Breaking: the API client's telemetry follows the OpenTelemetry JSON-RPC conventions, v1.45.0**
  ([ADR 0024](docs/adr/0024-health-reports-and-telemetry.md) §4). `rpc.response.status_code` is now `rpc.status_code`
  (the JSON-RPC code as a string) on the span and on `rpc.client.call.duration`. A method the SDK's catalogue doesn't
  know is `rpc.method` = `_OTHER` on both, its span is named `jsonrpc` and carries the caller's name as
  `rpc.method_original`; a known method in another case is recorded in the catalogue's spelling. The span gains
  `jsonrpc.protocol.version` (`2.0`) and `jsonrpc.request.id`. The telemetry guide lists every old name beside its new one.
- **`AddZabbixWireClient` and `AddZabbixListener` register what they use.** Each calls `AddLogging()`, `AddMetrics()` and
  `TryAddSingleton(TimeProvider.System)`, as `AddHttpClient` does, so a client or listener a container builds always counts on
  that container's `IMeterFactory`. Before, a container without `AddMetrics()` sent a wire client's measurements to the wire's
  process-wide meter, shared by every container. `Community.Zabbix.Wire` now references `Microsoft.Extensions.Logging` and
  `Microsoft.Extensions.Diagnostics`, which every host already has.
- **Breaking:** every PowerShell parameter in one of Zabbix's grammars is the SDK's type for it: `-Delay`
  `ZabbixInterval` (a web scenario's `ZabbixDuration`), `-History`, `-Trends`, `-Timeout` and the housekeeper's periods
  `ZabbixDuration`, `-Port` and `-InterfacePort` `ZabbixPort`, `-Key` `ZabbixItemKey`, `-TrapperHosts` `ZabbixPeer[]`.
  `Get-Command` and the help name the type. What a script types and what reaches the server are unchanged (`-History
  90d` is ninety days, `{$MACRO}` and `{#MACRO}` bind); text the type refuses is now a
  `ParameterArgumentTransformationError` naming the parameter.
- **Breaking:** `Get-ZbxAgentItem -Key` and `Initialize-ZbxAgentHost -Key` are `ZabbixItemKey[]` and refuse at binding a
  key Zabbix can't read; `Test-ZbxAgentItem -Key` reads an unquoted key as typed (`1y` is the key `1y`).
- **The testing guide and the ClientTests sample use `Community.Zabbix.Testing`**: the API client is faked with
  `FakeZabbixApi` and `UseFakeApi`, and the agent sends to a `FakeZabbixServer`; a handler or listener of your own remains
  the way to answer what the fakes don't.
- **Breaking:** `ZabbixConfigurationExportRequest.Format` and `ZabbixConfigurationImportRequest.Format` are the model's
  new `ZabbixConfigurationFormat` (`Json`, `Xml`, `Yaml`), sent as `json`, `xml` and `yaml`, in place of a `string`.
  The export's `raw`, which the import refuses, has no member.
- **Breaking:** the module's `Community.Zabbix.PowerShell.Commands.ZabbixConfigurationFormat` is gone for the model's
  `Community.Zabbix.ZabbixConfigurationFormat`; `-Format Json`, `-Format yaml` and the rest bind as before.
- **The configuration commands call the SDK:** `Export-ZbxConfiguration` merges and redacts a JSON export with
  `ZabbixConfigurationDocument`, `Copy-ZbxHost` and `Copy-ZbxTemplate` export, rename and import with its calls, and the
  sender commands find the trapper with `GetTrapperNodesAsync`. What each sends and writes is unchanged. YAML and XML stay
  at the module's edge, carried as the server wrote them.
- **Breaking: the types a caller names to use the SDK are in `Community.Zabbix`.** `ZabbixTelemetryNames`
  (was `.Diagnostics`); `ZabbixProxyRefusedException`, the task and its result (`ZabbixProxyTask`,
  `ZabbixProxyTaskResult`, `ZabbixProxyTaskType`, `ZabbixProxyTaskResultStatus`), `ZabbixProxyConfiguration`,
  `ZabbixProxyConfigurationVerdict`, `ZabbixProxyDataPage`, `ZabbixProxyStatisticsRequest`, `ZabbixProxyStatisticsType`,
  `ZabbixProxyDiscovery` and the host and service it writes (were `.Proxy`); `ZabbixRequest` and
  `ZabbixConversationContext` (were `.Listening`, which no longer holds a public type); `ZabbixConnectorOptions` and
  `ZabbixConnectorRecord` (were `.Connector`); `ZabbixComponentHealthCheck`, its options and `ZabbixSendLoopContext`
  (were `.Hosting`); `DrainAsync` and `DeliverAsync`'s class (was `.Protocol`); and the stores, `ZabbixStore<T>`,
  `ZabbixMemoryStore<T>`, `ZabbixPersistentStore<T>`, `ZabbixStorePolicy<T>`, `ZabbixStoreEntry<T>` and
  `ZabbixStoreDropReason` (were `.Storage`). A handler typed for its services, a store factory and an
  OpenTelemetry setup now need only `using Community.Zabbix;`. A PowerShell cast takes the new full name:
  `[Community.Zabbix.ZabbixProxyDataPage]::new($rows)`.
- **Breaking: an agent's builder turns the application's health reports into items with `AddHealthReports()`,** not
  `AddHealthChecks()`, which on a service collection means the reverse (it registers checks). The classes are
  `ZabbixHealthReportsAgentBuilderExtensions` and `ZabbixHealthReportsPushAgentBuilderExtensions`; the predicate
  overload is `AddHealthReports(Func<HealthCheckRegistration, bool>?)`.
- **Breaking: every health check takes `name`, `failureStatus`, `tags` and `timeout` after its component's name,** in
  that order, as `AddCheck` does; a component with thresholds takes `configure` after them. The push, active and
  passive agents and both proxies gain `timeout`, so `configure` moves one place right, and the passive proxy gains
  `configure`: `AddZabbixPassiveProxy("dmz", configure: o => o.DegradedFillFraction = 0.5)`.
- **The API client's health check holds a refused credential until a call with the credential succeeds.** An expired
  token (`TokenExpired`), a refused login (`LoginFailed`) and a login that wants a second factor now fail it as an
  unknown token and a terminated session did, and none of them clears after 30 seconds: the idle probe,
  `apiinfo.version`, sends no credential and never clears it.
- **Breaking:** `ZabbixNotFoundException(string objectType, string name)` and `(string objectType, ulong id)` are the
  factories `ZabbixNotFoundException.ForName` and `ForId`, and `ZabbixVersionException(string message, Version serverVersion)` is
  `(string? message, Version serverVersion, Exception? innerException)`. An exception's first text is its message, so
  `new ZabbixVersionException("…", null)` and `new ZabbixNotFoundException("…", null)` compile.
- **The standard exception constructors take nullable arguments.** `message` and `innerException` of the API client's
  exceptions (`ZabbixApiException`, `ZabbixMfaRequiredException`, `ZabbixRefusedException`, `ZabbixVersionException`,
  `ZabbixNotFoundException`) are nullable, as `System.Exception`'s are.
- **A misspelt method in `Timeouts` fails validation.** A key that names no API method fails at start, naming the key;
  a method the SDK doesn't list takes its timeout through `WithTimeout(new ZabbixApiMethod("…"), …)`.
- **An HTTP 500 with no body says what it usually is**: the frontend's PHP stopping on `memory_limit` or
  `max_execution_time`. The exception is still an `HttpRequestException` with `StatusCode` 500.
- **Breaking:** **The watcher is the abstract class `ZabbixWatcher`, not the interface `IZabbixWatcher`.** `Watch` on
  `ZabbixClient` and on every node returns `ZabbixWatcher`; a member added later is virtual with a default, which no derived
  type has to write. A test fakes a watcher by deriving from it through its protected constructor.
- **Breaking:** **`IZabbixNode`, `IZabbixReadable` and `IZabbixWatchable` are gone.** No public member took them, and a
  member added to a public interface breaks every implementer. `GetLatestAsync`, `GetHistoryAsync` and `Watch` are virtual
  members of `ZabbixNode` and `ZabbixClient`, documented there; code that took "any node" takes a `ZabbixNode`.
- **A watch job's failed read carries its cause.** The job's error record is the read's own exception, with the category the
  commands give it (an expired token is an `AuthenticationError`), where it was one `ReadError` with a count. A watch whose
  reader fails ends `Failed`, with the exception as `JobStateInfo.Reason`; `Stop-Job` still ends it `Stopped`.
- **Breaking:** **`ZabbixWatchJob` derives from `Job2`, not `Job`.** Only a `Job2` may give the reason for the state it
  sets, as the engine's thread job does. Starting it again does nothing; suspending, resuming and unblocking it throw
  `NotSupportedException`.
- **Breaking:** **A conversation is `OnConnection`, and `OnRequest` is one frame in and one out.** The listener builder's
  `OnRequest(conversation)` and `OnRequest<TService>(conversation)` are now `OnConnection`, so a lambda that only throws
  names one contract and completion offers one parameter list. The `ZabbixListener` constructors keep their shape.
- **Breaking:** **An active proxy opens no trapper until you ask for one.** `ZabbixProxyOptions.UseTrapper` is `false` by
  default; a `Listen…` verb on the proxy's builder sets it, and a document row sets it with `"UseTrapper": true`. A proxy
  that only uploads no longer binds 10051 or needs allowed peers, and a trapper asked for without one fails at start naming
  `AllowPeer` and `UseTrapper`. A passive proxy always opens its trapper and no longer refuses `UseTrapper = false`.
- **`Bind(path)` on a standalone builder fails at the call.** A builder whose container has no `IConfiguration`, such as
  a `CreateBuilder`'s, throws `InvalidOperationException` naming `Bind(section)` (API client, agents, proxies, listener, wire client).
- **Guides name only members the SDK has.** `TryCreateClient`, the listener's handler shapes, the proxy's trapper switch
  and the health checks' parameter list are corrected, a documentation test checks every SDK name a guide puts in
  backticks against the public API, and the sender guide puts 8.0's `{$TRAPPER.ALLOWED_HOSTS}` first.
- **Breaking: the cmdlet base classes are closed to code outside the modules.** `ZabbixCmdlet`, `ZabbixServerCmdlet`,
  `ZabbixGetCmdlet<,>` and the other abstract bases stay public, since a public cmdlet needs an accessible base, but their
  constructors and the members a command calls or overrides are `private protected`; only their parameters are public.
  The generated commands override them as `private protected` too.
- **Breaking: an agent handler's key parameter is `-KeyName`.** `New-`, `Register-` and `Unregister-ZbxAgentHandler` take
  `-KeyName` (a key's name, without parameters) where they took `-Key`, and `ZabbixAgentHandlerBinding.Key` is `KeyName`.
  `Unregister-ZbxAgentHandler` takes key names by property name only (a `New-ZbxAgentHandler` binding still binds); the
  pipeline's value is the session.
- **Breaking: `ZabbixAgentHostItemStatus.Key` is a `ZabbixItemKey`**, as `ZabbixItem.Key` is, not text.
- **Breaking: `Copy-ZbxHost` and `Copy-ZbxTemplate` copy one source per `-NewName`.** A second host or template given or
  piped for the same `-NewName` is a `ZabbixCopyNeedsOneSource` error and is not copied; before, its import merged into
  the first copy. Both commands call the SDK's copy, which always reads the copy back.
- **Breaking:** the interface an item, a discovery rule or a prototype of either is polled through is `-Interface`, a
  `ZabbixReference<ZabbixHostInterface>` that takes an id or the interface (`Get-ZbxHostInterface`), on the `New-` and
  `Set-` commands; `-InterfaceId` is its alias, so scripts are unchanged, and `-InterfaceId 0` still sends `0`. A name is
  refused at binding: an interface has none. The commands' `InterfaceId` property is `Interface`.
- The help examples pass dates and lengths as the parameters take them (`-ActiveSince $start -ActiveTill
  $start.AddHours(2)`, `-Period 2h`, `-Clock (Get-Date).AddHours(-1)`), not Unix seconds; one labelled example shows that
  `-Clock` takes Unix seconds too.
- The CI job for PowerShell 7.7 imports the agent and proxy modules too: each starts a listener on loopback and the
  agent answers a key, so the three modules are tested on the newer of the two versions the guide claims.
- **Breaking:** **A server-wire request the protocol doesn't know is `_OTHER`.** `ZabbixWireClient.SendRequestAsync`
  with a request outside the protocol's list records `rpc.method` = `_OTHER` on `zabbix.wire.exchange.duration` (was the
  caller's text), names the span `zabbix` (was the caller's text), and keeps the text on the span as
  `rpc.method_original`, as the API client does. A dashboard that grouped by the caller's request name changes.
- **New tags split listener series.** A query over `zabbix.listener.*` that groups by every tag sees `network.type`
  (and `tls.protocol.version` on certificate connections) as new dimensions. No instrument, tag or event was renamed.
- **Breaking:** **The wire's, the agents' and the proxies' exceptions take their message first.** The data constructors are
  factories: `ZabbixServerRefusedException.ForRequest`, `ZabbixTrapperRefusedException.ForResponse`,
  `ZabbixAgentRefusedException.ForKey`, `ZabbixItemNotSupportedException.ForKey`, `ZabbixSenderCanceledException.ForBatch`,
  `ZabbixSenderIncompleteException.ForBatch`, `ZabbixProxyRefusedException.ForRequest`, and in the module
  `ZabbixParameterException.ForParameter`. The standard constructors take a nullable message and inner exception, so
  `new ZabbixServerRefusedException("…", null)` compiles.
- **Breaking:** **An instant of Zabbix's is `Clock`, any other `Timestamp`.** `ZabbixValue.Time` and `ZabbixSample<T>.Time` are
  `Clock` (and their constructors' `time` is `clock`); `ZabbixSendProgress.At` and `ZabbixStoreEntry<T>.Stored` are
  `Timestamp`. The module's value view heads its column `Clock`.
- **Breaking:** **The API clients' section is `Zabbix:Clients`, not `Zabbix:Servers`.** `ZabbixConfigurationSections.Servers` is
  `Clients`, and an environment variable is `Zabbix__Clients__prod__ApiToken`.
- **Breaking:** **One spelling for a configuration and a component's name.** A parameter that takes the configuration a
  method navigates is `configuration` (`AddZabbixClients`, `AddZabbixWireClients`, `AddZabbixAgents`, `AddZabbixProxies`,
  `AddPlugins(options, configuration)`), and a component's own section is `section` (`ZabbixPluginEntry.Register`).
  `ZabbixPushAgent`, `ZabbixActiveAgent` and `ZabbixPassiveAgent`'s `CreateBuilder` take `name`, as their doors do.
- **Breaking:** **`ZabbixEndPoint.Parse` throws `FormatException`** for text that isn't an endpoint, as `IPAddress.Parse`
  does, where it threw `ArgumentException`.
- **Breaking:** **The send loop's report and the proxy's page rows are in `Community.Zabbix`.** `ZabbixSendProgress`,
  `ZabbixSendOutcome`, `ZabbixProxyHistoryItem`, `ZabbixProxyDiscoveryItem`, `ZabbixProxyAutoregistrationItem`,
  `ZabbixProxyAvailabilityItem` and `ZabbixProxyAutoregistrationConnection` moved from the layer namespaces, because a caller
  that builds a send loop's context or a proxy's page names them.
- **The SDK keeps its obsoletion ids on for hand-written code.** The generator package's suppressor switches `ZBX1001` and
  `ZBX1002` off in System.Text.Json's generated serializer only, where the project switched them off for every file.
- **A history page's row count is on its span only.** `zabbix.tree.history.rows` is no longer a tag of
  `zabbix.tree.operation.duration`, where it made a series per page size; the `zabbix.tree.history.page` span still carries it.
- **`Community.Zabbix.Agent` depends on `Microsoft.Extensions.Configuration.FileExtensions`.** The agent file source is a
  `FileConfigurationProvider`, so the package brings it and the physical file provider, as `AddJsonFile` and `AddIniFile` do.
- **The ActiveAgent sample starts from a Zabbix agent's configuration file** when `ZABBIX_AGENT_CONF` names one, and from
  `ZABBIX_SERVER` otherwise.
- **Known limitations name two items for after 1.0:** a JSON-RPC batch call on the API client, which can be added without a
  break, and a load context of the modules' own for their third-party dependencies, the SDK's types staying in the default
  context so a script's type names resolve.
- **Breaking: `New-ZbxNetworkDiscoveryCheck -Key` is `-CheckKey`**, so `-Key` has one type, `ZabbixItemKey`, on every
  command: a discovery check's key is an SNMP OID or an agent key by the check's type, which is text. The hashtable it
  writes still carries the value as `key_`. No alias keeps `-Key`: the module's alias rule takes no former spelling.
  The description names the parameter (`cmdlets.builders.parameterNames` in `schema/overlay.json`).
- **Breaking: the item-key catalogue's factories take overloads, not default arguments** (`ZabbixItemKeys.Cpu.Load()`,
  `Load(scope)`, `Load(scope, window)`, and so on for every factory). A default is compiled into the caller, an overload
  is not. A call that named a later argument and skipped earlier ones (`Process.Count(state: ZabbixProcessState.Running)`)
  now passes the earlier ones (`Process.Count(null, null, ZabbixProcessState.Running)`); the key it writes is the same.
- **Breaking: the bundled items' classes take a parameterless constructor and one that takes a `TimeProvider?`**
  (`ZabbixFileItems`, `ZabbixFileSystemItems`, `ZabbixNetworkItems`, `ZabbixProcessItems`, `ZabbixSystemItems`,
  `ZabbixWebItems`), where each took `TimeProvider? time = null`. Source that calls either form compiles unchanged;
  a compiled caller rebuilds.

### Known limitations

- Zabbix's Windows-only sources (registry, performance counters, services, WMI, event logs), its log file keys and a few
  keys with no source in the framework are not bundled; a template that uses them gets those keys' reasons
  (`docs/guides/bundled-items.md`).
The main ones; [docs/KNOWN-LIMITATIONS.md](docs/KNOWN-LIMITATIONS.md) lists them all and explains each.

- Periods of the week stay seconds (an SLA schedule's periods); Zabbix's `0` for "not
  yet" reads as `ZabbixClock.UnixEpoch`.
- Eighteen API fields stay untyped `JsonElement?` (free-form JSON whose shape Zabbix does not
  fix, and an entity in `configuration.importcompare`'s answer, a piece of the import format);
  `zabbix.stats`' parts that differ between components and versions are kept as the server sent them.
- Version gating is at run time only (`ZabbixVersionException`); there is no compile-time version analyzer.
- The 8.0 emulations of the removed mass-update and host interface methods are not atomic (reads, then a write).
- The passive proxy answers every `active checks` request in full; agent sessions are in memory and do not survive a
  restart.
- A wire client's call that fails is retried for up to 30 seconds by default; the modules' commands try once unless
  `-MaximumRetryCount` is given, and then retry at a constant interval, without backoff.
- A durable store's `TryWrite` is accepted, not committed: `WriteAsync` waits for the commit, which the store's own loop
  makes asynchronously, batching what was written meanwhile ([KNOWN-LIMITATIONS](docs/KNOWN-LIMITATIONS.md)).
- The tree has no trends read (`TrendsAsync`) and no template or proxy nodes.
- `Copy-ZbxHost` retargets graph items and trigger expressions, but not a calculated item's formula that names the
  source host.
- The modules' TLS parameters take certificate, key, CA and CRL files only, not an `X509Certificate2` or a
  certificate store.
- Requires .NET 10 (`net10.0` only) and PowerShell 7.6 or later.
- The APM objects (`apmlog`, `apmmetric`, `apmspan`, `apmtrace`) have SDK clients and no cmdlets.

[Unreleased]: https://github.com/schroeder247/community-zabbix/commits/main
