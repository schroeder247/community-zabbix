<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->

# .NET template catalog

Every item and trigger of the repository's .NET templates, and the instrument each of the runtime's event counters becomes.
[.NET applications](../sdk/10-dotnet-applications.md) shows how to link the templates and run the agent they read.

In a key, `app` is an application's name and `route` is a route, each a discovered value. A macro's default is in parentheses.

## .NET applications

Both templates have them, ".NET applications by SDK agent active" and ".NET applications by SDK agent".
[Link the template](../sdk/10-dotnet-applications.md#link-the-template) says how the items are discovered, and how to set a
threshold for one application.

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

## ASP.NET Core

Both templates have them, "ASP.NET Core by SDK agent active" and "ASP.NET Core by SDK agent".
[ASP.NET Core](../sdk/10-dotnet-applications.md#aspnet-core) says how to read the p95 and the mean, and how to set a threshold for
one route.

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

| Trigger | Problem when | Severity |
| --- | --- | --- |
| High share of HTTP 5xx responses; a route's: High share of 5xx responses | More than `{$ASPNETCORE.5XX.MAX}`% (5) of the requests of the last 5 minutes were answered with a 5xx status | Warning |
| Slow HTTP responses; a route's: Slow responses | The mean request duration of the last 5 minutes is above `{$ASPNETCORE.REQUEST.DURATION.MAX}` seconds (1) | Warning |
| Kestrel is rejecting connections | Kestrel rejected more than `{$ASPNETCORE.KESTREL.REJECTED.MAX}` (0) connections per second at every check of 5 minutes | Warning |
| Not every series is read | The runtime reached `MaxHistograms` or `MaxTimeSeries`, so series past them aren't read at all | Info |

## Event counters before .NET 9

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

[The runtime's counters before .NET 9](../sdk/10-dotnet-applications.md#the-runtimes-counters-before-net-9) has the counters without
an instrument, and how the two sources differ.
