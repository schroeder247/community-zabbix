<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Overview

Community Zabbix is a .NET SDK and three PowerShell modules for Zabbix 7.0, 7.4 and 8.0. This page explains why the
project exists, what each part is for, and where to learn it.

## Why it exists

Zabbix is reached in two ways. Its JSON-RPC API manages configuration: hosts, templates, users and everything else you
set up in the frontend. Its own TCP protocol carries monitoring data: values from agents and senders, checks, and the
server's status. Zabbix ships command-line tools for the protocol (`zabbix_sender`, `zabbix_get`) and C programs for the
agent and proxy, but nothing for .NET or PowerShell. Teams end up writing JSON by hand, shelling out to command-line
tools, or running extra agents beside their applications.

This project covers both sides natively:

- **Typed access to the whole API.** Every object and method of the three supported versions is generated from Zabbix's
  own source, so a call the connected server doesn't support fails before it is sent, and a query Zabbix can't express
  doesn't compile.
- **The Zabbix protocol as .NET classes.** Send values, read agents, and run agents, proxies and listeners inside your own
  applications, so your code answers the server directly.
- **PowerShell built on the same code.** The modules are a layer over the SDK, so a script and a C# program behave the
  same way, with the same retries, batching and error handling.
- **Standard .NET throughout.** Dependency injection, `IConfiguration`, `ILogger`, OpenTelemetry, health checks and
  `IAsyncEnumerable<T>` work as they do in any modern .NET library.

## The parts, and why each is included

| Part | Why it's included | Learn it |
| --- | --- | --- |
| `Community.Zabbix.Sdk` | Manage everything in Zabbix through its API, with typed requests, LINQ queries and batches | .NET chapters [2](../sdk/02-api-client.md) to [4](../sdk/04-api-at-scale.md) and [6](../sdk/06-read-and-watch-values.md) |
| `Community.Zabbix.Wire` | Send values and discovery data, read agents and ask the server for its status, as `zabbix_sender` and `zabbix_get` do | [5. The wire client](../sdk/05-wire-client.md) |
| `Community.Zabbix.Agent` | Make your application a Zabbix agent that answers keys from your code and survives outages | [7. Agents](../sdk/07-agents.md), [8. Custom items](../sdk/08-custom-items.md), [9. Stores](../sdk/09-stores.md) |
| `Community.Zabbix.Proxy` | Run a passive agent, a proxy, a trapper or a connector endpoint inside your application | [11. Proxies](../sdk/11-proxies.md), [12. Listeners](../sdk/12-listeners.md) |
| `Community.Zabbix.Agent.Storage.EntityFrameworkCore` | Keep unsent values in a database across restarts | [9. Stores](../sdk/09-stores.md#use-the-ef-core-store) |
| `Community.Zabbix.Agent.Plugins` | Let operators add item keys from a folder, without rebuilding the application | [8. Custom items](../sdk/08-custom-items.md#load-keys-from-plugins) |
| `Community.Zabbix.Agent.DotNet` | Monitor every .NET application on a host with no code in them | [10. .NET applications](../sdk/10-dotnet-applications.md) |
| `Community.Zabbix.Testing`, `Community.Zabbix.Testing.Server` | Test code that uses the SDK without a Zabbix server | [16. Test your code](../sdk/16-testing.md) |
| `Community.Zabbix` module | Administer Zabbix from PowerShell: every API object, values, watches and configuration files | PowerShell chapters [1](../powershell/01-quickstart.md) to [5](../powershell/05-values.md) |
| `Community.Zabbix.Agent` module | Run an agent in a PowerShell session, answering keys from scriptblocks | [6. Agents](../powershell/06-agents.md) |
| `Community.Zabbix.Proxy` module | Run a proxy in a PowerShell session, and read a connector's stream | [7. Proxies and connectors](../powershell/07-proxies.md) |

Each package brings the ones it depends on. [Install](install.md) lists them with the supported .NET and PowerShell
versions.

## Where to start

- New to Zabbix: [Zabbix concepts](zabbix-concepts.md), then a [lab server](lab.md).
- Writing C#: [the .NET path](../sdk/README.md).
- Writing scripts: [the PowerShell path](../powershell/README.md).

## What each part can do

The rest of this page lists the features of each package and module in detail.


## .NET packages

### `Community.Zabbix.Sdk`: the API client

- Every method of the Zabbix 7.0, 7.4 and 8.0 API, 244 methods on 68 objects, as typed clients (`zabbix.Hosts`,
  `zabbix.Items`, …), read with a lambda (`zabbix.Hosts.GetAsync(q => q.Search.VisibleName = "web")`), created from the
  fields they require and a lambda for the rest (`zabbix.Hosts.CreateAsync("web-02", [groupId], h => h.Tags = [("env", "prod")])`),
  and changed through a node's lambda (`zabbix.Hosts["web-02"].UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled)`).
- Requests whose required fields the compiler checks, and nested values without `new`: a group by its id, a tag or a user
  macro as a pair, and a host's interface from `ZabbixInterface.Agent(address)`, `Snmp`, `Ipmi` or `Jmx`.
- Types where the API takes text: a get's output, select and sort fields are the record's own (`ZabbixField<TRecord>`), so a
  host's field doesn't compile in an item's query, and its sort is one list of fields, each ascending or `Descending()`. An
  item's update interval converts from a `TimeSpan` (`ZabbixInterval`), as do its history, trends and timeout
  (`ZabbixDuration`); an interface's port from an `int` (`ZabbixPort`); and a trapper item's allowed hosts from an `IPAddress`
  or an `IPNetwork` (`ZabbixPeer`). Each has a `Parse` that takes Zabbix's spelling, macros included.
- A model generated from each Zabbix version's own source: a method or field the connected server's version does not
  have is refused before anything is sent.
- API tokens, or a user name and password whose session is renewed when the server ends it.
- A client built in one line from the frontend's address
  (`new ZabbixClient("https://zabbix.example/", token)`), one with more to set from `ZabbixClient.CreateBuilder()`, or named
  clients registered with `AddZabbixClient("prod")` and bound from `appsettings.json`, with the same verbs (`WithEndpoint`,
  `WithToken`, `WithTimeout`, `ConfigureResilience`) and the same HTTP pipeline either way.
- Timeouts, a circuit breaker and a concurrency limit on every call; a read is retried with backoff on a transient
  failure, and a write only when it never left.
- Batches: `zabbix.CreateBatch()` sends typed calls in one request, as one JSON-RPC batch, and each call reads its own
  result or error, matched by id.
- A tree of hosts, groups and items: `zabbix.Hosts["web-01"].GetLastAsync(ZabbixItemKeys.Cpu.Load())` reads a value as its
  type, `zabbix.Hosts[10084]` is the same host by its id, `host.Items["system.uptime"]` reaches an item,
  `zabbix.HostGroups["Linux"].Hosts["web-01"]` reaches a host through its group, and `GetLatestAsync` and `GetHistoryAsync`
  read values as streams. A `Get…Async` throws when there's nothing to return, and its `Find…Async` returns `null`.
- Every asynchronous method takes an optional `CancellationToken` last, on every form: `zabbix.Hosts.GetAsync()`,
  `GetAsync(stoppingToken)`, `GetAsync(q => q.Limit = 10, stoppingToken)`.
- `ZabbixItemKey<T>`, a key with its type, and `ZabbixItemKeys`, Zabbix's own keys with theirs.
- Watchers that poll a host, a group or an item and yield each new value once.
- The mass-update and host interface methods Zabbix 8.0 removed, emulated on 8.0.
- A link to any object's page in the web frontend.
- OpenTelemetry traces and metrics, and logs with fixed event ids that keep secrets and item keys out.

### `Community.Zabbix.Wire`: the Zabbix protocol

`ZabbixWireClient` speaks to a server, a proxy or an agent. `ZabbixClient` speaks JSON-RPC to the frontend.

- `SendAsync` sends values to trapper items, as `zabbix_sender` does: `wire.SendAsync("web-01", requests, 42)`. It follows HA
  nodes and the server's redirects, and reports how many values the server did not accept.
- `GetAgentItemAsync` reads an item from an agent, as `zabbix_get` does.
- `GetStatusAsync`, `GetStatisticsAsync` and `GetQueueAsync` ask a server for its status, statistics and queue, as the
  web frontend does, and answer them as records: `ZabbixServerStatus`, `ZabbixServerStatistics`, `ZabbixQueueDelays`.
- `TestItemAsync`, `TestReportAsync` and `SendAlertAsync` run the frontend's tests of an item, a report and a media type,
  and answer what each did.
- It names a peer as `host` or `host:port`, as Zabbix's own configuration spells one.
- `new ZabbixWireClient("zbx-server-01")` takes a server. `ZabbixWireClient.CreateBuilder()` sets more, such as the one
  server or HA cluster (`WithServer`), a token, TLS and logging, and checks it all when it builds. `AddZabbixWireClient("prod")`
  registers a named client in a host with the same verbs, and `IZabbixWireClientFactory` returns it. The container owns
  that client: disposing it where you use it leaves it running for the rest of the application.
- TLS with certificates or a pre-shared key (PSK), set with Zabbix's own setting names, including certificate
  revocation lists and issuer and subject checks. The builders of the wire client, the agents and the proxies share one set
  of connection verbs: `WithPsk`, `WithCertificate` (PEM files, or an `X509Certificate2` and the authorities to trust),
  `WithPeerCertificateIssuer`, `WithPeerCertificateSubject`, `WithTimeout` and `WithCompression`.
- Retries on Polly's resilience pipelines, around the HA node walk: a call is tried again with backoff when no node received
  it or when it's a read, and a write the server may have received, or a TLS handshake either end refused, is never sent again. `ConfigureResilience` and
  `AddResilience`, on the wire client's, the agents' and the active proxy's builders, tune them and add to them, and a
  configuration section binds them.

### `Community.Zabbix.Agent`: agents in your application

- `ZabbixPushAgent.CreateBuilder("web-01")` and `ZabbixActiveAgent.CreateBuilder("web-01")` build an agent with no host, which
  checks its options when it builds and stops when it's disposed. `AddZabbixPushAgent("web-01")` and
  `AddZabbixActiveAgent("web-01")` register the same classes as hosted services on the .NET generic host, with the same verbs.
  The name is the agent's host unless set. They do not need the API client.
- The push agent collects values from your own sources on a schedule and sends them to Zabbix: `AddPoll` reads a typed
  item, from a value at hand or a service of the agent's container, and `AddSource` takes any stream of values.
- `AddMeter` makes the push agent send, and the active agent answer, what your application's `System.Diagnostics.Metrics`
  meters record, with no key declared twice: counters as running totals, gauges, and histograms as their count, sum, least,
  greatest, percentiles and buckets, with `dotnet.meter.discovery` for discovery rules. Microsoft's metrics rules and the
  `Metrics` section decide which meters reach an agent. `ZabbixDiscovery` writes an item's own discovery rows.
- The active agent runs Zabbix active checks: the server says which item keys to collect, and your items answer them.
  `AddItem` takes a delegate whose shape says what it needs (a value at hand, the key's parameters, a read that waits on
  I/O, or a service), and the key's type fixes the type of the value.
- `AddServerActive` adds a destination, and several nodes in one call are an HA cluster. An agent sends to every destination it has,
  over the connection the connection verbs set (`WithPsk`, `WithCertificate`, `WithTimeout` and the rest).
- Item providers: a library's keys, implemented against `Community.Zabbix.Abstractions` alone, added to an active or a
  passive agent with `AddItems`, or `agent.Items.Add` while it runs.
- Zabbix's own item keys, answered by every active and passive agent: memory, processors, file systems, processes,
  files, network interfaces and services, web pages and certificates, with Zabbix's parameters and values, and
  Zabbix's `AllowKey` and `DenyKey` rules to restrict them.
- A send loop that batches and retries, and keeps each value until the server confirms it. An active agent whose item
  list can't be fetched asks again with backoff, as Zabbix's agent does.
- In-memory and durable stores (`UseStore`, `UseMemoryStore`), the same verbs on a push agent's and a proxy's builder, and
  health checks for the application's health endpoint, added as a library adds them: `services.AddHealthChecks().AddZabbixActiveAgent("web-01")`.

### `Community.Zabbix.Proxy`: listeners and proxies

- A trapper that accepts values from `zabbix_sender` and agents.
- A passive agent that answers the server's polls with your handlers.
- An active and a passive proxy: configuration from the server, and data uploaded through a durable buffer.
- The HTTP endpoint a Zabbix connector streams item values and events to.
- Lists of allowed peers, TLS and PSK, on Kestrel's socket transport without starting a web server.
- `ZabbixPassiveAgent.CreateBuilder("web-01")` builds a passive agent with no host, and `AddZabbixPassiveAgent("web-01")`
  registers one in a host, with the same verbs: `AllowPeer` takes an `IPAddress`, an `IPNetwork`, or a DNS name, and
  `AllowPsk` a peer's key as bytes.
- `ZabbixActiveProxy.CreateBuilder("proxy-01")` and `ZabbixPassiveProxy.CreateBuilder("dmz-proxy")` build the proxies, and
  `AddZabbixActiveProxy` and `AddZabbixPassiveProxy` register them in a host, with the same verbs: `WithServer` for the one
  server or HA cluster an active proxy reports to, `WithVersion`, `WithPsk` for the proxy's own key and the other connection
  verbs, `AllowPeer` and
  `AllowPsk`, the store's verbs, `Listen`, `ListenLocalhost` and `ListenAnyIP` for the trapper, `AddProvider`, and `OnTask`, `OnConfiguration`, `OnStatistics`, and `OnQueue` for what answers the
  server.
- `ZabbixListener.CreateBuilder()` builds a listener of your own on Kestrel's socket transport (`Listen`, `ListenLocalhost`, `ListenAnyIP`: an endpoint per call), and
  `AddZabbixListener("intake")` registers one in a host, with `AllowPeer`, `AllowPsk`, the connection verbs (`WithPsk`,
  `WithCertificate`), and `OnRequest`. A trapper is a source of a push agent (`WithTrapper`), with the options a proxy's
  trapper takes. The connector endpoint maps into an ASP.NET Core application.

### `Community.Zabbix.Agent.Storage.EntityFrameworkCore`: a durable store

- Keeps values in a database until the server has them, so a restart loses nothing, on the EF Core provider you
  choose: `UseEntityFrameworkStore(db => db.UseSqlite("Data Source=agent.db"))` on a push agent's or a proxy's builder.

### `Community.Zabbix.Agent.Plugins`: plugins from a folder

- Loads item providers from a folder the configuration names, as Zabbix's agent loads modules: only listed
  plugins, each in a load context of its own, so plugins can depend on different versions of one package.
- A plugin that cannot be loaded stops the agent from starting; on Linux and macOS, so does a plugin whose files, or a
  folder above it, other accounts can write.

### `Community.Zabbix.Agent.DotNet`: the host's .NET applications

- The other .NET applications on an agent's host as item keys, with no code in them, as Zabbix's Java gateway reads JVMs:
  `AddDotNetApplications("orders-*")` on an active or passive agent's builder.
- `dotnet.app.discovery` finds each .NET process from .NET 6 by its local diagnostics port and names it by its
  `OTEL_SERVICE_NAME` or entry assembly; the agent's own process is one more application, read in-process.
- `dotnet.app.metrics[app]` gives every instrument and series of the runtime's measures, ASP.NET Core's, HttpClient's and the
  meters you name as one JSON document for dependent items; `dotnet.app.info`, `dotnet.metric` and `dotnet.metric.discovery`
  give the process's facts, one value, and the series' discovery rows; `dotnet.app.running` is `1` while an application runs
  and `0` once it has gone; `dotnet.app.get` gives every application's instruments of some meters in one array, for a template
  that discovers inside each.
- Two Zabbix templates, ".NET applications by SDK agent" and its active twin, in Zabbix's 7.0 export format for 7.0, 7.4 and
  8.0: each application's CPU and memory, the GC, the thread pool, lock contentions, exceptions, JIT and assemblies, seven
  triggers (thread-pool starvation, GC pause time, an exception spike, a heap that only grows, a restart, an application that
  goes), and a dashboard; overrides read .NET 6 to 8's counters where those runtimes have no instrument.
- Two more, "ASP.NET Core by SDK agent" and its active twin, for ASP.NET Core 8 and later: each application's and each route's
  requests, 5xx responses, mean requests in progress and p95 duration, active requests, and Kestrel's connections, queues and
  rejections, from one master on `dotnet.app.get` and two dependent discovery rules; triggers on the 5xx share and the mean
  duration for each application and route, on Kestrel rejecting connections, and on the runtime's limits leaving series unread;
  and a dashboard. They link beside the .NET applications templates on one host.
- A runtime before .NET 9 is read from its event counters, under the names of the .NET 9 instruments, so one set of items
  reads every runtime.
- Read-only and local: a session starts with the first key that names an application and ends when it exits or goes
  unasked for an hour; every command to a port is the package's own, a Windows pipe is opened at the identification level
  so its server can't act as the agent, and no environment variable but `OTEL_SERVICE_NAME` is decoded.
- Shares the runtime's metrics session with dotnet-counters and dotnet-monitor when their settings match; the runtime's
  limits, `MaxHistograms` and `MaxTimeSeries`, are options, for an application with more routes than 20 histogram series hold.

### `Community.Zabbix.Testing` and `Community.Zabbix.Testing.Server`: fakes for your tests

- `FakeZabbixApi` (`Community.Zabbix.Testing`) answers the API client by method, with the results and errors a test gives it,
  and records every call: `ZabbixClient.CreateBuilder().UseFakeApi(api)`. The client's serialization, version gate, retries and
  telemetry run above it, and nothing goes to a network. The package takes the API client alone, so a test of code that calls
  the API restores what the application does and runs on .NET's shared framework alone.
- `FakeZabbixServer` (`Community.Zabbix.Testing.Server`) listens on a loopback port and answers `sender data`, `agent data`
  and an active agent's `active checks` as the server's trapper does, recording every value it takes:
  `AddServerActive(server.EndPoint)` on an agent's builder. It's made of the listener, so its tests run on ASP.NET Core's shared
  framework.
- Built on the other packages' public API only, with no test framework: the fakes record, and a test asserts with the
  framework it has. A proxy's side of the server isn't answered.

## What the .NET 11 build adds

Each package carries a build for .NET 10 (`net10.0`) and one for .NET 11 (`net11.0`), with the same public API
([ADR 0029](../adr/0029-target-frameworks.md)). An application on .NET 11 gets the `net11.0` build, which differs where .NET 11
does the same work better:

- **Fewer packages.** .NET 11 carries nine Microsoft.Extensions libraries in its shared framework: the abstractions of
  configuration, dependency injection, logging, hosting, diagnostics, caching and file providers, Options and Primitives.
  The `net11.0` builds don't ask for them, so an application on .NET 11 restores them from no package and gets them
  serviced with the runtime.
- **The runtime's own async.** The `net11.0` builds compile their async methods for .NET 11's runtime async, as .NET 11's
  own libraries are compiled: no state machine per method, so a profiler's or a debugger's stack shows the SDK's methods
  themselves. Measured on the API client: 2.4% fewer bytes allocated per call, and `Community.Zabbix.Sdk.dll` 5% and
  `Community.Zabbix.Wire.dll` 9% smaller.
- **Compressed frames without a stream.** The wire compresses and inflates frames with .NET 11's streamless zlib encoder
  and decoder. Writing a 99 KB batch that compresses to 5 KB allocates 144 bytes instead of 16.6 KB, and a compressed body
  a connection holds in several segments is inflated a segment at a time, without first being copied into one array. The
  bytes on the wire are the same.
- **No exception for a process that has gone.** `Community.Zabbix.Agent.DotNet` looks up the process behind a diagnostics
  port with `Process.TryGetProcessById`, so an application that exits between the scan and the lookup costs no exception.

Everything else .NET 11 improves, from the JIT to Native AOT's interface dispatch and TLS
hardening, reaches an application through the runtime, with either build. The modules are built for .NET 10 and load in
PowerShell 7.7 unchanged.

## Trimming and native AOT

A package marked compatible builds with `IsAotCompatible`, so the trim and AOT analyzers check it alone, and CI publishes
`tests/probes/Zabbix.AotSmoke` with native AOT under `-warnaserror`, every compatible library rooted whole, so they are also
checked together. An application that leaves out the other packages stays trimmable and AOT-compatible.

| Package | Trimming and native AOT |
| --- | --- |
| `Community.Zabbix.Abstractions` | Compatible |
| `Community.Zabbix.Api` | Compatible |
| `Community.Zabbix.Sdk` | Compatible |
| `Community.Zabbix.Wire` | Compatible |
| `Community.Zabbix.Agent` | Compatible |
| `Community.Zabbix.Proxy` | Compatible |
| `Community.Zabbix.Testing` | Compatible |
| `Community.Zabbix.Testing.Server` | Compatible |
| `Community.Zabbix.Agent.Storage.EntityFrameworkCore` | Not compatible: EF Core builds its model by reflection |
| `Community.Zabbix.Agent.Plugins` | Not compatible: it loads plugin assemblies at run time |
| `Community.Zabbix.Agent.DotNet` | Not compatible: TraceEvent, which it reads applications with, is neither trimmable nor AOT-compatible |

The PowerShell modules run inside `pwsh`, which isn't trimmed or AOT-compiled.

## PowerShell modules

### `Community.Zabbix` (268 cmdlets)

- `Connect-ZbxServer` with an API token or a user name and password, and several named connections in one session;
  `Set-ZbxContext` makes one of them the current server.
- `Get-`, `New-`, `Set-` and `Remove-` commands for every API object, with pipeline input, `-WhatIf` and `-Confirm`,
  and tab completion of names from the server.
- Configuration export, import, comparison and testing in JSON, XML or YAML, and copies of hosts, templates and items.
- History and trends, live watches of items, hosts and groups, and problem acknowledgement.
- `Send-ZbxData` and `Get-ZbxAgentItem` over the Zabbix protocol, and the server's queue and status.
- `-MaximumRetryCount` and `-RetryIntervalSec` on `Connect-ZbxServer` and every command that speaks a Zabbix protocol, as
  `Invoke-RestMethod` takes them: a call is tried once unless you ask for retries.
- `Show-ZbxPage` opens any object's page in the web frontend.
- `Enable-ZbxTelemetry`, `Disable-ZbxTelemetry` and `Get-ZbxTelemetry` export the logs, spans and metrics over OTLP.
- Help with examples for every command.

### `Community.Zabbix.Agent` (19 cmdlets)

- Runs an active or a passive agent in a PowerShell session, with item handlers written as scriptblocks, registered and
  unregistered while it runs.
- Loads the same plugins a .NET agent loads (`-Plugin`, `-PluginPath`, `-PluginSetting`).
- Sets up the agent's host in Zabbix, exports it with its items, and removes what it set up.
- Shows a running agent's status and log, and tests an item key without a server (`Test-ZbxAgentItem`).

### `Community.Zabbix.Proxy` (22 cmdlets)

- Runs an active or a passive proxy in a PowerShell session, with scriptblocks that provide its data.
- Builds, sends and receives proxy protocol messages (`New-ZbxProxyData`, `Send-ZbxProxyData`, `Receive-ZbxProxyConfig`).
- Reads the stream a Zabbix connector sends (`Read-ZbxConnectorStream`).
