<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0016. .NET application monitoring, as Zabbix monitors Java

- **Status:** Accepted; amended 2026-11-29 (§3: the metric keys follow 0015 §2 as its step 1 builds it); amended
  2026-11-30 (§2, §3, §4, §5, §6, §7 and Consequences, from the design of step 1: sticky names, the JSON, what an
  attached runtime gives, sessions on demand, and the package's own identification-only connections); amended again
  2026-11-30 (§3, §4 and Order, from the design of step 2: the `dotnet.app.running` key, the template names, the
  dashboard, the .NET 6–8 variants, lost resources and where the templates live); amended a third time 2026-11-30 (§3,
  §4, §5, §7, Order and Consequences, from the design of step 3: the `dotnet.app.get` key, what an attached runtime's
  levels and histograms give, the histogram limits as options, and the ASP.NET Core templates); amended 2026-12-01 (§6:
  the trust model, from the code review)
- **Date:** 2026-11-29
- **Amends:** [0015](0015-dotnet-measures-as-items.md) §3 (the agent's own process is one discovered application, not a separate key family) and §5 (the diagnostics package is `Community.Zabbix.Agent.DotNet`, this method's core).

## Context

Zabbix monitors any Java application in depth without changing it: the application opens JMX, a host's template asks
for `jmx[...]` items, and the Java gateway reads the MBeans. An administrator links a template and gets the JVM's heap,
GC, threads and the application's own beans. The maintainer asked for the same for .NET: "in depth .net monitoring
like java has", with items "named and built to be easy and intuitive from the server and templating side", and asked
whether it beats what Zabbix 8.0 brings.

.NET has the equivalent of JMX. Every .NET process since .NET Core 3.0 opens a diagnostics port, local IPC that
`dotnet-counters`, `dotnet-trace` and `dotnet-monitor` use. A tool on the same host can read a running application's
runtime counters and every meter it publishes, with no code in the application. For an out-of-process listener, the
runtime even computes the histograms' percentiles. ADR 0015 lists this as one package; this record makes it a monitoring
method of its own.

**Zabbix 8.0's APM.** Zabbix 8.0 receives OpenTelemetry data instead:
- **Where it lands:** only a proxy receives it, over OTLP/gRPC on port 4317. The server doesn't, and OTLP/HTTP needs a
  Collector in front.
- **Storage:** the data must be stored in a ClickHouse history backend.
- **Reading it:** through a new item type, Telemetry query, with a generic template.

It brings traces and logs, from any language. It needs 8.0, a proxy, ClickHouse, and an application built with the
OpenTelemetry SDK.

## What the sources say

| Source | Rule | What it decides |
| --- | --- | --- |
| [Java gateway](https://www.zabbix.com/documentation/7.0/en/manual/concepts/java), [JMX monitoring](https://www.zabbix.com/documentation/7.0/en/manual/config/items/itemtypes/jmx_monitoring) | A gateway reads a running JVM's beans for `jmx[object,attribute]` items; one template covers any Java application | The shape to match: no code in the application, one template, generic keys |
| [Diagnostics client library](https://learn.microsoft.com/dotnet/core/diagnostics/diagnostics-client-library) | A tool lists the .NET processes on a host and starts an EventPipe session on one, over the local diagnostics port | Attach, discover, read |
| [Built-in runtime metrics](https://learn.microsoft.com/dotnet/core/diagnostics/built-in-metrics-runtime), [EventCounters](https://learn.microsoft.com/dotnet/core/diagnostics/available-counters) | .NET 9 publishes the `System.Runtime` meter; .NET 6 to 8 publish the `System.Runtime` event counters | One set of names for every runtime |
| [dotnet-monitor](https://learn.microsoft.com/dotnet/core/diagnostics/dotnet-monitor) | A sidecar that serves the same data over an authenticated HTTP API | The remote source |
| [dotnet-dsrouter](https://learn.microsoft.com/dotnet/core/diagnostics/dotnet-dsrouter) | Its TCP endpoint is unauthenticated and unencrypted, for development | Not a remote source |
| [Diagnostics IPC protocol](https://github.com/dotnet/diagnostics/blob/main/documentation/design-docs/ipc-protocol.md) | ProcessInfo, ProcessEnvironment, CollectTracing and StopTracing are documented, versioned commands; the ports' names in the temporary directory | The package's own connections, and how ports are found |
| [`MetricsEventSource`](https://github.com/dotnet/runtime/blob/main/src/libraries/System.Diagnostics.DiagnosticSource/src/System/Diagnostics/Metrics/MetricsEventSource.cs) | One metrics aggregation per process; from .NET 8 a shared session joins only with equal settings; histograms as interval quantiles | What an attached application gives, and sharing with other tools |
| [Zabbix 8.0: what's new](https://www.zabbix.com/documentation/8.0/en/manual/whatsnew), [Monitor OpenTelemetry](https://www.zabbix.com/documentation/current/en/manual/installation/guides/more/monitor_opentelemetry) | OTLP/gRPC into a proxy, stored in ClickHouse, read with Telemetry query items | What this method complements |
| [OpenTelemetry environment variables](https://opentelemetry.io/docs/specs/otel/configuration/sdk-environment-variables/) | `OTEL_SERVICE_NAME` names a service | An application's name, shared with the APM |
| [Autoregistration](https://www.zabbix.com/documentation/7.0/en/manual/discovery/auto_registration) | An active agent's host metadata lets an action create the host and link templates | Agents that come and go, such as containers |

## Decision

### 1. The method

An SDK agent on an application's host, or in its pod, attaches to the .NET processes there over the diagnostics port and
answers `dotnet.*` keys for each. An administrator links one template to the host. It discovers the applications, and
each gets items, triggers and a dashboard. The application isn't changed, and the agent never needs a network path to
it.

Data comes from three sources, behind the same keys:
- **Attach:** the diagnostics port, for every .NET process the agent may read.
- **In-process:** an application that runs an SDK agent itself answers for itself, with its health checks and meters
  (0015).
- **dotnet-monitor:** its authenticated HTTP API, where it's already deployed.

### 2. Applications and their names

An application's name is its `OTEL_SERVICE_NAME`, so it carries the same name in this method's items and in Zabbix 8.0's
traces. Without one, or with one that can't name an item (empty, longer than 256 characters, or holding a control
character), the name is the entry assembly's. A name is sticky: an application keeps the name it was discovered with
until it exits, and a process whose name a running application holds is told apart by its process id
(`orders-api@1234`); when the agent starts and finds several, the oldest keeps the bare name. A process id changes on
restart, so instances that must keep their history get their own names. Names compare ordinally, as item keys do, and the
agent's filter by name ignores case. An empty application parameter names the agent's own process. The agent reads that
one variable from a process's environment and decodes no other, since the rest can hold secrets.

### 3. The keys

The agent answers a small, generic set of keys, as the Java gateway answers `jmx[object,attribute]`:

| Key | Value |
| --- | --- |
| `dotnet.app.discovery` | A row per application: `{#DOTNET.APP}`, `{#DOTNET.PID}`, `{#DOTNET.RUNTIME}` |
| `dotnet.app.metrics[app]` | Every collected measure of the application, as JSON: the master of the template's dependent items |
| `dotnet.app.info[app]` | The runtime version, OS and architecture, start time, GC mode and processor count, as JSON |
| `dotnet.app.running[app]` | `1` while an application of that name runs on the host, `0` once it has exited or when the agent knows none of that name |
| `dotnet.app.get[apps,excluded,meter…]` | The applications whose names match the first regular expression and not the second, ordered by name, each with its identity and the instruments of the named meters (every meter when none is named), as a JSON array: the master of a template that discovers across applications |
| `dotnet.metric[app,instrument,tag…]` | One measure, for an item written by hand |
| `dotnet.metric.discovery[app,instrument,rows]` | A row per series the application publishes: `{#METER}`, `{#INSTRUMENT}`, `{#KIND}`, `{#UNIT}`, and a macro per tag |

- **Names.** An instrument is named as .NET documents it: `dotnet.gc.collections`, `dotnet.thread_pool.queue.length`,
  `http.server.request.duration`. A histogram's statistics are suffixes, as in 0015 §2, carried in the `instrument`
  parameter: `dotnet.metric[orders-api,http.server.request.duration.p95,…]`. Tags follow 0015 §2's fixed order, and a
  tag value is the runtime's text, which is 0015's, so both methods make one key for one series.
- **Discovery rows.** `dotnet.metric.discovery[app,instrument,rows]` takes 0015's `instrument` and `rows` parameters, so
  a template holds one rule per instrument, and its rows are 0015's, `{#LE}` included where it offers buckets. It serves
  a rule written by hand for one application; a template that discovers across applications reads `dotnet.app.get`
  (below).
- **One name on every runtime.** An application on .NET 6, 7 or 8 publishes event counters instead of the
  `System.Runtime` meter. The agent maps each counter to the .NET 9 instrument that measures the same thing, so a
  template works on every runtime. A counter with no such instrument keeps its own name and unit (`cpu-usage`, in %).
- **What an attached application gives.** Out of process the runtime aggregates, so a histogram gives the runtime's own
  `.p50`, `.p95` and `.p99` for each interval and, from .NET 8, `.count` and `.sum`; never `.min`, `.max` or `.bucket`,
  which only the agent's own process gives. .NET 6 and 7 report no up-down counters out of process. A counter's value is
  the runtime's from .NET 8; before, it's the agent's running total of the reported increments, which starts at the
  attach. An up-down counter's value counts from the series' first measurement in the session, so a level read after an
  attach is offset by what was open then, and can be negative. An interval without a measurement gives a histogram no
  percentiles. The runtime tracks at most `MaxHistograms` histogram series and `MaxTimeSeries` series, shared by every
  meter and never freed: from .NET 8 for every tool that reads the process at once, and before that for each session.
- **The JSON.** `dotnet.app.metrics` has one shape for every instrument: `{"collected", "instruments": {<name>: {"meter",
  "kind", "unit", "series": [{"tags": {…}, "value" | "count", "sum", "p50", …}]}}}`. A dependent item reads it with
  bracket names and tag filters, which Zabbix 7.0's JSONPath has:
  `$.instruments['dotnet.gc.collections'].series[?(@.tags['gc.heap.generation'] == "gen0")].value.first()`. A value with
  no measurement in the interval is left out rather than written `null`, so "Custom on fail: discard value" keeps the
  item's last value. `dotnet.app.info` names its fields in plain words (`runtime`, `os`, `gc.server`), and
  `{#DOTNET.RUNTIME}` is the CLR product version (`8.0.11`).
- **What's collected.** By default: the runtime, plus ASP.NET Core's hosting and Kestrel meters and HttpClient's.
  Anything more the agent's configuration enables, with Microsoft's metrics rules (0015 §2).
- **The agent itself.** The agent's own process is one discovered application, answered in-process. 0015 §3's separate
  keys for the agent's process are dropped.
- **An application that disappears.** Its other keys answer "not supported" once it exits. Zabbix queues a dependent
  item only for a master that isn't in that state (7.0, "Preprocessing details"), so a template can't read the
  disappearance from them. `dotnet.app.running` answers `0` instead, as `proc.num` does for a process. It's the one value
  the master can't give, not a measure, so "Rejected" still stands.
- **Many applications at once.** Zabbix 7.0 has no nested discovery, so a template that discovers something inside each
  application, such as ASP.NET Core's routes, reads one master on `dotnet.app.get` and discovers through dependent rules,
  as Zabbix's own "OS processes" template reads `proc.get`. The key's meter parameters only filter what the agent
  collects; they never enable a meter. Its regular expressions are .NET's, with a match timeout.

### 4. Templates, written for the server side

The repository ships templates in Zabbix's YAML export format from 7.0, so 7.0, 7.4 and 8.0 import them. The items
people use are dependent items of `dotnet.app.metrics`, so one collection per interval feeds them all, and their keys
and names are written for whoever reads them in the frontend:

- **.NET applications by SDK agent** and **.NET applications by SDK agent active**, for the runtime, with passive and
  active checks:
  - **Items:** CPU and memory; GC collections by generation, pause-time share, heap size and allocation rate; the thread
    pool's threads, queue and throughput; lock contentions; exceptions; JIT; assemblies.
  - **Triggers:** thread-pool starvation, a high GC pause share, an exception spike, memory that only grows, a restart,
    and an application that disappears, which reads `dotnet.app.running`.
  - **Display:** one template dashboard. On its first page each graph has a line per application; on its second, each
    row of graphs is one application's. Zabbix 7.0 gives a discovered entity no dashboard of its own; host prototypes
    would, but only for passive checks.
  - **.NET 6–8:** overrides on `{#DOTNET.RUNTIME}` swap in prototypes that read `cpu-usage` (before .NET 9) and
    `time-in-gc` (before .NET 8), which have no .NET 9 instrument.
  - **An application that goes:** its items stay enabled, so its "not running" problem stays visible, and they're deleted
    after `{$DOTNET.APP.LOST.DELETE}` (7 days).
- **ASP.NET Core by SDK agent** and **ASP.NET Core by SDK agent active**, for ASP.NET Core 8 and later, whose meters
  they read:
  - **Discovery:** a row per application and a row per application and route, from `dotnet.app.get` through two
    dependent rules. Methods, status codes and the other tags are summed within a route; requests that matched no route
    count in the application's totals.
  - **Items:** requests and 5xx responses per second, the mean requests in progress, and a p95 that is the slowest 1xx–4xx
    series' (an upper bound for the route's), for each application and route; active requests, and Kestrel's
    connections, queues and rejections.
  - **Triggers:** the 5xx share and the mean duration for each application and route, Kestrel rejecting connections, and
    a notice when the runtime's limits leave series unread. None on levels: an attached application's are offset.
- **.NET Framework by SDK agent:** the CLR's performance counters, through `perf_counter` in
  `Community.Zabbix.Agent.Windows` (0015 §5). .NET Framework has no diagnostics port.

Item names start with the application, as in "orders-api: GC heap size". Thresholds are user macros such as
`{$DOTNET.THREADPOOL.QUEUE.MAX}`, and every item carries a `component` tag. The live tests read the test process itself,
the agent's own application, and import every template into each lab version.

The names say "SDK agent": Zabbix's trademark policy needs a licence for "Zabbix" with "agent" in a name
([decisions](../design/decisions.md#zabbixs-trademark-and-licences)), and only an agent built with this SDK answers
`dotnet.*`. The templates live in `templates/` at the root, a folder for each with its passive and active variants
([0001](0001-repository-layout.md), amendment). The test project generates their YAML from the package's own keys and counter map, a repository test holds
the files to it and walks every path through the package's real answers, and each release attaches them.

### 5. Collection

The agent holds one EventPipe session per application it's asked about. The first key that names an application starts
its session, without waiting for it, and the session ends when the process exits or no key has named the application for
an hour: a host runs .NET processes nobody monitors, and each session costs its process an aggregation and a buffer. The
interval is the agent's setting, 10 seconds by default, in whole seconds because the runtime reads it in its own culture;
it isn't derived from the template's update interval. Keys answer from the latest values, so a poll never waits for a
session. From .NET 8 the metrics session is shared with dotnet-monitor and dotnet-counters when their settings match the
agent's; when they don't, the agent reads what the other tool's session publishes rather than contend for it. The
runtime's limits are the agent's options, `MaxHistograms` and `MaxTimeSeries`, 20 and 1000 by default as dotnet-monitor
has them; a session is shared only with a tool whose interval and limits are the agent's. `dotnet.app.get` names every
application it lists, so it starts and keeps their sessions. The agent's
own process is read in-process, by a plain `MeterListener` that sees the meters an attach would. The agent caps how many
applications it attaches to (50 by default).

### 6. Security

- **Local only.** The diagnostics port is local IPC: the agent must run as the applications' user, or as root or
  LocalSystem. It never opens a network path to an application. It finds the ports by the protocol's documented names in
  its own temporary directory and connects to each by its exact path, so a dsrouter endpoint is never chosen for a
  process, and it doesn't walk other processes' environments on Linux to find other namespaces.
- **Trust.** The agent trusts every process whose port it can open, for the name it gives (§2) and for the values it
  reports. A port is a name in a shared directory, which anyone who can write there can take, so the agent trusts only
  what the kernel vouches for:
  - The scan keeps no link and no file with content.
  - A socket is used only when the process at its other end is the one its name gives: on Linux through `SO_PEERCRED`,
    and on macOS through `LOCAL_PEERPID`, as Microsoft's client reads it (dotnet/diagnostics#6133).
  - On Linux, a socket is also used when the peer's id in its own PID namespace (the last `NSpid`) is the name's. So is
    one whose peer the agent's namespace can't see (pid 0): a sidecar's application, where the shared volume is the
    boundary of trust.
  - A Windows pipe is used only when the process that created its server end is the one its name gives, as Windows
    records it (`GetNamedPipeServerProcessId`, the package's one platform call, through `LibraryImport`). Windows has
    no PID namespaces, so the ids must be equal; a server id Windows won't give refuses the pipe.
  - Otherwise the agent sends the port nothing (event 8007).
  - Within that trust a process still names itself and reports what it likes, so the agent bounds a session's state
    itself rather than through the runtime's limits: at most `MaxTimeSeries` series and as many instruments, and 64
    event counters, the rest dropped with one warning a session (event 8205).
  - On a host with other accounts and a shared `/tmp`, run the agent as the applications' account, and narrow it with
    the `Applications` filter.
- **Read-only.** The agent only reads counters and meters. No key takes a dump or a trace, starts a profiler, or
  changes the application, and the package bans Microsoft's diagnostics client whole.
- **No secrets.** The environment is read only for the name (§2): the package's reader decodes that one variable. A
  command line is reported only when the configuration allows it.
- **Own connections.** Microsoft's client keeps a process's facts (its entry assembly, runtime version and command line)
  internal ([dotnet/diagnostics#5087](https://github.com/dotnet/diagnostics/issues/5087)), and it opens a Windows pipe at
  the impersonation level, so a process holding `SeImpersonatePrivilege` that created a pipe of a runtime's name could take
  the agent's token. The package speaks every command it needs itself, from the documented protocol: ProcessInfo and
  ProcessEnvironment for the facts, CollectTracing2 (before .NET 9) or CollectTracing3 (from .NET 9) to start a session,
  whose stream it hands to TraceEvent, and StopTracing to end it. It opens pipes at the identification level only; the
  runtime's pipe server never impersonates its client.
- **Remote means dotnet-monitor.** The remote source is dotnet-monitor with its API key over HTTPS. dotnet-dsrouter's
  TCP route is never used.

### 7. Where it runs

- **In any SDK agent:** `AddDotNetApplications()` adds the provider, with a filter by name, to the active or the passive
  agent. `ConfigureDotNetApplications` and a configuration section set which applications, which meters beside the
  default ones (`MeterNames`), the runtime's limits (`MaxHistograms`, `MaxTimeSeries`), and the same `Meters` options as
  0015's agents, with a 10-second interval here.
- **A ready-made agent:** for administrators who write no code, a .NET tool and a container image, configured as
  `zabbix_agent2.conf` is, from a file or environment variables: server, host name, host metadata.
- **Containers:** the image runs as a sidecar sharing the application's temporary directory, where the diagnostics
  sockets live. It registers itself by host metadata, and an autoregistration action links the template.

### 8. With Zabbix 8.0

The two complement each other:
- **Traces and logs** go to 8.0's APM where it runs.
- **Runtime and application metrics** go through this method, on 7.0, 7.4 and 8.0, with no proxy, no ClickHouse and no
  change to the application.
- **One name:** with `OTEL_SERVICE_NAME` set, both views name the application the same.

### 9. A telemetry target for 7.x

The SDK's proxy and agents accept OTLP metrics over HTTP, as protobuf or JSON, from any application, and answer them as
items through the same discovery and metrics keys (`otel.metric.discovery[service]`, `otel.metric[service,metric,tag…]`).
This gives 7.x installs, which have no APM, a target for OpenTelemetry metrics. Traces and logs stay with 8.0's APM or
another backend: Zabbix 7.x has nowhere to keep them.

## Order

1. `Community.Zabbix.Agent.DotNet`: discovery, sessions, the event-counter mapping, the five keys, the in-process
   source, and `AddDotNetApplications()`.
2. The ".NET applications" templates and the `dotnet.app.running` key, tested in the lab against the test process.
3. `dotnet.app.get` and the "ASP.NET Core" templates (`dotnet.metric.discovery` came with step 1).
4. The ready-made agent: the tool, then the image.
5. dotnet-monitor as a source.
6. The ".NET Framework" template, with the Windows package.
7. The OTLP target.

## Rejected

- **Zabbix's Java gateway protocol**, answering `jmx[...]` items for .NET processes. The JMX item type and its object
  names would describe something they aren't, and a template would mislead its reader.
- **dotnet-dsrouter over TCP** as a remote source. It's unauthenticated and unencrypted.
- **A session per poll.** Starting an EventPipe session takes longer than a check should, and the counters need an
  interval to report.
- **Keys named per measure on the agent**, such as `dotnet.gc.heap.size[app]` answered directly. Each poll would ask
  separately, and the agent's surface would grow with every instrument. A JSON master with dependent items is Zabbix's
  own pattern, and the templates' dependent keys can be as readable as needed.
- **8.0's APM alone.** It leaves out 7.0 and 7.4, needs ClickHouse and a proxy, and can't reach an application that
  wasn't built with the OpenTelemetry SDK.

## Consequences

- **Packages.**
  - `Community.Zabbix.Agent.DotNet` takes `TraceEvent`, whose Windows-only native libraries don't flow to applications.
    Microsoft's diagnostics client comes in only as TraceEvent's dependency, and the package bans it. It isn't Native AOT
    compatible: its README says so, and its verbs carry the trimming attributes.
  - The ready-made agent is a new deliverable, a tool and an image, published with the release.
- **ADR 0015.** §3's own-process keys and §5's Diagnostics row are replaced by §3 and §1 here. Its other decisions stand,
  and §2's naming rules apply to these keys.
- **Documentation.** A guide, "Monitor .NET applications", leads with the template, as Zabbix's Java page does, and
  covers the ready-made agent, containers, security and the comparison with 8.0.
- **Tests.** The attach path against a child process the tests start, on .NET 10 and, where its runtime is installed (CI's
  Linux leg), on .NET 8; the event-counter mapping, also against .NET 10's counters; the JSON paths on every lab
  version; the templates imported in the lab. For the ASP.NET Core templates the test process serves HTTP through
  Kestrel, and the attach path also runs against an ASP.NET Core child.
