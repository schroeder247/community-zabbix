<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 4. The API at scale

**The .NET path** · Chapter 4 of 16 · Beginner · Before this: [3. Query with LINQ](03-linq-queries.md)

## Why it's included

A script that manages ten hosts can make one call per host. One that manages ten thousand can't: a single reply can exceed
the frontend's memory limit, one refused object can fail a whole call, and thousands of round trips take minutes. Zabbix
has answers to each of these, such as paging by id, JSON-RPC batches and configuration import, and this chapter shows the
SDK's typed form of each.

## What it can do

| Task | Where |
| --- | --- |
| Read results too large for one reply, page by page, as an `IAsyncEnumerable<T>` | [Read large results page by page](#read-large-results-page-by-page) |
| Split a create, update or delete of many objects into batches, in parallel, and isolate the objects the server refuses | [Split a call over many objects into batches](#split-a-call-over-many-objects-into-batches) |
| Send several independent calls in one HTTP request | [Send several calls in one request](#send-several-calls-in-one-request) |
| Store values with the timestamps you choose, through the API | [Store values with their own clocks](#store-values-with-their-own-clocks) |
| Export, redact, copy and import hosts and templates as configuration documents | [Export, copy and import configuration](#export-copy-and-import-configuration) |

The samples continue the program of [chapter 2](02-api-client.md#start-here): they use its `zabbix` client, and show only the
`using` lines they add. Those that write use `web-02` and its item `orders.pending`, which
[chapter 2 creates](02-api-client.md#create-and-update-objects), and [Clean up](#clean-up) deletes what chapters 2 to 4 leave
on the server.

```mermaid
flowchart TD
    start["What are you doing at scale?"]
    start -->|"Read more rows than fit in memory"| enum["await foreach over a query<br/>(5,000 rows per page)"]
    start -->|"Create, update, or delete many objects"| batch["WithBatchSize / ZabbixBatchOptions<br/>(splits list calls + optional parallelism)"]
    start -->|"Combine distinct API calls"| jrpc["CreateBatch<br/>(one HTTP POST, sequential on server)"]
    start -->|"Backfill timestamped values via HTTPS"| push["History.PushAsync<br/>(API token, port 443)"]
```

## Start here

`await foreach` over a query reads any number of objects and holds one page of them at a time. This goes through every item you may
read, and changes nothing:

```csharp
int count = 0;
await foreach (ZabbixItemId? id in zabbix.Items.Select(i => i.ItemId))
    count++;
Console.WriteLine($"{count} items");
```

`ToListAsync` would ask for them all in one reply. The sections below cover large reads first, then large writes, several calls in
one request, values with clocks of their own, and configuration documents.

## Read large results page by page

Items, triggers, events and the audit log can be too many for one reply. Read the query with `await foreach` instead of
`ToListAsync`: it reads 5,000 objects at a time and returns each record as it comes, as `Directory.EnumerateFiles` is the lazy
twin of `GetFiles`.

```csharp
await foreach (var item in zabbix.Items
    .Where(i => i.Monitored)
    .Select(i => new { i.ItemId, i.Name, i.LastValue }))
{
    Console.WriteLine($"{item.Name}: {item.LastValue}");
}
```

`AsAsyncEnumerable()` gives the same records as an `IAsyncEnumerable<T>`, over which .NET's own `System.Linq.AsyncEnumerable`
operators (`Where`, `Select`, `Take`) run on the client.

> [!NOTE]
> A query pages through the client's `EnumerateAsync`, which you can also call yourself: with nothing, for every object, or with
> [the API's own parameters](02-api-client.md#set-the-apis-own-parameters).

Most reads have no cursor, so they're paged by their ids:

- The first page is the `.get` itself, limited to 5,000. A read that fits is that one call.
- When the first page is full, the next call reads only the ids the query selects, with no selects: a few bytes an
  object. Then each page is the same `.get` with the next 5,000 of those ids, and comes back in the ids' order.
- `OrderBy` and `Take` apply to the ids, so they decide what is read and in what order. With no `OrderBy`, the order is by id.
- An object deleted between the two calls is skipped, and one created after the first call isn't read.

Events, problems, alerts and the audit log have a cursor of their own, so they page on it instead:

```csharp
DateTimeOffset since = DateTimeOffset.UtcNow.AddDays(-1);

await foreach (ZabbixAuditLogEntry record in zabbix.AuditLogs.Where(a => a.Clock >= since))
    Console.WriteLine($"{record.Clock} {record.UserName} {record.ResourceName}");

await foreach (ZabbixEvent e in zabbix.Events
    .Where(e => e.Severity.In(ZabbixSeverity.High, ZabbixSeverity.Disaster)))
{
    Console.WriteLine(e.Name);
}
```

- Events and problems continue from the event id after the last one read, in `eventid` order. Alerts and
  the audit log continue from the second after the last one read, in `clock` order. A second that a page ends inside is read
  again whole, so records that share it are neither lost nor read twice.
- On these four, paging sets the sort. A query with an `OrderBy` of its own is read whole, in one reply, and
  `EnumerateAsync` throws `ArgumentException` when its parameters set `Sort`.
- A lower bound on the cursor's field starts the read there: `EventId` for events and problems, `Clock` for alerts and the audit
  log. No page goes back before it. An upper bound is sent on every page and ends the read.
- `Take` caps the total, and the last page asks only for the rest.
- A page is read when the loop reaches it. Cancelling stops the next request.
- A `Select` that leaves out the cursor's field still asks the server for it.
- Trends have neither a sort nor ids of their own, so a query on them is read whole. Read them in time windows:
  `Where(t => t.Clock >= from && t.Clock < to)`.

## Split a call over many objects into batches

A call that takes a list (`CreateAsync(requests)`, `UpdateAsync(requests)`, `DeleteAsync(ids)` and the other calls that take
ids) sends the whole list in one call unless you set a batch size. For a complete bulk-provisioning walkthrough, see the
[ProvisionHosts](https://github.com/schroeder247/community-zabbix/blob/main/samples/ProvisionHosts/README.md) sample (and [MaintenanceWindow](https://github.com/schroeder247/community-zabbix/blob/main/samples/MaintenanceWindow/README.md)
for scheduling maintenance windows from code). Zabbix applies one call to every object or, when it
refuses one, to none. With `BatchSize`, the list goes in calls of at most that many objects, one after another, and
`BatchSize = 1` sends one object a call. The same three settings work in every style:

```csharp
using Community.Zabbix;

// the client's default, for every list call and query action: 100 objects a call, 4 calls at once
await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
    .WithEndpoint(endpoint)
    .WithToken(token)
    .WithBatchSize(100)
    .WithMaxDegreeOfParallelism(4)
    .WithBatchFailurePolicy(ZabbixBatchFailurePolicy.Bisect)
    .Build();

// one call: a lambda, or an options object
await zabbix.Hosts.DeleteAsync(hostIds, o => o.BatchSize = 1);
await zabbix.Hosts.CreateAsync(
    requests,
    new ZabbixBatchOptions { BatchSize = 50, FailurePolicy = ZabbixBatchFailurePolicy.Continue });
```

In configuration, the client's default is `Batch:BatchSize`, `Batch:MaxDegreeOfParallelism` and `Batch:FailurePolicy` (the
policy's name). A query's actions take `WithBatchSize`, `WithMaxDegreeOfParallelism`, `WithBatchFailurePolicy` and
`WithBatchOptions` ([Query with LINQ](03-linq-queries.md#act-on-what-a-query-selects)).

| Setting | Default | What it does |
| --- | --- | --- |
| `BatchSize` | unset: one call | The most objects one call sends |
| `MaxDegreeOfParallelism` | 1 | The most batches in flight at once, as in .NET's `ParallelOptions`; it needs a `BatchSize` |
| `FailurePolicy` | `Stop` | What happens after the server refuses a batch (below) |

To follow one list operation, create a `ZabbixBatchProgress` and pass it to
`new ZabbixBatchOptions(progress)` on that call. While the task runs, a UI or reporting loop can
read `progress.Succeeded`, `progress.Failed` and `progress.Unconfirmed`. Each counter counts
objects. A refused batch that is retried in smaller parts contributes only its final outcomes.
Concurrent calls can finish between reads, so use the returned result or exception for the final
accounting, including objects that were never sent. Verify unconfirmed writes on the server
before retrying them. Use a new counter object for each operation. See the
[retry and timeout rules](../specs/resilience-and-concurrency.md) for transport failures.

### When the server refuses a batch

A Zabbix call is one transaction, so a refused batch changed nothing, and the server rarely says which object it refused.
Only its input validator names one, by position (`Invalid parameter "/3/name": cannot be empty.`), and only the first it
found. A missing object or a permission refusal names none (`No permissions to referred object or it does not exist!`).
`FailurePolicy` decides what happens next:

| Policy | After a refused batch | Calls for k bad objects in a batch of n |
| --- | --- | --- |
| `Stop` (default) | The batch fails whole and no batch starts after it | none |
| `Continue` | The batch fails whole and the next batches run | none |
| `Bisect` | Halves of it go again, down to the objects the server refuses; the next batches run | about 2k·log2(n) |
| `RetryIndividually` | Each object goes again in a call of its own; the next batches run | n |

`Bisect` and `RetryIndividually` split a batch only when the server refused it for what it carried: an object it doesn't know
or you may not change, a validation or a database refusal. A refusal of the caller (the token, the role, a missing method)
would fail every part the same way, and a call the transport lost may have been carried out, so neither is ever sent again.
When the validator names a position, only that object fails, and the rest go again together. They split even without a
`BatchSize`: the whole list is then the one batch.

These are the shapes other SDKs use. `Stop` is EF Core's `SaveChanges` (one transaction, nothing applied on failure) and
Elasticsearch's `BulkAll`, which halts unless you set `ContinueAfterDroppedDocuments`. `Bisect` is AWS Lambda's
`BisectBatchOnFunctionError`, the established answer for a batch that fails whole without naming the bad record. Services that
answer each item (Elasticsearch's `_bulk`, Microsoft Graph's `$batch`, Azure's `BlobBatchClient`) don't need it, because the
server names the failure.

When anything fails, the call throws `ZabbixBatchException<T>` at the end, where `T` is what the list held (an id type or a
request type). `Succeeded`, `Failed` and `NotSent` list those objects, `Failures` pairs each failed object with the failure of
the call that carried it, `Answered` holds the ids the server answered, and `InnerExceptions` holds each failure once. It's
the shape .NET uses for work that fails in parts: `ZabbixBatchException<T>` is an `AggregateException`, as
`Parallel.ForEachAsync` and `Task.WhenAll` throw, and like Azure's `BlobBatchClient` it throws even when it ran every batch,
with the per-object results inside. One method keeps one return type and one failure shape whatever the options say. With
`MaxDegreeOfParallelism` above 1, a `Stop` stops new batches from starting and lets those already in flight finish, so every
object is in exactly one of the three lists. Batches in flight together reach the server in
no set order, so use parallel batches only where the objects don't depend on each other. The answers still come back in the
order of the list. A call that isn't split (no `BatchSize`, policy `Stop`) throws its failure as it is.

When you cancel a split call, it throws `ZabbixBatchCanceledException<T>`. It's an `OperationCanceledException` with your token,
so a `catch (OperationCanceledException)` still takes it, and it says how far the run got: `Succeeded` and `Answered` for the
batches the server answered, `Failed` for those it refused, `NotSent` for those that never started, and `Unconfirmed` for the
batches the cancellation cut. The server may have carried out an unconfirmed batch, so read those objects back before you send
them again.

### Choose the numbers

Leave them unset for most work: one call is one database transaction on the server (`CLocalApiClient` wraps each method
in `DBstart` and `DBend`), so a list either all lands or none of it does, which is usually what you want. Split a call
when it's too big for one request:

- **The frontend's PHP limits bound a call.** Zabbix's setup asks for at least 128 MB of `memory_limit`, 300 seconds of
  `max_execution_time` and 16 MB of `post_max_size` (`CFrontendSetup`), and a call that passes any of them fails whole. There's
  no count limit in the API itself, so the right size depends on how big each object is. Start around 100 to 500 objects a
  call for hosts, items or triggers, and go lower for objects that carry a lot (templates with many items, large maps).
  That range is a starting point to measure from. It isn't a number Zabbix defines.
- **Keep parallelism low.** Each create reserves its ids by locking the table's row in `ids` (`SELECT … FOR UPDATE` in
  `DB::reserveIds`) until the call commits, so parallel creates of the same kind of object wait for each other. Most of what
  parallelism buys is the time each call spends in PHP and on the network. 2 to 4 is a sensible ceiling. Deletes and updates
  of unrelated objects gain more than creates do, and higher values mostly add lock waits and load on the frontend.
- **Splitting gives up all-or-nothing.** Batches that were answered before a failure stay done. Use `Bisect` when you
  want every object the server takes to land, and check `ZabbixBatchException<T>.Failed` to report or fix the rest.

A batch size splits one call into several. It's not the JSON-RPC batch below, which joins several different calls into one
request.

## Send several calls in one request

A batch sends calls that don't depend on each other in one request, as one JSON-RPC batch. Make each call on the client the
lambda is given, then send the batch:

```csharp
using System.Net;

await using ZabbixBatch batch = zabbix.CreateBatch();
ZabbixBatchCall<IReadOnlyList<ZabbixHostGroup>> groups = batch.Add(z => z.HostGroups
    .Where(g => g.Name == "Linux servers")
    .ToListAsync());
ZabbixBatchCall<IReadOnlyList<ZabbixTemplate>> templates = batch.Add(z => z.Templates
    .Where(t => t.HostName == "Linux by Zabbix agent")
    .ToListAsync());
await batch.SendAsync();

ZabbixHostId hostId = await zabbix.Hosts.CreateAsync(
    "web-03",
    [groups.Value[0].GroupId!.Value],
    h =>
    {
        // the template's items need an agent interface
        h.Interfaces = [ZabbixInterface.Agent(IPAddress.Parse("10.0.0.3"))];
        h.Templates = [templates.Value[0].TemplateId!.Value];
    });
```

- `Add` runs the lambda at once. The call's arguments are checked then, as when it's sent alone, and its request is held.
  Nothing is sent before `SendAsync`. A call made on another client than the one the lambda is given, such as the `zabbix`
  outside it, is sent on its own at once, and nothing warns ([known limitations](../reference/known-limitations.md#behaviour)).
  A call that depends on the server's version waits for it: when the client hasn't read the version yet, `SendAsync` reads it
  first.
- After `SendAsync`, each call has the outcome it would have had alone. `Value` is its result, or throws what the call threw,
  such as the `ZabbixApiException` of its error object. `Exception` is that exception, or `null`. Read before the call has its
  outcome, both throw `InvalidOperationException`. A call with no result, such as `DeleteAsync(id)`, returns a `ZabbixBatchCall`, which
  has `Exception`.
- One call's error doesn't fail the others. Zabbix runs the calls one after another, each in its own transaction, so a batch
  saves round trips and isn't a transaction: a call that fails rolls back only itself, and the calls after it still run.
- Each answer is matched to its call by its id. The server may answer in any order: Zabbix 8.0 answers a call it refuses before
  running it, such as an unknown method, first.
- `SendAsync` throws only when the batch fails as a whole: an HTTP failure, a deadline, a reply that isn't the batch's, the
  server refusing the array, or a read of the server's version that failed, which the calls waited for, so the batch isn't
  sent. Every call fails with the same exception. An empty reply means the frontend stopped while it ran the calls, so those
  before the failure may have run.
- `batch.Calls` lists the calls in the order you added them, so one loop reads every outcome:
  `foreach (ZabbixBatchCall call in batch.Calls) if (call.Exception is { } e) …`.
- Every call works in a batch. A call that makes more than one request, such as `host.massupdate`, which the SDK emulates on 8.0,
  sends its first request in the batch and the others on their own. `apiinfo.version`, `user.login` and
  `user.checkAuthentication` are sent on their own, at once: they're sent without an `Authorization` header, and the batch
  carries one.
- A batch that holds a write is never sent again once it may have reached the server, as a write sent alone isn't. A batch of
  reads is retried as a read is. Zabbix runs the calls one after another, so the batch's deadline is the sum of its calls':
  a write's 100 seconds, the one `WithTimeout(method, timeout)` or a default gives a call's method, or the configured one
  for a read. The sum stops at five minutes, or at the longest deadline one of its calls has when that is longer: the
  frontend runs the batch as one request, and PHP's `max_execution_time` (300 seconds as Zabbix is installed) ends it as
  a whole. A handler in the pipeline reads a batch's methods, in order, from its `ZabbixHttp.BatchMethods` option.
- A batch is sent once: `Add` and `SendAsync` after it throw `InvalidOperationException`.
- Dispose a batch, as `await using` does. Until it's sent, it holds each call's request and a registration on the call's
  token, so a batch you drop unsent would keep them as long as a long-lived token, such as a worker's `stoppingToken`, lives.
  Disposed before it's sent, it sends nothing, and each call it holds ends with an `OperationCanceledException`; disposed
  after, it changes nothing. `DisposeAsync` returns once every call has its outcome.
- Each call has its own span, duration sample and log events, as when it's sent alone. Its duration is the whole batch's,
  and its span carries `zabbix.api.batch.size`, the number of calls the request carried.
- The whole batch runs in one PHP request, under the frontend's `memory_limit` and `max_execution_time`. Keep a batch to calls
  that each answer quickly.

## Store values with their own clocks

`history.push` stores values in trapper and HTTP agent items through the API, each at the time you give it. It takes the
`ZabbixValue` the sender and the agents use, so you write no JSON.

```csharp
ZabbixHistoryPushResult result = await zabbix.History.PushAsync(
[
    new ZabbixValue("web-02", "orders.pending", 42, DateTimeOffset.UtcNow.AddMinutes(-5)),
    new ZabbixValue("web-02", "orders.pending", 40, DateTimeOffset.UtcNow),
]);

foreach (ZabbixHistoryPushResultValue row in result.Values ?? [])
    if (row.Error is not null)
        Console.WriteLine(row.Error);

ZabbixItemKey<ulong> pending = new("orders.pending");
await zabbix.History.PushAsync("web-02", pending, 41UL);
```

The host and the trapper item must exist, and both must be enabled: these are the ones
[chapter 2 creates](02-api-client.md#create-and-update-objects). When every value is stored, the loop prints nothing. A value for
a host or an item the server doesn't know prints the server's refusal:

```text
No permissions to referred object or it does not exist.
```

- Each value goes as its host, key, text and clock. The API takes the text for every value type.
- A value the server refuses doesn't throw. Its row in `Values`, in the order you sent, has the `Error`, and the other values are
  stored. Until the server's configuration cache knows a new item, its values are refused this way.
- A typed key's form stamps the value with the client's `TimeProvider`.
- A value of an item that wasn't supported (`IsSupported` is `false`) throws `ArgumentException`: its text is a reason, not a value.
- For an item by its id, or a value as JSON, send a `ZabbixHistoryPushRequest`.

## Export, copy and import configuration

A configuration export in JSON is a `ZabbixConfigurationDocument`. Export hosts and templates as one document, merge
documents, redact the secrets in one, rename a host or a template in it, and import it, with the calls
`Export-ZbxConfiguration`, `Copy-ZbxHost`, `Copy-ZbxTemplate` and `Import-ZbxConfiguration` make.

```csharp
using Community.Zabbix.Requests; // names the export's options

ZabbixHost web02 = await zabbix.Hosts.GetByNameAsync("web-02");
ZabbixConfigurationDocument export = await zabbix.Configuration.ExportDocumentAsync(
    new ZabbixConfigurationExportOptionRequest { Hosts = [web02.HostId!.Value] });

Console.WriteLine($"{export.SecretCount} secrets");
// a copy to share, without the secrets
File.WriteAllText("export.json", export.Redact().ToString());

// the unredacted document
await zabbix.Configuration.ImportDocumentAsync(export.RenameHost("web-02", "web-05"));

ZabbixHost copy = await zabbix.Hosts.ByName("web-02").CopyAsync("web-06");

ZabbixTemplate linux = await zabbix.Templates.GetByNameAsync("Linux by Zabbix agent");
ZabbixTemplate template = await zabbix.Templates.CopyAsync(
    linux.TemplateId!.Value,
    "Linux by Zabbix agent copy",
    ZabbixTemplateClient.OverwriteCopyRules);
```

The export's options take ids: `Hosts`, `Templates`, `HostGroups` and the other kinds, each a list of that object's ids.

- `ExportDocumentAsync` exports hosts and templates 20 at a time and merges the answers, so a large export stays under
  the frontend's PHP memory limit. Pass a batch size to change it. One call's answer is kept as the server wrote it.
- `Redact` replaces the value of every password, passphrase, key, token and SNMP community with `"***REDACTED***"` and keeps the
  rest of the text. A value that is only a user macro (`{$SNMP_COMMUNITY}`) stays, since an import needs it. `SecretFields`
  names the fields, for a document in another format.
- `SecretCount` counts the secrets a document still holds in clear, and `RedactedSecretCount` the ones `Redact` replaced.
- `ImportDocumentAsync` refuses a redacted document with `ArgumentException`, because the import would write the
  placeholder over each real secret. Import the document as it was exported. To move a host without its secrets, import the
  redacted document with rules and `allowRedacted: true`,
  `ImportDocumentAsync(redacted, ZabbixHostResource.CopyRules, allowRedacted: true)`, and then set the real
  secrets on the new server: until you do, each secret there is the text `***REDACTED***`.
- `ImportDocumentAsync` creates what is missing and updates what exists, for every kind of object that 7.0 to 8.0
  import. It deletes nothing. Pass a `ZabbixConfigurationImportRuleRequest` for other rules.
- `CopyAsync` exports the host, renames it and its references, imports the copy and reads it back. A host that already
  has the new name keeps what it has, unless the rules you pass update it: `ZabbixHostResource.OverwriteCopyRules` does.
- `Templates.CopyAsync` copies a template by its id the same way, and gives the copy new UUIDs, since the import matches
  a template and its parts by UUID before name. `ZabbixTemplateClient.CopyRules` and `OverwriteCopyRules` are its rules.
- The SDK reads JSON only. To export or import YAML or XML, send a `ZabbixConfigurationExportRequest` or a
  `ZabbixConfigurationImportRequest` with its `Format`, and keep the text as it is.

## Try it

**Exercise 4.1: Copy a host.** Export a host, and import it under another name. The solution copies `web-02`, the host
chapter 2 creates: put the name of one of your hosts in its place.

<details>
<summary>Hint</summary>

See [Export, copy and import configuration](#export-copy-and-import-configuration).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHost source = await zabbix.Hosts.GetByNameAsync("web-02");
ZabbixConfigurationDocument export = await zabbix.Configuration.ExportDocumentAsync(
    new ZabbixConfigurationExportOptionRequest { Hosts = [source.HostId!.Value] });

await zabbix.Configuration.ImportDocumentAsync(export.RenameHost("web-02", "web-02-copy"));
ZabbixHost copy = await zabbix.Hosts.GetByNameAsync("web-02-copy");
Console.WriteLine($"copied to {copy.HostName} ({copy.HostId})");
```

`RenameHost` renames the host and its references inside the document, so the import creates a new host. The resource's
`CopyAsync("web-02-copy")` does the same three steps in one call. Delete the copy when you've seen it:
`await zabbix.Hosts.ByName("web-02-copy").DeleteAsync()`.

</details>

**Exercise 4.2: Create three groups in one request.** Then make one of the three fail, and read which one did.

<details>
<summary>Hint</summary>

Each call in a batch reads its own result or error. See [Send several calls in one request](#send-several-calls-in-one-request).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

await using ZabbixBatch batch = zabbix.CreateBatch();
batch.Add(z => z.HostGroups.CreateAsync("Batch A"));
batch.Add(z => z.HostGroups.CreateAsync("Batch B"));
// exists on every server, so this one fails
batch.Add(z => z.HostGroups.CreateAsync("Zabbix servers"));
await batch.SendAsync();

foreach (ZabbixBatchCall call in batch.Calls)
    Console.WriteLine(call.Exception is { } failure ? $"failed: {failure.Message}" : "created");
```

The three creates go in one request, and the program prints `created` twice and one `failed:` line with the server's message.
Each call has its own outcome, and the failed one doesn't undo the others: a batch saves round trips, but it isn't a
transaction. Delete the two groups afterwards, with
`await zabbix.HostGroups.Where(g => g.Name.In("Batch A", "Batch B")).DeleteAsync()`.

</details>

**Exercise 4.3: Backfill an hour.** Write sixty values to a trapper item, one for each minute of the last hour, and read them
back as history. The solution creates a host, `backfill-01`, and its item for this.

<details>
<summary>Hint</summary>

The API's `history.push` stores values with the clocks you give them. See
[Store values with their own clocks](#store-values-with-their-own-clocks).

</details>

<details>
<summary>Solution</summary>

```csharp
using System.Net;
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixItemKey<ulong> requests = new("app.requests");
// on every new server
ZabbixHostGroup group = await zabbix.HostGroups.GetByNameAsync("Linux servers");
ZabbixHostId host = await zabbix.Hosts.CreateAsync("backfill-01", [group.GroupId!.Value]);
await zabbix.Items.CreateAsync(host, requests, ZabbixItemType.Trapper, item =>
    // a lab only: anyone may send
    item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")]);

DateTimeOffset now = DateTimeOffset.UtcNow;
List<ZabbixValue> values =
[
    .. Enumerable.Range(1, 60).Select(minute =>
        new ZabbixValue("backfill-01", "app.requests", 100 + minute, now.AddMinutes(minute - 60)))
];

int refused = values.Count;
for (int attempt = 0; attempt < 12 && refused > 0; attempt++)
{
    await Task.Delay(TimeSpan.FromSeconds(5)); // the server learns of the item
    ZabbixHistoryPushResult result = await zabbix.History.PushAsync(values);
    refused = (result.Values ?? []).Count(row => row.Error is not null);
}
Console.WriteLine($"stored {values.Count - refused}, refused {refused}");

await Task.Delay(TimeSpan.FromSeconds(5)); // and writes the history
await foreach (ZabbixSample<ulong> sample in zabbix.Hosts.ByName("backfill-01")
    .EnumerateHistoryAsync(requests, TimeSpan.FromHours(2)))
{
    Console.WriteLine($"{sample.Clock:u} {sample.Value}");
}
```

`history.push` stores each value at the clock you give it. A refused value doesn't throw: its row in `Values` holds the error, and
the others are stored. The server refuses values for an item it doesn't know yet, all sixty alike, so the loop pushes again until
its next configuration refresh, for a minute at most. It writes history a moment after it takes it, so a read right after the
push can come back short. Delete the host when you've seen them: `await zabbix.Hosts.ByName("backfill-01").DeleteAsync()`.

</details>

## Clean up

Chapters 2 to 4 leave five hosts, a group and a template on the server. A query deletes the hosts by name, and nodes delete
the rest:

```csharp
IReadOnlyList<ZabbixHostId> deleted = await zabbix.Hosts
    .Where(h => h.HostName.In("web-02", "web-03", "web-04", "web-05", "web-06"))
    .DeleteAsync();
Console.WriteLine($"deleted {deleted.Count} hosts");

await zabbix.HostGroups.ByName("Web servers (lab)").DeleteAsync();
await zabbix.Templates.ByName("Linux by Zabbix agent copy").DeleteAsync();
```

A name the server doesn't have is not an error for the query, which deletes the hosts it finds. A node by a name that's
missing throws `ZabbixNotFoundException`. The exercises above create their own objects, and each solution says how to delete them.

## Check yourself

- You can say what happens to the other objects of a call when the server refuses one, and choose a `FailurePolicy` for it.
- You know when a JSON-RPC batch saves time, and why it isn't a transaction.
- You can move a host's configuration between servers, and say why an import refuses a redacted document unless you allow it.

**Scenario check 1:** A `ZabbixBatch` contains five `host.get` calls and one `host.create` call. If the HTTP request times out after leaving the client, does the SDK retry the batch?

<details>
<summary>Answer</summary>

No. Because at least one call inside the batch is a non-idempotent write (`host.create`), the SDK treats the whole batch as non-idempotent and never retries it once bytes may have reached the server.

</details>

**Scenario check 2:** You need to inspect 80,000 items to find the unsupported ones without buffering every item in memory at once. Which method do you pick?

<details>
<summary>Answer</summary>

`EnumerateAsync`. It streams pages of 5,000 records as `IAsyncEnumerable<ZabbixItem>`, keeping memory bounded to one page instead of holding all 80,000 items in a list.

</details>

## Next

[5. The wire client](05-wire-client.md): send values and read agents over the Zabbix protocol.

Related: the [CopyHosts sample](https://github.com/schroeder247/community-zabbix/blob/main/samples/CopyHosts/README.md) reads, exports, copies and checks the hosts of a group.
