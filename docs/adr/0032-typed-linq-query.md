<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# 0032. A typed query over a get: LINQ's names, Zabbix's grammar

- **Status:** Proposed
- **Date:** 2026-12-14
- **Amends:** [0012](0012-typed-bcl-fluent-api.md), Rejected, "`IQueryable` over the API": the rejection stands, and this
  record adds what it didn't consider, a query that isn't `IQueryable`.
- **Answers:** [0006](0006-protocol-split.md), which removed the earlier query provider as "a duplicate path". This one
  lowers to the same `*GetParameters` record and has no executor of its own.
- **Prototype:** [0032-typed-query-prototype/](0032-typed-query-prototype/), a standalone sketch (`dotnet run` prints
  each sample's request; `dotnet build -p:DefineConstants=SHOW_ERRORS` shows the compile errors below).

Items marked **Guess** are not verified yet and are listed again under [Open questions](#open-questions).

## Context

The project's goal names LINQ and fluent builders as first-class. ADR 0012 rejected `IQueryable` because the API has
"equality, IN, and substring and nothing else, so `Where` would promise what the server can't do". That's right for
`IQueryable`: any `Expression<Func<ZabbixHost, bool>>` compiles, and the provider can only refuse it at run time.

The lambda over parameters that 0012 chose is typed, but it isn't LINQ, and it leaves the hard part to the reader:

```csharp
var hosts = await zabbix.Hosts.GetAsync(q =>
{
    q.Filter.TechnicalName = ["web-01"];
    q.Filter.Status = [ZabbixHostStatus.Unmonitored];
    q.SearchByAny = true;   // ORs the filter's two fields... and the search's patterns too
    q.Output = [ZabbixHostFields.HostId, ZabbixHostFields.VisibleName];
});
```

- `searchByAny`, `startSearch`, `excludeSearch` and `searchWildcardsEnabled` are flags over the whole get. What they
  do to each other is in Zabbix's PHP, not in any type.
- `output` is written by hand, apart from the code that reads the fields.
- C#'s query syntax (`from h in ... where ... select ...`) has nothing to bind to.

The question this record answers is whether a query can have LINQ's shape and still refuse at compile time what the
server can't do.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| Zabbix 7.0.32, `ui/include/classes/api/CApiService.php`, `dbFilter()` (lines 1028–1125) | Each `filter` field is an IN over its values (`dbConditionId`, `dbConditionInt`, `dbConditionString`). The fields join with AND, or with OR when `searchByAny` is true **and** more than one field is set (1114). An empty value is skipped (`zbx_empty`, 1039), so `"name": ""` or `[]` matches every record | §3, §5 |
| Zabbix 7.4.16 and 8.0.0, the same function (8.0.0: line 858) | The `zbx_empty` skip is gone: only `null` is skipped. The glue is unchanged | §5 |
| Zabbix 7.0.32, `ui/include/db.inc.php`, `zbx_db_search()` (lines 543–598), unchanged in 7.4.16 and 8.0.0 but for Oracle | A field's `search` takes one pattern or an array. Every pattern of the get joins with one glue, AND or OR (`searchByAny`), within a field and across fields. `excludeSearch` puts `NOT` before every `LIKE`. Patterns and fields compare upper-cased, so a search ignores case. `startSearch` drops the leading `%`; `searchWildcardsEnabled` sends the pattern as written with `*` as `%`, and drops both automatic `%` | §3, §4, §5 |
| Zabbix 7.0.32, the get's `sql_parts` | The filter and the search are separate `where` parts, so they always AND with each other | §3 |
| [C# spec, query expressions](https://learn.microsoft.com/dotnet/csharp/language-reference/language-specification/expressions#1222-query-expressions) | Query syntax is translated to method calls (`Where`, `Select`, `OrderBy`, ...) before binding; any type with those methods is a source, and each lambda is typed by the method it's passed to | §1, §2 |
| [C# spec, user-defined conditional logical operators](https://learn.microsoft.com/dotnet/csharp/language-reference/language-specification/expressions#12153-user-defined-conditional-logical-operators) | `x && y` binds to a user-defined `operator &` whose parameters and return are one type `T` that declares `operator true` and `operator false`; `\|\|` the same with `operator \|` | §3 |
| [`ObsoleteAttribute(string, bool)`](https://learn.microsoft.com/dotnet/api/system.obsoleteattribute.-ctor#system-obsoleteattribute-ctor(system-string-system-boolean)) | `error: true` makes any use a compile error (CS0619) with the attribute's message | §4 |
| [EF Core 3.0, client evaluation](https://learn.microsoft.com/ef/core/what-is-new/ef-core-3.x/breaking-changes#linq-queries-are-no-longer-evaluated-on-the-client) | EF Core stopped running untranslatable parts of a query in .NET, because doing it silently hid slow queries | §1, Rejected |
| ADR [0013](0013-builders-verbs-and-typed-values.md) §4, ADR [0018](0018-typed-values.md) §5 | `ZabbixField<T>`, `ZabbixOutput<T>` and the typed `*Filter` / `*Search` records exist; `EnumerateAsync` reads a moving filter | §6, §7 |

## Decision

### 1. LINQ's names on the client, and no LINQ interface

Each generated client with a get gets `Where`, `OrderBy`, `OrderByDescending`, `Take` and `Select`, which start a
`ZabbixQuery<TRecord, TWhere, TSort>`. So both spellings work, with no `Query()` or `AsQueryable()` step:

```csharp
var web =
    from h in zabbix.Hosts
    where h.Status == ZabbixHostStatus.Monitored && h.VisibleName.Contains("web")
    orderby h.VisibleName
    select new { h.HostId, h.VisibleName };

foreach (var host in await web.Take(10).ToListAsync()) ...

var down = await zabbix.Hosts
    .Where(h => h.TechnicalName.In("web-01", "web-02") || h.Status == ZabbixHostStatus.Unmonitored)
    .CountAsync();
```

`ZabbixQuery` implements no `IQueryable`, `IEnumerable` or `IAsyncEnumerable`. That's the point: an operator it lacks
can't fall back to LINQ to Objects, or to .NET 10's `System.Linq.AsyncEnumerable`, and run in .NET without the
caller seeing it. `await foreach` binds to `GetAsyncEnumerator` by pattern. `AsAsyncEnumerable()` is the explicit,
named step to .NET-side LINQ, as EF Core's `AsEnumerable()` is.

### 2. Each clause sees what the get can do with it

Query syntax types each lambda by the method it's passed to (§ sources), so the range variable `h` is a different
type in each clause, and IntelliSense lists only what that clause can send:

| Clause | `h` is | Generated from | Members |
| --- | --- | --- | --- |
| `where` | `ZabbixHostWhere` | the get's `filterable` and `searchable` lists in `schema/zabbix-api.json` | a field in both is a `ZabbixTextField<TRecord>`; filterable only a `ZabbixFilterField<TRecord, TValue>`, typed as the record types it; searchable only a `ZabbixSearchField<TRecord>`. A secret is never a condition (as `ConditionMembers` rules today) |
| `orderby` | `ZabbixHostSort` | the get's `sortable` list | `ZabbixSortField<TRecord>` |
| `select` | `ZabbixHost` | the read record | the record itself |

Two generated types per get. The generator already derives the typed `*Filter` and `*Search` records from the same
lists, so this is a second emit over inputs it has.

### 3. The operators, and what each sends

| C# | Sends | Type |
| --- | --- | --- |
| `h.F == v` | `filter: { f: [v] }` | `ZabbixFilter<T>` |
| `h.F.In(a, b)`, `h.F.In(list)` | `filter: { f: [a, b] }`; an empty list makes no call and returns nothing | `ZabbixFilter<T>` |
| `h.F.Contains(s)` | `search: { f: [s] }` | `ZabbixSearch<T>` |
| `h.F.StartsWith(s)` | `search`, `startSearch: true` | `ZabbixSearch<T>` |
| `h.F.Like("web*")` | `search`, `searchWildcardsEnabled: true` | `ZabbixSearch<T>` |
| `x && y` | filter fields AND, search patterns AND, filter AND search. One field ANDed with itself intersects its values; no value left makes no call | `ZabbixCondition<T>` |
| filter `\|\|` filter | one field: one IN of both lists. Two fields: `searchByAny: true` | `ZabbixFilter<T>` |
| search `\|\|` search | `searchByAny: true` | `ZabbixSearch<T>` |
| `!search` | `excludeSearch: true`; `!(a \|\| b)` sends `!a && !b`, because Zabbix negates each pattern | `ZabbixSearch<T>` |
| `.Where(...).Where(...)` | the two ANDed | |
| `orderby a, b descending` | `sortfield: [a, b]`, `sortorder: ["ASC", "DESC"]` | |
| `Take(n)` | `limit: n` | |
| `select ...` | `output`: the record's properties the selector reads (§6) | |
| `CountAsync()` | `countOutput: true` | |

`&&` is declared on `ZabbixCondition<T>`, and `||` only on `ZabbixFilter<T>` and `ZabbixSearch<T>`. Since `&&` returns
the base type, an OR over an AND doesn't compile, and neither does an OR of a filter with a search, which Zabbix ANDs.
Search kinds mix: when one get has more than one of `Contains`, `StartsWith` and `Like`, all are sent as wildcards
(`*s*`, `s*`, the pattern).

### 4. What the compiler refuses

Every line compiles to an error in the prototype (`SHOW_ERRORS`), with these messages:

| Code | Error | Message |
| --- | --- | --- |
| `h.Status != x` | CS0619 | Zabbix's filter has no 'not equal': list the values you want with In(...). |
| `h.HostId > 100` (and `<`, `<=`, `>=`) | CS0619 | Zabbix's filter compares for equality only... Read and compare in .NET with AsAsyncEnumerable(). |
| `h.Description == "x"` (search-only field) | CS0619 | Zabbix can search this field but not filter by it: use Contains, StartsWith or Like. |
| `h.Status.Contains("1")` (filter-only field) | CS1929 | ...does not contain a definition for 'Contains' |
| `h.A == 1 \|\| h.B.Contains("x")` | CS0619 | Zabbix ANDs the filter with the search: '\|\|' joins two filters or two searches, not one of each, and not a group built with '&&'. |
| `(a && b) \|\| c` | CS0619 | (the same) |
| `!(h.HostId == 1)` | CS0619 | Zabbix's filter has no 'not': list the values you want with In(...), or search with !field.Contains(...). |
| `h.VisibleName.Length > 3` | CS1061 | ...does not contain a definition for 'Length' |
| `h => true`, `h => h.Name.ToString() == "x"` | CS0029 | Cannot implicitly convert type 'bool' to 'ZabbixCondition<ZabbixHost>' |
| `orderby h.Description` (not sortable) | CS1061 | 'ZabbixHostSort' does not contain a definition for 'Description' |
| `.Skip(10)` | CS0619 | Zabbix's get has no offset: sort by an id and filter past the last one read, or use Take. |
| `group h by h.Status`, `join`, `let`... | CS1936 | Could not find an implementation of the query pattern... 'GroupBy' not found. |

### 5. What throws at `Where`, before any call

Four shapes type-check but one get can't send them. `Where` lowers its condition as it's called, so the exception
points at the `Where`, never at a request:

- **One glue per get.** `(a == 1 || b == 2) && c == 3` on the filter, or the same on the search: Zabbix has one AND or
  one OR per group. So does a filter ORed over two fields beside a search ANDed over two patterns, since
  `searchByAny` is one flag for both.
- **One negation per get.** `a.Contains("x") && !b.Contains("y")`: `excludeSearch` negates every pattern or none.
- **A `*` in `Contains` or `StartsWith` text** when the get also needs wildcards: Zabbix has no escape for `*`.
- **`== ""` on Zabbix 7.0**, which skips an empty value and would match every record. 7.4 and 8.0 compare it, so
  the check uses the server's version, as `ZabbixApiMethods.EnsureOutputFields` does. (The prototype has no version
  and always throws.)

A Roslyn analyzer could move the first two to compile time later; they're rare enough to start at run time.

### 6. `Select` reads only what it uses

`Select` takes an `Expression<Func<TRecord, TResult>>`, finds the record properties the body reads and sends them as
`output`, then runs the compiled selector on each record in .NET. The body may call anything, because only its reads
of the record reach the server. A body that uses the record as a whole (`new { Host = h }`) sends `extend`. After
`Select`, only `Take` and the terminal methods follow, so `where` after `select` doesn't compile.

### 7. It lowers to the parameters record, and nothing else runs it

A query's terminal methods build the generated `*GetParameters` and call the client's own `GetAsync`, so retry,
telemetry, batching (0027) and testing (0022) see an ordinary get. `ToParameters()` returns that record for a test
or a log (`ToRequest()` in the prototype), and `null` when no record can match and no call will be made. What the
query doesn't model (`selectInterfaces`, `with_items`, the id lists such as `groupids`) is one escape hatch away:

```csharp
zabbix.Hosts.Where(h => h.VisibleName.Contains("web")).Configure(q => q.GroupIds = [groupId]);
```

(`Configure`, `ToParameters` and the terminal methods past `ToListAsync`, `FirstOrDefaultAsync` and `CountAsync` are
not in the prototype.)

The lambda overload `GetAsync(q => ...)` stays for whoever wants the grammar as it is; the query is a second
spelling of the same record, not a second engine.

Terminal methods: `ToListAsync`, `FirstOrDefaultAsync`, `FirstAsync`, `SingleAsync` (with `limit: 2`),
`CountAsync`, `AnyAsync`, `await foreach`, and `AsAsyncEnumerable()`. `EnumerateAsync` (0018) keeps the moving-filter
reads of history and trends.

### 8. The modules

The PowerShell commands keep their parameters (`-Filter`, `-Search`, `-SearchByAny`), which already state the grammar.
The query is a C# surface.

## Limits

- **Search ignores case**, because Zabbix compares upper case. .NET's `string.Contains(string)` doesn't. The
  documentation says so on each member.
- **Related objects aren't conditions yet.** `groupids`, `templateids` and the other id lists go through
  `Configure`. A typed `h.Groups.Contains(id)` is a possible follow-up.
- **Nested reads aren't selected.** `select h.Interfaces` sends `selectInterfaces` only through `Configure` for now.

## Rejected

- **`IQueryable<T>` with a provider.** Still rejected, for 0012's reason: everything compiles, and the refusal comes
  at run time.
- **`Expression<Func<TRecord, bool>>` with a Roslyn analyzer.** The lambda would see the
  whole record, so IntelliSense offers fields that can't be filtered; an analyzer's error can be suppressed; and it
  needs expression trees where delegates over typed fields need none.
- **Implementing `IAsyncEnumerable<T>` on the query.** It makes `await foreach` work by interface, but also makes
  every `System.Linq.AsyncEnumerable` operator applicable, so an unsupported `Where` would silently run in .NET: the
  failure EF Core 3.0 removed.
- **A fluent builder per field** (`.WhereField(f => f.Status).IsIn(...)`). It reads worse than the operators and gives
  the compiler nothing more to check.

## Consequences

- The generator emits a `Zabbix{Object}Where` and a `Zabbix{Object}Sort` per get, and the query methods on each client.
  The public API grows by two types per get and five methods per client (`PublicAPI.Unshipped.txt`).
- `Zabbix.Abstractions` gains the condition and field types; `Zabbix.Sdk` the query.
- Tests: the lowering table in §3 as cases, and §4 as compile-fail tests that build snippets with Roslyn and assert
  the diagnostic and message.
- A guide, "Query with LINQ", beside the existing `GetAsync` guide, opening with what Zabbix can and can't filter.

## Open questions

1. **Query methods on the client, or behind `Query()`?** On the client gives `from h in zabbix.Hosts`. `Query()` keeps
   the client's member list short. This record proposes the client.
2. **`Contains` or a name that says case is ignored?** `Contains` matches what a reader reaches for. An alternative is
   to require `Contains(s, StringComparison.OrdinalIgnoreCase)` and refuse any other comparison at compile time.
3. **Guess: `Select` under native AOT.** `Expression.Compile()` falls back to the interpreter where code can't be
   generated, so it should work, but the repository's trimming and AOT checks haven't run over it. If they warn, the
   generator could read the selector at compile time instead, through an interceptor, as the configuration binder's
   source generator does.
4. **Guess: every get has these lists.** The schema lists `filterable`, `searchable` and `sortable` for `host.get`; the
   prototype hasn't been run over all 68 services. A get without a list would get no `Where` member for it.
5. **Guess: C# 14 extension members** (the repository builds with C# 14) could put the query methods on the
   generated clients from a hand-written file, without changing the client emitter. Not tried.
6. **v1 scope:** the operators in §3 only, or also related ids (`h.Groups.Contains(id)`) and nested `select`?
