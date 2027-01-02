<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# LINQ query translation

- **Applies to:** `Community.Zabbix.Sdk`, `Community.Zabbix.Api`
- **Sources of truth:** [ZabbixQuery_4.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Sdk/ZabbixQuery_4.cs), [03-linq-queries.md](../sdk/03-linq-queries.md), [analyzer-diagnostics.md](../analyzer-diagnostics.md)

The key words **MUST**, **MUST NOT**, **REQUIRED**, **SHOULD**, and **MAY** in this document are to be interpreted as described in RFC 2119 and RFC 8174 when, and only when, they appear in all capitals.

## 1. Operator translation matrix

Each query compiles to the parameters of **one** JSON-RPC `*.get`. How many requests it sends depends on how you end it:

| You end the query with | Requests |
| --- | --- |
| `ToListAsync`, `FirstAsync`, `SingleAsync`, `CountAsync`, `AnyAsync` and the like | One `*.get` |
| `await foreach` or `AsAsyncEnumerable()` | One `*.get` when fewer than 5,000 records match. A full first page is followed by one `*.get` for the matching ids and one for each further page; a cursor get (events, problems, alerts, the audit log) needs no read of ids. A get the client doesn't page, or a cursor get you sort with `OrderBy`, is read whole in one. |
| An action, such as `DeleteAsync`, `UpdateAsync` or `AcknowledgeAsync` | One `*.get`, then one write, or several when a batch size is set. Nothing is written when no record matches. |
| Any of these, when no record can match | None |

A `Where` lambda receives a generated view exposing only fields and operators the connected object's `.get` accepts.

| C# operator / pattern | Example | Wire parameter emitted |
| --- | --- | --- |
| Equality / membership on filterable field | `h.Status == ZabbixHostStatus.Enabled`, `h.HostName.In("web-01", "web-02")` | `filter` |
| Substring / prefix / wildcard search | `h.VisibleName.Contains("web")`, `.StartsWith("web")`, `.Like("web-*-prod")` | `search` with `startSearch` or `searchWildcardsEnabled` (case-insensitive) |
| Search-only field | `h.Description.Contains("rack 4")` | `search` |
| The record's own ID | `h.HostId == id`, `t.TemplateId.In(a, b)` | the get's own list (`hostids`, `templateids`); `filter` when ORed with another field |
| Numeric / clock range | `p.Clock >= since && p.Clock < until`, `e.EventId > lastSeen`, `.Between(a, b)` | `time_from`, `time_till`, `eventid_from`, etc. |
| Event IDs | `e.EventId == id`, `e.EventId.In(a, b)` | `eventids` |
| APM duration range (8.0+) | `s.Duration >= TimeSpan.FromMilliseconds(1.5)` | `min_duration`, `max_duration`, in nanoseconds |
| Typed ID list | `h.GroupId.In(2UL, 4UL)`, `i.HostId == hostId` | `groupids`, `hostids`, etc. |
| Boolean switch | `p.Acknowledged`, `!p.Suppressed` | `acknowledged: true` or `false` |
| Flag | `h.WithTriggers`, `p.Recent` | `with_triggers: true` (no `!` operator) |
| Scalar parameter | `e.Action == ZabbixEventActions.Close` | Top-level parameter field |
| Tag predicate | `h.Tags["env"] == "prod"`, `!=`, `.Contains`, `.DoesNotContain`, `.Exists()`, `.DoesNotExist()` | `tags` and `evaltype` |
| APM attribute predicate (8.0+) | `t.ResourceAttributes["service.name"] == "checkout"`, `.Exists()` | `resource_attributes` and `resource_attributes_evaltype` |
| Sort / limit / offset | `OrderBy`, `ThenBy`, `Take(n)`, `Skip(n)` (APM only) | `sortfield`, `sortorder`, `limit`, `offset` |
| Projection / related object | `Select(h => new HostRow(...))`, `Include(h => h.HostGroups)` | `output` and matching `select*` (`extend`) |

## 2. Compile-time vs run-time rejection contract

| Condition | Enforced at | Behavior |
| --- | :---: | --- |
| Cross-part `\|\|` between `filter` and `search` (e.g., `HostName == "a" \|\| Description.Contains("b")`) | **Compile time** | Does not compile (Zabbix shares one `searchByAny` flag) |
| `!` on a filter field or a flag | **Compile time** | Does not compile |
| `Skip(n)` on non-APM `.get` methods | **Compile time** | Does not compile (only APM 8.0 services accept `offset`) |
| Wrong typed ID (e.g., group ID where host ID is expected) | **Compile time** | Does not compile |
| Mixed AND/OR across filter fields (or across search fields) | **Run time (`Where`)** | **MUST** throw `ArgumentException` before sending any request |
| Mixed positive and negated search (`Contains("x") && !Contains("y")`) | **Run time (`Where`)** | **MUST** throw `ArgumentException` (`excludeSearch` applies to all searches or none) |
| `\|\|` containing negative tag operators (`!=`, `DoesNotContain`, `DoesNotExist`) | **Run time (`Where`)** | **MUST** throw `ArgumentException` |
| Two conditions on the same tag key under `&&` (except `!=` + `DoesNotContain`) | **Run time (`Where`)** | **MUST** throw `ArgumentException` (Zabbix ORs conditions on the same tag) |
| Empty string equality in a filter (`h.HostName == ""`) | **Run time (`Where`)** | **MUST** throw `ArgumentException` (Zabbix 7.0 ignores empty filter strings) |

Unsatisfiable equality intersections (e.g., `HostId == 1UL && HostId == 2UL`) **MUST** return an empty result without issuing an HTTP request.

## 3. Range inclusivity and rounding

Different Zabbix services interpret range boundaries differently; the query translator normalizes every comparison to exact whole-second or ID bounds:

| Service family | Server comparison semantics | Fractional-second handling |
| --- | --- | --- |
| `alert.get` | Exclusive start, exclusive end | Rounded inward |
| `event.get`, `problem.get` | Inclusive start, inclusive end | Rounded inward |
| APM services (8.0+) | Inclusive start, exclusive end | Rounded inward |

Callers write standard `>=`, `>`, `<`, and `<=` predicates; the translator adjusts bounds so returned records match the written expression.

## 4. Projection, Native AOT, and analyzer rules

- **Named records for Native AOT / trimming:** `Select` **SHOULD** use a named record constructor (e.g., `new HostRow(h.HostId, h.HostName)`) rather than an anonymous type (`new { ... }`), which can emit `IL2026` under Native AOT / trimming.
- **Query inspection:** Call `ToParameters()` on any query to inspect the generated `*.get` request payload without sending it.
- **Compile-time tag diagnostics:** Analyzer rule [ZBX2004](../analyzer-diagnostics.md) flags unsupported or ambiguous query tag expressions at build time.
