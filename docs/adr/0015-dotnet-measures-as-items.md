<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0015. What .NET already measures becomes Zabbix items

- **Status:** Accepted; amended 2026-11-29 (§2, from the design of step 1: the listener's rules, the interval, running
  totals and clamped percentiles, the declared order first, series as the limit's unit, and the discovery key's
  instrument and rows)
- **Date:** 2026-11-29
- **Amended by:** [0016](0016-dotnet-application-monitoring.md), for §3 (the agent's own process is one discovered application) and §5 (the diagnostics package is `Community.Zabbix.Agent.DotNet`); [0024](0024-health-reports-and-telemetry.md), for §4: the active and passive agents answer from the publisher's last report, an overall status key, and "not supported" before the first report; [0025](0025-review-of-the-finished-shape.md), for §4: the verb is `AddHealthReports`.
- **Amends:** [0009](0009-bundled-items.md) (the SDK's own keys, under `dotnet.`; the Windows package split in two; other .NET processes as a package); [0012](0012-typed-bcl-fluent-api.md) (`AddMeter` takes histograms, runs on the active agent, and reads Microsoft's metrics rules).

## Context

The maintainer asked for every useful part of .NET to be usable as agent items, reusing what is already written rather
than writing collectors: "the .net framework is comprehensive and there is no reason why we can't use all the useful
things in this .net agent". A review of .NET, Microsoft's packages and Zabbix's agents found what the SDK has and lacks:

- **Meters.** `AddMeter` (0012) sends an application's counters and gauges from the push agent. It drops histograms,
  and every latency .NET publishes is one: `http.server.request.duration`, `http.client.request.duration`,
  `dns.lookup.duration`, Polly's durations. It puts tag values into key parameters by sorted tag name, so a tag that is
  present on only some measurements shifts the others. It has no discovery, and no limit on how many keys a tag with
  unbounded values makes.
- **Health checks.** The agents report their own health to ASP.NET Core. Nothing turns an application's health checks
  into items, though they are the largest set of finished probes in .NET: Microsoft's own, and about sixty community
  packages for databases, brokers, caches and cloud services.
- **The runtime.** Since .NET 9, the `System.Runtime` meter publishes the GC, the thread pool, lock contention, JIT and
  exceptions. Nothing answers them as keys a server can poll, and 0009 left keys of the SDK's own undecided.
- **Zabbix's templates.** Zabbix's official templates ask for agent keys: the Windows keys 0009 planned
  (`perf_counter`, `eventlog`, `service.*`, `registry.*`, `wmi.*`), and agent 2's plugin keys (`docker.*`, `mssql.*`,
  `pgsql.*` and more). An agent that answers those keys makes those templates work unchanged.
- **Databases.** Zabbix monitors databases with ODBC items run by the server or a proxy (`db.odbc.select`,
  `db.odbc.get`, `db.odbc.discovery`), or with agent 2's database plugins. .NET's way to a database is ADO.NET, with a
  managed driver per database and no ODBC driver to install.

## What the sources say

| Source | Rule | What it decides |
| --- | --- | --- |
| [Built-in runtime metrics](https://learn.microsoft.com/dotnet/core/diagnostics/built-in-metrics-runtime) | `System.Runtime` publishes `dotnet.gc.collections`, `dotnet.thread_pool.queue.length` and the rest, observed in-process | The `dotnet.*` keys and their names |
| [`IMetricsBuilder`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.diagnostics.metrics.imetricsbuilder), [`EnableMetrics`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.diagnostics.metrics.metricsbuilderextensions.enablemetrics) | Listeners (`IMetricsListener`) are registered with `AddListener`; rules from code or configuration (`AddConfiguration`) decide which meters and instruments each listener gets | The agent is a metrics listener |
| [`InstrumentAdvice<T>`](https://learn.microsoft.com/dotnet/api/system.diagnostics.metrics.instrumentadvice-1) | A histogram can advise its bucket boundaries | The buckets a histogram's percentiles come from |
| [Health checks](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks) | `HealthCheckService` runs the registered checks into a `HealthReport`; an `IHealthCheckPublisher` receives reports on a schedule set by `HealthCheckPublisherOptions` | The health bridge, polled and pushed |
| [`DbDataSource`](https://learn.microsoft.com/dotnet/api/system.data.common.dbdatasource), [`DbProviderFactory.CreateDataSource`](https://learn.microsoft.com/dotnet/api/system.data.common.dbproviderfactory.createdatasource) | A data source hands out connections and commands for one database, from any ADO.NET provider | Databases through keyed data sources |
| [Zabbix ODBC checks](https://www.zabbix.com/documentation/7.0/en/manual/config/items/itemtypes/odbc_checks) | `select` returns one value, `get` rows as JSON, `discovery` rows as discovery data | The three database keys |
| [Agent 2's keys](https://www.zabbix.com/documentation/7.0/en/manual/config/items/itemtypes/zabbix_agent/zabbix_agent2) | The database plugins take their connection as key parameters or a named session, and `*.custom.query` keys run SQL files kept on the agent | Named queries kept on the agent |
| [Low-level discovery](https://www.zabbix.com/documentation/7.0/en/manual/discovery/low_level_discovery) | Discovery data is a JSON array of objects whose keys are macros (`{#NAME}`) | The discovery builder |
| [Aggregate functions](https://www.zabbix.com/documentation/7.0/en/manual/appendix/functions/aggregate) | `bucket_percentile` computes a percentile from bucket items whose key names the bucket's upper bound | Optional cumulative buckets |
| [Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot), [EF Core and AOT](https://learn.microsoft.com/ef/core/performance/nativeaot-and-precompiled-queries) | Native AOT has no built-in COM; EF Core's AOT support is experimental | Which pieces stay out of `Community.Zabbix.Agent` |

## Decision

### 1. The principle

What .NET already measures, the agent answers, through the API that measures it. A key Zabbix already defines is
answered as Zabbix spells it, so its templates work unchanged. A key Zabbix doesn't define starts with `dotnet.`, so it
never collides with one Zabbix adds later, and the repository ships the templates that ask for it (§9).

### 2. Meters

- **The agent is a metrics listener.** Each push and active agent registers an `IMetricsListener` named after it, and
  Microsoft's metrics rules decide what reaches it. `AddMeter("MyApp")` adds the rule that enables the meter for that
  listener, matching as Microsoft's rules match: ignoring case, as a prefix, with one `*`. An application can write the
  same rules itself (`EnableMetrics`) or in configuration (`Metrics:EnabledMetrics`), as it does for OpenTelemetry, and
  a rule that names no listener reaches the agents too. A standalone builder sees the meters of an application's
  container through `UseMeterFactory`.
- **Both agents.** Each agent closes an interval every `Meters.Interval`, 30 seconds by default. The push agent sends
  each instrument's values as trapper values, and its stop closes the interval it cuts short, so a job shorter than an
  interval still sends what it recorded. The active agent answers the server's active checks for instrument keys
  from the last closed interval, so a template's active items read a meter with no trapper item. The passive agent
  doesn't answer them yet: a poll has no answer for an interval without measurements.
- **Histograms.** A histogram gives `{name}.count`, `{name}.sum`, `{name}.min`, `{name}.max` and `{name}.p50`, `.p95`
  and `.p99`. The count and the sum are running totals, as a counter's are; the least, the greatest and the percentiles
  are the last interval's. The percentiles are interpolated from the interval's counts in the instrument's advised
  buckets, or OpenTelemetry's default buckets, as Zabbix's `bucket_percentile` interpolates, and kept within the
  interval's least and greatest measurement. Advice of no buckets gives no percentiles. Cumulative bucket items,
  `{name}.bucket[le,…]`, with the bound first as `bucket_percentile` reads it, are an option for templates that compute
  their own percentiles. Which keys a histogram gives is an option of the agent and of each instrument.
- **Tags.** A key's parameters follow one fixed order per instrument: the order the application declares; else the
  documented order for Microsoft's meters, which the SDK carries from the attribute tables of Microsoft's built-in
  metrics pages; else the measurement's tag names, sorted. With a declared or documented order, a missing tag is an empty
  parameter and never shifts the others. The sorted fallback can't promise that, so the agent warns when an instrument's
  measurements carry different tags. A tag value's text is .NET's invariant text (`True`), which the runtime's own
  aggregation writes too.
- **A limit.** An instrument makes at most 100 series, each one list of key parameters, by default; the agent and each
  instrument can set another. A measurement that would make one more is dropped, with one warning per instrument.
- **Discovery.** `dotnet.meter.discovery[meter,instrument,rows]` returns series as discovery rows: `{#METER}`,
  `{#INSTRUMENT}`, `{#KIND}`, `{#UNIT}`, and a macro per tag of the instrument's order, empty where a series lacks the tag
  (`server.address` becomes `{#SERVER.ADDRESS}`, and a character a macro can't hold becomes `_`). With `rows` set to
  `buckets`, it returns a row per bucket, with `{#LE}`. The instrument parameter lets a template hold one rule per
  instrument, since Zabbix substitutes macros only in a key's parameters, never its name. A meter with no series yet
  answers no value, and the push agent sends the rows to trapper discovery rules when they change, and hourly.

On Zabbix 8.0, which takes OpenTelemetry metrics itself, the telemetry guide's exporter is the other way to send
histograms. `AddMeter` serves 7.0 and 7.4 as well.

### 3. The runtime: `dotnet.*` keys

The bundled set gains the agent process's own measures, named as the `System.Runtime` instruments
(`dotnet.gc.collections[gen]`, `dotnet.thread_pool.queue.length`, `dotnet.monitor.lock_contentions`, …), so polling
the key and `AddMeter("System.Runtime")` produce the same series. It also gains the GC's memory figures
(`GC.GetGCMemoryInfo`) and `dotnet.runtime.info`, the runtime's version, configuration and limits as JSON. They need
no dependency, are trim- and AOT-safe, and sit in the bundled tier, below every application key.

### 4. Health checks

`AddHealthChecks()` on an agent's builder exposes the application's health checks as items, as `MapHealthChecks`
exposes them over HTTP. An optional predicate chooses which checks.

| Key | Value |
| --- | --- |
| `dotnet.health.discovery` | A row per registered check: `{#NAME}`, `{#TAGS}` |
| `dotnet.health.report` | The report as JSON: each check's status, duration and tags, the master of a template's dependent items |
| `dotnet.health.status[name]` | `HealthStatus`: 0 unhealthy, 1 degraded, 2 healthy, with a value map in the template |
| `dotnet.health.duration[name]` | Seconds |

On the push agent, the verb registers an `IHealthCheckPublisher`, so `HealthCheckPublisherOptions` sets the schedule
and the agent sends each report. A check's description and exception text can carry a connection string, so they are
left out unless the application asks for them.

*Amended by [0025](0025-review-of-the-finished-shape.md) §2:* The agents' verb is `AddHealthReports`, not `AddHealthChecks`, which on a service collection registers checks.

### 5. Zabbix's keys from packages

Each key family that needs a dependency, or that only one platform has, is an item provider in a package of its own. It
can be used from code (`AddItems<T>`) and as a plugin from a folder ([0008](0008-item-providers-and-plugins.md)):

| Package | Keys | Dependency | AOT |
| --- | --- | --- | --- |
| `Community.Zabbix.Agent.Windows` | `perf_counter*`, `perf_instance*.discovery`, `eventlog*`, `service.*`, `services`, `registry.*` | first-party Windows packages | yes |
| `Community.Zabbix.Agent.Wmi` | `wmi.get`, `wmi.getall`, and the Windows parts of `proc.*` that need WMI | `System.Management` | no: built-in COM |
| `Community.Zabbix.Agent.Docker` | `docker.*`, over the engine's socket | none beyond the shared framework | yes |
| `Community.Zabbix.Agent.SqlServer` | agent 2's `mssql.*` | `Microsoft.Data.SqlClient` | not declared |
| `Community.Zabbix.Agent.PostgreSql` | agent 2's `pgsql.*` | `Npgsql` | yes |
| `Community.Zabbix.Agent.Diagnostics` | `dotnet.process.discovery`, `dotnet.process.metrics[pid]`: every .NET process on the host | `Microsoft.Diagnostics.NETCore.Client`, `TraceEvent` | no |

This splits 0009's planned Windows package in two, so that the Windows keys stay AOT-safe without WMI. The Diagnostics
package reverses 0009's rejection of other processes' counters: Zabbix watches Java through JMX and has nothing
for .NET.

The keys and the JSON shapes are Zabbix's interface, and the packages answer them exactly. The SQL behind them is
written here: Zabbix's own code is AGPL, and none of it is copied.

### 6. Databases: ADO.NET, not ODBC, and not EF Core

`AddDatabaseItems()` answers three keys over the application's data sources, the way Zabbix's ODBC items work:

| Key | Value |
| --- | --- |
| `dotnet.db.select[source,query,arg…]` | The first column of the first row |
| `dotnet.db.get[source,query,arg…]` | The rows as JSON |
| `dotnet.db.discovery[source,query,arg…]` | The rows as discovery data, a macro per column |

- **Sources.** A source is a `DbDataSource` registered in the container under its name as a keyed service, as Npgsql's
  `AddNpgsqlDataSource` registers one. Any ADO.NET provider works: `DbProviderFactory.CreateDataSource` makes one from a
  connection string. Connection strings and credentials stay in the application's configuration, never in a key.
- **Queries.** A query is SQL kept on the agent and named, as agent 2's custom-query files are: in configuration or in a
  folder of `.sql` files. The key's arguments are bound as parameters and never pasted into the SQL.
- **SQL in the key is off.** Running SQL that arrives in a key would hand the database to whoever controls the server.
  An application can turn it on, and must also allow the key in `KeyRules`, as Zabbix guards `system.run`.
- **Why not ODBC.** It needs unixODBC and a driver on the host, and ADO.NET's managed drivers need neither. The ODBC
  items Zabbix's server and proxies run don't change.
- **Why not an EF Core package.** Monitoring queries read system views (`sys.dm_*`, `pg_stat_*`), not an application's
  model. An application that wants EF Core already has it: an item delegate takes its `DbContext` from the container
  and runs a LINQ query, and the samples show it. EF Core's own meter comes through `AddMeter`, and its database check
  (`AddDbContextCheck`) through §4.
- **Telemetry.** SqlClient, Npgsql and EF Core publish meters, and `AddMeter` sends them, so connection pools and
  command rates come with no new code.

### 7. A discovery builder

`ZabbixDiscovery`, in `Community.Zabbix.Abstractions`, takes rows and a selector of macros, checks each macro's name,
and writes Zabbix's discovery JSON. Every discovery key above answers with it, and an application's discovery items and
a proxy's custom discovery do too, instead of building JSON by hand.

### 8. Native AOT

`Community.Zabbix.Agent` stays trim- and AOT-safe with all of §2, §3, §4, §6 and §7. A package that can't be safe
(WMI, Diagnostics, SqlClient) says so in its package description and README. The AOT probe keeps composing an agent
with the bundled additions.

### 9. Templates

The repository ships Zabbix templates, in Zabbix's YAML export format from 7.0, for the keys it defines: an
application template (`dotnet.*`: runtime, health, meter discovery) and one per package that defines keys of its own.
The packages that answer Zabbix's keys are tested against Zabbix's own templates. The live tests import every template
into each lab version.

## Order

1. The discovery builder; meters as a listener, with histograms, fixed tag order, the limit, discovery and the active
   agent.
2. Health checks.
3. The `dotnet.*` runtime keys and the application template.
4. The database keys.
5. `Community.Zabbix.Agent.Windows`, then `.Wmi`.
6. `.SqlServer` and `.PostgreSql` against Zabbix's database templates.
7. `.Docker`, then `.Diagnostics`.

Each step is its own change, with its tests, docs and samples.

## Rejected

- **An EF Core package.** See §6. LINQ needs a model, and system views aren't an application's model. A provider's
  query works through ADO.NET, and EF Core's AOT support is experimental.
- **ODBC from the agent.** It needs unixODBC and drivers on the host; the managed providers don't.
- **SQL from the server by default.** It would make the server's operator the database's operator.
- **A Prometheus endpoint as the main path.** It needs an HTTP listener in the application and Prometheus parsing on the
  server. An application can still offer one and read it with an HTTP agent item.
- **OpenTelemetry only.** Zabbix takes it only from 8.0. The exporter remains the route for 8.0.
- **Everything in `Community.Zabbix.Agent`.** The drivers, WMI and the diagnostics client would weigh on every agent and
  break Native AOT for all of them.

## Consequences

- **Packages.** `Community.Zabbix.Agent` gains the listener, the health bridge, the runtime keys and the database keys
  with no new dependency: it already takes `Microsoft.Extensions.Diagnostics` (the metrics rules) and
  `Microsoft.Extensions.Diagnostics.HealthChecks`, and ADO.NET's base classes are in the shared framework. Six packages
  join [0002](0002-package-ids.md)'s list as they're built, and `DesignConformanceTests` gets each one's dependency rule.
- **Keys.** `dotnet.` is the SDK's prefix: the bundled items reference lists those keys apart from Zabbix's.
- **Security.** Health details and SQL in keys are off by default. Database credentials never travel in keys.
- **Documentation.** The agents guide gains meters, health checks and databases. The telemetry guide gives the 8.0
  route. The samples show EF Core through an item delegate, a custom discovery, and the Windows packages.
- **Tests.** Each key against fakes. The templates and the packages that answer Zabbix's keys run in the lab, and the
  database keys run against the lab's PostgreSQL.
