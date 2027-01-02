<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 3. Query with LINQ

**The .NET path** · Chapter 3 of 16 · Beginner · Before this: [2. The API client](02-api-client.md)

## Why it's included

Zabbix's `get` methods select objects with a dozen kinds of parameter: `filter`, `search`, id lists, ranges, switches and tag
conditions, each with its own rules. Writing them by hand is error-prone, and a mistake usually doesn't fail: a get that
doesn't know a parameter ignores it and reads everything. A LINQ query states the same selection in C# with `Where`,
`OrderBy`, `Take` and `Select`. The SDK turns it into exactly one `get`. What Zabbix can't express is a compile error that
says what to write instead, or, for the few combinations the types can't rule out, an `ArgumentException` when building the query,
before anything is sent. Either way, a query never quietly reads more than you asked for.

## What it can do

| Task | Where |
| --- | --- |
| Select objects with typed conditions, and sort, limit and choose fields | [Write conditions](#write-conditions), [Sort, limit, and choose fields](#sort-limit-and-choose-fields) |
| Learn what a query sends, from the query and its request side by side | [Compare a query with its request](#compare-a-query-with-its-request) |
| Read the results as a list, a count, one record or a stream | [Read the results](#read-the-results) |
| Delete, update, or add to everything a query selects, in batches | [Act on what a query selects](#act-on-what-a-query-selects) |
| See exactly what a query sends, and what LINQ operators map to | [How a query becomes one request](#how-a-query-becomes-one-request) |
| Find objects by name, read related objects, and handle what differs between Zabbix versions | [Find one object by a name or id](#find-one-object-by-a-name-or-id) and the sections after it |

## Start here

Every `get` in the API can be written as a query with LINQ's method names: `Where`, `OrderBy`, `Take`, `Select`, and
`ToListAsync`. The query becomes the get's own parameters, one request, and the compiler refuses what Zabbix can't send
([a few combinations](#what-throws-when-where-runs) are refused when `Where` runs instead).
The typed query builds get parameters directly. It uses expression trees for field selection and projection.
For example, `Include(h => h.HostName)` compiles but fails locally because the name is a scalar field.
Unsupported expressions never silently fall back to fetching every row ([ADR 0032](../adr/0032-typed-linq-query.md)). [How a query becomes one request](#how-a-query-becomes-one-request)
maps each LINQ operator onto the SDK.

```csharp
using Community.Zabbix;

string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!;
await using var zabbix = new ZabbixClient("https://zabbix.example/", token);

var problems = await zabbix.Problems
    .Where(p => p.Severity.In(ZabbixSeverity.High, ZabbixSeverity.Disaster) && !p.Acknowledged)
    .Where(p => p.Clock >= DateTimeOffset.UtcNow.AddHours(-1))
    .Where(p => p.Tags["env"] == "prod")
    .OrderByDescending(p => p.EventId)
    .Take(50)
    .ToListAsync();
```

That sends one `problem.get` with `filter`, `acknowledged`, `time_from`, `tags`, `evaltype`, `sortfield`, `sortorder` and
`limit`. Nothing is sent until a method that ends in `Async` runs.

The samples after this one continue it: they use its `zabbix`, and names such as `since` and `lastSeenEventId` stand for values
of your own. The reads run on any server. The samples that change objects, under
[Act on what a query selects](#act-on-what-a-query-selects), use the hosts that
[chapter 2](02-api-client.md#create-and-update-objects) creates.

## Compare a query with its request

Each query is beside the request it sends. Read one this way when you know Zabbix's API and want the C#, or the reverse.

A filter, a search, a sort, a limit and the fields to read:

<div class="czb-compare">

**C#**

```csharp
var hosts = await zabbix.Hosts
    .Where(h => h.Status == ZabbixHostStatus.Enabled
        && h.VisibleName.StartsWith("web"))
    .OrderBy(h => h.HostName)
    .Take(10)
    .Select(h => new { h.HostId, h.HostName })
    .ToListAsync();
```

**Request**

```json
{
  "method": "host.get",
  "params": {
    "filter": { "status": 0 },
    "search": { "name": "web" },
    "startSearch": true,
    "output": ["hostid", "host"],
    "sortfield": ["host"],
    "sortorder": ["ASC"],
    "limit": 10
  }
}
```

</div>

Tags and a switch:

<div class="czb-compare">

**C#**

```csharp
var open = await zabbix.Problems
    .Where(p => p.Tags["team"] == "web"
        && !p.Acknowledged)
    .Where(p => p.Severity.In(
        ZabbixSeverity.High,
        ZabbixSeverity.Disaster))
    .ToListAsync();
```

**Request**

```json
{
  "method": "problem.get",
  "params": {
    "tags": [{ "tag": "team", "operator": 1, "value": "web" }],
    "evaltype": 0,
    "acknowledged": false,
    "filter": { "severity": [4, 5] }
  }
}
```

</div>

A change to everything a query selects reads the ids, then sends one update:

<div class="czb-compare">

**C#**

```csharp
await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("tmp-"))
    .UpdateAsync(h =>
        h.Status = ZabbixHostStatus.Disabled);
```

**Requests**

```json
{
  "method": "host.get",
  "params": {
    "search": { "name": "tmp-" },
    "startSearch": true,
    "output": ["hostid"]
  }
}
```

```json
{
  "method": "host.update",
  "params": [
    { "hostid": "10101", "status": 1 },
    { "hostid": "10102", "status": 1 }
  ]
}
```

</div>

The client adds the rest of the JSON-RPC message, and the token as a header. [How a query becomes one request](#how-a-query-becomes-one-request)
has every operator. To see the requests your own program sends, [test it with a fake API](16-testing.md#answer-the-api-client-from-a-fake-api), which records them.

## Start a query

Each client with a `get` has the query's starts as extension methods: `Where`, `OrderBy`, `OrderByDescending`, `Take`,
`Select`, and `AsQuery` for a query with no condition yet. A query is immutable: each call returns a new one, so a query
can be kept and built on.

```csharp
var linux = zabbix.Hosts.Where(h => h.GroupId.In(2UL));
var webLinux = linux.Where(h => h.VisibleName.Contains("web")); // linux is unchanged
```

## Write conditions

A `Where` lambda gets a view of what the get can select by. Each member's type says what it can do, so IntelliSense offers
only what Zabbix accepts.

| Member kind | Example | Sent as |
| --- | --- | --- |
| A field the get filters | `h.Status == ZabbixHostStatus.Enabled`, `h.HostName.In("web-01", "web-02")` | `filter` |
| A field the get also searches | `h.VisibleName.Contains("web")`, `.StartsWith("web")`, `.Like("web-*-prod")` | `search`, with `startSearch` or `searchWildcardsEnabled` |
| A field the get only searches | `h.Description.Contains("rack 4")` | `search` |
| The object's own id | `h.HostId == hostId`, `t.TemplateId.In(10001UL, 10002UL)` | `hostids`, `templateids`, … (`filter` when `\|\|` joins it to another field) |
| An event's id | `e.EventId == id`, `e.EventId.In(5UL, 9UL)`, `e.EventId > lastSeen` | `eventids`, or `eventid_from` and `eventid_till` |
| A range | `p.Clock >= since && p.Clock < until`, `s.Duration >= TimeSpan.FromMilliseconds(250)`, `.Between(a, b)` | `time_from`, `time_till`, `min_duration`, … |
| An id list | `h.GroupId.In(2UL, 4UL)`, `i.HostId == 10084UL`, `i.HostId == hostId` | `groupids`, `hostids`, … |
| A switch | `p.Acknowledged`, `!p.Suppressed` | `acknowledged: true` or `false` |
| A flag | `h.WithTriggers`, `p.Recent` | `with_triggers: true` (a flag has no `!`) |
| A value | `e.Action == ZabbixEventActions.Close` | the parameter itself |
| Tags | `h.Tags["env"] == "prod"`, `!=`, `.Contains`, `.DoesNotContain`, `.Exists()`, `.DoesNotExist()` | `tags` and `evaltype` |
| APM attributes | `t.ResourceAttributes["service.name"] == "checkout"`, `t.SpanAttributes["http.route"].Exists()` | `resource_attributes` and `resource_attributes_evaltype`, and their kin |

An id list takes the id type of its object ([Ids](02-api-client.md#ids)): a number converts to it, and an id an earlier call
returned, such as a `ZabbixHostId`, goes in as it is. A host's id doesn't compile where a group's belongs.

Combine conditions with `&&`, `||` and `!`, within the shapes one get can send:

- `&&` joins conditions on different parts, and on different fields of one part. Two conditions on the same filter field
  intersect: `In("a", "b") && In("b", "c")` sends `b`. A query that can't match anything, such as
  `HostId == 1UL && HostId == 2UL`, sends no request and returns nothing.
- `||` joins two filters, two searches, or two tag conditions. Zabbix reads one `searchByAny` flag for both `filter` and
  `search`, so `HostName == "a" || Description.Contains("b")` doesn't compile.
- `!` negates a search (`excludeSearch`) or a switch. A filter has no "not": list the values you want with `In`. A tag
  condition has its own negatives: `!=`, `DoesNotContain` and `DoesNotExist()`.
- Search is case-insensitive, as Zabbix's is.

The lambda is .NET code that runs once, before the request, so it can call a helper of your own for a value or a whole
condition: `h.HostName.In(WebServers())`, where `WebServers` returns an `IEnumerable<string>`. The helper can't look at a record,
because none has been read yet. A projection can call one on each record: `Select(h => Labels.For(h.HostName))` reads only
the name and runs `Labels.For`, a static method, in .NET.

### What throws when `Where` runs

A few combinations have the right types, so they compile, but one get can't send them. `Where` checks its condition as it is
called and throws `ArgumentException`, whose message names the combination, before any request:

| You write | Why it can't be sent |
| --- | --- |
| `(h.HostName == "a" \|\| h.Status == ZabbixHostStatus.Enabled) && h.ProxyId == 3UL` | A get joins its filter fields with one AND or one OR (`searchByAny`), not both. The same holds for its searches. |
| `h.VisibleName.Contains("x") && !h.Description.Contains("y")` | `excludeSearch` negates every search of a get, or none. |
| `h.Tags["env"] == "prod" \|\| h.Tags["env"] != "test"` | `\|\|` joins only what a tag has or matches: `==`, `Contains` and `Exists()`. |
| `h.Tags["env"] != "test" && h.Tags["env"].DoesNotExist()` | Two conditions on one tag are ORed by Zabbix, so `&&` joins different tags, or one tag's `!=` and `DoesNotContain`. |
| `h.HostName == ""` | Zabbix 7.0 skips an empty text in a filter and would match every record. |

To see what a query sends without sending it, call [`ToParameters`](#reach-a-parameter-the-query-doesnt-model).

### Ranges and their bounds

The services compare their range parameters differently: `alert.get` excludes both bounds, `event.get` and `problem.get`
include them, and the APM services include the start and exclude the end. The query knows each, and converts what you
write into the whole seconds or ids the service compares, so `>=`, `>`, `<` and `<=` mean what they say. A time with a
fraction of a second is rounded inward.

```csharp
var lastHour = zabbix.Alerts.Where(a => a.Clock >= DateTimeOffset.UtcNow.AddHours(-1));
var newer = zabbix.Events.Where(e => e.EventId > lastSeenEventId);
// min_severity: a lower bound only
var severe = zabbix.Triggers.Where(t => t.MinSeverity >= ZabbixSeverity.High);
```

## Sort, limit, and choose fields

`OrderBy` and `OrderByDescending` take one of the fields the get sorts by (`sortfield`); `ThenBy` and `ThenByDescending`
add more. `Take(n)` sets `limit`. `Select` sets `output` to the fields the projection reads, and runs the projection on
each record. A property that a `select` option fills, such as a host's `HostGroups`, sets that option to `extend`.
`Include` asks for one with the whole record.

```csharp
var names = await zabbix.Hosts
    .Where(h => h.Status == ZabbixHostStatus.Enabled)
    .OrderBy(h => h.HostName)
    .Take(100)
    .Select(h => new HostRow(h.HostId, h.HostName))
    .ToListAsync();

var withGroups = await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("web"))
    .Include(h => h.HostGroups) // selectHostGroups: extend
    .ToListAsync();

// Put the type after all top-level statements or in its own file.
internal sealed record HostRow(ZabbixHostId? HostId, string? HostName);
```

For trimmed and Native AOT applications, use the named record constructor shown here. An anonymous
projection such as `new { h.HostId, h.HostName }` can produce IL2026 when the compiler builds the
expression tree. The native smoke test publishes and runs the named projection on both target frameworks.

The APM gets take an offset on Zabbix 8.0, so `Skip(n)` sets `offset` there. Every other get has none, and `Skip` doesn't
compile.

## Read the results

| Method | Sends | Returns |
| --- | --- | --- |
| `ToListAsync` | the get | every record, as `IReadOnlyList<T>` |
| `FirstOrDefaultAsync`, `FirstAsync` | the get with `limit: 1` | one record |
| `SingleOrDefaultAsync`, `SingleAsync` | the get with `limit: 2` | one record, or an exception when there are two |
| `CountAsync` | the get with `countOutput` | the count as an `int`, at most what `Take` allows; `LongCountAsync` gives a `long` |
| `AnyAsync` | the get with `limit: 1` | whether a record matches |
| `ToDictionaryAsync`, `ToHashSetAsync` | the get | every record, as `IReadOnlyDictionary<TKey, T>` or `IReadOnlySet<T>` |
| `AsAsyncEnumerable`, `await foreach` | the get, page by page | the records, one at a time, as each page arrives |

`FirstAsync`, `FirstOrDefaultAsync`, `SingleAsync`, `SingleOrDefaultAsync`, `CountAsync` and `AnyAsync` also take a
condition, as EF Core's do: `zabbix.Hosts.AsQuery().FirstOrDefaultAsync(h => h.HostName == "web-01")` sends what
`Where(h => h.HostName == "web-01").FirstOrDefaultAsync()` sends. `In(...)` takes the values, an array or a sequence.

- `Take(10).CountAsync()` is at most 10, as the count of the list the query reads is. Zabbix counts every match whatever `limit`
  the call carries, so the count is held to the limit in .NET.
- A query after `Select` has the same methods, without the condition: `Select(h => h.HostName).FirstAsync()`. Its `FirstAsync` and
  `SingleAsync` throw when no record matches, so they tell that from a record whose shape is `null`.
`ToDictionaryAsync` and `ToHashSetAsync` read every record, as `ToListAsync` does, and build the collection in .NET. The key
selector runs on each record, so a key two records share throws `ArgumentException`, as `Enumerable.ToDictionary` does. A
second selector picks the value to keep:

```csharp
IReadOnlyDictionary<string, ZabbixHost> byName = await zabbix.Hosts
    .Where(h => h.Status == ZabbixHostStatus.Enabled)
    .ToDictionaryAsync(h => h.HostName!);

IReadOnlyDictionary<string, ZabbixHostId> idByName = await zabbix.Hosts.AsQuery()
    .ToDictionaryAsync(h => h.HostName!, h => h.HostId!.Value);

IReadOnlySet<string> names = await zabbix.Hosts.AsQuery()
    .Select(h => h.HostName!) // reads only the name
    .ToHashSetAsync();
```

`await foreach` reads through the client's `EnumerateAsync` ([ADR 0033](../adr/0033-enumerate-by-ids.md)). A result of
5,000 or fewer is one get, as `ToListAsync` sends. A larger one comes 5,000 at a time in the query's order, so memory
holds a page, and leaving the loop early sends nothing more. On events, problems, alerts and the audit log the pages
follow the API's own cursor, which sets the sort, so a query there that orders with `OrderBy` reads one get instead.

```csharp
await foreach (var item in zabbix.Items
    .Where(i => i.Status == ZabbixItemStatus.Active)
    .Select(i => new { i.ItemId, i.Name, i.LastValue }))
{
    // the next 5,000 are read when the loop reaches them
}
```

## Act on what a query selects

A query can feed the calls that take a list of ids: it reads the ids of the records it selects, then sends them in one call.
An action on a query with no `Where` throws before anything is sent, so it can't reach every record by accident.

> [!CAUTION]
> An action changes every object its query selects, on the server you're connected to. To see what a query would reach, end
> it with `CountAsync()` or `ToListAsync()` first. The samples select the hosts chapter 2 created and hosts named `tmp-`: on a
> server that has hosts of its own with those names, change the conditions.

```csharp
IReadOnlyList<ZabbixHostId> deleted = await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("tmp-") && h.Status == ZabbixHostStatus.Disabled)
    .DeleteAsync();

// chapter 2's host
ZabbixHostId web02 = (await zabbix.Hosts.GetByNameAsync("web-02")).HostId!.Value;
await zabbix.Items
    .Where(i => i.HostId == web02 && i.Key.StartsWith("orders."))
    // one item.update: [{itemid, status}, ...]
    .UpdateAsync(i => i.Status = ZabbixItemStatus.Disabled);

ZabbixHostGroupId servers =
    (await zabbix.HostGroups.GetByNameAsync("Linux servers")).GroupId!.Value;
await zabbix.Hosts
    .Where(h => h.HostName.StartsWith("web-"))
    // one host.massadd: hosts [{hostid}, ...], groups [{groupid}]
    .MassAddAsync(r => r.Groups = [servers]);

await zabbix.Problems
    .Where(p => p.Tags["team"] == "web" && !p.Acknowledged)
    .AcknowledgeAsync("on it");

IReadOnlyDictionary<ulong, long> perTrigger = await zabbix.Events
    .Where(e => e.Severity == ZabbixSeverity.High)
    .CountByObjectAsync(); // countOutput with groupBy: ["objectid"]
```

| Method | On | Sends |
| --- | --- | --- |
| `DeleteAsync` | every get whose object can be deleted | the get, then `*.delete` |
| `UpdateAsync(set)` | every get whose object can be updated | the get, then one `*.update` with the same change for each record |
| `MassAddAsync(configure)`, `MassRemoveAsync(configure)` | hosts, host groups, templates, template groups | the get, then one `*.massadd` or `*.massremove` naming every record |
| `UnblockAsync`, `ProvisionAsync`, `ResetTotpAsync` | users | the get, then `user.unblock`, `user.provision`, `user.resettotp` |
| `AcknowledgeAsync` | events and problems | the get, then `event.acknowledge` |
| `CountByObjectAsync` | events | one `event.get` with `countOutput` and `groupBy` |

The update above disables `orders.pending`, which [chapter 4](04-api-at-scale.md#store-values-with-their-own-clocks) writes
to. Turn it back on with the same query and `i.Status = ZabbixItemStatus.Active`.

### One record at a time, or in batches

An action sends one call for all the records it selects, unless the query or the client sets a batch size. `WithBatchSize(1)`
acts on one record a call, in the order the query reads them, and stops at the first failure:

```csharp
try
{
    await zabbix.Hosts
        .Where(h => h.VisibleName.StartsWith("tmp-"))
        .WithBatchSize(1)
        .DeleteAsync();
}
catch (ZabbixBatchException<ZabbixHostId> failure)
{
    // failure.Succeeded were deleted, failure.Failed was refused (failure.InnerException says why),
    // failure.NotSent remain
}

await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("tmp-"))
    .WithBatchOptions(o =>
    {
        o.BatchSize = 50;
        o.MaxDegreeOfParallelism = 4;
        o.FailurePolicy = ZabbixBatchFailurePolicy.Bisect;
    })
    .UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
```

Every action takes it: `DeleteAsync`, `UpdateAsync`, `MassAddAsync`, `MassRemoveAsync`, `AcknowledgeAsync` and the user
actions. The read before the action is never split. The settings are the same as on the client's list calls
([Split a call over many objects into batches](04-api-at-scale.md#split-a-call-over-many-objects-into-batches)).

A mass action's lambda sets what to add or remove; the query fills in its own records after the lambda runs. On a group query
the lambda names the members: `zabbix.HostGroups.Where(g => g.Name.StartsWith("Linux")).MassRemoveAsync(r => r.HostIds = [hostId])`
takes one host out of every matching group. A lambda that leaves a required list empty (a group's `hosts`) throws
`ArgumentException` before anything is sent.

## Gets with fewer parameters

Every get has a query, including those without `filter` or `search`, such as `trend.get`, `task.get` and `graphitem.get`. Their
`Where` view holds only what they take: `zabbix.Trends.Where(t => t.ItemId.In(23296UL) && t.Clock >= since)` sends `itemids` and
`time_from`. A sort or limit the get doesn't take throws when the query is read.

## What doesn't compile, and what to write instead

What a get can't send is a compile error (`CS0619`) whose message says what to write:

| You write | The compiler says |
| --- | --- |
| `h.Status != ZabbixHostStatus.Enabled` | Zabbix's filter has no 'not equal': list the values you want with `In(...)`. |
| `h.ProxyId > 5UL` | Zabbix's filter compares for equality only. |
| `h.Description == "x"` | Zabbix can search this field but not filter by it: use `Contains`, `StartsWith` or `Like`. |
| `h.HostName == "a" \|\| h.Description.Contains("b")` | `\|\|` joins two filters, two searches or two tag conditions, never two different parts. |
| `e.EventId != 5UL` | A range parameter can't exclude one value. |
| `.Skip(10)`, except on the APM gets | Zabbix's get has no offset: sort by an id and filter past the last one read, or use `Take`. |
| `.LastAsync()`, `.LastOrDefaultAsync()` | Zabbix's get has no 'last': sort the other way with `OrderByDescending` and use `FirstAsync`. |
| `.GroupBy(h => h.Status)` | Zabbix's get doesn't group: read with `AsAsyncEnumerable()` and group in .NET, or count with `CountAsync` per key. |
| `.Distinct()` | A Zabbix get answers each record once: for the distinct values of a field, `Select` it and use `AsAsyncEnumerable().Distinct()`. |

A member that isn't in the view, because the get can't select by it, is `CS1061`. For anything else, read the records and
use LINQ to Objects on them.

## Reach a parameter the query doesn't model

`Configure` sets the get's parameters record directly, after the query has set its own, for what the query doesn't model:
a `select*` option with fewer fields or a count, and the like. `ToParameters` returns the record the query would
send, for a test or a log, or `null` when no record can match.

```csharp
var hosts = await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("web"))
    .Configure(p => p.LimitSelects = 5)
    .ToListAsync();
```

> [!NOTE]
> A read can also be written in the API's own terms: `zabbix.Hosts.ListAsync(q => q.Search.VisibleName = "web")` sets the parameters
> by name, and sends what the query sends for the same conditions. It helps when you copy a request from Zabbix's documentation. See
> [Set the API's own parameters](02-api-client.md#set-the-apis-own-parameters).

## How a query becomes one request

A query is a description of one request, and its types decide what you can write. This section covers what happens between
`Where` and the request, and how each LINQ operator maps onto the SDK. For the normative translation and rejection rules,
see [LINQ query translation](../specs/linq-query-translation.md).

```mermaid
flowchart LR
    q["Where · OrderBy · Take<br/>Include · Select"] --> p["Single *.get parameters<br/>(filter, search, sortfield, limit, select*, output)"]
    p --> api["One JSON-RPC POST"]
    api --> r["Typed records / projection"]
```

### From a lambda to one request

```csharp
var problems = await zabbix.Problems
    .Where(p => p.Severity.In(ZabbixSeverity.High, ZabbixSeverity.Disaster) && !p.Acknowledged)
    .OrderByDescending(p => p.EventId)
    .Take(50)
    .ToListAsync();
```

1. **The lambda runs once, in .NET.** `p` isn't a problem record but the get's *view*: one member for each way
   `problem.get` can select. `Severity` is a filter field, `Acknowledged` a switch, `Clock` a range, `Tags` a tag
   filter. Each operator on a member returns a condition object, so the lambda builds data, not an expression tree.
2. **The type is the check.** A member has only the operators its parameter can send. The ones Zabbix can't send are
   `[Obsolete(error: true)]`, so writing one is a `CS0619` error whose message says what to write instead. A member the get
   doesn't have is `CS1061`.
3. **`Where`, `OrderBy` and `Take` collect.** Each returns a new immutable query. A second `Where` ANDs with the first.
   Nothing is sent yet.
4. **An `…Async` method lowers the conditions into the get's parameters.** Filters on the same field intersect, ranges
   tighten to their narrowest bounds, id lists intersect, and tags join under `evaltype`. Ranges become the whole seconds or
   ids that the service compares, with each service's own bounds. A combination that no record can match, such as two
   different ids, sends no request and returns nothing. `||` across two different parts (a filter and a search) can't be
   sent as one request, so it doesn't compile. The few shapes the types can't rule out are refused when `Where` runs
   ([What throws when `Where` runs](#what-throws-when-where-runs)).
5. **`Configure` runs last** on the parameters record, for what the query doesn't model. `ToParameters()` returns that
   record without sending it.
6. **One request.** The client sends the get and reads the records. A `Select` projection runs on each record in .NET,
   after `output` has asked for only the fields it reads.

Nothing is read twice or filtered in .NET behind your back. If the server can't do it, the query doesn't compile, or its
`Where` throws before a request is made, and you read the records and use LINQ to Objects on them yourself. This is the
difference from `IQueryable`, where an untranslatable operator is found only when the query is sent, or is quietly run on
the client ([ADR 0032](../adr/0032-typed-linq-query.md)).

### LINQ operators and what they become

| LINQ | On a query | Zabbix |
| --- | --- | --- |
| `Where` | `Where(p => …)`, typed per get | `filter`, `search`, ranges, id lists, switches, flags, `tags` |
| `x == a`, `Contains(x)` on a list | `field == a`, `field.In(a, b)` | a `filter` value or an id list |
| `string.Contains`, `StartsWith` | `field.Contains("web")`, `StartsWith`, `Like("web-*")` | `search`, `startSearch`, `searchWildcardsEnabled` |
| `>`, `>=`, `<`, `<=` | on a range member only | `time_from`, `eventid_till`, … (each service's own bounds) |
| `!` | on a search or a switch | `excludeSearch`, or the switch set to `false` |
| `OrderBy`, `ThenBy`, and their `Descending` forms | the get's sortable fields | `sortfield`, `sortorder` |
| `Take` | `Take(n)` | `limit` |
| `Skip` | APM gets on Zabbix 8.0 | `offset`; elsewhere `CS0619` |
| `Select` | `Select(h => new { … })` | `output`, plus a `select*` option for related objects |
| `Include` (EF Core's) | `Include(h => h.HostGroups)` | `selectHostGroups: extend` |
| `ToListAsync`, `await foreach` | the records | the get |
| `First`, `Single`, `Any` | `FirstAsync`, `SingleAsync`, `AnyAsync` | the get with `limit` 1 or 2 |
| `Count` | `CountAsync` | `countOutput`; `Take(n).Count()` is at most `n` |
| `GroupBy(…).Count()` | `CountByObjectAsync` on events | `countOutput` with `groupBy: ["objectid"]` |
| `ExecuteDelete` (EF Core's) | `DeleteAsync`, and the user actions | the get for the ids, then `*.delete` |
| `ExecuteUpdate` (EF Core's) | `UpdateAsync(set)` | the get for the ids, then one `*.update` with the same change for each |
| | `AcknowledgeAsync` on events and problems | the get for the ids, then `event.acknowledge` |
| | `MassAddAsync`, `MassRemoveAsync` on hosts, templates and their groups | the get for the ids, then one `*.massadd` or `*.massremove` |
| `Distinct`, `GroupBy`, `Last` | none | `CS0619`, whose message says what to write |
| `Sum`, `Min`, `Max`, `Join` | none: Zabbix computes none of them | A compile error, `CS0411`, or `CS1929` for `Sum`: .NET's own async LINQ can't take a query. Read with `AsAsyncEnumerable()` and use LINQ on it |

An action (`DeleteAsync` and the rest) on a query with no `Where` throws before anything is sent.

### Outside the API

The server's trapper port has one request that selects on the server's side: the queue. `wire.Queue` is the same kind of
query ([The wire client](05-wire-client.md#ask-a-server-for-its-status-and-queue)).

| LINQ | On `wire.Queue` | Zabbix |
| --- | --- | --- |
| `Where(q => q.Delay >= a && q.Delay < b)` then `Count` | `CountAsync`, `AnyAsync` | `zabbix.stats` with `type: queue`, `from`, `to` |
| `Take(n)` then `ToList` | `ToListAsync` | `queue.get` with `type: details`, `limit` |
| `GroupBy(…).Count()` | `CountByAsync(q => q.Proxy)`, `q => q.ItemType` | `queue.get` with `type: overview by proxy` or `overview` |

The server counts a delay range but doesn't list it, so `ToListAsync` after `Where` is a `CS0619` error.

## Find one object by a name or id

Use `Templates.GetByNameAsync("Linux by Zabbix agent")` for a required template and
`Templates.FindByNameAsync("Linux by Zabbix agent")` for an optional one. Both use the technical name.
For proxies and proxy groups, pass the name. For users, pass the username.

To work with the same resource more than once, use `Proxies.ByName("edge-01")`, `ProxyGroups.ByName("site-a")`
or `Users.ByName("Admin")`. Each returns the same type as `ById(id)`. Creating the resource sends no request.
Its `Name` holds the name and its `Id` is `null`. If the name is absent, `GetAsync` throws
`ZabbixNotFoundException`, `FindAsync` returns `null` and `ExistsAsync` returns `false`.

`event.get` defaults to trigger events. `Events.FindAsync(id)` and `Events.GetAsync(id)` query each source and
object type in turn until one matches. A trigger event needs one call, an internal one two to four, and a missing
event eight. `Events.FindAsync(id, source, objectType)` needs one. `Events.ById(id)` defers the search until a read.

## Fields and selects

- Most selects take fewer fields than their record has. A host's `SelectParentTemplates` takes a template's id, technical name,
  visible name, description, UUID and link type, and the server refuses any other. So a list with another field throws
  `ArgumentException` before anything is sent, naming the field and the ones the select takes. Where the list differs between
  versions, the server's version is read first. Each `Select*` member lists its fields in its documentation, and
  `ZabbixApiMethods.TryGetOutputFields(method, option, version, out fields)` returns them.
- A get's reply is always its records. The parameters leave out what would change its shape (`countOutput`, `groupCount`, `groupBy`,
  `preservekeys`, and a select's `count`): `CountAsync` counts.

## Conditions the versions read differently

Zabbix 7.0, 7.4 and 8.0 don't all read the same parameters the same way. The client sends what means the same on each.

- A filter field set to an empty list throws `ArgumentException` before anything is sent. Zabbix 7.0 reads it as no condition and
  returns everything; 7.4 and 8.0 match nothing. Leave the field unset, or don't call when there's nothing to look for. A `Limit`
  below 1 throws `ArgumentOutOfRangeException` for the same reason: 7.x reads it as no limit, and its stricter gets refuse it.
- Some switches, such as `MonitoredHosts`, `WithItems` and a trigger's `ExpandDescription`, are read by the server as there or
  not: it switches one on for any value but null, `false` too. They're sent only when `true`, so `false` means the same as
  unset, on every version. Their documentation says so.

## What the SDK doesn't name

- For a field the SDK doesn't name yet, use the wire name in the query's `Configure`: `.Configure(p => p.Filter["a_new_field"] = "x")`,
  and `p.Output = [new ZabbixField<ZabbixHost>("a_new_field")]`. A parameter the SDK doesn't name goes in `AdditionalFields`, which
  refuses the ones that would change the reply's shape.
- A field the server sends that a record doesn't model is kept in its `AdditionalFields` (`IZabbixAdditionalFields`).
- For a method the clients don't name, `zabbix.SendAsync(method, parameters, cancellationToken)` sends raw JSON and returns the raw
  `result`. The parameters are a `JsonElement`, or the JSON text itself, which the client checks and writes as it is, with no
  document to dispose:
  `await zabbix.SendAsync(ZabbixApiMethod.HostGet, """{"output":["hostid","host"]}""")`. The result owns its memory.
- `ZabbixJson.Options`, and its `TypeInfoResolver`, are the contract the SDK reads and writes the API with: ids as strings and enums as
  their numbers. `JsonSerializer.Serialize(host, ZabbixJson.Options)` writes a record as the API takes it.

## Large replies

`ToListAsync` reads one reply whole, up to `ZabbixClientOptions.MaxResponseContentBytes` (128 MiB). For a large read, use
`await foreach` over the query, which reads page by page ([Read large results page by page](04-api-at-scale.md#read-large-results-page-by-page)).

## Try it

**Exercise 3.1: List only the disabled hosts.** Write a query that lists the hosts that are disabled, and nothing else, with
their technical and visible names.

<details>
<summary>Hint</summary>

A filter field compares with `==` or `In(...)`. See [Write conditions](#write-conditions) and
[Sort, limit, and choose fields](#sort-limit-and-choose-fields).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

var disabled = await zabbix.Hosts
    .Where(h => h.Status == ZabbixHostStatus.Disabled)
    .OrderBy(h => h.HostName)
    .ToListAsync();
foreach (ZabbixHost host in disabled)
    Console.WriteLine($"{host.HostName} ({host.VisibleName})");
```

The query sends one `host.get` with `filter: {status: 1}` and `sortfield: host`.

</details>

**Exercise 3.2: Write a condition Zabbix can't send.** Change the query above to `h.Status != ZabbixHostStatus.Enabled`, build,
and read the compiler's message.

<details>
<summary>Hint</summary>

See [What doesn't compile, and what to write instead](#what-doesnt-compile-and-what-to-write-instead).

</details>

<details>
<summary>Solution</summary>

The build fails with `CS0619`, and the message says what to write instead:

```text
'ZabbixFilterField<ZabbixHost, ZabbixHostStatus>.operator !=(ZabbixFilterField<ZabbixHost, ZabbixHostStatus>, ZabbixHostStatus)' is obsolete: 'Zabbix's filter has no 'not equal': list the values you want with In(...).'
```

List the statuses you want. A host is enabled or disabled, so `!= Enabled` is `== Disabled`, and with more values it's `In`:

```csharp
var notEnabled = await zabbix.Hosts
    .Where(h => h.Status.In(ZabbixHostStatus.Disabled))
    .ToListAsync();
```

</details>

## Check yourself

- You can tell, from a condition, which `get` parameter it sends.
- You know why a query refuses `!=` on a filter field, and what to write instead.
- You can act on what a query selects without reading the records first.
- You can name a condition that compiles and is still refused, and say when.

**Scenario check 1:** Why does `h.HostName == "web-01" || h.Description.Contains("rack 4")` fail to compile?

<details>
<summary>Answer</summary>

Zabbix shares a single `searchByAny` flag across both `filter` and `search`, so one `.get` call cannot express an OR between a filter condition (`HostName`) and a search condition (`Description`). Issue two queries or filter the combined result client-side.

</details>

**Scenario check 2:** Why should a Native AOT or trimmed application pass a named record constructor (`new HostRow(h.HostId, h.HostName)`) to `Select` instead of an anonymous type (`new { h.HostId, h.HostName }`)?

<details>
<summary>Answer</summary>

Anonymous-type expression trees can trigger `IL2026` trimming warnings under Native AOT. Named record constructors keep the projection trim- and AOT-safe (and are exercised by the repository's AOT smoke probe).

</details>

## Next

[4. The API at scale](04-api-at-scale.md): large reads, batches of writes, JSON-RPC batches, and configuration import and export.
