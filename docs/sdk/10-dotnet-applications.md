<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 10. .NET applications

**The .NET path** · Chapter 10 of 16 · Intermediate · Before this: [9. Stores](09-stores.md)

## Why it's included

Most .NET services in production have no monitoring code of their own, and adding it to each one is slow. The .NET
runtime already publishes what operators need, such as GC, thread pool, exceptions and ASP.NET Core's request rates, over
a local diagnostics port in every process. An SDK agent with `Community.Zabbix.Agent.DotNet` reads that port, as Zabbix's
Java gateway reads JVMs, so every .NET application on a host is monitored by one agent, with no package or code change in
the applications. Zabbix templates in this repository turn the data into items, triggers and dashboards.

## What it can do

| Task | Where |
| --- | --- |
| Monitor every .NET process on a host with one template | [Link the template](#link-the-template), [Run the agent](#run-the-agent) |
| Monitor ASP.NET Core request rates, errors and latency | [ASP.NET Core](#aspnet-core) |
| Read any runtime or custom meter as an item | [The keys](#the-keys), [Read the metrics with dependent items](#read-the-metrics-with-dependent-items) |
| Know what each runtime version reports | [What each runtime gives](#what-each-runtime-gives) |
| Run beside `dotnet-counters` or `dotnet-monitor` | [Run it beside dotnet-counters or dotnet-monitor](#run-it-beside-dotnet-counters-or-dotnet-monitor) |

## Start here

An agent can monitor the other .NET applications on its host, as Zabbix's Java gateway monitors JVMs: no code and no package in
the applications. The agent finds each .NET process by its diagnostics port, reads the runtime's measures and the meters the
process publishes over that local port, and answers seven keys for each, its own process included, which it reads in-process.
The verbs are in the `Community.Zabbix.Agent.DotNet` package, on the active and the passive agent; Zabbix templates read the
keys, for the runtime and for [ASP.NET Core](#aspnet-core).

You need three things, and the sections below take them in turn: a template imported on the server and linked to a host
([Link the template](#link-the-template)), an agent with `AddDotNetApplications` that runs on the applications' machine under
that host's name ([Run the agent](#run-the-agent)), and access to the applications' diagnostics ports
([Give the agent access](#give-the-agent-access)). [Exercise 10.1](#try-it) walks through all of it on the lab server.

## Link the template

The repository ships two templates in Zabbix's 7.0 export format, which Zabbix 7.0, 7.4 and 8.0 import, in
[templates/dotnet-applications](https://github.com/schroeder247/community-zabbix/tree/main/templates/dotnet-applications), and
attaches them to each release:

| Template | File | For |
| --- | --- | --- |
| .NET applications by SDK agent active | `template_dotnet_applications_sdk_agent_active.yaml` | An active agent: items of type "Zabbix agent (active)" |
| .NET applications by SDK agent | `template_dotnet_applications_sdk_agent.yaml` | A passive agent the server polls: items of type "Zabbix agent" |

Import one in Data collection → Templates → Import, run an agent with `AddDotNetApplications` ([Run the agent](#run-the-agent)),
and link the template to the host the agent answers for. The names say "SDK agent": only an agent built with this SDK answers
`dotnet.*`, and Zabbix's trademark policy asks a licence of a name that pairs "Zabbix" with "agent".

- **Discovery.** A rule on `dotnet.app.discovery`, every `{$DOTNET.APP.DISCOVERY.INTERVAL}`, gives each application whose name
  matches `{$DOTNET.APP.MATCHES}` and not `{$DOTNET.APP.NOT_MATCHES}` its items, triggers and graphs.
- **Two masters, no history.** `dotnet.app.metrics[app]`, every `{$DOTNET.METRICS.INTERVAL}`, feeds the measures, and
  `dotnet.app.info[app]`, every `{$DOTNET.INFO.INTERVAL}`, the facts. Make `{$DOTNET.METRICS.INTERVAL}` the agent's
  `Meters.Interval`, 10 seconds by default: a check between two intervals gives the last values again.
- **Names and tags.** Every item's name starts with the application (`orders-api: GC heap size`), and every item carries a
  `component` tag and an `application` tag.

| Item | Key | Unit | From |
| --- | --- | --- | --- |
| CPU utilization | `dotnet.process.cpu.time.pct[app]` | % | `dotnet.process.cpu.time` per `dotnet.process.cpu.count`, as a rate (.NET 9 and later) |
| CPU utilization (cpu-usage counter) | `dotnet.process.cpu.time.pct[app,cpu-usage]` | % | The `cpu-usage` counter (.NET 6 to 8) |
| Working set | `dotnet.process.memory.working_set[app]` | B | |
| GC heap size | `dotnet.gc.last_collection.heap.size[app]` | B | Every generation after the latest collection |
| GC heap size, hourly low | `dotnet.gc.last_collection.heap.size.low[app]` | B | A calculated item: the last hour's lowest |
| GC committed memory | `dotnet.gc.last_collection.memory.committed_size[app]` | B | |
| GC allocation rate | `dotnet.gc.heap.total_allocated.rate[app]` | Bps | |
| GC collections per second, gen0, gen1, gen2 | `dotnet.gc.collections.rate[app,gen0]`, `…[app,gen1]`, `…[app,gen2]` | | Each collection at its highest generation |
| GC pause time | `dotnet.gc.pause.time.pct[app]` | % | `dotnet.gc.pause.time` as a share of time (.NET 8 and later) |
| GC pause time (time-in-gc counter) | `dotnet.gc.pause.time.pct[app,time-in-gc]` | % | The `time-in-gc` counter (.NET 6 and 7) |
| Thread pool threads, queue length | `dotnet.thread_pool.thread.count[app]`, `dotnet.thread_pool.queue.length[app]` | | |
| Thread pool work items per second | `dotnet.thread_pool.work_item.count.rate[app]` | | |
| Lock contentions per second | `dotnet.monitor.lock_contentions.rate[app]` | | |
| Exceptions per second | `dotnet.exceptions.rate[app]` | | Every exception type summed |
| JIT methods compiled per second | `dotnet.jit.compiled_methods.rate[app]` | | |
| JIT compilation time | `dotnet.jit.compilation.time.pct[app]` | % | The JIT's time as a share of time, its threads summed |
| Assemblies loaded | `dotnet.assembly.count[app]` | | |
| Uptime, .NET version, GC mode, Metrics collection state | `dotnet.app.uptime[app]`, `dotnet.app.runtime[app]`, `dotnet.app.gc.server[app]`, `dotnet.app.metrics.state[app]` | | `dotnet.app.info` |
| State | `dotnet.app.running[app]` | | 1 while the application runs, 0 once it has gone |

| Trigger | Problem when | Severity |
| --- | --- | --- |
| Thread pool starvation suspected | The thread pool's queue stayed above `{$DOTNET.THREADPOOL.QUEUE.MAX}` (10) at every check of `{$DOTNET.THREADPOOL.QUEUE.TIME}` (5m) | Warning |
| High GC pause time | The GC paused the process for more than `{$DOTNET.GC.PAUSE.MAX}`% (10) of the time for `{$DOTNET.GC.PAUSE.TIME}` (5m) | Warning |
| Exception spike | The last 5 minutes' rate is above `{$DOTNET.EXCEPTIONS.RATE.MIN}` (1 per second) and `{$DOTNET.EXCEPTIONS.SPIKE}` (5) times the last hour's | Warning |
| GC heap has grown for 6 hours | Six hourly lows of the heap, each above the one before, the last `{$DOTNET.GC.HEAP.GROWTH.MIN}`% (10) above the first | Warning |
| Has been restarted | Uptime below `{$DOTNET.RESTART.UPTIME}` (10m) | Info |
| Is not running | `dotnet.app.running` has been 0 for `{$DOTNET.APP.DOWN.TIME}` (5m) | High |

- **Thresholds per application.** Every trigger reads its macros with the application as context, so
  `{$DOTNET.GC.PAUSE.MAX:"orders-api"}` on the host sets one application's threshold.
- **.NET 6 to 8.** Overrides on `{#DOTNET.RUNTIME}` give an application before .NET 9 the CPU item that reads `cpu-usage`, and
  one before .NET 8 the GC pause time item and trigger that read `time-in-gc`, since those runtimes publish no instrument for
  them ([The runtime's counters before .NET 9](#the-runtimes-counters-before-net-9)).
- **An application that goes.** Its items stay enabled, so "Is not running" stays a problem until the application comes back, a
  user closes it, or `{$DOTNET.APP.LOST.DELETE}` (7d) passes and its items are deleted. A restarted application is found again at
  the next discovery, within `{$DOTNET.APP.DOWN.TIME}`. A second instance of a name, `orders-api@1234`, gets no "Is not running":
  its process id never comes back.
- **The agent's own application's health.** The item `dotnet.health.status` reads the overall status of the health checks of
  the application the agent runs in, 0 unhealthy, 1 degraded, 2 healthy, and its trigger ".NET health: the application is not
  healthy" (Warning) fires below 2. A second rule discovers the checks from `dotnet.health.discovery` and reads each one's
  status and duration. The agent answers them when it's built with `AddHealthReports()`
  ([Send or answer the application's health](07-agents.md#send-or-answer-the-applications-health)); otherwise they're
  not supported.
- **The dashboard.** One template dashboard, ".NET applications". Its Overview page has the host's problems and a graph per
  measure with a line per application; on its Applications page each widget shows one graph for each application, sorted by
  name, so a row of widgets is one application's. Zabbix 7.0 gives a discovered entity no dashboard of its own.
- **Generated.** `tests/Zabbix.Tests/DotNetTemplate.cs` writes both files from the package's own keys and counter map
  (`tools/regenerate-templates.sh`), and the repository's tests and the live tests on each lab version hold them to it.

## ASP.NET Core

Two more templates read the ASP.NET Core applications among them, in
[templates/aspnetcore](https://github.com/schroeder247/community-zabbix/tree/main/templates/aspnetcore), attached to each release
too:

| Template | File | For |
| --- | --- | --- |
| ASP.NET Core by SDK agent active | `template_aspnetcore_sdk_agent_active.yaml` | An active agent: items of type "Zabbix agent (active)" |
| ASP.NET Core by SDK agent | `template_aspnetcore_sdk_agent.yaml` | A passive agent the server polls: items of type "Zabbix agent" |

Link one beside the .NET applications template, or alone. Their keys differ, and the four macros they share,
`{$DOTNET.APP.MATCHES}`, `{$DOTNET.APP.NOT_MATCHES}`, `{$DOTNET.METRICS.INTERVAL}` and `{$DOTNET.APP.LOST.DELETE}`, have the same
defaults, so a host's value sets both. ASP.NET Core 8 and later publish the two meters they read, `Microsoft.AspNetCore.Hosting`
and `Microsoft.AspNetCore.Server.Kestrel`, which the agent reads by default.

- **One master, two rules.** Zabbix 7.0 has no nested discovery, so the routes can't be a rule of each application's. One item,
  `dotnet.app.get[{$DOTNET.APP.MATCHES},{$DOTNET.APP.NOT_MATCHES},Microsoft.AspNetCore.Hosting,Microsoft.AspNetCore.Server.Kestrel]`,
  every `{$DOTNET.METRICS.INTERVAL}`, reads every application's ASP.NET Core and Kestrel instruments at once, as Zabbix's own "OS
  processes" template reads `proc.get`. Two dependent rules work out their rows from it with a script: the applications that
  publish those instruments, and each application's routes. Every item depends on that master, through an item per application
  and per route that picks its part.
- **Routes.** A route is a row for each `http.route` an application served a request on, as ASP.NET Core wrote it
  (`/orders/{id}`). Methods, status codes and protocols are summed within it, and requests that matched no route count in the
  application's totals only. `{$ASPNETCORE.ROUTE.MATCHES}` and `{$ASPNETCORE.ROUTE.NOT_MATCHES}` filter the routes.
- **Lost resources.** An application or a route that goes keeps its items enabled for `{$ASPNETCORE.LOST.DISABLE}` (1h), so a
  restart, which takes a route away until it serves a request again, doesn't toggle them; they're deleted after
  `{$DOTNET.APP.LOST.DELETE}` (7d). The rules run when their rows change, and at least hourly.

| Item | Key | Unit | From |
| --- | --- | --- | --- |
| HTTP requests per second | `http.server.request.duration.count.rate[app,*]` | | The request duration's count, every series summed, as a rate |
| HTTP 5xx responses per second | `http.server.request.duration.count.rate[app,*,5xx]` | | The series whose `http.response.status_code` starts with 5 |
| HTTP requests in progress, mean | `http.server.request.duration.sum.rate[app,*]` | | The request duration's sum, as a rate: the time spent on requests per second |
| HTTP request duration, p95 | `http.server.request.duration.p95[app,*]` | s | The slowest 1xx–4xx series' 95th percentile of the interval |
| Active HTTP requests | `http.server.active_requests[app]` | | |
| Kestrel: active, queued and upgraded connections, queued requests | `kestrel.active_connections[app]`, `kestrel.queued_connections[app]`, `kestrel.upgraded_connections[app]`, `kestrel.queued_requests[app]` | | Every endpoint summed |
| Kestrel: rejected connections per second | `kestrel.rejected_connections.rate[app]` | | |
| Series limits reached | `dotnet.app.metrics.limits[app]` | | How many of the runtime's limits the application reached |
| A route's requests, 5xx responses, requests in progress, request duration p95 | `….count.rate[app,route]`, `….count.rate[app,route,5xx]`, `….sum.rate[app,route]`, `….p95[app,route]` | | The route's series |

- **`*` is every route.** An application's request items read every series, requests that matched no route included; a route's
  read the route's.
- **The p95 is an upper bound.** No one percentile can be made of several series', so the item is the slowest series' of the
  interval among the 1xx–4xx responses, each series a method, status code and protocol: an upper bound for their 95th percentile
  together, since no mix of series can exceed every series' own. An interval without a request gives no value.
- **The mean is exact.** The time spent on requests per second is, by Little's law, the mean number of requests in progress, and
  divided by the requests per second, their mean duration. Unlike the active requests, it's exact after an attach.
- **5xx is the status code.** `error.type` doesn't count on its own: ASP.NET Core sets it for an exception, and a handled one's
  request is already a 500.

| Trigger | Problem when | Severity |
| --- | --- | --- |
| High share of HTTP 5xx responses; a route's: High share of 5xx responses | More than `{$ASPNETCORE.5XX.MAX}`% (5) of the requests of the last 5 minutes were answered with a 5xx status | Warning |
| Slow HTTP responses; a route's: Slow responses | The mean request duration of the last 5 minutes is above `{$ASPNETCORE.REQUEST.DURATION.MAX}` seconds (1) | Warning |
| Kestrel is rejecting connections | Kestrel rejected more than `{$ASPNETCORE.KESTREL.REJECTED.MAX}` (0) connections per second at every check of 5 minutes | Warning |
| Not every series is read | The runtime reached `MaxHistograms` or `MaxTimeSeries`, so series past them aren't read at all | Info |

- **Thresholds per application and route.** An application's triggers read their macros with the application as context, a
  route's with `application:route`: `{$ASPNETCORE.REQUEST.DURATION.MAX:"orders-api:/reports/{id}"}` on the host sets one route's
  threshold, and `{$ASPNETCORE.5XX.MAX:regex:"^orders-api:"}` every route of one application.
- **Zabbix's own defaults.** "NGINX Plus by HTTP" raises 5% of 5xx responses over 5 minutes, and "Generic OpenTelemetry by
  OTLP" a mean duration above 1 second of spans whose status is unset, as an HTTP server's 1xx–4xx responses' are.
- **They divide by nothing.** The share and the mean compare sums, `sum(5xx,5m)>sum(requests,5m)*5/100`, as NGINX Plus writes it,
  so no request means no problem, and a trigger never turns unknown while its items have values. A quiet route fires on a few
  failures: give it its own threshold.
- **No trigger on levels.** Active requests, connections and queues read after an attach count from the attach
  ([What each runtime gives](#what-each-runtime-gives)), so they can be offset or negative.
- **What an attached application shows.** Its runtime tracks `MaxHistograms` histogram series for the agent, 20 by default,
  across every histogram of every meter it reads, first come first served, and never frees one: Kestrel's and HttpClient's
  histograms take some, so a busy application shows its first few routes. "Not every series is read" says so; raise
  `MaxHistograms` ([Configure it](#configure-it)) to see more. The agent's own process has no such limit: each of its instruments
  keeps `Meters.MaxSeriesPerInstrument` series, 100 by default.
- **The dashboard.** One template dashboard, "ASP.NET Core": an Overview page with a graph per measure and a line per
  application, an Applications page whose rows are one application's, and a Routes page whose rows are one route's, its requests
  beside its duration.
- **Generated.** `tests/Zabbix.Tests/AspNetCoreTemplate.cs` writes both files over the model it shares with
  `DotNetTemplate.cs` (`tools/regenerate-templates.sh`), and the repository's tests, an attached ASP.NET Core child and the
  live tests on each lab version, which link both templates to one host, hold them to it.

## Run the agent

```bash
dotnet add package Community.Zabbix.Agent.DotNet --prerelease
```

```csharp
using Community.Zabbix;

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddDotNetApplications("orders-*", "billing")              // and the agent's own process, if its name matches
    .ConfigureDotNetApplications(dotnet => dotnet.MeterNames.Add("Orders"))
    .Build();
await agent.StartAsync();
```

The agent's name, `web-01`, is the host on the server that the template is linked to. An application's name is its
`OTEL_SERVICE_NAME` when it has one, and its entry assembly's name otherwise, so `orders-*` and `billing` match processes
named that way and nothing else. `AddDotNetApplications()` without a name takes every application the agent can read.

The agent now answers `dotnet.app.discovery` with a row for each application whose name matches, and the per-application keys of
[The keys](#the-keys) for each. A runtime before .NET 9 publishes event counters rather than the `System.Runtime` meter; the
agent gives them the names of the .NET 9 instruments, so one set of items reads every runtime from .NET 6.

## The keys

| Key | Answer |
| --- | --- |
| `dotnet.app.discovery` | A row per application: `{#DOTNET.APP}`, `{#DOTNET.PID}`, `{#DOTNET.RUNTIME}`, ordered by name. |
| `dotnet.app.metrics[<app>]` | Every instrument and series of the application as JSON: the master item of dependent items. |
| `dotnet.app.info[<app>]` | The process, its runtime, its GC settings, and its session, as JSON. |
| `dotnet.app.running[<app>]` | `1` while an application of that name runs on the host, read by the agent or not; `0` once it has exited or when the agent knows none of that name. |
| `dotnet.app.get[<apps>,<excluded apps>,<meter>…]` | The applications whose names match the first regular expression and not the second, ordered by name, each with its process, runtime and the instruments of the named meters, as a JSON array. |
| `dotnet.metric[<app>,<instrument>,<tag>…]` | One value: `dotnet.metric[orders-api,dotnet.gc.collections,gen0]`. |
| `dotnet.metric.discovery[<app>,<instrument>,<rows>]` | A row per series of an instrument, or of every instrument. |

```json
[{"{#DOTNET.APP}":"billing","{#DOTNET.PID}":"4120","{#DOTNET.RUNTIME}":"8.0.11"},{"{#DOTNET.APP}":"orders-api","{#DOTNET.PID}":"1234","{#DOTNET.RUNTIME}":"10.0.14"}]
```

- **Discovery answers all or nothing.** A rule can disable lost resources at once, so the agent never answers a partial list: it
  waits up to 2 seconds for the ports it hasn't asked yet, and answers no value if they haven't all answered by then. They finish in
  the background, for the next check.
- **A key of an unknown application** is not supported, and the message lists the names the agent sees. One that exited in the
  last hour is not supported with the time it exited, until a scan, at most once an interval, finds an application of that name
  again, as when its service manager starts it again. One that runs and that the `Applications` filter leaves out is not
  supported, and the message says so.
- **`dotnet.app.running` answers a value where the other keys aren't supported**: `0` for an application that exited or that a
  scan doesn't find, as `proc.num` answers for a process, so a template reads the disappearance from a value; `1` for one that
  runs and that the `Applications` filter or `MaxApplications` leaves out. It starts no session; an application without one is
  asked at its port, since a Unix socket a crashed process left behind stays listed. An empty name is the agent's own process.
- **A key of a known application answers no value until its first values**, while its session starts or reconnects, so Zabbix
  keeps the item supported. The first values come one interval after the first key named it. `zabbix_get` prints no value as
  `ZBX_NODATA`. Asked in the classic form (`-P plaintext`), which has no way to say no value, the passive agent answers not
  supported: "The key has no value yet."
- **`dotnet.app.get` reads many applications at once**, for a template that discovers inside each, as the ASP.NET Core templates
  do. It lists the applications `dotnet.app.discovery` would, and names each, so its session starts and stays. Its patterns are
  .NET's regular expressions, each matched within a second, an empty one every application or none left out; one .NET can't read
  is not supported, with the reason. Its meters, by name or by a prefix ending in `*`, ignoring case, only filter what the agent
  reads: naming a meter never reads it. With no meter named, every instrument.

  ```json
  [{"name":"billing","pid":4120,"runtime":"8.0.11","collected":"2026-11-29T20:15:30Z","instruments":{}},
   {"name":"orders-api","pid":1234,"runtime":"10.0.14","collected":"2026-11-29T20:15:30Z","limits":["histograms"],"instruments":{"http.server.request.duration":{"meter":"Microsoft.AspNetCore.Hosting","kind":"histogram","unit":"s","series":[…]}}}]
  ```

  `collected` appears once an application's first interval has closed, and `limits` once its runtime reached one.
- `AllowKey` and `DenyKey` cover these keys as any other: `DenyKey=dotnet.app.info[*]` with `DenyKey=dotnet.app.info`, which
  the bracketed pattern doesn't match, keeps the facts in.

## Read the metrics with dependent items

`dotnet.app.metrics[<app>]` gives one object of the same shape for every source and every instrument:

```json
{
  "collected": "2026-11-29T20:15:30Z",
  "instruments": {
    "dotnet.gc.collections": {
      "meter": "System.Runtime", "kind": "counter", "unit": "{collection}",
      "series": [
        {"tags": {"gc.heap.generation": "gen0"}, "value": 41},
        {"tags": {"gc.heap.generation": "gen1"}, "value": 7},
        {"tags": {"gc.heap.generation": "gen2"}, "value": 2}
      ]
    },
    "dotnet.process.memory.working_set": {
      "meter": "System.Runtime", "kind": "updowncounter", "unit": "By",
      "series": [{"tags": {}, "value": 85196800}]
    },
    "http.server.request.duration": {
      "meter": "Microsoft.AspNetCore.Hosting", "kind": "histogram", "unit": "s",
      "series": [{
        "tags": {"http.route": "orders/{id}", "error.type": "", "http.request.method": "GET", "http.response.status_code": "200",
                 "network.protocol.version": "1.1", "url.scheme": "https", "aspnetcore.request.is_unhandled": ""},
        "count": 1532, "sum": 41.7, "p50": 0.012, "p95": 0.081, "p99": 0.2
      }]
    }
  }
}
```

- **`instruments`** holds each instrument that has a series, by name: its meter, its kind (`counter`, `updowncounter`, `gauge`, or
  `histogram`), its unit, and its series.
- **`series`** holds one element per list of key parameters, in the order of the keys. `tags` holds every tag of the
  instrument's order, an empty string where a measurement didn't carry it, then any other, sorted, as an agent's own meters
  order a key's parameters ([Send or answer your application's metrics](07-agents.md#send-or-answer-your-applications-metrics)).
- **A value** is `value` for a counter, an up-down counter, and a gauge; a histogram's statistics are `count`, `sum`, `min`, `max`,
  `p50`, `p95`, `p99`, and `buckets` where the source gives them ([What each runtime gives](#what-each-runtime-gives)). Numbers are
  JSON numbers, whole ones without an exponent.
- **A value the source has none of this interval is left out**, never `null`: a gauge not reported, a quiet histogram's
  percentiles. A JSONPath that finds nothing fails, and with "Custom on fail: Discard value" the dependent item keeps its last
  value. A `null` would reach a numeric item as the text `null` instead.

Make the master item `dotnet.app.metrics[{#DOTNET.APP}]` of type "Zabbix agent (active)" or "Zabbix agent", type of information
"Text", with no history kept, and read its values with dependent items. Instrument and tag names hold dots, so a path names them
in brackets, which Zabbix 7.0's JSONPath reads, filters included:

| Item | JSONPath |
| --- | --- |
| Working set | `$.instruments['dotnet.process.memory.working_set'].series[0].value` |
| Gen 0 collections | `$.instruments['dotnet.gc.collections'].series[?(@.tags['gc.heap.generation'] == "gen0")].value.first()` |
| All collections | `$.instruments['dotnet.gc.collections'].series[*].value.sum()` |
| p95 of one route, in a prototype | `$.instruments['http.server.request.duration'].series[?(@.tags['http.route'] == "{#HTTP.ROUTE}" && @.tags['http.request.method'] == "{#HTTP.REQUEST.METHOD}")].p95.first()` |

- Put a macro inside double quotes: that's all Zabbix escapes when it substitutes one.
- Give each JSONPath step "Custom on fail: Discard value", so a value the interval didn't have leaves the item as it was.
- A counter's value is a running total: add "Change per second" to read a rate.
- Make the master item's update interval equal to `Meters.Interval`, 10 seconds by default. A check between two intervals gives
  the values of the last one again.

A discovery rule on `dotnet.app.discovery` creates the items for each application: its prototypes are the master item above and
one dependent item per value, with `{#DOTNET.APP}` in their keys, as [the templates](#link-the-template) have them.

## Read an application's facts

`dotnet.app.info[<app>]` answers at once, from what the runtime said when the agent first asked it:

```json
{
  "name": "orders-api", "pid": 1234, "source": "attach",
  "serviceName": "orders-api", "entryAssembly": "Orders.Api",
  "runtime": "8.0.11", "os": "Linux", "architecture": "x64",
  "startTime": "2026-11-29T08:12:44Z",
  "processorCount": 4,
  "gc": {"server": true, "concurrent": true, "from": "configuration"},
  "metrics": {"state": "collecting", "interval": 10, "from": "eventcounters"}
}
```

- `source` is `attach` for another process and `in-process` for the agent's own. `serviceName` is the `OTEL_SERVICE_NAME` the
  name came from, `null` when it came from elsewhere.
- `processorCount` and `gc` appear once the application's session has read them. `gc.from` is `configuration` for another
  process, the settings its `runtimeconfig.json` asks for, which a `DOTNET_gcServer` variable can override unseen; it's `runtime`
  for the agent's own process, the mode in effect.
- `metrics.state` is `starting`, `collecting`, `shared` (another tool's session, with `otherInterval`), `reconnecting`, or `idle`
  (no key named the application for an hour). `metrics.from` is `meters`, `eventcounters`, `meters+eventcounters`, or `listener`.
  `limits` lists `timeSeries` or `histograms` when the runtime reached its limit of series (event 8105).
- `commandLine` appears only with `IncludeCommandLine`. A command line can carry secrets.

## Ask for one value

`dotnet.metric` and `dotnet.metric.discovery` answer as an agent's own instrument keys and `dotnet.meter.discovery` do, with the
application first:

- `dotnet.metric[orders-api,dotnet.gc.collections,gen0]` is the series' value; a histogram's statistic is a suffix of the
  instrument, `dotnet.metric[orders-api,http.server.request.duration.p95,orders/{id},,GET,200,1.1,https,]`, and a bucket's
  key takes its upper bound first. The tags follow the instrument's order: the one `Meters.Instruments[name].Tags` declares, else
  the one Microsoft documents for its built-in instruments, else the tag names sorted.
- `dotnet.metric.discovery[orders-api,http.server.request.duration]` gives `{#METER}`, `{#INSTRUMENT}`, `{#KIND}`, `{#UNIT}`, and a
  macro per tag; with no instrument, a row for every series of the application. `buckets` as the third parameter gives a row per
  bucket, for the agent's own process only.
- A statistic the source can't give, such as an attached application's `.min`, is not supported, and the message lists the
  statistics it does give.

## What each runtime gives

An attached application's runtime aggregates its own measurements and publishes each interval's results; the agent's own process
is read by a listener of the agent's, with the statistics of the agent's own meters.

| Value | .NET 6, 7 | .NET 8 | .NET 9, 10, 11 | The agent's own process |
| --- | --- | --- | --- | --- |
| Counter | The running total of the interval's increments since the session began | The runtime's total since the session began | Same | The total since the listener subscribed |
| Observable counter | The running total of its increments since the session began | What its callback said | Same | What its callback said |
| Up-down counter | Absent | The runtime's level; a synchronous one's since the session began | Same | Its level; a synchronous one's since the listener subscribed |
| Gauge | What it last said | Same | Same, `Gauge<T>` included | Same |
| Histogram `p50`, `p95`, `p99` | The runtime's quantiles of the interval | Same | Same | Interpolated within the buckets |
| Histogram `count`, `sum` | Absent | Running totals | Same | Running totals |
| Histogram `min`, `max`, `buckets` | Absent | Absent | Absent | The interval's, and buckets with `Buckets` |
| `System.Runtime` | Event counters, renamed | Event counters, renamed | The meter | The meter |

- **Up-down counters start at zero.** A synchronous up-down counter's level counts from the moment the session began, so work in
  flight then is never counted: `http.server.active_requests` can read low, and `kestrel.active_connections` can go below zero as
  connections opened before the session close. The same holds in-process for what was in flight when the listener subscribed.
- **Tag values are the runtime's text.** A `double` or `decimal` tag value is written in the application's own culture, where the
  agent's own process writes the invariant text.
- **One aggregation per process.** The runtime aggregates for one set of settings at a time; see
  [Run it beside dotnet-counters or dotnet-monitor](#run-it-beside-dotnet-counters-or-dotnet-monitor).
- **The meters read** are `System.Runtime`, ASP.NET Core's `Microsoft.AspNetCore.Hosting` and `Microsoft.AspNetCore.Server.Kestrel`,
  and HttpClient's `System.Net.Http`, unless `IncludeDefaultMeters` is off, and the meters `MeterNames` names. On .NET 6 and 7,
  whose runtime has none of the default meters and lets one tool read meters at a time, the agent reads meters only when
  `MeterNames` names one. A prefix, `Orders*`, is read from .NET 9; an older runtime leaves it out (event 8204).

### The runtime's counters before .NET 9

Before .NET 9 the runtime publishes its measures as event counters. The agent gives each the name, the tags, the kind and the unit
of the `System.Runtime` instrument that .NET 9 publishes for it, converted where the units differ:

| Event counter | .NET 9 instrument | Tags | Conversion |
| --- | --- | --- | --- |
| `gen-0-gc-count`, `gen-1-gc-count`, `gen-2-gc-count` | `dotnet.gc.collections` | `gc.heap.generation`: `gen0`, `gen1`, `gen2` | A collection counted once, at its highest generation |
| `working-set` | `dotnet.process.memory.working_set` | | MB × 1,000,000 |
| `gc-committed` | `dotnet.gc.last_collection.memory.committed_size` | | MB × 1,000,000 |
| `gen-0-size`, `gen-1-size`, `gen-2-size`, `loh-size`, `poh-size` | `dotnet.gc.last_collection.heap.size` | `gc.heap.generation`: `gen0` … `poh` | None |
| `alloc-rate` | `dotnet.gc.heap.total_allocated` | | Running total |
| `total-pause-time-by-gc` | `dotnet.gc.pause.time` | | Running total, ms to s |
| `exception-count` | `dotnet.exceptions` | `error.type`, empty | Running total |
| `monitor-lock-contention-count` | `dotnet.monitor.lock_contentions` | | Running total |
| `threadpool-thread-count` | `dotnet.thread_pool.thread.count` | | None |
| `threadpool-queue-length` | `dotnet.thread_pool.queue.length` | | None |
| `threadpool-completed-items-count` | `dotnet.thread_pool.work_item.count` | | Running total |
| `active-timer-count` | `dotnet.timer.count` | | None |
| `assembly-count` | `dotnet.assembly.count` | | None |
| `il-bytes-jitted` | `dotnet.jit.compiled_il.size` | | None |
| `methods-jitted-count` | `dotnet.jit.compiled_methods` | | None |
| `time-in-jit` | `dotnet.jit.compilation.time` | | Running total, ms to s |
| The processor count (.NET 7 and 8) | `dotnet.process.cpu.count` | | None |

- **Five counters have no instrument** and keep their own names, units, and values, as gauges of `System.Runtime`: `cpu-usage` (%),
  `time-in-gc` (%), `gc-heap-size` (MB), `gc-fragmentation` (%), and from .NET 8 `gen-0-gc-budget` (MB). So `cpu-usage` is there
  before .NET 9, and `dotnet.process.cpu.time` from .NET 9.
- **Running totals start at the attach.** A counter the runtime publishes as an increment per interval becomes the agent's running
  total since its session began, where the .NET 9 instrument counts from the process's start. "Change per second" reads both
  alike; an item that keeps the raw value sees the difference.
- **Not quite the same source.** The generation counters count every collection that collected a generation; the instrument counts
  each collection at its highest generation, and the agent subtracts to match it. `exception-count` counts exceptions thrown;
  the instrument counts them by type, which the counter doesn't give, so `error.type` is empty.
- The GC's mode and the processor count of `dotnet.app.info` come from the same session.

## Configure it

| `ZabbixDotNetApplicationOptions` | Default | Meaning |
| --- | --- | --- |
| `Applications` | Every application | Names, ignoring case, or patterns with one `*`. The agent's own process is filtered too. |
| `MaxApplications` | 50 | How many applications the agent reads at once, its own process not counted; 1 to 1,000. |
| `MaxHistograms` | 20 | How many histogram series an attached application's runtime tracks for the agent, across every histogram it reads; 1 to 1,000, and no more than `MaxTimeSeries`. |
| `MaxTimeSeries` | 1000 | How many series an attached application's runtime tracks for the agent, histograms' included; 1 to 100,000. |
| `IncludeDefaultMeters` | `true` | Whether the runtime's measures, ASP.NET Core's meters and HttpClient's are read. |
| `MeterNames` | None | Other meters, by name, ignoring case; a trailing `*` is a prefix, from .NET 9. `System.Runtime` reads the runtime alone when `IncludeDefaultMeters` is off. |
| `Meters` | `Interval` 10 s | The options an agent's own meters take: `Interval` in whole seconds, `MaxSeriesPerInstrument`, `HistogramStatistics`, and `Instruments` by name with their `Tags`. |
| `IncludeCommandLine` | `false` | Whether `dotnet.app.info` reports the command line. |

`ConfigureDotNetApplications` sets them, and `AddDotNetApplications(section)` binds a section of your own:

```json
{
  "Zabbix": {
    "ActiveAgents": {
      "web-01": {
        "ServerActive": "zbx-server-01",
        "DotNetApplications": {
          "Applications": [ "orders-*", "billing" ],
          "MeterNames": [ "Orders" ],
          "Meters": { "Interval": "00:00:10", "Instruments": { "orders.placed": { "Tags": [ "region", "status" ] } } }
        }
      }
    }
  }
}
```

```csharp
builder.Services.AddZabbixAgents(builder.Configuration);
builder.Services.AddZabbixActiveAgent("web-01")
    .AddDotNetApplications(builder.Configuration.GetSection("Zabbix:ActiveAgents:web-01:DotNetApplications"));
```

- **Whole seconds.** The runtime reads the interval in the application's own culture, where `0.5` can read as 5, so
  `Meters.Interval` takes whole seconds, and anything else fails validation at start.
- **Meter names** can't hold a comma, a semicolon, a backslash, a quote, or a line break, which would split the runtime's list.
- **The runtime's limits are a trade.** More series read more of an application's routes, at a cost in its memory: the runtime
  allocates an array of 4,096 references, 32 KB in a 64-bit process, for each histogram series every interval, and a counter's
  series holds up to eight 64-byte cells. And from .NET 8 tools share the runtime's one aggregation only with the same interval
  and limits: with limits other than dotnet-monitor's 20 and 1,000, the agent and dotnet-monitor can't share it, and whichever
  starts second reads what the first publishes ([Run it beside dotnet-counters or
  dotnet-monitor](#run-it-beside-dotnet-counters-or-dotnet-monitor)). The agent's own process is read without them.
- **Read once.** The agent reads the options when it's built; a reload of the configuration doesn't reach running sessions.
- An agent you construct takes the keys through its items: `agent.Items.Register(items => items.AddDotNetApplications())`.

## Give the agent access

- **The account.** A diagnostics port admits its process's own account and the super-user. Run the agent as the applications'
  account, or as root or LocalSystem.
- **macOS** gives each user a temporary directory of their own, so an agent sees the applications that share its own.
- **Containers.** A runtime makes its port in its `TMPDIR`, else `/tmp`, so in a container the port is in the container's own
  `/tmp`. Run the agent as a sidecar that shares that directory with the application, a volume mounted at `/tmp` in both, with the
  same account. An agent on the host doesn't look inside containers.
- **Keep an application out** with `DOTNET_EnableDiagnostics=0` in its environment, which closes its port to every tool, the
  debugger and dotnet-counters included, or with the `Applications` filter.
- **Trust.** The agent trusts every process whose port it can open, for the names it gives and for the values it reports: a
  process names itself, through `OTEL_SERVICE_NAME` or its entry assembly, and reports what it likes. Anyone who can write to
  the temporary directory can make a socket of a runtime's name, so the scan leaves out links, which could lead to any socket
  on the host, and files with content, and on Linux and macOS the agent uses a socket only when the process at its other end
  is the one its name gives, as Microsoft's diagnostics client now checks it. Otherwise it sends the socket nothing, warns
  once (event 8007), and asks again at later scans. On Linux an agent on the host also reads a container's process by its id
  inside the container, and a sidecar reads its application, which its PID namespace can't see: the shared directory is the
  boundary there. On Windows the agent uses a pipe only when the process that serves it is the one the port's name gives,
  as Windows records it. It sends a pipe another process serves nothing, warns once (event 8007), and asks again at later
  scans, as it does for a socket: anyone who may create a pipe can create one of a runtime's name. The identification
  level is the other half of that protection: a pipe's server may learn who the agent is, and never act as it.
  A session keeps at most `MaxTimeSeries` series, as many instruments, and 64 event counters, and drops the rest
  with one warning (event 8205), so a process that reports ever-new names costs the agent no more. On a host with other
  accounts and a shared `/tmp`, run the agent as the applications' account, and narrow it with the `Applications` filter.

## What it does and doesn't do to an application

- **Read-only.** The agent asks a runtime for its process information and its environment, and opens a session of event counters
  and meters at the informational level, without stacks from .NET 9 and without a trace written anywhere. No key takes a dump or a
  trace, starts a profiler, or changes an application.
- **Its own connections.** Every command the agent sends is the package's own, written from the protocol's documentation:
  ProcessInfo3 or ProcessInfo2, ProcessEnvironment, CollectTracing2 before .NET 9 or CollectTracing3 from .NET 9, and
  StopTracing on a connection of its own. TraceEvent reads the events that stream back. Microsoft's diagnostics client, which
  TraceEvent brings, is a banned symbol in the package: it can write to a process (dumps, profilers, startup hooks), and it
  opens a pipe that lets the pipe's server act as the caller.
- **Identification only.** On Windows a port is a named pipe, and any process can create a pipe of a runtime's name. The agent
  opens every pipe at the identification level: a pipe's server can learn which account connected, never act as it, so a
  process that holds `SeImpersonatePrivilege` can't borrow the agent's token, even when the agent runs as LocalSystem. A
  runtime's own pipe server never acts as its client, so the runtime answers the same.
- **Local only.** Ports are found by their documented names and connected to by their exact path, so a `dotnet-dsrouter` endpoint
  is never chosen, and nothing connects off the host. For applications on other hosts, run an agent beside them.
- **Secrets.** The agent decodes one variable of an environment, `OTEL_SERVICE_NAME`. The runtime sends the whole environment
  block over the local port, and the agent reads past every other entry without keeping it. The command line is reported only
  with `IncludeCommandLine`. An error a runtime reports is logged as a peer's text, redacted by default
  ([Telemetry](15-telemetry.md)).
- **The cost in the application.** A session costs the application its aggregation of the meters read and a buffer of at most
  16 MB, which fills only while the agent stops reading. The runtime tracks at most `MaxTimeSeries` series and `MaxHistograms`
  histogram series for the agent, 1,000 and 20 by default; beyond them it reports no more (event 8105).

## Run it beside dotnet-counters or dotnet-monitor

A runtime keeps one aggregation of its meters. From .NET 8 tools share it when their settings are the same, and the agent's are
10-second intervals, 20 histograms, and 1,000 series by default (`Meters.Interval`, `MaxHistograms`, `MaxTimeSeries`):

- `dotnet-counters monitor --refresh-interval 10 --maxHistograms 20 --maxTimeSeries 1000`.
- dotnet-monitor's `"GlobalCounter": { "IntervalSeconds": 10, "MaxHistograms": 20, "MaxTimeSeries": 1000 }`.

When another tool's session holds other settings, the agent reads what that session publishes for the meters it asked for, at
that session's pace: totals stay right, and histogram statistics cover the other tool's intervals. `metrics.state` is `shared`,
the agent warns once (event 8103), and reads the runtime's event counters too, in case that session doesn't publish the runtime's
meter. It asks again every hour, and takes the aggregation over with its own settings once the other tool has gone.

On .NET 6 and 7, and beside a tool that doesn't share, one tool reads meters at a time: the agent then reads only the runtime's
event counters (event 8104). By default it opens no meter session on those runtimes, so dotnet-counters keeps working there.

## Events

The package's events are 80xx for finding and naming applications, 81xx for their sessions, and 82xx for their instruments,
under the category `Community.Zabbix.DotNet.ZabbixDotNetApplicationRegistry`: ports found (8000), skipped (8002) and held by
another process (8007), applications attached (8100) and detached (8101), sessions lost (8102), shared (8103) and taken (8104),
runtime limits (8105) and errors (8106), a sweep of idle sessions that failed (8108), instruments left out (8200 to 8204), and a
session's limits in the agent (8205). The agent's own process logs the events of an agent's own meters, 3011 to
3019, under `Community.Zabbix.Hosting.ZabbixMeterListener`. An event names an application and its process id, never a tag value,
an environment value, or a command line. See [Telemetry](15-telemetry.md#alert-on-log-events).

## Native AOT

The package reads the runtime's event stream with TraceEvent, which trimming and native AOT don't support, so its
`AddDotNetApplications` verbs carry `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`. An agent published with native AOT
leaves the package out. TraceEvent's Windows-only native libraries don't flow into an application that references the package.

## Try it

**Exercise 10.1: Monitor an application you didn't write for it.** Run a new ASP.NET Core application and an agent beside it
on your machine, and see the application's runtime and request items appear on the [lab server](../start/lab.md).

<details>
<summary>Hint</summary>

See [Link the template](#link-the-template) and [Run the agent](#run-the-agent). The application needs no package and no
code: its name is its entry assembly's.

</details>

<details>
<summary>Solution</summary>

1. Create the application to monitor, and leave it running in a terminal of its own:

   ```bash
   dotnet new web -o OrdersApi
   dotnet run --project OrdersApi
   ```

2. On the server, import `template_dotnet_applications_sdk_agent_active.yaml` and `template_aspnetcore_sdk_agent_active.yaml`
   from the repository's `templates` folder (Data collection → Templates → Import). Then create a host named `web-01` in any
   host group, or use the one chapters 5 to 9 left, and link both templates to it: ".NET applications by SDK agent active" and
   "ASP.NET Core by SDK agent active".

3. Create the agent in a second terminal:

   ```bash
   dotnet new console -o DotNetAgent
   cd DotNetAgent
   dotnet add package Community.Zabbix.Agent.DotNet --prerelease
   ```

   `Program.cs`:

   ```csharp
   using Community.Zabbix;

   await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
       .AddServerActive("localhost")
       .AddDotNetApplications("OrdersApi")
       .Build();
   await agent.RunAsync();
   ```

   Run it with `dotnet run`. It prints nothing.

4. Wait about three minutes: the discovery rules run first, and the first values come an interval later. Then
   Monitoring → Latest data shows the application's items on `web-01`, such as:

   ```text
   OrdersApi: State                       1
   OrdersApi: .NET version                11.0.1
   OrdersApi: Working set                 84029440
   OrdersApi: Thread pool threads         2
   OrdersApi: HTTP requests per second    0
   ```

   Open the application's address in a browser, and after the next discovery the route's items appear, such as
   "OrdersApi: /: requests per second". The item `dotnet.health.status` is not supported, "This agent does not answer the
   key.", because this agent isn't built with `AddHealthReports()`.

5. Clean up: stop both programs with Ctrl+C, and on the server delete the host `web-01` and then the two templates.

Started with `OTEL_SERVICE_NAME=orders-api` in its environment, the application is named `orders-api` instead. `dotnet run`
passes its environment on, so both the `dotnet run` process and the application then carry that name, and the second one is
listed as `orders-api@<pid>`: set the variable on the built application, not on `dotnet run`.

</details>

## Check yourself

- You can monitor a .NET application you can't change.
- You know what the agent needs on the host to read another process.

## Next

[11. Proxies](11-proxies.md): collect for a remote site and forward to the server.

Related:

- [Agents](07-agents.md): the agents, and their own meters' keys, which this chapter's keys follow.
- [Bundled items](../reference/bundled-items.md): the other keys an agent answers.
- [Configuration](13-configuration.md): the agents' sections.
- [Known limitations](../reference/known-limitations.md): what an attached application can't give, and what the templates can't show.
- [Telemetry](15-telemetry.md): the events and their categories.
