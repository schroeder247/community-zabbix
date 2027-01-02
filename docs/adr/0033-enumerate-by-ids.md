<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0033. `EnumerateAsync` on every get with ids: one page, then the rest by their ids

- **Status:** Accepted
- **Date:** 2026-12-14
- **Amends:** [0018](0018-typed-values.md), section 6, which gave `EnumerateAsync` only to the four gets with a moving
  filter; and [decisions.md](../design/decisions.md), "A list read is one reply", which said no other get could page.

## Context

`IAsyncEnumerable<T>` is how .NET streams a sequence that arrives over time: `JsonSerializer.DeserializeAsyncEnumerable`,
`HttpClient.GetFromJsonAsAsyncEnumerable`, `ChannelReader<T>.ReadAllAsync`, `File.ReadLinesAsync`, and the Azure SDK's
`AsyncPageable<T>`, which yields items, not pages. .NET 10 puts `System.Linq.AsyncEnumerable` in the box, so every such
sequence composes with `Where`, `Select` and `Take` without a package.

The SDK already streams where Zabbix does:

| Direction | What | Shape |
| --- | --- | --- |
| In | A connector's NDJSON body | `ZabbixConnectorFeed.ReadAsync(Stream)`, over `JsonSerializer.DeserializeAsyncEnumerable` |
| In | The connector endpoint | `MapZabbixConnector(pattern, ChannelWriter<ZabbixConnectorRecord>)`: a bounded channel with `Wait` pushes back on the server; `ReadAllAsync` is the consumer's `IAsyncEnumerable` |
| Out | Events, problems, alerts, the audit log | `EnumerateAsync`, on the API's moving filter (0018, section 6) |
| Out | History | The tree's `EnumerateHistoryAsync`, paged by time and merged across value types |
| Out | A watch | `ZabbixWatcher : IAsyncEnumerable<ZabbixValue>` |

Every other list get, 48 of them (items, triggers, hosts, templates and the rest), read one reply whole. On a large
install `item.get` with selects meets the response bound, PHP's `memory_limit` and the call's deadline long before the
caller has used the first record. The earlier decision held that nothing could be done: the grammar has no offset and
no `id > last`.

It does have an IN list on the object's own ids (`hostids`, `itemids`), on every get whose object has one.

## Decision

Every list get that has no moving filter, whose record has an id of its own, and whose parameters take that id's list
gains the same pair `EnumerateAsync` has on the four:

```csharp
public virtual IAsyncEnumerable<ZabbixItem> EnumerateAsync(
    Action<ZabbixItemGetParameters> configure,
    CancellationToken cancellationToken = default);
public virtual IAsyncEnumerable<ZabbixItem> EnumerateAsync(
    ZabbixItemGetParameters parameters,
    CancellationToken cancellationToken = default);
```

1. **The first page is the get itself.** On the first `MoveNextAsync`, the caller's parameters with `limit` set to
   5,000 (or the caller's, when lower) and the sort of step 3. A read that fits in a page is that one call, as
   `ListAsync` is, so streaming costs nothing extra on a small install. Only a page that comes back full goes on.
2. **Then the ids.** One `.get` with the caller's parameters, `output` set to the id alone and every `select*` cleared.
   Its reply, `[{"itemid":"…"}, …]`, is read by a converter straight into a
   `ulong` list, never into records: a million ids are about 20 MB of reply and 8 MB of list.
3. **The caller's `Sort` and `Limit` apply to the first page and the ids,** so they decide what is read and in what
   order. With no `Sort`, both are sorted by the id where the get can sort by it. Unlike the four cursors, a caller may set `Sort`.
4. **Then the rest, 5,000 ids a page.** Each page is the same parameters with the ids option set to the next 5,000 ids
   the first page didn't read, the caller's output (with the id added when it names fields) and selects, no sort and no limit. It goes through
   `ListAsync`, so its checks and version gates apply, and a test double that overrides `ListAsync` serves it. The
   page's records are put back in the ids' order, and yielded one at a time.
5. **Consistency is the read's, not a snapshot's.** An object deleted between the ids and its page is skipped. One
   created after the ids is not read. An id named twice (a join) is read once.
6. **Laziness and cancellation as on the four.** Nothing is sent until the enumeration starts, each page is read when
   the enumeration reaches it, and cancellation stops the next request. Argument errors (`null`, a limit below 1)
   throw when the call is made.
7. **`ListAsync` stays one reply.** Its remarks now name `EnumerateAsync` and how it pages, on every get that has one.

The generator emits it (`ZabbixApiEmitter.Enumerate.cs`) from the description, by the rules `FindAsync` uses for an
object's own id. The runtime is `ZabbixIdRead`, beside `ZabbixHistoryRead`.

## Rejected

- **A growing `limit`.** Reading the first 5,000, then the first 10,000, costs the square of the result, and gives no
  order guarantee without a sort.
- **A sort on the id and `{id}s` from a range.** The API has no range on ids, only an IN list.
- **Reading the ids into records** (`ListAsync` with `output: ["itemid"]`). Correct, but a record with 70 nullable
  members per id costs about 100 times the memory of the id. A client built for mocking, which has no transport, does
  read its ids this way, through its own `ListAsync`.
- **Implementing `IAsyncEnumerable<T>` on the typed query** (ADR 0032). The query stays off the interface, as 0032
  decided; its `await foreach`, `AsAsyncEnumerable` and a projection's read through this method instead, so a query
  pages exactly where its client does (a cursor get that the query orders reads one `.get`, since the cursor owns the
  sort).
- **An `AsPages()` view.** As in 0018: a page has no continuation token to hand back.

## Consequences

- 48 clients gain `EnumerateAsync`; with the four cursors, every list get with ids has one.
- A read of 5,000 objects or fewer is one request, as before. A larger one costs one extra request (the ids), and each
  page repeats the caller's filter. The first page's 5,000 records are the only ones held at once beside a page.
- The PowerShell `Get-Zbx*` commands write records to the pipeline as pages arrive, through this method. A command on
  a cursor get reads one reply when `-SortField` is given, since the cursor owns the sort.
- Tests: `EnumerateByIdsTests`; `GeneratedApiTests` checks the remarks of every list read and that the four cursors
  stay on their moving filter.
