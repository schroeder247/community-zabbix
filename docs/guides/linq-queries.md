<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Query with LINQ

Every `get` in the API can be written as a query with LINQ's method names: `Where`, `OrderBy`, `Take`, `Select`, and
`ToListAsync`. The query becomes the get's own parameters, one request, and the compiler refuses what Zabbix can't send.
It is not `IQueryable`: there is no expression tree to translate at run time and nothing that falls back to reading
everything ([ADR 0032](../adr/0032-typed-linq-query.md)). [How queries work](how-queries-work.md) maps each LINQ
operator onto the SDK.

```csharp
using Community.Zabbix;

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

## Start a query

Each client with a `get` has the query's starts as extension methods: `Where`, `OrderBy`, `OrderByDescending`, `Take`,
`Select`, and `AsQuery` for a query with no condition yet. A query is immutable: each call returns a new one, so a query
can be kept and built on.

```csharp
var linux = zabbix.Hosts.Where(h => h.GroupId.In(2UL));
var webLinux = linux.Where(h => h.VisibleName.Contains("web"));   // linux is unchanged
```

## Write conditions

A `Where` lambda gets a view of what the get can select by. Each member's type says what it can do, so IntelliSense offers
only what Zabbix accepts.

| Member kind | Example | Sent as |
| --- | --- | --- |
| A field the get filters | `h.Status == ZabbixHostStatus.Enabled`, `h.HostName.In("web-01", "web-02")` | `filter` |
| A field the get also searches | `h.VisibleName.Contains("web")`, `.StartsWith("web")`, `.Like("web-*-prod")` | `search`, with `startSearch` or `searchWildcardsEnabled` |
| A field the get only searches | `h.Description.Contains("rack 4")` | `search` |
| A range | `p.Clock >= since && p.Clock < until`, `e.EventId > lastSeen`, `.Between(a, b)` | `time_from`, `time_till`, `eventid_from`, … |
| An id list | `h.GroupId.In(2UL, 4UL)`, `i.HostId == 10084UL` | `groupids`, `hostids`, … |
| A switch | `p.Acknowledged`, `!p.Suppressed` | `acknowledged: true` or `false` |
| A flag | `h.WithTriggers`, `p.Recent` | `with_triggers: true` (a flag has no `!`) |
| A value | `e.Action == ZabbixEventActions.Close` | the parameter itself |
| Tags | `h.Tags["env"] == "prod"`, `!=`, `.Contains`, `.DoesNotContain`, `.Exists()`, `.DoesNotExist()` | `tags` and `evaltype` |
| APM attributes | `t.ResourceAttributes["service.name"] == "checkout"`, `t.SpanAttributes["http.route"].Exists()` | `resource_attributes` and `resource_attributes_evaltype`, and their kin |

Combine conditions with `&&`, `||` and `!`, within the shapes one get can send:

- `&&` joins anything. Two conditions on the same filter field intersect: `In("a", "b") && In("b", "c")` sends `b`. A
  query that can't match anything, such as `HostId == 1UL && HostId == 2UL`, sends no request and returns nothing.
- `||` joins two filters, two searches, or two tag conditions. Zabbix reads one `searchByAny` flag for both `filter` and
  `search`, so `HostName == "a" || Description.Contains("b")` doesn't compile.
- `!` negates a search (`excludeSearch`) or a switch. A filter has no "not": list the values you want with `In`. A tag
  condition has its own negatives: `!=`, `DoesNotContain` and `DoesNotExist()`.
- Search is case-insensitive, as Zabbix's is.

### Ranges and their bounds

The services compare their range parameters differently: `alert.get` excludes both bounds, `event.get` and `problem.get`
include them, and the APM services include the start and exclude the end. The query knows each, and converts what you
write into the whole seconds or ids the service compares, so `>=`, `>`, `<` and `<=` mean what they say. A time with a
fraction of a second is rounded inward.

```csharp
var lastHour = zabbix.Alerts.Where(a => a.Clock >= DateTimeOffset.UtcNow.AddHours(-1));
var newer = zabbix.Events.Where(e => e.EventId > lastSeenEventId);
var severe = zabbix.Triggers.Where(t => t.MinSeverity >= ZabbixSeverity.High);   // min_severity: a lower bound only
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
    .Select(h => new { h.HostId, h.HostName })
    .ToListAsync();

var withGroups = await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("web"))
    .Include(h => h.HostGroups)                     // selectHostGroups: extend
    .ToListAsync();
```

The APM gets take an offset on Zabbix 8.0, so `Skip(n)` sets `offset` there. Every other get has none, and `Skip` doesn't
compile.

## Read the results

| Method | Sends | Returns |
| --- | --- | --- |
| `ToListAsync` | the get | every record, as `IReadOnlyList<T>` |
| `FirstOrDefaultAsync`, `FirstAsync` | the get with `limit: 1` | one record |
| `SingleOrDefaultAsync`, `SingleAsync` | the get with `limit: 2` | one record, or an exception when there are two |
| `CountAsync` | the get with `countOutput` | the count |
| `AnyAsync` | the get with `limit: 1` | whether a record matches |
| `AsAsyncEnumerable`, `await foreach` | the get, page by page | the records, one at a time, as each page arrives |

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

```csharp
IReadOnlyList<ZabbixHostId> deleted = await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("tmp-") && h.Status == ZabbixHostStatus.Disabled)
    .DeleteAsync();

await zabbix.Items
    .Where(i => i.HostId == 10084UL && i.Key.StartsWith("vfs.fs."))
    .UpdateAsync(i => i.Status = ZabbixItemStatus.Disabled);   // one item.update: [{itemid, status}, ...]

await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("web-"))
    .MassAddAsync(r => r.Groups = [new ZabbixHostGroupId(4)]);   // one host.massadd: hosts [{hostid}, ...], groups [{groupid: 4}]

await zabbix.Problems
    .Where(p => p.Tags["team"] == "web" && !p.Acknowledged)
    .AcknowledgeAsync(ZabbixEventActions.Acknowledge | ZabbixEventActions.Message, r => r.Message = "on it");

IReadOnlyDictionary<ulong, long> perTrigger = await zabbix.Events
    .Where(e => e.Severity == ZabbixSeverity.High)
    .CountByObjectAsync();                          // countOutput with groupBy: ["objectid"]
```

| Method | On | Sends |
| --- | --- | --- |
| `DeleteAsync` | every get whose object can be deleted | the get, then `*.delete` |
| `UpdateAsync(set)` | every get whose object can be updated | the get, then one `*.update` with the same change for each record |
| `MassAddAsync(configure)`, `MassRemoveAsync(configure)` | hosts, host groups, templates, template groups | the get, then one `*.massadd` or `*.massremove` naming every record |
| `UnblockAsync`, `ProvisionAsync`, `ResetTotpAsync` | users | the get, then `user.unblock`, `user.provision`, `user.resettotp` |
| `AcknowledgeAsync` | events and problems | the get, then `event.acknowledge` |
| `CountByObjectAsync` | events | one `event.get` with `countOutput` and `groupBy` |

### One record at a time, or in batches

An action sends one call for every record it selects, unless the query or the client sets a batch size. `WithBatchSize(1)`
acts on one record a call, in the order the query reads them, and stops at the first failure:

```csharp
try
{
    await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).WithBatchSize(1).DeleteAsync();
}
catch (ZabbixBatchException<ZabbixHostId> failure)
{
    // failure.Succeeded were deleted, failure.Failed was refused (failure.InnerException says why), failure.NotSent remain
}

await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-"))
    .WithBatchOptions(o => { o.BatchSize = 50; o.MaxDegreeOfParallelism = 4; o.FailurePolicy = ZabbixBatchFailurePolicy.Bisect; })
    .UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
```

Every action takes it: `DeleteAsync`, `UpdateAsync`, `MassAddAsync`, `MassRemoveAsync`, `AcknowledgeAsync` and the user
actions. The read before the action is never split. The settings are the same as on the client's list calls
([Split a call over many objects into batches](api-client.md#split-a-call-over-many-objects-into-batches)).

A mass action's lambda sets what to add or remove; the query fills in its own records after the lambda runs. On a group query
the lambda names the members: `zabbix.HostGroups.Where(g => g.Name.StartsWith("Linux")).MassRemoveAsync(r => r.HostIds = [hostId])`
takes one host out of every matching group. A lambda that leaves a required list empty (a group's `hosts`) throws
`ArgumentException` before anything is sent.

## Gets with fewer parameters

Every get has a query, including those without `filter` or `search`, such as `trend.get`, `task.get` and
`graphitem.get`. Their `Where` view holds only what they take: `zabbix.Trends.Where(t => t.ItemId.In(23296UL) &&
t.Clock >= since)` sends `itemids` and `time_from`. A sort or limit the get doesn't take throws when the query is read.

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

The lambda form of `GetAsync` (see [The API client](api-client.md#read-objects)) stays: it sets every parameter by name,
and a query and a lambda send the same request for the same conditions.
