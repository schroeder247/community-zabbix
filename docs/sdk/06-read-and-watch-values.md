<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 6. Read and watch values

**The .NET path** · Chapter 6 of 16 · Intermediate · Before this: [5. The wire client](05-wire-client.md)

## Why it's included

Once values are in Zabbix, applications want them back: a dashboard of their own, a deployment gate that checks a
metric, a report. The API can read history, but it is item ids, value types and five history tables; reading one
metric by its host and key means three calls. The tree reads values the way you name them, by host group, host and item
key, and returns them typed. The watcher turns the same reads into a stream of new values, so an application can react
to monitoring data without polling code of its own.

## What it can do

| Task | Where |
| --- | --- |
| Read the latest value of an item, a host or a whole group | [Read the latest values](#read-the-latest-values) |
| Read history over a time window, typed | [Read history](#read-history), [Read a typed item](#read-a-typed-item) |
| List hosts and items, and handle one that is missing | [List hosts and items](#list-hosts-and-items), [Handle a missing host, group, or item](#handle-a-missing-host-group-or-item) |
| Watch new values as an `IAsyncEnumerable`, and stop the watch | [Watch values](#watch-values), [Cancel a read and stop a watch](#cancel-a-read-and-stop-a-watch) |
| Reach what the tree doesn't cover through the API clients | [Read what the tree doesn't cover](#read-what-the-tree-doesnt-cover) |

## Start here

The tree reads monitored values by name, through three levels: the server, its hosts, and their items. Every node answers the same
reads and the same `Watch`. A read of a typed item returns its type, and a read that mixes items yields `ZabbixValue`. It's part of
`ZabbixClient`, in `Community.Zabbix.Sdk`.

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
```

`zabbix` is a `ZabbixClient`, built or registered as [The API client](02-api-client.md) shows.

```csharp
double load = await zabbix.Hosts.ByName("web-01").GetLastAsync(ZabbixItemKeys.Cpu.Load());

await foreach (ZabbixValue value in zabbix.Hosts.ByName("web-01").EnumerateLastValuesAsync())
    Console.WriteLine($"{value.Key} = {value.Value} at {value.Clock:u}");
```

With the items of [What the examples need](#what-the-examples-need), it prints a line for each item that has a value:

```text
app.requests = 42 at 2026-12-21 21:58:45Z
system.cpu.load[all,avg1] = 0.75 at 2026-12-21 21:59:14Z
system.uptime = 4346 at 2026-12-21 21:59:15Z
vfs.fs.size[/,pfree] = 70.526511 at 2026-12-21 21:59:16Z
```

### What the examples need

The examples read the host `web-01` in the group `Linux servers`, which
[chapter 5](05-wire-client.md#what-the-examples-need) creates, and three items a Zabbix agent answers:
`system.cpu.load[all,avg1]`, `system.uptime` and `vfs.fs.size[/,pfree]`. A host that has none of them makes the first read
above throw `ZabbixNotFoundException`. On the [lab server](../start/lab.md), add them once: the server then polls the lab's
agent through the host's agent interface.

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests;   // names the item's request

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHostResource host = zabbix.Hosts.ByName("web-01");
ZabbixHostId hostId = (await host.GetAsync()).HostId!.Value;
ZabbixHostInterfaceId agent = (await zabbix.HostInterfaces.Where(i => i.HostId == hostId).FirstAsync()).InterfaceId!.Value;
Action<ZabbixItemCreateRequest> polled = item =>
{
    item.InterfaceId = agent;                     // the interface the server polls the item through
    item.Delay = TimeSpan.FromSeconds(30);        // how often
};

await host.Items.CreateAsync(ZabbixItemKeys.Cpu.Load(), ZabbixItemType.Zabbix, polled);               // system.cpu.load[all,avg1]
await host.Items.CreateAsync(ZabbixItemKeys.Host.Uptime, ZabbixItemType.Zabbix, polled);              // system.uptime
await host.Items.CreateAsync(ZabbixItemKeys.Disk.FreePercent("/"), ZabbixItemType.Zabbix, polled);    // vfs.fs.size[/,pfree]
```

The first values arrive within a minute.

## Choose what to read

| Resource | Reached by | A read covers |
| --- | --- | --- |
| `ZabbixClient` | The root | Every item on the server |
| `ZabbixHostCollection` | `zabbix.AllHosts`, `zabbix.HostGroups.ByName("Linux servers").Hosts` | Every item of every host in the set |
| `ZabbixHostGroupResource` | `zabbix.HostGroups.ByName("Linux servers")`, `zabbix.HostGroups.ById(5)` | Every item of every host in the group |
| `ZabbixHostResource` | `zabbix.Hosts.ByName("web-01")`, `zabbix.Hosts.ById(10084)`, `zabbix.HostGroups.ByName("Linux servers").Hosts.ByName("web-01")`, `zabbix.AllHosts.ByName("web-01")` | Every item of one host |
| `ZabbixItemResource` | `zabbix.Items.ById(itemId)` | One item by id, with latest values, history, trends and watches |
| `ZabbixHostItemResource` | `host.Items.ByKey("system.uptime")`, `host.Items.ByKey(key)` | One item |

- Name a host by its technical name (the API's `host` field) or its id, a group by its name or its id, and an item by its key's
  text or a `ZabbixItemKey`. `Items.ByKey(string)` throws `FormatException` for text that isn't an item key.
- A host reached by id and one reached by name are the same resource, with the same members. So are two groups. `Id` and `Name` hold
  what the resource was reached by.
- Building a resource makes no call.
- A host reached through its group is read, changed and deleted only while it's in the group. Outside it, the resource answers as
  for a host that isn't there: `FindAsync` returns `null` and `ExistsAsync` `false`, and the other reads and the writes throw
  `ZabbixNotFoundException`, whose message names the group.
- A host's or a group's resource reads its object with `GetAsync`, or `FindAsync` for `null` when there's none, changes it with
  `UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled)`, and deletes it with `DeleteAsync`. A resource reached by name reads the
  id first. An item's resource reads and changes its item the same way.
- The level you call a read at is both the scope of the request and the size of its reply. `client.EnumerateLastValuesAsync()` reads every item
  on the server.

## Read the latest values

```csharp
ZabbixValue uptime = await zabbix.Hosts.ByName("web-01").Items.ByKey("system.uptime").GetLastAsync();
```

- `EnumerateLastValuesAsync` pages `item.get` and yields each item’s last value. `item.get` fills the last value from the
  server's history period only (24 hours unless it is set otherwise), so an item with nothing newer yields nothing.
- `ZabbixHostItemResource.GetLastAsync` returns the item's last value. When `item.get` has none, it reads the newest row of the item's
  history with one more call (`history.get`, one row, newest first), so an item polled once a day still has a last value. It throws
  `ZabbixNotFoundException` when the item exists and its history holds no value. `FindLastAsync` returns `null` instead.

## Read history

```csharp
ZabbixHostItemResource load = zabbix.Hosts.ByName("web-01").Items.ByKey("system.cpu.load[all,avg1]");

await foreach (ZabbixValue value in load.EnumerateHistoryAsync(DateTimeOffset.UtcNow.AddHours(-1)))
    Console.WriteLine(value);
```

A `ZabbixValue` prints its members, with the clock as your culture writes a date:

```text
ZabbixValue { HostName = web-01, Key = system.cpu.load[all,avg1], Value = 0.960938, Clock = 12/21/2026 21:58:54 +00:00, IsSupported = True }
ZabbixValue { HostName = web-01, Key = system.cpu.load[all,avg1], Value = 0.886719, Clock = 12/21/2026 21:59:04 +00:00, IsSupported = True }
```

- `EnumerateHistoryAsync(from, to)` reads `history.get` between two instants, both inclusive to the nanosecond. Omit `to` to read up to
  the current time.
- Values come in clock order across all the items and value types beneath the resource.
- The read goes page by page, so a long history never sits in memory whole. A second that fills a page is read whole, so nothing is
  truncated.

## Read trends

For weeks and months, read trends: Zabbix keeps the count, the lowest, the average and the highest value of each hour of a numeric
item, and keeps them after the history is gone. `EnumerateTrendsAsync` takes the same window as `EnumerateHistoryAsync`:

```csharp
await foreach (ZabbixTrend hour in load.EnumerateTrendsAsync(TimeSpan.FromDays(30)))
    Console.WriteLine($"{hour.Hour:u}: {hour.Minimum} to {hour.Maximum}, {hour.Average} on average");
```

The server writes an hour's trend when the hour is over, so an item you have just created has none yet. Items that aren't numeric
have no trends and are left out.

## Read a result twice

Each enumeration reads the server again: two `await foreach` over one sequence are two full reads. Copy a result into a list to use it
twice.

```csharp
List<ZabbixValue> values = await zabbix.Hosts.ByName("web-01").EnumerateLastValuesAsync().ToListAsync();
```

## List hosts and items

```csharp
await foreach (ZabbixHostResource host in zabbix.HostGroups.ByName("Linux servers").Hosts)
    await foreach (ZabbixHostItemResource item in host.Items)
        Console.WriteLine($"{host.HostName} {item.Key}");
```

| What you call | On | What you get |
| --- | --- | --- |
| `await foreach` | A scope | Its hosts, from one `host.get` |
| `await foreach` | A host's `Items` | Its items |
| `GetAsync` | A host or an item | The `ZabbixHost` or `ZabbixItem` as the API returns it at that moment |
| `EnumerateItemsAsync` | A scope, a host, or an item | The item records beneath it. For the whole server, call `client.AllHosts.EnumerateItemsAsync()`. |

## Handle a missing host, group, or item

```csharp
ZabbixHostResource web = zabbix.Hosts.ByName("web-01");
if (!await web.ExistsAsync()) return;
```

- The first read of a resource whose host, group, or item doesn't exist throws `ZabbixNotFoundException`, a `KeyNotFoundException`. Its
  `ObjectType` (`host`, `hostgroup`, or `item`) and `Name` or `Id` say what's missing. `ExistsAsync` asks first.
- Every `Get…Async` throws `ZabbixNotFoundException` when there's nothing to return, and its `Find…Async` returns `null`:
  `GetAsync` and `FindAsync`, and `GetLastAsync` and `FindLastAsync` (a host takes the item's key, an item takes none).
- A host that exists and has no items isn't missing. It yields nothing.
- An item whose key the SDK can't read is left out and logged once (event 5005). The other items are answered.

## Watch values

```csharp
using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));

await using ZabbixWatcher watcher = zabbix.HostGroups.ByName("Linux servers").Watch(new ZabbixWatchPlan(TimeSpan.FromSeconds(30)));
try
{
    await foreach (ZabbixValue changed in watcher.WithCancellation(stop.Token))
        Console.WriteLine(changed);
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    Console.WriteLine($"{watcher.SucceededPollCount} polls, {watcher.FailedPollCount} failed, {watcher.DroppedCount} dropped");
}
```

`Watch` turns a resource into a running stream. Each tick reads the history written since the newest clock the watcher has seen, for every
item beneath the resource, and yields each value once, whatever each item's own `delay`.

```mermaid
flowchart TD
    tick["A tick, every Interval"] --> due{"The first tick, or<br/>RefreshInterval passed?"}
    due -->|"yes"| items["Read the items:<br/>item.get"]
    due -->|"no"| history["Read the history since<br/>the newest clock seen:<br/>history.get"]
    items -->|"a later tick"| history
    items -->|"the first tick:<br/>the latest values"| readers
    history --> readers["Values not yielded before go to<br/>each reader's own buffer"]
    items -. "failed" .-> skipped["Log and count the failure"]
    history -. "failed" .-> skipped
    readers --> wait["Wait for the next tick"]
    skipped --> wait
    wait --> tick
```

A tick reads the item set when it's due, then the history, and hands each reader the values it hasn't yielded before. A read that
fails ends that tick only. The first tick takes the latest values from the item read, and reads history only when an item collected
after you called `Watch`.

`ZabbixWatchPlan` is the policy. Its interval applies to every resource it watches.

| Member | Default | Meaning |
| --- | --- | --- |
| `Interval` | Required | How often history is read. |
| `RefreshInterval` | 1 minute | How often the item set is read again (`item.get`), so added items join and deleted ones leave. |
| `AllowedLateness` | One `Interval` | How late a value may reach the server's history and still be yielded. |
| `MaxItems` | 4096 | How many values each reader may fall behind before its buffer sheds. |
| `FullMode` | `DropOldest` | What a full reader buffer does. `Wait` throws `ArgumentException`, because a reader must never pace the poll. |
| `StartsOnFirstReader` | `false` | Whether the first read waits for the first reader, so that reader also gets the first read's values. |

What to expect:

- The watcher starts polling as soon as you call `Watch`, on its own timer, whether or not anyone reads. With `StartsOnFirstReader`,
  it starts when the first enumerator is created instead.
- The first tick reads the item set and yields each item's latest value. For an item that collected after you called `Watch`, it yields
  every value since then. Later ticks yield what the items collected since.
- Each `await foreach` is its own reader with its own bounded buffer, attached when its enumerator is created. It sees the values that
  arrive from then on, so a reader created after the first tick has ended misses that tick's values. Set `StartsOnFirstReader` when
  the first reader must have them.
- A slow reader loses counted values (`DroppedCount`, logged as event 5009). It never delays the poll.
- `Current` holds the latest value of every item seen so far, by host and key.
- A failed tick never ends the watch. It's logged (event 5003), counted in `FailedPollCount`, and skipped, and the next tick
  tries again. A group that doesn't exist yet is such a failure. `LastPollFailure` is the latest failed tick's exception, and
  `null` again once a tick succeeds. A `ZabbixApiException` whose `Kind` is `TokenExpired` says the credential needs renewing;
  an `HttpRequestException` says the server can't be reached.
- A value that reaches the server's history later than `AllowedLateness` after the watcher read a newer value, such as a proxy
  delivering a backlog, isn't seen by the watcher. `EnumerateHistoryAsync` over that window reads it.
- The newest clock seen is never later than your clock: a value stamped in the future, by a collector whose clock runs fast, doesn't
  move the read window past the other items' values.

## Read a typed item

A `ZabbixItemKey<T>` declares a key once, with its type. `ZabbixItemKeys` has one for each of Zabbix's own keys, and you can
declare your own.

```csharp
ZabbixItemKey<long> requests = new("app.requests");

long count = await zabbix.Hosts.ByName("web-01").GetLastAsync(requests);
double free = await zabbix.Hosts.ByName("web-01").GetLastAsync(ZabbixItemKeys.Disk.FreePercent("/"));

if (await zabbix.Hosts.ByName("web-01").FindLastAsync(requests) is { } last)
    Console.WriteLine($"{last.Value} at {last.Clock:u}");

await foreach (ZabbixSample<long> sample in zabbix.Hosts.ByName("web-01").EnumerateHistoryAsync(requests, TimeSpan.FromHours(1)))
    Console.WriteLine($"{sample.Clock:u} {sample.Value}");
```

- `GetLastAsync` throws `ZabbixNotFoundException` when the item has no value, and `FindLastAsync` returns `null`.
- A value that isn't a `T` throws `FormatException`.
- The key must be an item of the host. Both reads throw `ZabbixNotFoundException` for a key the host doesn't have. Zabbix's own
  *Linux by Zabbix agent* template, for one, has no `vfs.fs.size[/,pfree]`: it discovers each file system's space as
  `vfs.fs.dependent.size[/,pused]` and the like, so add the item yourself to read it so.

## Use a value, its key, and its time

The reads that mix items yield `ZabbixValue`, and its `As<T>` reads the value as a type:

```csharp
ZabbixItemKey key = ZabbixItemKey.Create("vfs.fs.size", "/", "pfree");   // vfs.fs.size[/,pfree]

if (await zabbix.Hosts.ByName("web-01").Items.ByKey(key).FindLastAsync() is { } last)
    Console.WriteLine($"{key.Name}: {last.As<double>():0.0} % free at {last.Clock:u}");
```

Every read and watch yields a `ZabbixValue`, with these members:

| Member | What it holds |
| --- | --- |
| `HostName` | The host's technical name. |
| `Key` | A `ZabbixItemKey`. Its verbatim text is its identity, as the server matches it: `k["a"]` and `k[a]` are two keys. `Name` and `Parameters` are the parsed view. `ZabbixItemKey.Parse`, `TryParse`, and `Create` build one. |
| `Value` | The value as text, the form Zabbix carries it in. `As<T>()` reads it as a type. |
| `Clock` | A `DateTimeOffset`, to its 100 ns. Zabbix stores nanoseconds, and the SDK keeps them when it forwards a value. |
| `IsSupported` | `false` when `Value` is the reason an item isn't supported. |

## Cancel a read and stop a watch

Every read takes a `CancellationToken` last, which reaches the socket:
`host.EnumerateHistoryAsync(requests, TimeSpan.FromHours(1), cancellationToken)`. `WithCancellation` on the sequence passes one too.

| What you do | What happens |
| --- | --- |
| Cancel a watcher's enumeration | The `await foreach` throws `OperationCanceledException` and that reader detaches. The watcher keeps running for its other readers. |
| Dispose the watcher (`await using`, `DisposeAsync`) | The poll stops, and every reader's loop ends normally. |
| Dispose the client | All of its watchers stop. After that, `Watch` on any of its resources, `ById` and `ByName` on `Hosts` and `HostGroups`, and the reads on the client itself, throw `ObjectDisposedException`. A client from a container is the container's: your dispose leaves it running, and the container's disposal stops it. |
| Abandon an enumerator without disposing it | It keeps its buffer until the watcher is disposed. `await foreach` always disposes it. |

## Read what the tree doesn't cover

The tree reads values by host, group and key. For any other condition, query an API client with [LINQ](03-linq-queries.md). Here
`trend.get` reads an item's trends by its id:

```csharp
ZabbixItem cpu = await zabbix.Hosts.ByName("web-01").Items.ByKey("system.cpu.load[all,avg1]").GetAsync();

var hours = await zabbix.Trends
    .Where(t => t.ItemId == cpu.ItemId!.Value && t.Clock >= DateTimeOffset.UtcNow.AddDays(-7))
    .ToListAsync();
foreach (ZabbixTrendRecord hour in hours)
    Console.WriteLine($"{hour.Clock:u}: avg {hour.ValueAverage}, max {hour.ValueMax}");
```

- The server writes a trend once an hour, so an item created less than an hour ago has none yet and the loop prints nothing.
- The tree has no template or proxy nodes and no query language. A node selects by group, host, and key only. For anything else, use
  a query.
- A watch has one interval. A resource can't poll at its own.

[Known limitations](../reference/known-limitations.md#behaviour) has the full list.

## In an application with a host

A registered client has the same tree. Run a watch in a hosted service, and pass it the stopping token. The container shares the
client and disposes it, which stops all of its watchers.

```csharp
using Microsoft.Extensions.Hosting;

internal sealed class GroupWatch(IZabbixClientFactory clients) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ZabbixHostGroupResource group = clients.CreateClient("prod").HostGroups.ByName("Linux servers");
        await using ZabbixWatcher watcher = group.Watch(new ZabbixWatchPlan(TimeSpan.FromSeconds(30)));

        await foreach (ZabbixValue value in watcher.WithCancellation(stoppingToken))
            Console.WriteLine(value);
    }
}
```

## Try it

**Exercise 6.1: Watch what you send.** Watch your lab's host in one program, and send it a value every ten seconds from another.
Each value should appear once.

<details>
<summary>Hint</summary>

See [Watch values](#watch-values) and [5. The wire client](05-wire-client.md#send-a-value).

</details>

<details>
<summary>Solution</summary>

The SendValues sample sends `42` to the trapper item `app.requests` of the host `sample-web-01`, which the LabSetup sample
creates in the host group `SDK samples`. Run each program in its own terminal, from the repository root, with the lab's
addresses [in the environment](../start/lab.md#point-the-samples-and-scripts-at-it): `ZABBIX_URL` and `ZABBIX_API_TOKEN` for
LabSetup and the watch, and `ZABBIX_SERVER` for the sends.

```bash
dotnet run --project samples/LabSetup                      # once: the host, its items and its trigger
dotnet run --project samples/WatchValues -- "SDK samples"
```

```bash
while true; do dotnet run --project samples/SendValues; sleep 10; done
```

Each send prints one line, and the watch prints the value once, at its next read:

```text
Sent 42 to app.requests of sample-web-01 at localhost: processed 1, failed 0 of 1
```

```text
21:06:39  sample-web-01  app.requests = 42
```

A value over 40 also raises LabSetup's trigger *Many requests on sample-web-01*, which the
[TriageProblems sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/TriageProblems) lists, and
`dotnet run --project samples/SendValues -- sample-web-01 app.requests 7` resolves it. To watch the chapter's own `web-01`
instead, run `dotnet run --project samples/SendValues -- web-01` and watch `Linux servers`.

The watcher reads the history written since the newest clock it has seen, so each value shows once, even when two sends
land in the same poll.

</details>

**Exercise 6.2: Read an hour, and name what's missing.** For a host that doesn't exist, print what's missing. Create it with an item,
and show that the item has no value. Then store three values, one of them 90 minutes old, and read the last hour.
The solution creates a host, `window-01`, and deletes it.

<details>
<summary>Hint</summary>

See [Handle a missing host, group, or item](#handle-a-missing-host-group-or-item) and [Read a typed item](#read-a-typed-item).
[Exercise 4.3](04-api-at-scale.md#try-it) stores values with clocks of their own.

</details>

<details>
<summary>Solution</summary>

```csharp
using System.Net;
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixItemKey<ulong> depth = new("app.queue.depth");
ZabbixHostResource host = zabbix.Hosts.ByName("window-01");                                         // makes no call

try
{
    await host.FindLastAsync(depth);
}
catch (ZabbixNotFoundException missing)
{
    Console.WriteLine($"missing {missing.ObjectType}: {missing.Name}");
}

ZabbixHostGroup group = await zabbix.HostGroups.GetByNameAsync("Linux servers");             // on every new server
ZabbixHostId hostId = await zabbix.Hosts.CreateAsync("window-01", [group.GroupId!.Value]);
try
{
    await zabbix.Items.CreateAsync(hostId, depth, ZabbixItemType.Trapper, item =>
        item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")]);    // a lab only: anyone may send
    Console.WriteLine(await host.FindLastAsync(depth) is null ? "no value yet" : "has a value");

    DateTimeOffset now = DateTimeOffset.UtcNow;
    List<ZabbixValue> values =
    [
        new("window-01", "app.queue.depth", 3, now.AddMinutes(-90)),
        new("window-01", "app.queue.depth", 5, now.AddMinutes(-30)),
        new("window-01", "app.queue.depth", 8, now.AddMinutes(-10)),
    ];
    int refused = values.Count;
    for (int attempt = 0; attempt < 12 && refused > 0; attempt++)
    {
        await Task.Delay(TimeSpan.FromSeconds(5));                                       // the server learns of the item
        ZabbixHistoryPushResult result = await zabbix.History.PushAsync(values);
        refused = (result.Values ?? []).Count(row => row.Error is not null);
    }

    await Task.Delay(TimeSpan.FromSeconds(5));                                           // and writes the history
    await foreach (ZabbixSample<ulong> sample in host.EnumerateHistoryAsync(depth, TimeSpan.FromHours(1)))
        Console.WriteLine(sample.Value);
}
finally
{
    await host.DeleteAsync();
}
```

```text
missing host: window-01
no value yet
5
8
```

`FindLastAsync` returns `null` only for an item that exists and has no value. A missing host throws, so a misspelled name never
looks like an item that hasn't collected. The window is measured by each value's own clock and not by when the server took it, so the
value from 90 minutes ago stays out.

</details>

## Check yourself

- You can read a value by its host and key without knowing its item id.
- You know what a watch does when a read fails, and how to stop one.

## Next

[7. Agents](07-agents.md): make your application a Zabbix agent.

Related:

- [The API client](02-api-client.md): create a client, authenticate, handle errors, and change retries.
- [Get started with the SDK](01-quickstart.md): a watch in a whole program.
- [Known limitations](../reference/known-limitations.md).
- The [QueryApi and WatchValues samples](../../samples/README.md).
