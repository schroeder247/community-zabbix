<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 9. Stores

**The .NET path** · Chapter 9 of 16 · Intermediate · Before this: [8. Custom items](08-custom-items.md)

## Why it's included

Monitoring data is only useful if it arrives. Networks drop, servers restart and deployments happen while values are
being collected. By default, Zabbix's own agent buffers in memory, so a restart loses what it hasn't sent. The SDK's agents, proxies and
relays put every value in a store before they send it, and take it out only when the server has confirmed it. The store
is memory by default. It can also be files on disk, a database through EF Core, memory that spills to either of them, or a
backend of your own, so values can survive a crash or a restart.

## What it can do

| Task | Where |
| --- | --- |
| Keep values across restarts with a durable store | [Keep an agent's values across restarts](#keep-an-agents-values-across-restarts) |
| Keep values in memory, and on disk only when they pile up | [Spill to disk with a hybrid store](#spill-to-disk-with-a-hybrid-store) |
| Keep values in files, with no database | [Use the file store](#use-the-file-store) |
| Read and write a store directly, from your own code | [Read from a store](#read-from-a-store), [Write to a store](#write-to-a-store) |
| Cap a store and choose what it sheds when full | [Set a policy](#set-a-policy) |
| Keep values in SQL Server, PostgreSQL, SQLite or any EF Core provider | [Use the EF Core store](#use-the-ef-core-store) |

### Choose a store

| Store | Survives restart? | Relative throughput (ADR 0038) | Extra dependency | Best fit |
| --- | :---: | --- | --- | --- |
| `ZabbixMemoryStore<T>` | No | Fastest (in-memory only) | None | Short-lived apps or metrics that can be re-sampled |
| `ZabbixFileStore` | Yes | ~689k writes/s · ~612k drains/s | None | Durable queues without operating a database |
| `ZabbixHybridStore<T>` (over file store) | Yes (flushes on spill & clean stop) | In-memory fast path; ~500k writes/s on spill | None | High-rate proxies and agents needing outage resilience |
| `ZabbixEntityFrameworkStore<T>` | Yes | ~22k writes/s · ~219k drains/s (SQLite) | EF Core + provider | Environments that require storing backlog rows in an existing DB |

For the binary segment format (`ZBXSTOR\x01`, `ZBXAGNT\x01`), CRC-32C framing, and spill/shutdown invariants, see
[Storage and durability](../specs/storage-and-durability.md).

## Start here

A store holds values between collection and delivery: sources write into it, and the send loop takes each value out and keeps it
until the destination has it.

```mermaid
flowchart LR
    sources["Your code, providers,<br/>a trapper"] -- write --> store[("Store<br/>memory, files or database")]
    store -- "send loop takes a page" --> server["Zabbix server<br/>or proxy"]
    server -- "processed" --> ack["the page leaves the store"]
    server -. "unreachable or failed" .-> store
```

A value leaves the store only once the server has it, so a value written while the server is away is sent when it's back.

The memory store, the file store, the hybrid store and the base class for durable stores are in `Community.Zabbix.Agent`, in the
`Community.Zabbix` namespace with the agents. The EF Core store, tested on PostgreSQL and SQLite, is in
`Community.Zabbix.Agent.Storage.EntityFrameworkCore`.

```bash
dotnet add package Community.Zabbix.Agent.Storage.EntityFrameworkCore --prerelease
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL       # or Microsoft.EntityFrameworkCore.Sqlite
```

## Keep an agent's values across restarts

A push agent keeps its values in memory unless its builder chooses a durable store. `UseEntityFrameworkStore` builds one per
destination, at start:

```csharp
using Microsoft.EntityFrameworkCore;
using Community.Zabbix;

string buffer = Environment.GetEnvironmentVariable("ZABBIX_BUFFER")!;          // the database's connection string
ZabbixItemKey<long> memory = new("app.memory");

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")    // the store's name comes from the agent's
    .AddServerActive("zabbix.example")
    .AddPoll(memory, TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false))
    .UseEntityFrameworkStore(db => db.UseNpgsql(buffer))
    .Build();
await agent.StartAsync();
```

Values the server hasn't taken when the process stops stay in the table, and the next process sends them.

`ZABBIX_BUFFER` holds the provider's own connection string, such as `Host=db.example;Database=buffer;Username=agent;Password=…`
for Npgsql. With SQLite the database is a file and needs no server: the line is
`.UseEntityFrameworkStore(db => db.UseSqlite("Data Source=agent.db"))`, as [exercise 9.1](#try-it) runs it.

- `UseEntityFrameworkStore` is in the `Community.Zabbix` namespace, beside the other verbs, so it needs no `using` of its own.
- The store's policy carries the agent's `MaxItems` and `FullMode`. It can't drop the newest: while it's the store chosen, an agent
  or a proxy whose `FullMode` is `DropNewest` is refused when it's built.
- The store's name is the agent's name. With several destinations, it's the agent's name and the destination's nodes, so each
  destination gets its own table. Give two agents that share a database names of their own.
- `UseStore` chooses any other store, built from what its constructor takes, the destination's policy and the agent's logging,
  clock and meters: `UseStore((policy, loggers, time, meters) => new MyStore(policy, loggers, time, meters))`. A store that needs
  the agent's container takes it first: `UseStore((provider, policy, loggers, time, meters) => …)`. Each destination must get a
  store of its own: a factory that returns one store for two destinations is refused at start.
- `UseFileStore(directory)` keeps the values in files instead, with no database and no other package. See
  [Use the file store](#use-the-file-store).
- `UseMemoryStore()` chooses the in-memory store, the default. A later `Use…Store` replaces an earlier one.
- An [active agent's](07-agents.md#answer-the-servers-active-checks) builder has `UseFileStore`, `UseHybridStore` and `UseMemoryStore`.
- A [proxy's](11-proxies.md#keep-values-through-an-outage) builder has the same verbs, and builds one store for its history, named
  after the proxy. Its policy also carries the proxy's offline buffer and admission rule.

## Spill to disk with a hybrid store

A durable store writes every value to disk, even when the server takes it a moment later. A hybrid store keeps values in memory
while they leave as fast as they come, and moves them to disk when they don't. It's Zabbix proxy's `ProxyBufferMode=hybrid`:

```csharp
using Community.Zabbix;

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    .WithServer("zabbix.example")
    .UseHybridStore("/var/lib/zabbix-proxy")                                   // a file store in this directory
    .Configure(o => o.MemoryBufferSize = 64 * 1024 * 1024)                     // 16 MiB unless you say so
    .Build();
```

`UseHybridStore` is on the push agent's and the active agent's builders too. The directory form spills to a [file store](#use-the-file-store). To spill to
a database, give the EF Core package's form a provider, as in `.UseHybridStore(db => db.UseNpgsql(buffer))`. To spill to a store of
your own, give a factory that returns a `ZabbixPersistentStore<ZabbixValue>`. An active agent takes the directory form only, because
what it stores is a check's result for an item id, not a `ZabbixValue`.

The store spills when:

- the values waiting in memory take three quarters of `MemoryBufferSize`, by estimate;
- the oldest of them has waited longer than `MemoryBufferAge`, which is off unless you set it;
- it's disposed. A clean stop saves everything memory held.

Once it has spilled, every value goes through the disk, so the order holds. When the consumer has caught up, the store is back in
memory. It logs both changes (events 2002 and 2003), and `IsSpilled` on `ZabbixHybridStore<T>` says where it is.

| What happens | What you keep |
| --- | --- |
| A clean stop or restart | Everything, unless the disk refuses it (event 2004 says how many values were lost) |
| The process is killed while the store is in memory | Nothing that memory held |
| The process is killed after a spill | What was committed to disk, the batch being sent included. Values still on their way there are lost |
| The disk fails | Everything until memory is full. A full disk is such a failure too: what it had no room for stays in memory. The store tries the disk again after 1 to 30 seconds, and `FullMode` decides what a full memory sheds |

- **A container needs a clean stop too.** `podman stop` and `docker stop` kill a container that takes longer than 10 seconds. A
  hybrid store is saved well within that, also while the server is away. An agent or proxy that keeps its values only in memory waits for
  `DrainTimeout`, so give the container more: `podman stop -t 40`, or `--stop-timeout 40` when you create it. The host stops its services one after another; `HostOptions.ServicesStopConcurrently`
  stops them together.
- **`processed` means in memory.** A trapper over a hybrid store answers once the value is held, as Zabbix's proxy does in this mode.
  Use a durable store on its own if an answered value must survive a killed process.
- **A writer waits rather than sheds.** While a full memory is being moved to disk, `WriteAsync` waits for the room. `TryWrite` can't
  wait, so it does what `FullMode` says.
- **Sequences start at 1 in each process.** They're the hybrid store's own, whatever the store behind it numbers its records.

## Read from a store

The send loop (`ZabbixSendLoop.RunAsync`, `DrainAsync`) reads a store for you, with batching and backoff. See
[Agents](07-agents.md#send-through-the-send-loop). A consumer of your own does the same. Here `store` is a `ZabbixStore<ZabbixValue>`
and `wire` is a `ZabbixWireClient`:

```csharp
using Community.Zabbix.Hosting;

while (await store.WaitToLeaseAsync(cancellationToken))
{
    List<ZabbixStoreEntry<ZabbixValue>> batch = [];
    while (batch.Count < 250 && store.TryLease(out ZabbixStoreEntry<ZabbixValue> entry)) batch.Add(entry);
    if (batch.Count == 0) continue;
    ZabbixSendOutcome answer = await wire.DeliverAsync([.. batch.Select(leased => leased.Record)], cancellationToken);
    if (answer is ZabbixSendOutcome.Delivered or ZabbixSendOutcome.Rejected)
        store.Acknowledge(batch[^1].Sequence);                            // the batch has its final answer
    else
    {
        store.Release(batch[0].Sequence - 1);                             // lease it again, with the same sequences
        await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
    }
}
```

A store has one consumer. That consumer leases records as above, or reads the store as an `IAsyncEnumerable<T>`, where a record leaves
as it's read.

| Member | What it does |
| --- | --- |
| `WaitToLeaseAsync` | Waits for a record. |
| `TryLease` | Hands out the oldest record not yet leased, as a `ZabbixStoreEntry<T>`: its `Sequence`, its `Timestamp` (when the store took it), and the `Record`. A leased record stays in the store until `Acknowledge` covers it. |
| `TryPeek` | Shows the next record without leasing it. |
| `Acknowledge(sequence)` | Removes every record leased at or below the sequence. It's cumulative. |
| `Release(sequence)` | Rewinds: every record leased above the sequence and not acknowledged is handed out again, oldest first, with the same sequence. |
| `TryComplete` | Completes the writer. The stream and the lease wait end once every record has been handed out, and throw the completion error if there is one. |
| `Count`, `DroppedCount` | What the store holds, and what it didn't keep. |

## Write to a store

`ZabbixStore<T>` is a `ChannelWriter<T>` for its producers. Use `WriteAsync` when you must know the record is safe.

| | `TryWrite(item)` | `WriteAsync(item)` |
| --- | --- | --- |
| Memory store | `true` once the record is taken: kept, or shed by a drop mode, as a bounded channel's drop modes are | Returns when the record is kept or dropped by the policy |
| Durable store | `true` once the policy accepted the record, or shed it as above: **accepted, not committed** | Returns when the record is **committed** or dropped by the policy, and throws the backend's fault |
| Full under `Wait` | `false` | Waits for room |
| Refused by `Admit` or `Discard` | `false`, counted | Returns, counted |
| After `TryComplete` | `false` | Throws `ChannelClosedException` |

- A durable store commits on a loop of its own, never on the caller's thread. What's written while a commit is under way goes in the
  next one, as one transaction.
- A record `TryWrite` accepted whose commit then fails is dropped, logged (event 2000), and counted `faulted`.
- A proxy's trapper waits for the commit, so it answers `processed` only for committed values. A relay's trapper answers once a value
  is in its intake buffer. See [Read what a trapper answers](12-listeners.md#read-what-a-trapper-answers).

## Set a policy

```csharp

var policy = new ZabbixStorePolicy<ZabbixValue> { MaxItems = 1_000_000, MaxAge = TimeSpan.FromHours(24) };
var store = new ZabbixMemoryStore<ZabbixValue>(policy);
```

You state the policy once, in the store's constructor. It's an immutable record, so write a variant with `with`, for instance in a
`UseStore` factory: `policy with { MaxAge = TimeSpan.FromHours(24) }`.

| Member | Default | Meaning |
| --- | --- | --- |
| `MaxItems` | 100,000 (`DefaultMaxItems`) | The cap, counted in records, or `null` for none. It's about 28 hours of one value a second. |
| `FullMode` | `DropOldest` | What a full store does. |
| `Admit` | None | A record it answers `false` for is refused at the door. |
| `Discard` | None | A record it answers `true` for is refused at the door and dropped on the way out, to shed stale records. |
| `MaxAge` | None | A record held longer is dropped on the way out, as Zabbix's `ProxyOfflineBuffer` does. |
| `MemoryBufferSize` | None; 16 MiB in a hybrid store | How many bytes the records waiting in memory may take, by estimate, as Zabbix's `ProxyMemoryBufferSize`. The memory store then does what `FullMode` says, and refuses `DropNewest`. A durable store on its own doesn't read it. |
| `MemoryBufferAge` | None | How long a record may wait in a hybrid store's memory before the store spills, as Zabbix's `ProxyMemoryBufferAge`. |
| `SizeOf` | An estimate for a `ZabbixValue` | How many bytes a record takes. A store of your own record type needs one to have a `MemoryBufferSize`. |

`FullMode` takes the channel's own `BoundedChannelFullMode`:

| Mode | What a full store does |
| --- | --- |
| `DropOldest` | Sheds the oldest held record to admit the incoming one. A durable store sheds the oldest record not yet leased, or the incoming one when every held record is leased. |
| `DropWrite` | Refuses the incoming record. A writer that only writes (a source, `zabbix_sender` through a trapper) loses it. An agent keeps what it sent until it is answered `success`, so a trapper answers `agent data` this mode turned away `failed`, and the agent sends it again when there may be room: the mode never sheds an agent's values, and the drop it counts each time is a write turned away ([Listeners](12-listeners.md)). `DropOldest` is the mode that sheds them. |
| `DropNewest` | Evicts the newest held record. A durable store refuses this mode at construction. |
| `Wait` | Drops nothing, and makes `WriteAsync` wait for room. The agents refuse it, because their sources run on a schedule and a slow server must not delay a check. |

Every record a store doesn't keep is counted on the `zabbix.store.dropped` metric (meter `Community.Zabbix.Store`), tagged with
the store's name and the reason: `refused`, `discarded`, `expired`, `drop_oldest`, `drop_newest`, `drop_write`, or `faulted`
(the `ZabbixStoreDropReason` values, in snake case). It's logged as event 2100 at the 1st, 10th, 100th, and later powers of ten
of each reason.

## Use the memory store

```csharp

var store = new ZabbixMemoryStore<ZabbixValue>(new ZabbixStorePolicy<ZabbixValue> { Name = "edge-01" });
```

`new ZabbixMemoryStore<T>(policy)` is a channel with the policy as its options. Nothing survives the process: `Acknowledge` only
counts, and what the store holds goes with its disposal. Its cap counts records not yet leased, so a leased batch that isn't yet
acknowledged is held on top of `MaxItems`. A durable store counts it.

Every store takes `(policy, loggers, time, meters)`, as the agents do: the policy, and with it the store's `Name` (the tag on its
telemetry, and a durable store's table or file); an `ILoggerFactory`; the clock a record's age runs on; and the host's
`IMeterFactory`. Each may be `null`: a store with none is named `default`, logs nothing, runs on the system clock, and counts on a
meter of its own.

## Rely on a durable store

`ZabbixPersistentStore<T>` is the base of every durable store. The lease cursor lives in memory, and a record stays in the backend
until it's acknowledged, so:

- **A batch in flight when the process stops is sent again.** The next process leases every record still in the backend, oldest
  first, with the sequence it was stored with. Sequences only grow and are never reused.
- **Delivery is at least once.** An acknowledgement leaves `Count` at once and the backend on the loop's next turn, so a record
  acknowledged just before a crash is leased again by the next process. A proxy's upload carries each record's sequence as its id, and
  the server drops the repeat. A sender's values carry no id.
- **The first lease waits for the backend.** After a restart, nothing can be leased until the store has opened its backend and loaded
  ahead of the cursor (`ReadAhead`, 1,000 records at a time). `WaitToLeaseAsync` waits for it. Until then, `Count` counts only this
  process's writes.
- **Disposal keeps what's leased.** `DisposeAsync` commits what was written, removes what was acknowledged, and releases the backend. A
  leased record that wasn't acknowledged stays for the next process.

For a backend of your own, subclass `ZabbixPersistentStore<T>` and supply `OpenAsync`, `AppendAsync`, `LoadAfterAsync`, and
`RemoveAsync`. A backend that holds a connection or a file overrides `DisposeAsyncCore`, calls the base first, which commits what
was written through the backend, and then releases it. `AppendAsync` must commit all or nothing, and every
sequence it returns must exceed every sequence the backend ever gave. A batch can hold one record instance twice, when it was
written twice: each is a row of its own.

## Use the file store

`ZabbixFileStore` keeps `ZabbixValue` records in files it appends to, with no database and no package beyond
`Community.Zabbix.Agent`:

```csharp
await using var files = new ZabbixFileStore("/var/lib/edge-01", new ZabbixStorePolicy<ZabbixValue> { Name = "edge-01" });
Console.WriteLine(files.Location);
```

- `Location` is a directory of the store's own under the one you name, after the store's name, so several stores can share a parent.
  Outside Windows, only the user the process runs as can read it.
- A commit is one append and one flush to the disk, however many values were written meanwhile. A file is deleted once every
  value in it has been acknowledged.
- **A crash leaves whole commits.** Every commit carries a checksum. A commit the process didn't live to finish is cut off at the next
  start, and a damaged one is passed over. Both are logged (event 2001), and the values around them are kept.
- **A directory belongs to one store.** A second store or process on it fails with `IOException`: an agent or a proxy at its
  start, which a directory that can't be written ends too, and a store you made yourself at its first use.
- Give it a local disk. The lock and the flush are only as good as the file system's.

## Use the EF Core store

Use an untrimmed application with a JIT runtime. The store builds its model at runtime using reflection.
Its constructors and the EF overloads of `UseEntityFrameworkStore` and `UseHybridStore` warn callers
when trimming or Native AOT analysis is enabled. For a trimmed or Native AOT application, use the file store.

```csharp
using Microsoft.EntityFrameworkCore;
using Community.Zabbix.Storage.EntityFrameworkCore;

await using var store = new ZabbixEntityFrameworkStore<ZabbixValue>(
    o => o.UseSqlite("Data Source=buffer.db"),
    new ZabbixStorePolicy<ZabbixValue> { Name = "edge-01" });
Console.WriteLine(store.Table);
```

The constructor takes EF Core's own options builder, so the provider is your choice.

- The columns are generated from the record, `T`.
- The table, `Table`, is `zbx_store_` followed by the store's name folded to lower-case letters, digits, and `_`, and a short hash of
  the name. It's created at first use, not in the constructor.
- Its key, `__seq`, is the database's identity column, so a sequence is never reused, even after the table empties.
- Every database call is asynchronous and made by the store's loop: one `SaveChangesAsync` per commit, with a row for each write,
  one record written twice included, and one `DELETE` per acknowledgement.
- **A table belongs to one store.** Two stores or two processes on one table lease the same rows, and one's acknowledgement removes
  rows the other still holds. Give each store its own name.
- **`Log` is one column of JSON.** A log value's details (`ZabbixValue.Log`) are kept together; most values leave it null.
- **An existing table must match the record.** A table left by another record type, or by an earlier shape of the same one, fails the
  first use with `InvalidOperationException`. So does a table that can't be created, such as for a user without the right to create it.
  A database that can't be reached fails with the provider's own exception.

## In an application with a host

```csharp
using Microsoft.EntityFrameworkCore;

builder.Services.AddZabbixPushAgent("edge-01")
    .AddServerActive("zabbix.example")
    .UseEntityFrameworkStore(db => db.UseNpgsql(builder.Configuration.GetConnectionString("buffer")));
```

What the database needs from the container, such as a data source or an interceptor, comes through the form that takes the
container first, as EF Core's `AddDbContext` does:
`.UseEntityFrameworkStore((provider, db) => db.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()))`.

The builder `AddZabbixPushAgent` returns has the verbs `CreateBuilder` has. See
[Agents](07-agents.md#in-an-application-with-a-host).

## Try it

**Exercise 9.1: Survive a restart.** Run a push agent with a SQLite store while it can't reach the server, and let it end.
Run it again with the server in reach, and check that the first run's values arrive too.

<details>
<summary>Hint</summary>

See [Keep an agent's values across restarts](#keep-an-agents-values-across-restarts). A port nothing listens on is an outage,
as the agent sees it.

</details>

<details>
<summary>Solution</summary>

Add the store and the SQLite provider to a console project that has `Community.Zabbix.Agent`:

```bash
dotnet add package Community.Zabbix.Agent.Storage.EntityFrameworkCore --prerelease
dotnet add package Microsoft.EntityFrameworkCore.Sqlite
```

The program takes the server and the number it counts from, sends a number every two seconds to `lab.tick`, the trapper item of
[exercise 7.2](07-agents.md#try-it), and ends after eleven seconds:

```csharp
using Community.Zabbix;
using Microsoft.EntityFrameworkCore;

ZabbixItemKey<long> tick = new("lab.tick");
long ticks = long.Parse(args[1]);

await using (ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive(args[0])
    .AddPoll(tick, TimeSpan.FromSeconds(2), () => Interlocked.Increment(ref ticks))
    .UseEntityFrameworkStore(db => db.UseSqlite("Data Source=agent.db"))
    .Build())
{
    await agent.StartAsync();
    await Task.Delay(TimeSpan.FromSeconds(11));
    Console.WriteLine($"{agent.Status.DeliveredCount} delivered, {agent.Status.Stored} stored, {agent.Status.Held} held");
}                                                          // disposing sends what it can, for DrainTimeout at most
```

Run it twice against the [lab server](../start/lab.md): first with a port nothing listens on, then with the trapper.

```bash
dotnet run -- localhost:10059 100
dotnet run -- localhost 200
```

```text
0 delivered, 6 stored, 3 held
11 delivered, 1 stored, 0 held
```

The first run delivers nothing and leaves its values in `agent.db`. The second run delivers them with its own: the item's
history, read as in [exercise 7.2](07-agents.md#try-it), holds 101 to 106 with the first run's clocks, then 201 to 206. Without
`UseEntityFrameworkStore`, the first run's values end with its process.

When you've finished, delete `agent.db`.

</details>

**Exercise 9.2: Stop with a value in flight.** Write three values to a hybrid store over a file store. Take two, acknowledge only the
first, and dispose the store. Before you run it, say which values a second store over the same directory holds. This
needs no server.

<details>
<summary>Hint</summary>

See [Spill to disk with a hybrid store](#spill-to-disk-with-a-hybrid-store) and [Read from a store](#read-from-a-store).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix;

string directory = Path.Combine(Path.GetTempPath(), $"hybrid-{Guid.NewGuid():N}");

await using (var store = new ZabbixHybridStore<ZabbixValue>(new ZabbixFileStore(directory)))
{
    foreach (int number in new[] { 1, 2, 3 })
        await store.WriteAsync(new ZabbixValue("store-01", "lab.order", number, DateTimeOffset.UtcNow));

    ZabbixStoreEntry<ZabbixValue> first = await LeaseAsync(store);
    store.Acknowledge(first.Sequence);                                 // the server has it
    ZabbixStoreEntry<ZabbixValue> second = await LeaseAsync(store);    // sent, and never answered
    Console.WriteLine($"acknowledged {first.Record.Value}, in flight {second.Record.Value}");
}                                                                      // a clean stop: memory is saved to the files

await using (var reopened = new ZabbixHybridStore<ZabbixValue>(new ZabbixFileStore(directory)))
{
    for (int i = 0; i < 2; i++)
    {
        ZabbixStoreEntry<ZabbixValue> entry = await LeaseAsync(reopened);
        Console.WriteLine($"still held: {entry.Record.Value}");
        reopened.Acknowledge(entry.Sequence);
    }
}
Directory.Delete(directory, recursive: true);

static async Task<ZabbixStoreEntry<ZabbixValue>> LeaseAsync(ZabbixStore<ZabbixValue> store)
{
    while (true)
    {
        if (store.TryLease(out ZabbixStoreEntry<ZabbixValue> entry)) return entry;
        await store.WaitToLeaseAsync();
    }
}
```

```text
acknowledged 1, in flight 2
still held: 2
still held: 3
```

Taking a value doesn't remove it, only the acknowledgement does. So the value in flight is saved with the one that never left, and
the next process sends both, in order. The server may then get 2 twice, which is the safe side of not knowing. A killed process
saves nothing: whatever was only in memory is lost.

</details>

## Clean up

Chapters 5 to 9 work on one host, `web-01`, which [chapter 5 creates](05-wire-client.md#what-the-examples-need). One call
deletes it, with every item and discovery rule the chapters gave it and their history:

```csharp
await zabbix.Hosts.ByName("web-01").DeleteAsync();
```

## Check yourself

- You know what each store keeps through a crash, and what it loses.
- You can choose what a full store sheds.

**Scenario check 1:** A low-traffic active agent uses a hybrid store with the default 16 MiB memory buffer, and its container is killed unexpectedly after 4 hours. Why might recent values still be lost, and which option prevents it?

<details>
<summary>Answer</summary>

A quiet agent can take days to hit the 75% memory spill threshold, so values stay only in memory until spilled or cleanly stopped. Set `MemoryBufferAge` to cap how long values wait in memory, or use `ZabbixFileStore` directly if zero memory loss is required.

</details>

**Scenario check 2:** You are deploying a proxy on a machine with no database server and need high write throughput across restarts. Do you pick `ZabbixFileStore` or `ZabbixEntityFrameworkStore<T>`?

<details>
<summary>Answer</summary>

`ZabbixFileStore`. It writes CRC-32C checksummed segment files with no database dependency and measured roughly 30× the write throughput of EF Core over SQLite in ADR 0038. Use EF Core when you must store queued rows in an existing relational database.

</details>

## Next

[10. .NET applications](10-dotnet-applications.md): monitor every .NET process on a host with no code in them.

Related:

- [Agents](07-agents.md): the agents and the send loop that drain a store.
- [The wire client](05-wire-client.md): the client a store is drained into.
- [Proxies](11-proxies.md): a proxy's history store.
- [ADR 0038](../adr/0038-hybrid-store.md): why the file store is the SDK's own, with measurements.
- [Explore the Zabbix database](../guides/explore-the-database.md#look-inside-an-agents-store): see what waits in a store's file.
- [Known limitations](../reference/known-limitations.md): accepted versus committed, one table per store, and the memory store's cap.
- The [PushAgent sample](https://github.com/schroeder247/community-zabbix/blob/main/samples/PushAgent/README.md): with `--keep`, its values survive an outage and a restart.
