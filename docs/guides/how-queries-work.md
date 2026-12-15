<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# How queries work

A query is a description of one request, and its types decide what you can write. This page covers what happens between
`Where` and the request, and how each LINQ operator maps onto the SDK. [Query with LINQ](linq-queries.md) is the
how-to, with every condition and what it sends.

## From a lambda to one request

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
   sent as one request, so it doesn't compile.
5. **`Configure` runs last** on the parameters record, for what the query doesn't model. `ToParameters()` returns that
   record without sending it.
6. **One request.** The client sends the get and reads the records. A `Select` projection runs on each record in .NET,
   after `output` has asked for only the fields it reads.

Nothing is read twice or filtered in .NET behind your back. If the server can't do it, the query doesn't compile, and
you read the records and use LINQ to Objects on them yourself. This is the difference from `IQueryable`, where an
untranslatable operator is found only at run time ([ADR 0032](../adr/0032-typed-linq-query.md)).

## LINQ operators and what they become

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
| `Count` | `CountAsync` | `countOutput` |
| `GroupBy(…).Count()` | `CountByObjectAsync` on events | `countOutput` with `groupBy: ["objectid"]` |
| `ExecuteDelete` (EF Core's) | `DeleteAsync`, and the user actions | the get for the ids, then `*.delete` |
| `ExecuteUpdate` (EF Core's) | `UpdateAsync(set)` | the get for the ids, then one `*.update` with the same change for each |
| | `AcknowledgeAsync` on events and problems | the get for the ids, then `event.acknowledge` |
| | `MassAddAsync`, `MassRemoveAsync` on hosts, templates and their groups | the get for the ids, then one `*.massadd` or `*.massremove` |
| `Distinct`, `Sum`, `Min`, `Max`, `Join`, `Last` | none: Zabbix computes none of them | `CS1061`. Read with `AsAsyncEnumerable()` and use LINQ on it |

An action (`DeleteAsync` and the rest) on a query with no `Where` throws before anything is sent.

## Outside the API

The server's trapper port has one request that selects on the server's side: the queue. `wire.Queue` is the same kind of
query ([The wire client](wire-client.md#ask-a-server-for-its-status-and-queue)).

| LINQ | On `wire.Queue` | Zabbix |
| --- | --- | --- |
| `Where(q => q.Delay >= a && q.Delay < b)` then `Count` | `CountAsync`, `AnyAsync` | `zabbix.stats` with `type: queue`, `from`, `to` |
| `Take(n)` then `ToList` | `ToListAsync` | `queue.get` with `type: details`, `limit` |
| `GroupBy(…).Count()` | `CountByAsync(q => q.Proxy)`, `q => q.ItemType` | `queue.get` with `type: overview by proxy` or `overview` |

The server counts a delay range but doesn't list it, so `ToListAsync` after `Where` is a `CS0619` error.
