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
dotnet add package Community.Zabbix.Sdk
```

`zabbix` is a `ZabbixClient`, built or registered as [The API client](02-api-client.md) shows.

```csharp
double load = await zabbix.Hosts["web-01"].GetLastAsync(ZabbixItemKeys.Cpu.Load());

await foreach (ZabbixValue value in zabbix.Hosts["web-01"].GetLatestAsync())
    Console.WriteLine($"{value.Key} = {value.Value} at {value.Clock:u}");
```

## Choose what to read

| Node | Reached by | A read covers |
| --- | --- | --- |
| `ZabbixClient` | The root | Every item on the server |
| `ZabbixHostScope` | `zabbix.AllHosts`, `zabbix.HostGroups["Linux servers"].Hosts` | Every item of every host in the set |
| `ZabbixHostGroupNode` | `zabbix.HostGroups["Linux servers"]`, `zabbix.HostGroups[5]` | Every item of every host in the group |
| `ZabbixHostNode` | `zabbix.Hosts["web-01"]`, `zabbix.Hosts[10084]`, `zabbix.HostGroups["Linux servers"].Hosts["web-01"]`, `zabbix.AllHosts["web-01"]` | Every item of one host |
| `ZabbixItemNode` | `host.Items["system.uptime"]`, `host.Items[key]` | One item |

- Name a host by its technical name (the API's `host` field) or its id, a group by its name or its id, and an item by its key's
  text or a `ZabbixItemKey`. `Items[string]` throws `FormatException` for text that isn't an item key.
- A host reached by id and one reached by name are the same node, with the same members. So are two groups. `Id` and `Name` hold
  what the node was reached by.
- Building a node makes no call.
- A host reached through its group is read, changed and deleted only while it's in the group. Outside it, the node answers as
  for a host that isn't there: `FindAsync` returns `null` and `ExistsAsync` `false`, and the other reads and the writes throw
  `ZabbixNotFoundException`, whose message names the group.
- A host's or a group's node reads its object with `GetAsync`, or `FindAsync` for `null` when there's none, changes it with
  `UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled)`, and deletes it with `DeleteAsync`. A node reached by name reads the
  id first. An item's node reads and changes its item the same way.
- The level you call a read at is both the scope of the request and the size of its reply. `client.GetLatestAsync()` reads every item
  on the server.

## Read the latest values

```csharp
ZabbixValue uptime = await zabbix.Hosts["web-01"].Items["system.uptime"].GetLastAsync();
```

- `GetLatestAsync` is one `item.get` with each item's last value, read whole and then yielded. `item.get` fills the last value from the
  server's history period only (24 hours unless it is set otherwise), so an item with nothing newer yields nothing.
- `ZabbixItemNode.GetLastAsync` returns the item's last value. When `item.get` has none, it reads the newest row of the item's
  history with one more call (`history.get`, one row, newest first), so an item polled once a day still has a last value. It throws
  `ZabbixNotFoundException` when the item exists and its history holds no value. `FindLastAsync` returns `null` instead.

## Read history

```csharp
ZabbixItemNode load = zabbix.Hosts["web-01"].Items["system.cpu.load[all,avg1]"];

await foreach (ZabbixValue value in load.GetHistoryAsync(DateTimeOffset.UtcNow.AddHours(-1)))
    Console.WriteLine(value);
```

- `GetHistoryAsync(from, to)` reads `history.get` between two instants, both inclusive to the nanosecond. Omit `to` to read up to
  the current time.
- Values come in clock order across all the items and value types beneath the node.
- The read goes page by page, so a long history never sits in memory whole. A second that fills a page is read whole, so nothing is
  truncated.

## Read a result twice

Each enumeration reads the server again: two `await foreach` over one sequence are two full reads. Copy a result into a list to use it
twice.

```csharp
List<ZabbixValue> values = await zabbix.Hosts["web-01"].GetLatestAsync().ToListAsync();
```

## List hosts and items

```csharp
await foreach (ZabbixHostNode host in zabbix.HostGroups["Linux servers"].Hosts)
    await foreach (ZabbixItemNode item in host.Items)
        Console.WriteLine($"{host.HostName} {item.Key}");
```

| What you call | On | What you get |
| --- | --- | --- |
| `await foreach` | A scope | Its hosts, from one `host.get` |
| `await foreach` | A host's `Items` | Its items |
| `GetAsync` | A host or an item | The `ZabbixHost` or `ZabbixItem` as the API returns it at that moment |
| `GetItemsAsync` | A scope, a host, or an item | The item records beneath it. For the whole server, call `client.AllHosts.GetItemsAsync()`. |

## Handle a missing host, group, or item

```csharp
ZabbixHostNode web = zabbix.Hosts["web-01"];
if (!await web.ExistsAsync()) return;
```

- The first read of a node whose host, group, or item doesn't exist throws `ZabbixNotFoundException`, a `KeyNotFoundException`. Its
  `ObjectType` (`host`, `hostgroup`, or `item`) and `Name` or `Id` say what's missing. `ExistsAsync` asks first.
- Every `Get…Async` throws `ZabbixNotFoundException` when there's nothing to return, and its `Find…Async` returns `null`:
  `GetAsync` and `FindAsync`, and `GetLastAsync` and `FindLastAsync` (a host takes the item's key, an item takes none).
- A host that exists and has no items isn't missing. It yields nothing.
- An item whose key the SDK can't read is left out and logged once (event 5005). The other items are answered.

## Watch values

```csharp
using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));

await using ZabbixWatcher watcher = zabbix.HostGroups["Linux servers"].Watch(new ZabbixWatchPlan(TimeSpan.FromSeconds(30)));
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

`Watch` turns a node into a running stream. Each tick reads the history written since the newest clock the watcher has seen, for every
item beneath the node, and yields each value once, whatever each item's own `delay`.

`ZabbixWatchPlan` is the policy. Its interval applies to every node it watches.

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
- A failed tick never ends the watch. It's logged (event 5003), counted in `FailedPollCount`, and skipped, and the next tick tries again.
  A group that doesn't exist yet is such a failure. `LastPollFailure` is the latest failed tick's exception, and `null` again once a tick
  succeeds. A `ZabbixApiException` whose `Kind` is `TokenExpired` says the credential needs renewing; an `HttpRequestException` says the
  server can't be reached.
- A value that reaches the server's history later than `AllowedLateness` after the watcher read a newer value, such as a proxy
  delivering a backlog, isn't seen by the watcher. `GetHistoryAsync` over that window reads it.
- The newest clock seen is never later than your clock: a value stamped in the future, by a collector whose clock runs fast, doesn't
  move the read window past the other items' values.

## Read a typed item

A `ZabbixItemKey<T>` declares a key once, with its type. `ZabbixItemKeys` has one for each of Zabbix's own keys, and you can declare your own.

```csharp
ZabbixItemKey<long> requests = new("app.requests");

long count = await zabbix.Hosts["web-01"].GetLastAsync(requests);
double free = await zabbix.Hosts["web-01"].GetLastAsync(ZabbixItemKeys.Disk.FreePercent("/"));

if (await zabbix.Hosts["web-01"].FindLastAsync(requests) is { } last)
    Console.WriteLine($"{last.Value} at {last.Clock:u}");

await foreach (ZabbixSample<long> sample in zabbix.Hosts["web-01"].GetHistoryAsync(requests, TimeSpan.FromHours(1)))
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

if (await zabbix.Hosts["web-01"].Items[key].FindLastAsync() is { } last)
    Console.WriteLine($"{key.Name}: {last.As<double>():0.0} % free at {last.Clock:u}");
```

Every read and watch yields `ZabbixValue(HostName, Key, Value, Time)`:

| Member | What it holds |
| --- | --- |
| `HostName` | The host's technical name. |
| `Key` | A `ZabbixItemKey`. Its verbatim text is its identity, as the server matches it: `k["a"]` and `k[a]` are two keys. `Name` and `Parameters` are the parsed view. `ZabbixItemKey.Parse`, `TryParse`, and `Create` build one. |
| `Value` | The value as text, the form Zabbix carries it in. `As<T>()` reads it as a type. |
| `Time` | A `DateTimeOffset`, to its 100 ns. Zabbix stores nanoseconds, and the SDK keeps them when it forwards a value. |
| `IsSupported` | `false` when `Value` is the reason an item isn't supported. |

## Cancel a read and stop a watch

Every read takes a `CancellationToken` last, which reaches the socket: `host.GetHistoryAsync(requests, TimeSpan.FromHours(1),
cancellationToken)`. `WithCancellation` on the sequence passes one too.

| What you do | What happens |
| --- | --- |
| Cancel a watcher's enumeration | The `await foreach` throws `OperationCanceledException` and that reader detaches. The watcher keeps running for its other readers. |
| Dispose the watcher (`await using`, `DisposeAsync`) | The poll stops, and every reader's loop ends normally. |
| Dispose the client | All of its watchers stop. After that, `Watch` on any of its nodes, the `Hosts` and `HostGroups` indexers, and the reads on the client itself, throw `ObjectDisposedException`. A client from a container is the container's: your dispose leaves it running, and the container's disposal stops it. |
| Abandon an enumerator without disposing it | It keeps its buffer until the watcher is disposed. `await foreach` always disposes it. |

## Read what the tree doesn't cover

The tree has no trends. Read them through the API client:

```csharp
ZabbixItem cpu = await zabbix.Hosts["web-01"].Items["system.cpu.load[all,avg1]"].GetAsync();

var hours = await zabbix.Trends.GetAsync(q =>
{
    q.ItemIds = [cpu.ItemId!.Value];
    q.TimeFrom = DateTimeOffset.UtcNow.AddDays(-7);
});
foreach (ZabbixTrendRecord hour in hours)
    Console.WriteLine($"{hour.Clock:u}: avg {hour.ValueAverage}, max {hour.ValueMax}");
```

- The tree has no template or proxy nodes and no query language. A node selects by group, host, and key only. For anything else, use
  the API's parameters.
- A watch has one interval. A node can't poll at its own.

[Known limitations](../reference/known-limitations.md#behaviour) has the full list.

## In an application with a host

A registered client has the same tree. Run a watch in a hosted service, and pass it the stopping token. The container shares the
client and disposes it, which stops all of its watchers.

```csharp
internal sealed class GroupWatch(IZabbixClientFactory clients) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ZabbixHostGroupNode group = clients.CreateClient("prod").HostGroups["Linux servers"];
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

The SendValues sample sends `42` to the trapper item `app.requests` of the host `web-01`. Create them first, if your lab
doesn't have them: the host in the group `Linux servers`, and the item as [chapter 1](01-quickstart.md#create-a-host-and-an-item)
does. Then run each program in its own terminal, from the repository root:

```bash
dotnet run --project samples/WatchValues -- "Linux servers"
```

```bash
export ZABBIX_SERVER=zabbix.example
while true; do dotnet run --project samples/SendValues; sleep 10; done
```

The watcher reads the history written since the newest clock it has seen, so each value shows once, even when two sends
land in the same poll.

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
