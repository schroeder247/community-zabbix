<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Send a lot of values

A service sends thousands of values a second, or changes thousands of objects. This guide finds what limits it, changes one
number at a time, and shows when values are being lost.

## Why do it this way

The defaults suit an application that sends a few hundred values a second or less, so measure before you change them. A larger
buffer doesn't make a slow server faster. It only hides the problem for longer.

If most values are the same as the last one, send fewer: a longer interval, or an item's own *Discard unchanged* preprocessing.

## How it works

```mermaid
flowchart LR
    source["Your code"] -->|"1. how fast it writes"| store[("Store<br/>MaxItems, FullMode")]
    store -->|"2. BatchSize a round trip"| server["Zabbix server"]
    server -->|"3. how fast it writes history"| database[("Database")]
    store -. "full: values are dropped" .-> lost["zabbix.store.dropped"]
```

An agent sends one batch at a time to each destination, in order. So its ceiling is `BatchSize` divided by the time of one round
trip: 250 values in 10 ms is at most 25,000 a second. When your code writes faster, the store fills, and then `FullMode` decides
what is lost.

The store is rarely the limit. On one machine, a file store took 689,000 values a second and gave out 612,000, where SQLite
through EF Core took 22,000. [What was measured](../adr/0038-hybrid-store.md#what-was-measured) has the conditions. They compare
the stores, and promise nothing for your machine.

## Create the load

You need a server you may load, such as the [lab server](../start/lab.md), with `ZABBIX_URL`, `ZABBIX_API_TOKEN` and
`ZABBIX_SERVER` set as [the lab page shows](../start/lab.md#point-the-samples-and-scripts-at-it).

The first program creates 1,000 items, 100 a call. That is the API's side of the same question:

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
dotnet add package Community.Zabbix.Agent --prerelease
```

```csharp
using System.Net;
using Community.Zabbix;
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient(
    Environment.GetEnvironmentVariable("ZABBIX_URL")!,
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHostGroupId groupId = await zabbix.HostGroups.CreateAsync("Load test");
ZabbixHostId hostId = await zabbix.Hosts.CreateAsync("load-01", [groupId]);
var items = Enumerable.Range(0, 1_000).Select(i =>
    new ZabbixItemCreateRequest(
        hostId,
        $"Load {i}",
        ZabbixItemType.Trapper,
        ZabbixItemKey.Parse($"load.value[{i}]"),
        ZabbixItemValueType.Unsigned)
    {
        TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")], // a lab server only
    });
await zabbix.Items.CreateAsync(items, batch =>
{
    batch.BatchSize = 100;
    batch.MaxDegreeOfParallelism = 2;
});
```

Start at 100 to 500 objects a call and 2 to 4 calls at once. More calls at once mostly wait for each other's database locks
([Choose the numbers](../sdk/04-api-at-scale.md#choose-the-numbers)).

The second program writes values at the rate you give it, and prints what the agent does with them:

```csharp
using System.Threading.Channels;
using Community.Zabbix;

int rate = args.Length > 0 ? int.Parse(args[0]) : 5_000; // values a second
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

var values = Channel.CreateBounded<ZabbixValue>(10_000);
await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("load-01")
    .AddServerActive(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!)
    .AddSource(_ => values.Reader)
    .UseHybridStore("load-buffer")
    .Configure(o =>
    {
        o.Send.BatchSize = 1_000;
        o.Send.FlushInterval = TimeSpan.FromSeconds(1);
        o.MaxItems = 500_000;
        o.MemoryBufferSize = 64 * 1024 * 1024;
        o.FullMode = BoundedChannelFullMode.DropOldest;
    })
    .Build();
await agent.StartAsync();

using var report = new Timer(
    _ => Console.WriteLine(
        $"{agent.Status.DeliveredCount} delivered, {agent.Status.FailedCount} failed, {agent.Status.Stored} stored"),
    null,
    TimeSpan.FromSeconds(5),
    TimeSpan.FromSeconds(5));
using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
long written = 0;
try
{
    while (await tick.WaitForNextTickAsync(stop.Token))
    {
        if (agent.Status.Stored > 400_000)
            continue; // backpressure: produce less before the store drops
        for (int i = 0; i < rate / 10; i++, written++)
            await values.Writer.WriteAsync(
                new ZabbixValue(
                    "load-01",
                    $"load.value[{written % 1_000}]",
                    written,
                    DateTimeOffset.UtcNow),
                stop.Token);
    }
}
catch (OperationCanceledException)
{
}
values.Writer.Complete();
Console.WriteLine($"{written} written");
```

## Change one number at a time

| Setting | Default | Change it when | What it costs |
| --- | --- | --- | --- |
| `Send.BatchSize` | 250 | Raise it when the backlog grows and the server is idle | A failed batch is sent again whole |
| `Send.FlushInterval` | 5 s | Lower it for fresher values. It doesn't matter once batches are full | More small requests |
| `MaxItems` | 100,000 a destination | Raise it when an outage you must survive holds more values | Disk, or memory |
| `MemoryBufferSize` | 16 MiB with a hybrid store | Raise it when the store often moves to disk and back | Memory, and what a killed process loses |
| `MaxConcurrentChecks` | 4 a processor | Raise it when an active agent's checks wait on something slow | Load on what they read |

To size `MaxItems`, multiply your rate by the longest outage: 500 values a second for an hour is 1,800,000.

`FullMode` chooses the loss:

| Mode | A full store loses | Use it for |
| --- | --- | --- |
| `DropOldest` | The oldest values | Metrics, where the latest matters most |
| `DropWrite` | The incoming values | Events, where the first matters most |
| `Wait` | Nothing | A store you write to yourself. An agent refuses it, because its polls can't wait |

The bounded channel above doesn't protect you alone: the agent empties it into the store at once. So the program looks at
`Status.Stored`, and produces less.

Two other ways to get past one agent's ceiling:

- **Several agents,** each with its own host and buffer. Values of one item must stay with one agent to stay in order.
- **A proxy near the sources.** It buffers for many hosts and sends pages of 1,000 values. Its `OfflineBuffer` is how long it keeps
  them ([Keep values through an outage](../sdk/11-proxies.md#keep-values-through-an-outage)).

## See where it stops

Run the second program with 1,000, then 5,000, then 20,000. While the rate fits, `stored` stays near one batch and `delivered`
rises by five times the rate at each line. When it doesn't fit, `stored` rises from line to line. These say why:

| You see | The limit is | Do |
| --- | --- | --- |
| `zabbix.store.pending` rises, `zabbix.agent.exchange.duration` is steady | The agent's one batch at a time | Raise `BatchSize` |
| Both rise | The server or its database | Ask the server, below |
| `zabbix.store.dropped` counts | Values are lost. Its `zabbix.store.reason` says how | Send less, or hold more |
| `zabbix.agent.values` with the outcome `retried` | The server is away or refuses | Read the log: event 3104 |
| `failed` rises in the program's lines | Items that don't exist or don't allow you | Fix the items |
| `zabbix.proxy.values` with the outcome `held` | The server isn't taking a proxy's values | Ask the server |

The server tells how busy it is:

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!);
ZabbixServerStatistics server = await wire.GetStatisticsAsync();
Console.WriteLine($"{server.WriteCache?.History?.UsedPercent:F1}% of the history cache is used");
foreach ((string process, ZabbixProcessUtilization busy) in server.Processes
    ?? new Dictionary<string, ZabbixProcessUtilization>())
{
    if (busy.Busy?.Average > 75)
        Console.WriteLine($"{process}: {busy.Busy.Average:F1}% busy");
}
```

It answers only the addresses in the server's `StatsAllowedIP`. Busy trappers need a higher `StartTrappers`. A full history
cache with busy history syncers needs a faster database.

## Before production

- **Alert on `zabbix.store.dropped`,** and on event 2100, which says the same in the log.
- **Test the outage, not only the rate.** Stop the server for as long as you claim to survive, and watch `stored` empty afterwards.
- **Choose what a killed process may lose.** A hybrid store loses what memory held. `UseFileStore` loses nothing it confirmed.
- **Leave room.** A store that only just keeps up never catches up after an outage.

## Clean up

Delete the folder `load-buffer`, then the host with its items and history:

```csharp
await zabbix.Hosts.ByName("load-01").DeleteAsync();
await zabbix.HostGroups.ByName("Load test").DeleteAsync();
```

Next: [Ship agent plugins](ship-agent-plugins.md).

Related: [Stores](../sdk/09-stores.md) · [The API at scale](../sdk/04-api-at-scale.md) ·
[Build a dashboard](../sdk/15-telemetry.md#build-a-dashboard)
