<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 7. Agents

**The .NET path** · Chapter 7 of 16 · Intermediate · Before this: [6. Read and watch values](06-read-and-watch-values.md)

## Why it's included

Zabbix's own agent monitors an operating system. It can't see inside your application: queue depths, business
counters, cache hit rates and health checks stay invisible unless something reports them. Running the official agent
beside your application and wiring scripts to it adds a process to deploy and secure. The SDK's agents run inside your
application instead. They speak the same protocol as Zabbix's agent, so the server needs no plug-in, and they answer
from your code: a lambda, a `System.Diagnostics.Metrics` instrument or an ASP.NET Core health check. The push and
active agents keep values in a store while the server is unreachable, and deliver them when it returns.

## What it can do

| Task | Where |
| --- | --- |
| Send values on your own schedule, including your application's metrics, with a push agent | [Send values on a schedule](#send-values-on-a-schedule) |
| Send to an HA cluster and to several destinations at once | [Send to several destinations](#send-to-several-destinations) |
| Answer the item keys the server asks for, actively or passively | [Answer the server's active checks](#answer-the-servers-active-checks), [Answer the server's polls](#answer-the-servers-polls) |
| Control how an agent retries, and read its status | [Tune how an agent retries](#tune-how-an-agent-retries), [Read an agent's status](#read-an-agents-status) |
| Run in a worker service or ASP.NET Core application, with health checks | [In an application with a host](#in-an-application-with-a-host) |
| Start from an existing `zabbix_agentd.conf` | [Start from Zabbix's agent configuration file](#start-from-zabbixs-agent-configuration-file) |

## Choose an agent

| If | Use | Chapter section |
| --- | --- | --- |
| Your code decides what to send and when, and the server only stores it | `ZabbixPushAgent` | [Send values on a schedule](#send-values-on-a-schedule) |
| The server decides which keys to collect, and your application can reach the server | `ZabbixActiveAgent` | [Answer the server's active checks](#answer-the-servers-active-checks) |
| The server decides which keys to collect, and the server can reach your application | `ZabbixPassiveAgent` | [Answer the server's polls](#answer-the-servers-polls) |

An agent only answers keys. Which keys the server asks for is configuration: items on a host, usually brought by a
template. You manage that through the API ([chapter 2](02-api-client.md)) or in the frontend. Writing the keys themselves is
[8. Custom items](08-custom-items.md).

## Start here

An agent runs in your application and collects values for a Zabbix server. Build one with its builder and start it, or register it
in a host, which runs the same class with the same verbs. Pick the agent by who decides what to collect, and who connects:

| Agent | Use it when | Who connects | Package |
| --- | --- | --- | --- |
| `ZabbixPushAgent` | Your code decides what to collect and when. It answers no item keys. | The agent, to a trapper port | `Community.Zabbix.Agent` |
| `ZabbixActiveAgent` | The server decides which keys to collect, and the agent can reach the server. | The agent, to a trapper port | `Community.Zabbix.Agent` |
| `ZabbixPassiveAgent` | The server decides which keys to ask for, and the server can reach the agent. | The server, to port 10050 | `Community.Zabbix.Proxy` |

```mermaid
sequenceDiagram
    participant App as Your application
    participant Server as Zabbix server
    Note over App,Server: ZabbixPushAgent
    App->>Server: values your code collected (trapper, 10051)
    Note over App,Server: ZabbixActiveAgent
    App->>Server: which items do I have?
    Server-->>App: the item keys and their intervals
    App->>Server: the values of those keys (10051)
    Note over App,Server: ZabbixPassiveAgent
    Server->>App: the value of this key, please (10050)
    App-->>Server: the value
```

```bash
dotnet add package Community.Zabbix.Agent --prerelease
dotnet add package Community.Zabbix.Proxy --prerelease    # for ZabbixPassiveAgent or WithTrapper; it brings Community.Zabbix.Agent
```

`Community.Zabbix.Agent` brings `Community.Zabbix.Wire`, and not the API client. `Community.Zabbix.Proxy` listens with Kestrel,
so an application that references it runs on the ASP.NET Core runtime (`Microsoft.AspNetCore.App`). The .NET SDK brings that
runtime, and a machine with only the .NET runtime needs it installed as well.

The examples name the agents' server `zbx-server-01`, which is `localhost` on the [lab server](../start/lab.md), and report
for the host `web-01` that [chapter 5](05-wire-client.md#what-the-examples-need) creates.

## Send values on a schedule

`ZabbixPushAgent` collects values from your own sources and sends them to trapper items.

```csharp
using Community.Zabbix;

ZabbixItemKey<long> memory = new("app.memory");

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddPoll(memory, TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false))
    .Build();
await agent.StartAsync();

Console.ReadLine();    // the agent runs until it's disposed, which drains it
```

The builder's name, `web-01`, is the agent's name and the host its values are for, as Zabbix knows it. The agent samples every 30
seconds, keeps each value in a store, and sends it until the server answers. On the server, `web-01` must have an item
`app.memory` of type "Zabbix trapper", and the item's allowed hosts (`trapper_hosts`) must admit the agent's address.

`Build()` checks the options with the rules a host checks at start, and throws `InvalidOperationException` saying what to set. It
runs once.

### Create the item and see the values arrive

The item is configuration, so create it once with the API client ([chapter 2](02-api-client.md)), in a program of its own
or before the agent starts:

```csharp
using System.Net;
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixItemKey<long> memory = new("app.memory");
await zabbix.Hosts["web-01"].Items.CreateAsync(memory, ZabbixItemType.Trapper,
    item => item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")]);       // any sender: a lab server only
```

The agent prints nothing. To see what it did, print its status and read the item's last value back, a minute after the start:

```csharp
foreach (ZabbixComponentStatus status in agent.Statuses)
    Console.WriteLine($"{status.Name}: {status.DeliveredCount} delivered, {status.Stored} stored, {status.Held} held");
Console.WriteLine(await zabbix.Hosts["web-01"].FindLastAsync(memory));
```

```text
web-01: 2 delivered, 0 stored, 0 held
ZabbixSample { Clock = 12/21/2026 21:59:44 +00:00, Value = 1034728 }
```

`DeliveredCount` counts the values the server took. The ones it acknowledged and did not take are in `FailedCount`: a host the
server doesn't know, a missing item, or a sender its allowed hosts refuse. The agent's log has them too, as the warning
`Zabbix reported 2 of 2 value(s) failed at localhost:10051` (event 1002), and the item's last value stays `null`. So give the
agent a logger while you set it up: [Start and stop an agent](#start-and-stop-an-agent) shows `UseLogging`.

### Send or answer your application's metrics

If your application records metrics with `System.Diagnostics.Metrics`, a push agent sends them and an active agent answers them,
and you declare nothing twice:

```csharp
using System.Diagnostics.Metrics;
using Community.Zabbix;

Meter meter = new("Orders");
Counter<long> placed = meter.CreateCounter<long>("orders.placed", "{order}");

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddMeter("Orders", "Microsoft.AspNetCore.Hosting")
    .ConfigureMeters(meters => meters.Instruments["orders.placed"] = new ZabbixInstrumentOptions { Tags = { "region", "status" } })
    .Build();
await agent.StartAsync();

placed.Add(1, new("region", "eu"), new("status", "ok"));                // the agent sends orders.placed[eu,ok]
```

- **Which meters.** `AddMeter` adds Microsoft's metrics rule for the agent, whose name is the listener's name. A name matches as
  Microsoft's rules match: ignoring case, as a prefix, so `Orders` also enables `Orders.Archive` and `OrdersX`, with at most one
  `*`. `EnableMetrics` and `DisableMetrics` write rules in code,
  `services.AddMetrics(metrics => metrics.DisableMetrics("Orders", "orders.debug", "web-01"))`, and a host's `Metrics` section
  writes them in configuration, `Metrics:web-01:EnabledMetrics:Orders`.
- **A rule that names no listener reaches every listener**, the agents included, so a push agent also sends what a rule written
  for OpenTelemetry enables, such as `Metrics:EnabledMetrics:Microsoft.AspNetCore.Hosting`. To keep an agent to the rules that
  name it, set `Metrics:web-01:EnabledMetrics:Default` to `false`.
- **The keys.** An instrument's name is the item key, and a measurement's tags are its parameters, in one order for the
  instrument: the order `Meters.Instruments[name].Tags` declares, else the order Microsoft documents for its built-in
  instruments (`http.server.request.duration` and the others), else the tag names sorted. A tag the order names and a measurement
  doesn't carry is an empty parameter. Tags the order doesn't name come after it, sorted, and the agent warns once (event 3013),
  as it does when an instrument without an order gets differing sets of tags. A tag's value is its .NET text in the invariant
  culture: `True`, `1.5`.
- **The values.** A counter gives its running total, because Zabbix stores whole values: "Change per second" preprocessing makes
  it a rate. An up-down counter gives its total, which can fall. A gauge gives what it last recorded, and an observable instrument
  what its callback said when the interval closed.
- **Histograms.** A histogram gives `.count` and `.sum`, running totals, and `.min`, `.max`, `.p50`, `.p95`, and `.p99` over the
  interval, each a key of its own: `http.server.request.duration.p95[…]`. The percentiles interpolate within the histogram's
  buckets as Zabbix's `bucket_percentile` does, and stay between `.min` and `.max`. With `ZabbixHistogramStatistics.Buckets`,
  each bucket's running count is a key too, its upper bound first: `app.latency.bucket[0.25]` up to `app.latency.bucket[+Inf]`,
  which `bucket_percentile(//app.latency.bucket[*],5m,95)` reads. The buckets are those `Meters.Instruments[name]` declares,
  else the instrument's advice (`InstrumentAdvice<T>.HistogramBucketBoundaries`), else OpenTelemetry's defaults, 0 to 10,000,
  made for milliseconds. Advice of no boundaries means no buckets, so no percentiles either.
- **The limit.** One instrument makes at most `MaxSeriesPerInstrument` series, each a list of parameters: 100 by default. A
  measurement that would make another is dropped, the agent warns once (event 3012), and `zabbix.agent.meter.dropped` counts it.
- **What's left out.** An instrument whose name can't be an item key, or a series whose key can't be (a parameter that needs quotes
  and ends with a backslash, or a key longer than 2,048 characters), is left out (event 3011). So is an instrument whose keys
  another meter's instrument already makes (event 3014), since a key doesn't carry its meter's name.
- **When.** Every `Meters.Interval`, 30 seconds by default, the agent closes an interval. A push agent then sends for its
  `HostName`, which `Build()` requires once `AddMeter` named a meter; a rule in configuration that reaches an agent without a
  host sends nothing, and the agent warns (event 3016). A push agent's stop closes the interval it cuts short and sends it
  in the drain, so a job that ends before its first interval still sends what it recorded. Measurements recorded before
  the agent's listener subscribes, at `Build()` or the host's start, aren't seen.

On the active agent, the same verbs make the instruments' keys answer the server's checks:

```csharp
using Community.Zabbix;

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddMeter("Orders")
    .Build();
```

- **An answer comes from the last interval the agent closed:** a series' value, nothing for a statistic without a measurement in
  the interval (the item keeps its last value), and not supported for parameters no series has, with the tag names the key
  takes. A key an application's item, a provider, or the bundled items answer is theirs; `AllowKey` and `DenyKey` cover
  instrument keys as every other.
- **Make an item's update interval equal to `Meters.Interval`.** Otherwise `.min`, `.max`, and the percentiles cover only the last
  interval before each check. The running totals don't mind.
- `agent.Items.AnswerAsync(key, timeout)` answers instrument keys too, so a test can ask one.

A builder's container has its own meter factory, so a builder's agent sees a meter your application's `IMeterFactory` created
only when you pass that factory to `UseMeterFactory`. A meter you create with `new Meter(name)` reaches every listener.

#### Discover the series

`dotnet.meter.discovery[<meter>,<instrument>,<rows>]` answers a row for each series of the instruments its parameters name:
`{#METER}`, `{#INSTRUMENT}`, `{#KIND}` (`counter`, `updowncounter`, `gauge`, or `histogram`), and `{#UNIT}`, then a macro for each
tag, its name upper-cased with any character but a letter, a digit, a dot, or an underscore as `_`: `server.address` is
`{#SERVER.ADDRESS}`. Every parameter is optional. `buckets` as the third gives a row for each series and bucket, with `{#LE}`.

```json
[{"{#METER}":"Orders","{#INSTRUMENT}":"orders.placed","{#KIND}":"counter","{#UNIT}":"{order}","{#REGION}":"eu","{#STATUS}":"ok"}]
```

- An item prototype takes the macros as its key's parameters, in the instrument's order: `orders.placed[{#REGION},{#STATUS}]`.
  Zabbix quotes a substituted value that needs quotes.
- An active agent answers the key to a discovery rule of type "Zabbix agent (active)"; the key joins its `Items` when it starts,
  as the keys every agent answers do, under its name if you left it free. A push agent sends each meter's and each
  instrument's rows, and a histogram's bucket rows, when they change and at least hourly, to trapper discovery rules with these
  keys: `dotnet.meter.discovery[Orders]`, `dotnet.meter.discovery[Orders,orders.placed]`,
  `dotnet.meter.discovery[Orders,app.latency,buckets]`.
- A meter or instrument the agent doesn't listen to is not supported. One without series answers no value, so a restarted
  application doesn't lose its discovered items before it records again.
- An instrument whose tags make one macro twice, or one of the row's own, is left out of the rows (event 3015).

| `ZabbixMeterOptions`, the agent's `Meters` | Default | Meaning |
| --- | --- | --- |
| `Interval` | 30 s | How often the agent closes an interval: it reads the observable instruments, takes the histograms' statistics, and a push agent sends. |
| `MaxSeriesPerInstrument` | 100 | How many series one instrument may make. |
| `HistogramStatistics` | `Summary`, `Percentiles` | The keys a histogram gives. `Buckets` adds the bucket keys. |
| `Instruments[name]` | None | One instrument's `Tags`, the order of its key's parameters, its `BucketBoundaries`, `HistogramStatistics`, and `MaxSeries`. |

`ConfigureMeters` sets them, and a `Meters` section binds them. Zabbix 8.0 also receives OpenTelemetry data itself, on a proxy
with a ClickHouse history backend; see [Telemetry](15-telemetry.md#zabbix-80s-opentelemetry).

### Add a source

```csharp
using System.Net;
using System.Threading.Channels;
using Community.Zabbix;

Channel<ZabbixValue> orders = Channel.CreateUnbounded<ZabbixValue>();

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddSource(_ => orders.Reader)                                     // a channel your application writes to
    .WithTrapper(t => t.ListenAnyIP(10051)
        .AllowPeer(IPNetwork.Parse("10.0.0.0/8")))                     // values from senders, with Community.Zabbix.Proxy
    .Build();
```

| Verb | What it adds | What to know |
| --- | --- | --- |
| `AddPoll(key, interval, read)` | A cycle on the agent's clock for a typed item, for the agent's host. The key's type fixes what `read` returns. | `read` is `() => value`, `ct => ReadAsync(ct)`, or takes a service from the agent's container. A failed cycle is logged and the next one runs. |
| `AddPoll(interval, collect)` | A cycle for values known only at run time. `collect` returns one `ZabbixValue`, also asynchronously, or several. | A cycle that throws is logged (event 3005) and skipped. A poll holds up to 4,096 values for a reader that falls behind and drops the oldest (event 3006), so it keeps its cadence. |
| `AddSource(services => …)` | Any `IAsyncEnumerable<ZabbixValue>`, or a `ChannelReader<ZabbixValue>` that ends by completion, made from the agent's container when it starts. | At stop the agent reads such a channel to its end rather than cutting it short. |
| `AddMeter(meterNames)` | What the `Meter`s of your application record. | See [Send or answer your application's metrics](#send-or-answer-your-applications-metrics). |
| `WithTrapper(t => …)` | Values from senders, on the endpoints the trapper's `Listen…` verbs add. It starts after the agent and stops before it. | The trapper's builder takes the verbs a listener takes: `Listen…`, `AllowPeer`, `AllowPsk` and the connection verbs. `WithTrapper(port)` listens on every interface. See [Listeners](12-listeners.md). |

A source that faults is logged (event 3002), and the others continue.

### Read a value from a service

A poll's delegate can take a service from the agent's container. The builder's `Services` is that container:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix;

ZabbixItemKey<long> pending = new("orders.pending");

ZabbixPushAgentBuilder builder = ZabbixPushAgent.CreateBuilder("web-01").AddServerActive("zbx-server-01");
builder.Services.AddSingleton<OrderQueue>();
builder.AddPoll(pending, TimeSpan.FromMinutes(1), (OrderQueue queue) => queue.Count);

await using ZabbixPushAgent agent = builder.Build();
await agent.StartAsync();

sealed class OrderQueue
{
    public long Count => 0;
}
```

Each read resolves the service in a scope of its own, as a web host does for a request, so a scoped service such as a
`DbContext` works. A read that waits on I/O takes the cancellation too: `(OrdersDb db, CancellationToken ct) => db.CountAsync(ct)`.
A service the container doesn't have fails `Build()`.

### Send to several destinations

```csharp
using Community.Zabbix;

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive(cluster => cluster.AddNode("zbx1").AddNode("zbx2"))  // one destination: the HA nodes of one cluster, tried in order
    .AddServerActive("proxy-b:10051")                                      // a second destination, which gets every value too
    .Configure(o => o.Send.BatchSize = 100)
    .Build();
```

Each `AddServerActive` adds a destination, with its own store and connection, and each destination gets every value. An HA
cluster is one destination, its nodes added in the lambda:
`AddServerActive(cluster => cluster.AddNode("zbx1").AddNode("zbx2"))`, as strings or `DnsEndPoint`s.
`AddServerActive("zbx1").AddServerActive("zbx2")` is two destinations, each sent everything. The verb is named for Zabbix's
`ServerActive` key; the agent's `Server` key, who may connect, is `AllowPeer`. The nodes of a cluster are tried in order, with
failover at connect only, never after the request is written. See [HA nodes and
redirects](05-wire-client.md#ha-nodes-and-redirects).

The options keep the destinations as Zabbix's `ServerActive` text, `zbx1:10051;zbx2:10051,proxy-b:10051`, so configuration can
bind them. `Configure` sets any option, and `Bind` binds a configuration section, each in order with the other verbs.

The connection verbs set the connection every destination shares, on the push and the active agent alike: `WithPsk` and
`WithCertificate` for [TLS](14-tls-and-psk.md), `WithPeerCertificateIssuer` and `WithPeerCertificateSubject` for the server's
certificate, `WithTimeout` for one attempt on one node, and `WithCompression`. They're the wire client's and the proxies' verbs too.
`ConfigureResilience` and `AddResilience` set how each destination retries. See [Tune how an agent retries](#tune-how-an-agent-retries).

| `ZabbixPushAgentOptions` | Default | Meaning |
| --- | --- | --- |
| `HostName` | The builder's name | The host typed polls and meters report for. A `ZabbixValue` names its own host. |
| `ServerActive` | None | The destinations, which `AddServerActive` adds to. |
| `Connection` | 10 s, no TLS | Timeout, [TLS](14-tls-and-psk.md), compression, and reply cap. |
| `MaxItems` | 100,000 | The store's cap, per destination, and the most values a trapper's intake holds. |
| `FullMode` | `DropOldest` | What a full store sheds. `Wait` is refused, because sources run on a schedule. |
| `MemoryBufferSize`, `MemoryBufferAge` | None; 16 MiB and none with a hybrid store | How much memory the waiting values may take, and how long they may wait there before a [hybrid store](09-stores.md#spill-to-disk-with-a-hybrid-store) moves to disk. |
| `Send.BatchSize` | 250 | The most values in one frame. |
| `Send.FlushInterval` | 5 s | How long a partial batch waits before it's sent anyway. |
| `Send.DrainTimeout` | 10 s | How long a stopping agent keeps delivering. |
| `Resilience` | `Upload`: until delivered, 0.5 s to 5 s | How a batch that failed is sent again. See [Tune how an agent retries](#tune-how-an-agent-retries). |
| `Meters` | 30 s, 100 series | How the agent reads the instruments its metrics rules enable. See [Send or answer your application's metrics](#send-or-answer-your-applications-metrics). |

The store is in memory unless `UseFileStore`, `UseHybridStore`, `UseEntityFrameworkStore` or `UseStore` chooses another, as on a
proxy's builder. See [Stores](09-stores.md).

## Send through the send loop

Each destination of a push or active agent runs one send loop. To run one without an agent, call `DrainAsync`, which drains a
store or any stream into a wire client:

```csharp
using Community.Zabbix;
using Community.Zabbix.Hosting;

await using var store = new ZabbixMemoryStore<ZabbixValue>();
using var wire = new ZabbixWireClient("zabbix.example");
var context = new ZabbixSendLoopContext { Send = new ZabbixSendOptions { BatchSize = 100 } };

Task<long> drain = wire.DrainAsync(store, context);
await store.WriteAsync(new ZabbixValue("web-01", "app.requests", 42, DateTimeOffset.UtcNow));
store.TryComplete();                 // no more values: the drain ends once the store is empty
long answered = await drain;         // values delivered or rejected
```

The loop cuts the values into batches by `BatchSize` or `FlushInterval`, sends each batch as one frame, and delivers one batch at
a time, in order. The server's answer decides what happens to the batch:

| Outcome | When | What happens to the batch | Event |
| --- | --- | --- | --- |
| Delivered | The trapper answered `success`. | It leaves the store. Values the server counted as failed inside that answer are its verdict on each value, and they aren't sent again. | 1002 |
| Rejected | The trapper refused the batch for good. | It's dropped and logged. | 3105 |
| Retried | The exchange failed (unreachable, timed out, TLS refused, a redirect that couldn't be followed), or the server paused data collection. | It's kept and sent again by the `Upload` pipeline, after an exponential backoff with jitter from 0.5 up to 5 seconds, for as long as the failure lasts. Meanwhile the store fills, and its `FullMode` policy decides what survives a long outage. | 3104 |

A batch the `Upload` pipeline stops retrying, because its options set `MaxRetryAttempts` or a `ShouldHandle` that says so, is
dropped and logged (event 3108).

At stop, an agent stops its sources, then gives the send loop `DrainTimeout` to deliver what it holds. What's still undelivered
goes back to the store: a durable store keeps it for the next process, and a memory store loses it with the process. A value
nothing can keep is counted and logged as abandoned (events 3008 and 3106). The default windows fit inside `StopTimeout` and the
generic host's 30-second `HostOptions.ShutdownTimeout`.

With a durable or a hybrid store, the send loop doesn't wait for a server that is away: it stops at the first attempt that fails, and
the next process sends what's left.

- A source is any `IAsyncEnumerable<ZabbixValue>`, or a store, read through its acknowledged face.
- `ZabbixSendLoop.RunAsync` drains into a destination of your own: a delegate that takes a batch and a `CancellationToken` and
  answers a `ZabbixSendOutcome`, `Delivered`, `Rejected`, `Retried`, or `Held`. `DeliverAsync` on a `ZabbixWireClient` is one.
- `ZabbixSendLoopContext` also takes a `Logger`, a clock (`Time`), and a `Progress` that receives a `ZabbixSendProgress` (an
  outcome, a count, and a time) for every batch. Its `Send` holds the settings a configuration binds, a `ZabbixSendOptions`, and
  its `Resilience` the `Upload` pipeline that sends a batch again. The loop reads no other role.
- Each of these takes an optional `CancellationToken` last, which stops reading and starts the drain window; without one, the loop
  runs until its source ends.

## Answer the server's active checks

`ZabbixActiveAgent` asks the server which keys to collect, and your items answer them.

```csharp
using Community.Zabbix;

ZabbixItemKey<long> cpus = new("app.cpu.count");
ZabbixItemKey<long> diskFree = new("app.disk.free");

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")    // the host, as the server knows it
    .AddServerActive("zbx-server-01")
    .Configure(o => o.HostMetadata = "Linux web")                                   // what autoregistration matches on
    .AddItem(cpus, () => Environment.ProcessorCount)
    .AddItem(diskFree, key => new DriveInfo(key[0]).AvailableFreeSpace)
    .Build();
await agent.StartAsync();
```

On the server, `web-01` must have items of type "Zabbix agent (active)" with these keys (`app.disk.free[/]`), each with the
interval the agent collects it on. Create them once, with the API client:

```csharp
ZabbixHostNode host = zabbix.Hosts["web-01"];
await host.Items.CreateAsync(cpus, ZabbixItemType.ZabbixActive, item => item.Delay = TimeSpan.FromSeconds(30));
await host.Items.CreateAsync(diskFree.With("/"), ZabbixItemType.ZabbixActive, item => item.Delay = TimeSpan.FromSeconds(30));
```

The server hands out a new item after its next configuration refresh. With a logger
([Start and stop an agent](#start-and-stop-an-agent)), the agent then logs `Active agent web-01 received 2 item(s)` (event
3200), and [its status](#read-an-agents-status) counts the values it delivers. A server that doesn't know the host answers with a
refusal, which `Status.LastRefusal` holds.

- **The start.** `StartAsync` makes no call to the server and returns once the agent runs, so an application's own endpoints
  don't wait on Zabbix. The first item list is the refresh loop's first turn, asked for at once and retried like any other.
  Until it arrives, the agent's health check reports Degraded and `Status.LastConfigured` is `null`. A batch job or a test that
  needs the server reached before it goes on sets `WaitForServerAtStart`: `StartAsync` then waits for the server's first
  answer from each destination. A refusal is an answer: a server that doesn't know the host yet has answered, so the start
  returns, `Status.LastRefusal` holds what the server said, and the agent keeps asking with backoff. The `Config` pipeline
  retries until the server answers, so the wait ends with the server's first answer, the host's `StartupTimeout`, or the
  cancellation of the start's token. `Start-ZbxActiveAgent` waits by default, up to `-Timeout` (30 seconds), writes a
  warning with the server's words when its first answer is a refusal, and `-NoWait` returns at once.
- **The item list.** Every `RefreshInterval`, the agent asks for its item list. When the list changes, the new schedule replaces
  the old, and an item whose key and delay didn't change keeps its next due time. A refused request is logged (event 3201), and a
  list that can't be refreshed is kept (event 3202). Either way, the agent asks again on its `Config` pipeline, from 2 seconds
  and doubling up to 60, with jitter, until the server answers, rather than at the next refresh.
- **Global regular expressions.** A server sends the ones its log items name as `@name`, and `agent.GlobalRegularExpressions` holds
  them by name. A handler of your own for a log key asks `GlobalRegularExpressions["Errors"].IsMatch(line)`.
- **The schedule.** Each item is collected on its own `delay`, a `ZabbixInterval` read as Zabbix reads it: an update interval
  (`30s`), flexible intervals (`50s;10s/1-5,09:00-18:00`), and scheduling intervals (`0;wd1-5h9m30`), in the agent's local time
  zone, with items of the same delay spread by their id. A delay that doesn't parse makes the item not supported (event 3205).
  When the wall clock is stepped back, the schedule moves with it (event 3209).
  `ZabbixInterval.Parse(text).GetNextCheck(now, zone)` gives the same answer to your own code.
- **The checks.** The agent's items answer them, and the [rules every key
  follows](08-custom-items.md#the-rules-every-key-follows) apply. Up to `MaxConcurrentChecks` checks run at once, each bounded
  by the item's timeout or `CheckTimeout`.
- **The upload.** Values go through a store per destination, in memory unless you choose another, and the send loop, as `agent data`. A reply other than
  `success` keeps and retries the batch (event 3203). A server that answers `"upload":"disabled"` holds history until it says
  otherwise (event 3206). The agent follows a redirect from an HA cluster, as Zabbix's agent does.
- **Remote commands.** From Zabbix 7.0, a server hands an active agent the commands an operator or an action runs on its host.
  The agent runs each as the check `system.run[command,wait]` (or `nowait`), so nothing runs until you allow it and say what it
  does: `AllowKey("system.run[*]")`, which every agent denies by default, and `AddItem("system.run", ...)` with your own handler.
  The result, or the reason it was refused, goes back at once, and is offered for an hour (events 3212 and 3213, which name the
  command's id and never its text).
- **The sessions.** Each destination, each `AddServerActive`, has its own item list, session, buffer, and heartbeat. The session id is
  random and new in each process, and the server de-duplicates values within a session, so a restart starts a new session.
- **The buffer.** It's in memory, so values not yet sent are lost when the process stops, as Zabbix's agent loses them.
  `UseHybridStore(directory)` moves them to files when memory fills and at a clean stop, and `UseFileStore(directory)` writes
  each value to files first, as agent 2's `EnablePersistentBuffer` does. The next process sends what was left before anything new.
  The values belong to items by id, so they need no database: these are the two choices. See
  [Spill to disk with a hybrid store](09-stores.md#spill-to-disk-with-a-hybrid-store).

| `ZabbixActiveAgentOptions` | Default | Meaning |
| --- | --- | --- |
| `HostName` | The builder's name | The Zabbix host. An agent you construct has the machine's host name, as Zabbix's agent: the whole name on Linux and macOS, the NetBIOS name on Windows. |
| `Name` | `HostName` | The agent's name in logs, metrics, and status, for an agent you construct. A builder's name takes its place. |
| `HostMetadata` | None | What autoregistration matches on. |
| `HostMetadataItem` | None | The key of one of the agent's own items whose value is the host metadata when `HostMetadata` is unset, Zabbix's `HostMetadataItem`: asked before each `active checks` request, whatever the key rules say, and what `agent.hostmetadata` answers. While it gives no value the agent doesn't ask for its checks, and its health names the item. `WithHostMetadataItem(key)` sets it. |
| `ListenAddress`, `ListenPort` | None | The address and port of the host's passive agent, Zabbix's `ListenIP` and `ListenPort`, which the agent sends with `active checks` so that autoregistration gives the host's agent interface them. Without them, the server takes the address the request comes from, and port 10050. |
| `RefreshInterval` | 5 s | How often the item list is refreshed. Zabbix's `RefreshActiveChecks`. |
| `WaitForServerAtStart` | `false` | Whether `StartAsync` waits for the server's first answer, an item list or a refusal. Read once, at start. |
| `HeartbeatInterval` | 60 s | How often a heartbeat goes: whole seconds, 1 to 3600. Zero turns it off. |
| `CheckTimeout` | 3 s | How long a check may take when the server doesn't say. |
| `MaxConcurrentChecks` | 4 per processor | How many checks run at once. |
| `KeyRules`, `IncludeBundledItems` | None, `true` | Which keys the agent answers. See [Bundled items](../reference/bundled-items.md). |
| `ServerActive`, `Connection`, `MaxItems`, `FullMode`, `Send` | [As on the push agent](#send-to-several-destinations) | `Wait` is refused here too, because checks run on a schedule. |
| `MemoryBufferSize`, `MemoryBufferAge` | None; 16 MiB and none with a hybrid store | As on the push agent. |
| `Resilience` | `Config` and `Upload` | How an item list and a batch that failed are asked for and sent again. See [Tune how an agent retries](#tune-how-an-agent-retries). |
| `Meters` | 30 s, 100 series | How the agent reads the instruments its metrics rules enable, and answers them. See [Send or answer your application's metrics](#send-or-answer-your-applications-metrics). |

## Tune how an agent retries

Each destination of a push or active agent retries on its own resilience pipelines, which Polly runs. Each pipeline has a role:

| Role | What it carries | Retries | Delay |
| --- | --- | --- | --- |
| `Upload` | The push agent's `sender data` and the active agent's `agent data` | Until the batch is delivered | 0.5 s to 5 s, exponential, with jitter |
| `Config` | The active agent's `active checks` | Until the server answers | 2 s to 60 s, exponential, with jitter |

```csharp
using Community.Zabbix;
using Polly;
using Polly.CircuitBreaker;

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive(cluster => cluster.AddNode("zbx1").AddNode("zbx2"))
    .ConfigureResilience(resilience => resilience.Upload.Retry.MaxDelay = TimeSpan.FromMinutes(1))
    .AddResilience((pipeline, _) => pipeline.AddCircuitBreaker(new CircuitBreakerStrategyOptions()))
    .Build();
```

- `ConfigureResilience` sets each role's `Retry`, Polly's `RetryStrategyOptions`, and its `TotalTimeout`. They're the agent's
  `Resilience`, so `Bind` reads them from a section with Polly's own keys,
  `"Resilience": { "Upload": { "Retry": { "MaxDelay": "00:01:00" } } }`, and they reload while the agent runs.
- A `Retry.ShouldHandle` you set narrows what the agent retries and never widens it. To stop retrying, narrow it to nothing:
  `Retry.ShouldHandle = _ => PredicateResult.False()`. Polly refuses `MaxRetryAttempts = 0`.
- `AddResilience` adds a strategy inside the retry, so it runs once for each attempt: a circuit breaker, or a chaos fault in a
  test. Don't add a retry there, because it would retry inside the agent's own.
- The cadences stay the agent's own: the pipelines only space the attempts after a failure. A heartbeat isn't retried.
- `Build()` builds each pipeline once, so a setting Polly refuses fails there. An agent you construct reads its options when it
  starts.
- Each destination has its own pipelines, which Polly's logs and metrics name after the agent, and after the destination when
  the agent has several. See [Telemetry](15-telemetry.md#see-a-retry).

## Answer the server's polls

`ZabbixPassiveAgent` listens on port 10050 and answers the server's requests. It's in the `Community.Zabbix.Proxy` package.

```csharp
using System.Net;
using Community.Zabbix;

ZabbixItemKey<long> queueDepth = new("app.queue.depth");

await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder("web-01")   // what agent.hostname answers
    .AllowPeer(IPNetwork.Parse("10.0.0.0/24"))                                     // who may poll
    .AddItem("app.version", _ => "2.4.1")
    .AddItem(queueDepth, key => Queues.Depth(key[0]))                              // Queues: your own; key[0]: the first parameter
    .Build();
await agent.StartAsync();
```

- **Who may poll.** You must name them, as Zabbix's `Server=` line does: `AllowPeer` takes an `IPAddress`, an `IPNetwork`, or a DNS
  name, and each call adds one. An agent with no peers fails `Build()`. `AllowPsk` takes a peer's pre-shared key. A proxy's and a
  listener's builders have both verbs too.
- **Where it listens.** Every interface at port 10050 unless a verb says otherwise. `Listen`, `ListenLocalhost` and `ListenAnyIP`
  are Kestrel's verbs: each call adds an endpoint, with its own port. `ListenLocalhost(10050)` binds `127.0.0.1` and `::1`, and
  `ListenAnyIP(10050)` binds `[::]`, which takes IPv4 pollers too.
- **What it answers.** The four keys every Zabbix agent answers (`agent.ping`, `agent.version`, `agent.hostname`, `system.uname`),
  [Zabbix's own keys](../reference/bundled-items.md), as its `KeyRules` allow, and each of its items. The
  [rules every key follows](08-custom-items.md#the-rules-every-key-follows) apply.
- **What it understands.** Both forms a server uses: the JSON `passive checks` request, each key with its own timeout (1 to 600
  seconds), and the classic one key per connection that a server before 7.0 and `zabbix_get -P plaintext` send. `CheckTimeout`
  bounds a key whose request names no timeout. The connection stays open for as long as each key's timeout needs, past the
  listener's `Timeout`, so a key with a 45-second timeout that answers at 35 seconds is answered.
- **Live keys.** `Items` is live, so a key you add while the agent runs is answered from the next request on.

To try the agent from its own machine, also allow `IPAddress.Loopback`, and read a key as a server would, with the
[wire client](05-wire-client.md#read-an-item-from-an-agent):

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient();
Console.WriteLine((await wire.GetAgentItemAsync("127.0.0.1", "app.version")).Value);     // 2.4.1
```

For a server to poll the agent, the host needs an agent interface at an address where the server reaches your machine, and
items of type "Zabbix agent" on that interface, created as [chapter 6](06-read-and-watch-values.md#what-the-examples-need)
creates its three. The lab's server runs in a container, so it reaches your machine at its Docker network's gateway address, and
the agent sees it arrive from that network's subnet.
[Let the server reach your machine](../start/lab.md#let-the-server-reach-your-machine) has the command that prints both, such as
`172.18.0.1` and `172.18.0.0/16`:

- Give the host the interface `ZabbixInterface.Agent(IPAddress.Parse("172.18.0.1"))`, and the agent the peer
  `.AllowPeer(IPNetwork.Parse("172.18.0.0/16"))`, with your own two values.
- In a codespace, the server shares the workspace's network: the interface is `ZabbixInterface.Agent(IPAddress.Loopback)` and
  the peer is `IPAddress.Loopback`.
- A poller the agent doesn't allow is refused and, with a logger, logged with its address:
  `Connection from 172.18.0.3 refused: peer_not_allowed` (event 6003). That address is the one to allow.

| `ZabbixPassiveAgentOptions` | Default | Meaning |
| --- | --- | --- |
| `HostName` | The builder's name | What `agent.hostname` answers. An agent you construct has the machine's host name, as Zabbix's agent. |
| `Name` | `HostName` | The agent's name in logs, metrics, and status, for an agent you construct. A builder's name takes its place. |
| `AllowedPeers` | None (required) | Who may poll this agent, as Zabbix's `Server=` text, which `AllowPeer` adds to. |
| `Address`, `Port` | `0.0.0.0`, 10050 | Where to bind without a `Listen` verb, as Zabbix's `ListenIP` and `ListenPort`: `Address` is one address or a comma-delimited list. Port `0` lets the platform pick, and `agent.Listener!.LocalEndPoints` then names it: `Listener` is `null` until the agent has started. |
| `CheckTimeout` | 3 s | How long one key may take when the request doesn't say. |
| `KeyRules`, `IncludeBundledItems` | None, `true` | Which keys the agent answers. See [Bundled items](../reference/bundled-items.md). |

The rest, including connection limits and TLS, are the options every listener has. See [Listeners](12-listeners.md). The connection
verbs, `WithPsk` and `WithCertificate`, set the key or certificate the agent presents to the server that polls it.

## Answer your own item keys

The active and passive agents answer item keys from one table, `Items`. Their builders add keys with `AddItem`, a library's
`ZabbixItemProvider` with `AddItems`, providers from a folder with `AddPlugins`
(`Community.Zabbix.Agent.Plugins`), and the keys of the host's .NET applications with `AddDotNetApplications`
(`Community.Zabbix.Agent.DotNet`). A delegate answers a key, its shape says what it needs, and the key's type fixes the type of
the value it returns:

| Delegate | For |
| --- | --- |
| `() => queue.Count` | A value at hand |
| `key => orders.Count(key[0])` | A key with parameters |
| `(key, ct) => orders.CountAsync(key[0], ct)` | A read that waits on I/O, within the check's deadline |
| `(IOrderQueue queue) => queue.Count` | A service from the agent's container |
| `(IOrderQueue queue, CancellationToken ct) => queue.CountAsync(ct)` | A service, and a read that waits on I/O |

While an agent runs, `agent.Items.Add` adds a key, and `agent.Items.Register` runs a library's registration or loads plugins,
`agent.Items.Register(items => items.AddPlugins(section))`; each returns `Items`, so the calls chain. To ask a key without a
server, call `await agent.Items.AnswerAsync(ZabbixItemKey.Parse("app.disk.free[/]"), TimeSpan.FromSeconds(3))`, which answers
within the timeout as the agent would. See [Items](08-custom-items.md), which also covers the PowerShell sessions' scriptblocks,
and [Plugins](08-custom-items.md#load-keys-from-plugins).

## Monitor the host's .NET applications

An active or passive agent can read the other .NET applications on its host, with no code in them: their runtime's measures
and their meters, over each process's local diagnostics port, and its own process's in-process.

```csharp
using Community.Zabbix;

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddDotNetApplications("orders-*")                       // Community.Zabbix.Agent.DotNet
    .Build();
```

The agent answers `dotnet.app.discovery`, and for each application `dotnet.app.metrics[<app>]`, a JSON document that dependent
items read, `dotnet.app.info[<app>]`, `dotnet.app.running[<app>]`, `dotnet.metric[<app>,<instrument>,<tag>,…]`, and
`dotnet.metric.discovery`, which the ".NET applications by SDK agent" templates read; and `dotnet.app.get`, every application's
instruments of some meters at once, which the "ASP.NET Core by SDK agent" templates read. It runs as the applications' account, or
as root or LocalSystem. See [.NET applications](10-dotnet-applications.md).

## Start and stop an agent

Every agent and proxy derives from `ZabbixComponent`, which gives it one lifetime.

```csharp
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) => { press.Cancel = true; stop.Cancel(); };

agent.StopTimeout = TimeSpan.FromSeconds(10);
await agent.RunAsync(stop.Token);
```

`RunAsync` starts the agent itself, so call it in place of `StartAsync`, on an agent you built and didn't start: a second start
throws `InvalidOperationException`, because an agent starts once.

An agent takes no process signals. The application decides when to stop it, so it fits a console app, a desktop app, a test, or a
script. To run several agents or proxies, start each one, or register them in a host.

| Member | What it does | What can go wrong |
| --- | --- | --- |
| `StartAsync` | Starts the agent, then what its builder's container hosts, such as a trapper. An agent starts once. | An agent you construct is checked here: something missing or invalid throws `InvalidOperationException` saying what to set, with the `OptionsValidationException` inside, and nothing has started. A start that fails after that, a port already in use for one, stops what had started and rethrows, and you can then only dispose the agent. |
| `StopAsync` | Stops what the builder's container hosts, then the agent, draining what its store still holds, as a host's shutdown does. An agent that isn't running is left as it is. | Every phase runs even when another fails, and the failure is thrown: one as itself, several as an `AggregateException`. |
| `RunAsync` | Starts the agent, waits until its token is canceled or the agent is stopped, and stops it, as `WebApplication.RunAsync` does. | It throws what `StartAsync` and `StopAsync` throw. |
| `DisposeAsync` | Stops a running agent first, so `await using` drains it, then disposes the builder's container. | A failure to stop is logged (event 3305), not thrown. To see it, call `StopAsync` first. |
| `Dispose` | Closes at once, without delivering what the agent holds. It's the synchronous form, for a container disposed synchronously. | |
| `StopTimeout` | How long a stop may take before the token its phases hold is canceled: 30 seconds, the generic host's default. `Timeout.InfiniteTimeSpan` waits for as long as the stop takes. A host bounds an agent it runs with its own timeout instead. | |

Your logging, clock, and meters go to the builder: `UseLogging`, `UseTimeProvider`, and `UseMeterFactory`. Without them, the agent
logs nowhere, runs on the system's clock, and counts on meters of its own. The meters `UseMeterFactory` passes are also the ones
whose instruments the agent's metrics rules can enable. Your application keeps owning what it passes. `AddConsole` comes from
the `Microsoft.Extensions.Logging.Console` package, which the agents' packages don't bring:
`dotnet add package Microsoft.Extensions.Logging.Console`.

```csharp
using Microsoft.Extensions.Logging;
using Community.Zabbix;

using ILoggerFactory loggers = LoggerFactory.Create(logging => logging.AddConsole());   // your application's own logging

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .UseLogging(loggers)
    .Build();
```

The builder holds a container of its own, `Services`, where it registers the agent as a host does. The agent owns that container
and disposes it. An application that sets the options itself constructs the agent instead, with `()`, `(options)`, or
`(options, loggers, time, meters)`, and `Options` is read at start.

## Read an agent's status

A push or active agent keeps a `ZabbixComponentStatus` for each destination, with its counters, `DeliveredCount`, `FailedCount`,
`RejectedCount` and `AbandonedCount`, what it holds now, `Stored` and `Held`, its `LastDelivered`, `LastConfigured` (when an active agent last had its
item list) and `Fault`, among others. `Statuses` lists them, in `ServerActive` order, and `Status` is the first. Every agent and
proxy has a `Status`: the proxies report the same states, and a passive agent, which the server polls, its name and its start.

```csharp
foreach (ZabbixComponentStatus status in agent.Statuses)
    Console.WriteLine($"{status.Name}: {status.DeliveredCount} delivered, {status.Stored} stored, {status.Held} held");
```

## Alert on log events

The agents log under event ids 3000 to 3399, the stores under 2000 and 2100, and the wire under 1000 to 1399. These are worth an
alert:

| Event | Level | Meaning |
| --- | --- | --- |
| 3005, 3002, 3003 | Error | A poll cycle, a source, or a loop failed. The cycle's values are lost, the source ends, and a send loop that faults stops. |
| 3104, 3100 | Warning | A batch wasn't acknowledged, or its delivery threw, and is retried. |
| 3105, 3103, 3108 | Warning, Error, Error | A batch was rejected and dropped, or dropped when its retries stopped. |
| 3106, 3008, 3007 | Warning | Values were lost at stop. |
| 2100 | Warning | A store dropped records (its policy, logged at the 1st, 10th, 100th, …). |
| 3201, 3203 | Warning | The server refused the active checks request or the agent data. |
| 3011, 3014, 3015 | Warning | An instrument, or one of its series, is left out of the keys or of discovery. |
| 3012, 3013 | Warning | An instrument reached its series limit, or its tags don't follow one order. |
| 3016, 3019 | Warning | A push agent has meter values and no host, or an observable instrument's callback threw. |
| 3206 | Information | The server paused or resumed history upload. |

Item keys in these messages are classified data, which a plain logger drops. [Telemetry](15-telemetry.md) covers redaction, the
`Community.Zabbix.Agent` and `Community.Zabbix.Store` traces and metrics, and every layer's block of event ids.

## In an application with a host

`AddZabbixPushAgent`, `AddZabbixActiveAgent`, and `AddZabbixPassiveAgent` register an agent under its name and return its builder,
with the verbs `CreateBuilder` has. The host validates the options, starts the agent, and stops it.

```csharp
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Community.Zabbix;

ZabbixItemKey<long> memory = new("app.memory");
ZabbixItemKey<string> version = new("app.version");

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.Services.AddZabbixPushAgent("edge-01")
    .AddServerActive(cluster => cluster.AddNode("zbx-server-01").AddNode("zbx-server-02"))
    .AddPoll(memory, TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false));

builder.Services.AddZabbixActiveAgent("web-01")
    .AddServerActive("zbx-server-01")
    .AddItem(version, () => "2.4.1");

builder.Services.AddZabbixPassiveAgent("web-01")
    .AllowPeer(IPNetwork.Parse("10.0.0.0/24"));

builder.Services.AddHealthChecks()
    .AddZabbixPushAgent("edge-01")
    .AddZabbixActiveAgent("web-01")
    .AddZabbixPassiveAgent("web-01");

await builder.Build().RunAsync();
```

- **The name is the agent's identity.** It's the name of its options, its key in the container, and its host name unless `Configure`
  or `Bind` sets another. Registering a name again continues setting up the same agent, as `AddHttpClient` does.
- **Resolve an agent** by its name: `GetRequiredKeyedService<ZabbixPushAgent>("edge-01")`, and likewise for the other two. A push
  or active agent's statuses are also the keyed service `GetRequiredKeyedService<IReadOnlyList<ZabbixComponentStatus>>(name)`.
- **The container owns the agent.** Disposing the one you resolve leaves it running, as disposing an `HttpClient` from
  `IHttpClientFactory` leaves its handler, and the container disposes it at shutdown.
- **An active and a passive agent of one name answer the same items**, as one Zabbix agent answers a key whether the server polls
  it or the agent sends it. Above, the passive agent `web-01` answers `app.version` too.
- **Services.** A delegate that takes a service resolves it from the application's container.
- **Bind from configuration** with `AddZabbixAgents(builder.Configuration)`, which registers every push agent under
  `Zabbix:PushAgents:{name}` and every active agent under `Zabbix:ActiveAgents:{name}`. `AddZabbixPassiveAgents(builder.Configuration)`,
  from `Community.Zabbix.Proxy`, registers every passive agent under `Zabbix:PassiveAgents:{name}`, and so does
  `AddZabbixProxies(builder.Configuration)`. See [Configuration](13-configuration.md). Sources, items, and stores are code
  only: an `AddZabbixPushAgent` or `AddZabbixActiveAgent` call with the same name adds them to the agent a row declares.
- **On the host builder**, `builder.AddZabbixPushAgent(name)`, `builder.AddZabbixActiveAgent(name)` and
  `builder.AddZabbixPassiveAgent(name)` read the host's configuration themselves: the agent's row, then, for a push or active agent,
  `ConnectionStrings:{name}` as its `ServerActive`, then the verbs you chain. They add no health check. See
  [Register from the host builder](13-configuration.md#register-from-the-host-builder).

```csharp
builder.AddZabbixActiveAgent("web-01").AddItem(version, () => "2.4.1");
```

### Add a health check

`AddZabbixPushAgent`, `AddZabbixActiveAgent` and `AddZabbixPassiveAgent` on `services.AddHealthChecks()` put an agent on the
host's health checks, by the name you registered it under. Each check is named `zabbix-push-agent-{name}`,
`zabbix-active-agent-{name}`, or `zabbix-passive-agent-{name}`, and tagged `zabbix` and `agent`, unless you pass a `name` and
`tags` of your own; `failureStatus` says what an unhealthy agent reports, and `timeout` how long the check may take. Every check
the SDK adds takes these four, in this order, as `AddCheck` does. A web host maps the checks with `MapHealthChecks`, and an
agent's `AddHealthReports()` sends or answers them as items, as the next section shows. A push or active agent with several
destinations reports the worst. To set its thresholds, pass `configure: o => o.StaleAfter = TimeSpan.FromMinutes(2)`. An agent
built by its own builder, outside the application's container, takes a check over its status:
`AddCheck("edge-01", new ZabbixComponentHealthCheck(agent.Status))`.

| Status | A push or active agent | A passive agent |
| --- | --- | --- |
| Unhealthy | A loop is faulting, or values are waiting and nothing has been delivered for `StaleAfter` (5 min). | It stopped listening. |
| Degraded | An active agent has had no item list since start, the store is past `DegradedFillFraction` (0.8) of its cap, the send loop holds a batch the destination didn't take, the latest final answer was a rejection, or nothing has been delivered in `StaleAfter` since start. | It hasn't started. |
| Healthy | Otherwise. | It listens. |

### Send or answer the application's health

`AddHealthReports()` on an agent's builder makes the application's health checks Zabbix items, as `MapHealthChecks` makes them an
HTTP endpoint. A push agent sends each health report the host publishes; an active or passive agent answers the keys from the
last report, and runs no check when the server asks.

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.Services.AddHealthChecks()
    .AddCheck("web", () => HealthCheckResult.Healthy())
    .AddCheck("db", () => HealthCheckResult.Unhealthy("The database refused the connection."), tags: ["ready"]);

builder.Services.Configure<HealthCheckPublisherOptions>(options => options.Period = TimeSpan.FromMinutes(1));

builder.Services.AddZabbixPushAgent("edge-01")
    .AddServerActive("zbx-server-01")
    .AddHealthReports();

builder.Services.AddZabbixActiveAgent("web-01")
    .AddServerActive("zbx-server-01")
    .AddHealthReports(check => check.Tags.Contains("ready"));

await builder.Build().RunAsync();
```

| Key | Value |
| --- | --- |
| `dotnet.health.status` | The report's overall status: `0` unhealthy, `1` degraded, `2` healthy, as `HealthStatus` numbers them. |
| `dotnet.health.status[<name>]` | A check's status, in the same numbers. |
| `dotnet.health.duration[<name>]` | How long the check took, in seconds. |
| `dotnet.health.report` | The report as JSON, `{"status":0,"duration":…,"entries":{"db":{"status":0,"duration":…,"tags":["ready"]}}}`, for dependent items. |
| `dotnet.health.discovery` | A row per check, `{#NAME}` and `{#TAGS}`, for a discovery rule. |

- **One report for every agent.** The verb registers one `IHealthCheckPublisher` in the container, however many agents call it.
  `HealthCheckPublisherOptions` sets the schedule: the first report 5 s after the start, then one every 30 s, unless you set
  `Delay` and `Period`. Its `Predicate` chooses which checks run.
- **The predicate chooses what the items show.** `AddHealthReports(predicate)` takes the type of `HealthCheckPublisherOptions.Predicate`
  and leaves out the checks it refuses. `dotnet.health.status` stays the whole report's status. Above, `web-01` answers
  `dotnet.health.status[db]` and not `dotnet.health.status[web]`; `edge-01` sends both.
- **A trigger needs no discovery.** `last(/web-01/dotnet.health.status)<2` fires when anything is degraded or unhealthy.
- **Before the first report** every key is not supported, with the reason that there is no health report yet, as an agent answers
  an item it can't read yet. A push agent sends nothing until then.
- **No descriptions or exceptions.** A check's description and exception text can carry a connection string, so no key carries
  them: only statuses, durations, names and tags.
- **A push agent** sends every key of each report to its `HostName`, so create the keys as trapper items. It sends the discovery
  rows when they change and at least once an hour, as it sends its meters' rows.

## Start from Zabbix's agent configuration file

A host that runs Zabbix's agent today has a `zabbix_agentd.conf` or a `zabbix_agent2.conf`. `AddZabbixAgentFile` reads it into the
agents' rows of the configuration document, so an agent of the SDK starts with the same server, host name, timeouts, key rules and
TLS settings:

```csharp
using Microsoft.Extensions.Hosting;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Configuration.AddZabbixAgentFile("/etc/zabbix/zabbix_agentd.conf", "web-01");
builder.AddZabbixAgents();                                     // the active agent, when the file's ServerActive turns it on
builder.AddZabbixPassiveAgents();                              // the passive one, when its Server does: Community.Zabbix.Proxy
builder.AddZabbixActiveAgent("web-01").AddItem(new ZabbixItemKey<string>("app.version"), () => "2.4.1");

await builder.Build().RunAsync();
```

- **The rows.** The file writes `Zabbix:ActiveAgents:{name}` when it sets `ServerActive`, and `Zabbix:PassiveAgents:{name}` when it
  sets `Server` and doesn't set `StartAgents=0`: Zabbix's agent runs active checks and listens on the same conditions. The name is
  the second argument. `AddZabbixAgents` starts the agent of each active row and `AddZabbixPassiveAgents` the agent of each
  passive row, so the file decides which of the two run.
- **The host.** Both rows answer for the host the file names in `Hostname`. Without it, they answer for what `HostnameItem`
  gives, `system.hostname` by default, as Zabbix's agent computes it when it starts: the machine's host name, not the rows'
  name.
- **The overloads** are `AddIniFile`'s: `(path, name)`, `(path, name, optional)`, `(path, name, optional, reloadOnChange)`, one that
  takes an `IFileProvider`, one that sets up the `ZabbixAgentFileConfigurationSource` by hand, and `AddZabbixAgentStream(stream, name)`.
  `optional` makes a missing file no error. `reloadOnChange` reads the file again when it changes, and the agents apply what they
  apply on a reload. A change to an included file alone is read at the next change to the main file.
- **It's one source among the others.** A source added after it, such as the environment variables a host adds, overrides its
  keys, and a verb overrides both.
- **A push agent** has no row in the file, as Zabbix's sender has none: bind one to the active row,
  `builder.Services.AddZabbixPushAgent("web-01").Bind(builder.Configuration.GetSection("Zabbix:ActiveAgents:web-01"))`. It reads
  `ServerActive`, `HostName`, `Connection` and `Send`, and passes the rest over.

The file is read as Zabbix's agents read it:

- A line is trimmed of blanks; a blank line and a line that starts with `#` are skipped. A parameter's name is case-sensitive.
- A value that is exactly `${NAME}` is that environment variable's value, as in Zabbix 7.4 and later. When the variable is unset,
  or a value is empty, the line is as if it weren't there.
- `Include` is followed where it stands: a file, every file of a folder, or the files of a folder that a `*` in the last component
  matches. A relative path starts from the main file's folder. Ten levels deep at most. A folder's files are read in ordinal order,
  where Zabbix reads them in the file system's order.
  On Windows a backslash separates a path's parts as a forward slash does, so `zabbix_agentd.d\*.conf`,
  `C:\zabbix\conf.d\*.conf` and `\\server\share\*.conf` are read; on Linux and macOS only a forward slash does, and a
  backslash is part of a file name.
- A parameter that can be given once and is given twice keeps the last value, as both agents do.
- What Zabbix's agent refuses is refused, with its message: a line without `=`, an unknown parameter, a number out of its range, a
  `TLSConnect` or `TLSAccept` word it doesn't know, a missing include. Loading the configuration then throws an
  `InvalidDataException` whose inner `FormatException` carries the message.

| Parameter | Row and key | Note |
| --- | --- | --- |
| `ServerActive` | Active `ServerActive` | Writes the active row. Blanks around `,` and `;` are removed. |
| `Server` | Passive `AllowedPeers` | Writes the passive row. |
| `StartAgents` | None | `0` writes no passive row. Other values aren't read. |
| `Hostname` | Both rows' `HostName` | One name. A comma-delimited list is refused: an agent of the SDK answers for one host. |
| `HostnameItem` | Both rows' `HostName`, when `Hostname` is unset | `system.hostname` when unset too. The file source answers `system.hostname` and its parameters as the bundled item does, when the configuration loads, and cuts the name at 128 characters, as Zabbix's agents do. Any other item is refused, because only an agent's own items answer it and the host would change: set `Hostname`. |
| `HostMetadata` | Active `HostMetadata` | |
| `HostMetadataItem` | Active `HostMetadataItem`, when `HostMetadata` is unset | The agent asks the item of its own items before each request, as Zabbix's agent does. |
| `ListenIP` | Passive `Address`, and its first address as active `ListenAddress` | The active agent sends its part with each `active checks` request, for autoregistration. |
| `ListenPort` | Passive `Port`, and active `ListenPort` | 1024 to 32767. The active agent sends its part likewise. |
| `RefreshActiveChecks` | Active `RefreshInterval` | Seconds. |
| `HeartbeatFrequency` | Active `HeartbeatInterval` | Seconds; `0` turns heartbeats off. |
| `Timeout` | Active `CheckTimeout` and `Connection:Timeout`, passive `CheckTimeout` | Seconds. |
| `BufferSend` | Active `Send:FlushInterval` | Seconds. |
| `BufferSize` | Active `Send:BatchSize` | |
| `AllowKey`, `DenyKey`, `EnableRemoteCommands` | Both rows' `KeyRules` | In file order, includes in place. `EnableRemoteCommands` is `AllowKey=system.run[*]` (1) or `DenyKey=system.run[*]` (0), as Zabbix reads it. |
| `TLSConnect` | Active `Connection:Tls:Mode` | `unencrypted`, `psk`, `cert`. |
| `TLSAccept` | Passive `TlsAccept` | |
| `TLSPSKIdentity`, `TLSPSKFile` | `PskIdentity` and `Psk` of the active row's `Connection:Tls` when `TLSConnect=psk`, and of the passive row's `Tls` when `TLSAccept` has `psk` | `Psk` is the key file's content, read when the configuration loads. |
| `TLSCAFile`, `TLSCertFile`, `TLSKeyFile`, `TLSCRLFile`, `TLSServerCertIssuer`, `TLSServerCertSubject` | `CaFile`, `CertificateFile`, `KeyFile`, `CrlFile`, `PeerCertificateIssuer`, `PeerCertificateSubject`, in the same places when the mode is `cert` | |
| `Include` | None | Followed. |
| `AllowKeyRegexp`, `DenyKeyRegexp` | None | Refused: the SDK's key rules are wildcard patterns, and leaving a rule out would change which keys the agent answers. |
| `UserParameter`, `UserParameterDir`, `UnsafeUserParameters`, `Alias`, `LoadModule`, `LoadModulePath`, `Plugins.*`, `PluginSocket`, `PluginTimeout`, `PerfCounter`, `PerfCounterEn` | None | Not read. An agent's items are code: `AddItem`, and [Plugins](08-custom-items.md#load-keys-from-plugins). |
| `HostInterface`, `HostInterfaceItem` | None | Not read. The SDK's agents send no host interface for autoregistration. |
| `TLSCipherAll`, `TLSCipherAll13`, `TLSCipherCert`, `TLSCipherCert13`, `TLSCipherPSK`, `TLSCipherPSK13` | None | Not read. .NET's TLS chooses the cipher suites. |
| `EnablePersistentBuffer`, `PersistentBufferFile`, `PersistentBufferPeriod` | None | Not read. A durable buffer is code, `UseFileStore` or `UseHybridStore` on the active agent's builder: [Stores](09-stores.md). |
| `SourceIP`, `ListenBacklog`, `ForceActiveChecksOnStart`, `StatusPort`, `ControlSocket` | None | Not read. The SDK's agents have no equivalent. |
| `LogFile`, `LogFileSize`, `LogType`, `DebugLevel`, `LogRemoteCommands`, `MaxLinesPerSecond`, `PidFile`, `User`, `AllowRoot`, `EnableProfiler`, `ProfilerDir`, `ProfilerInterval`, `ProfilerMaxFilesPerProfile` | None | Not read. Logging, the process and its account are the host's. |

## Try it

**Exercise 7.1: Send your application's metrics.** Count something in a program with a `Meter`, and have a push agent send it.

<details>
<summary>Hint</summary>

See [Send or answer your application's metrics](#send-or-answer-your-applications-metrics) and
[1. Your first program](01-quickstart.md#run-an-agent).

</details>

<details>
<summary>Solution</summary>

On the server, give the host `web-01` a trapper item with the key `lab.jobs`, as
[Create the item and see the values arrive](#create-the-item-and-see-the-values-arrive) does for `app.memory`:

```csharp
using System.Net;

ZabbixItemKey<long> labJobs = new("lab.jobs");
await zabbix.Hosts["web-01"].Items.CreateAsync(labJobs, ZabbixItemType.Trapper,
    item => item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")]);       // any sender: a lab server only
```

Then, once the server has loaded the item at its next configuration refresh, ten seconds or so later:

```csharp
using System.Diagnostics.Metrics;
using Community.Zabbix;

Meter meter = new("Lab");
Counter<long> jobs = meter.CreateCounter<long>("lab.jobs");

await using (ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddMeter("Lab")
    .Build())
{
    await agent.StartAsync();
    for (int i = 0; i < 3; i++) jobs.Add(1);
}                                                          // disposing sends what the agent still holds
```

The item's latest value is `3`, which `await zabbix.Hosts["web-01"].FindLastAsync(labJobs)` reads back as
`ZabbixSample { Clock = 12/21/2026 22:08:46 +00:00, Value = 3 }`: the agent sends a counter's total under the instrument's name.
A counter with tags goes to a key with the tags' values as its parameters, such as `lab.jobs[eu]`.

</details>

**Exercise 7.2: Survive an outage.** Run a push agent, stop the Zabbix server for a minute, start it again, and check that no
value is missing from the item's history.

<details>
<summary>Hint</summary>

See [Tune how an agent retries](#tune-how-an-agent-retries) and [9. Stores](09-stores.md).

</details>

<details>
<summary>Solution</summary>

Give `web-01` a trapper item `lab.tick`, as exercise 7.1 creates `lab.jobs`, and run an agent that sends a new number every
five seconds and prints its status every ten, until you press Enter:

```csharp
using Community.Zabbix;

long ticks = 0;
await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddPoll(new ZabbixItemKey<long>("lab.tick"), TimeSpan.FromSeconds(5), () => Interlocked.Increment(ref ticks))
    .Build();
await agent.StartAsync();

using var report = new Timer(_ => Console.WriteLine(
    $"polled {Interlocked.Read(ref ticks)}: {agent.Status.DeliveredCount} delivered, {agent.Status.Stored} stored, {agent.Status.Held} held"),
    null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
Console.ReadLine();
```

While it runs, stop the server (`docker stop zabbix-server` in the [lab](../start/lab.md)), wait a minute, and start it again
(`docker start zabbix-server`). The store fills while the server is away and empties when it's back:

```text
polled 3: 2 delivered, 0 stored, 0 held
polled 5: 2 delivered, 2 stored, 1 held
polled 7: 2 delivered, 4 stored, 1 held
polled 9: 2 delivered, 6 stored, 1 held
polled 11: 10 delivered, 0 stored, 0 held
```

Then read the item's history:

```csharp
await foreach (ZabbixSample<long> sample in zabbix.Hosts["web-01"].GetHistoryAsync(new ZabbixItemKey<long>("lab.tick"), TimeSpan.FromMinutes(10)))
    Console.WriteLine($"{sample.Clock:T} {sample.Value}");
```

It holds every number from 1 up, five seconds apart, with none missing: the store kept the values
while the server was away, and sent them, with their own clocks, when it came back. The default store is in memory, so it keeps
values through an outage but not through a restart of the agent; [9. Stores](09-stores.md) keeps them on disk.

</details>

## Check yourself

- You can choose between a push, an active, and a passive agent for a given network.
- You can say which part is configuration (the items and templates on the server) and which is the agent's: answering keys.
- You know what an agent does with a value while the server is down.

## Next

[8. Custom items](08-custom-items.md): answer item keys of your own with handlers, providers and plugins, including discovery.

Related:

- [Let agents register themselves](../guides/self-registering-agents.md): hosts that appear as instances of an application start.
- [Items](08-custom-items.md) and [Plugins](08-custom-items.md#load-keys-from-plugins): the keys the active and passive agents answer.
- [.NET applications](10-dotnet-applications.md): the keys of the other .NET applications on the agent's host.
- [Bundled items](../reference/bundled-items.md): Zabbix's own keys, and the rules that restrict them.
- [Stores](09-stores.md): the store between collection and delivery, and durable stores.
- [The wire client](05-wire-client.md): the Zabbix protocol the agents send over.
- [TLS and PSK](14-tls-and-psk.md): TLS for the agents' connections.
- [Listeners](12-listeners.md) and [Proxies](11-proxies.md): the trapper, the options every listener has, and the proxies.
- [Getting started](01-quickstart.md): an agent in a whole program, run against a server.
- [Known limitations](../reference/known-limitations.md): what's lost at stop, and sessions that don't survive a restart.
- The [PushAgent, ActiveAgent, PassiveAgent, and WorkerService samples](../../samples/README.md).
