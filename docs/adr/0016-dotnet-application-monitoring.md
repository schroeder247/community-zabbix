<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# 0016. .NET application monitoring, as Zabbix monitors Java

- **Status:** Accepted; amended 2026-11-29 (§3: the metric keys follow 0015 §2 as its step 1 builds it)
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
traces. Without one, the name is the entry assembly's. Two processes with one name are told apart by their process id
(`orders-api@1234`); that changes on restart, so instances that must keep their history get their own names. The agent
reads that one variable from a process's environment and discards the rest, which can hold secrets.

### 3. The keys

The agent answers a small, generic set of keys, as the Java gateway answers `jmx[object,attribute]`:

| Key | Value |
| --- | --- |
| `dotnet.app.discovery` | A row per application: `{#DOTNET.APP}`, `{#DOTNET.PID}`, `{#DOTNET.RUNTIME}` |
| `dotnet.app.metrics[app]` | Every collected measure of the application, as JSON: the master of the template's dependent items |
| `dotnet.app.info[app]` | The runtime version, OS and architecture, start time, GC mode and processor count, as JSON |
| `dotnet.metric[app,instrument,tag…]` | One measure, for an item written by hand |
| `dotnet.metric.discovery[app,instrument,rows]` | A row per series the application publishes: `{#METER}`, `{#INSTRUMENT}`, `{#KIND}`, `{#UNIT}`, and a macro per tag |

- **Names.** An instrument is named as .NET documents it: `dotnet.gc.collections`, `dotnet.thread_pool.queue.length`,
  `http.server.request.duration`. A histogram's statistics are suffixes, as in 0015 §2, carried in the `instrument`
  parameter: `dotnet.metric[orders-api,http.server.request.duration.p95,…]`. Tags follow 0015 §2's fixed order, and a
  tag value is the runtime's text, which is 0015's, so both methods make one key for one series.
- **Discovery rows.** `dotnet.metric.discovery[app,instrument,rows]` takes 0015's `instrument` and `rows` parameters, so
  a template holds one rule per instrument, and its rows are 0015's, `{#LE}` included where it offers buckets.
- **One name on every runtime.** An application on .NET 6, 7 or 8 publishes event counters instead of the
  `System.Runtime` meter. The agent maps each counter to the .NET 9 instrument that measures the same thing, so a
  template works on every runtime. A counter with no such instrument keeps its own name.
- **What's collected.** By default: the runtime, plus ASP.NET Core's hosting and Kestrel meters and HttpClient's.
  Anything more the agent's configuration enables, with Microsoft's metrics rules (0015 §2).
- **The agent itself.** The agent's own process is one discovered application, answered in-process. 0015 §3's separate
  keys for the agent's process are dropped.

### 4. Templates, written for the server side

The repository ships templates in Zabbix's YAML export format from 7.0, so 7.0, 7.4 and 8.0 import them. The items
people use are dependent items of `dotnet.app.metrics`, so one collection per interval feeds them all, and their keys
and names are written for whoever reads them in the frontend:

- **.NET applications by Zabbix agent**, for the runtime:
  - **Items:** CPU and memory; GC collections by generation, pause-time share, heap size and allocation rate; the thread
    pool's threads, queue and throughput; lock contentions; exceptions; JIT; assemblies.
  - **Triggers:** thread-pool starvation, a high GC pause share, an exception spike, memory that only grows, a restart,
    and an application that disappears.
  - **Display:** a dashboard per application.
- **ASP.NET Core by Zabbix agent:** request rate, p95 latency and 5xx rate per route, active requests, and Kestrel's
  connections, queue and rejections. The routes come from `dotnet.metric.discovery`.
- **.NET Framework by Zabbix agent:** the CLR's performance counters, through `perf_counter` in
  `Community.Zabbix.Agent.Windows` (0015 §5). .NET Framework has no diagnostics port.

Item names start with the application, as in "orders-api: GC heap size". Thresholds are user macros such as
`{$DOTNET.THREADPOOL.QUEUE.MAX}`, and every item carries a `component` tag. The live tests attach the agent to the test
process itself, a .NET application, and import every template into each lab version.

### 5. Collection

The agent holds one EventPipe session per application, with the counters' interval set from the template's update
interval (10 seconds by default), and keeps the latest values. Keys answer from them, so a poll never starts a session.
The agent caps how many applications it attaches to (50 by default) and closes a session when its process exits.

### 6. Security

- **Local only.** The diagnostics port is local IPC: the agent must run as the applications' user, or as root or
  LocalSystem. It never opens a network path to an application.
- **Read-only.** The agent only reads counters and meters. No key takes a dump or a trace, starts a profiler, or
  changes the application.
- **No secrets.** The environment is read only for the name (§2), and a command line is reported only when the
  configuration allows it.
- **Remote means dotnet-monitor.** The remote source is dotnet-monitor with its API key over HTTPS. dotnet-dsrouter's
  TCP route is never used.

### 7. Where it runs

- **In any SDK agent:** `AddDotNetApplications()` adds the provider, with a filter by name.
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
2. The ".NET applications" template, tested in the lab against the test process.
3. Meter discovery and the "ASP.NET Core" template.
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
  - `Community.Zabbix.Agent.DotNet` takes `Microsoft.Diagnostics.NETCore.Client` and `TraceEvent`. It isn't Native AOT
    compatible, and its README says so.
  - The ready-made agent is a new deliverable, a tool and an image, published with the release.
- **ADR 0015.** §3's own-process keys and §5's Diagnostics row are replaced by §3 and §1 here. Its other decisions stand,
  and §2's naming rules apply to these keys.
- **Documentation.** A guide, "Monitor .NET applications", leads with the template, as Zabbix's Java page does, and
  covers the ready-made agent, containers, security and the comparison with 8.0.
- **Tests.** The attach path against the test process and against a sample application on .NET 8 and on .NET 10; the
  event-counter mapping; the templates imported in the lab.
