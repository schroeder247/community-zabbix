<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0034. An id says which object it names

- **Status:** Accepted
- **Date:** 2026-12-14
- **Amends:** [0012](0012-typed-bcl-fluent-api.md) §4 (`ZabbixId` became `ulong`)

## Context

ADR 0012 replaced `ZabbixId` with `ulong`, so that an id would be the BCL's own number. Every id since has been a `ulong`:
a host's `HostId`, an item's `HostId`, `Hosts.DeleteAsync(ulong id)`, a get's `GroupIds`. The number is right, but it does
not say what it numbers, so a group's id goes where a host's belongs and the compiler is content:

```csharp
ulong groupId = (await zabbix.HostGroups.GetAsync(q => q.Filter.Name = ["Linux"]))[0].GroupId!.Value;
await zabbix.Hosts.DeleteAsync(groupId);          // compiles, and deletes whichever host has that number
```

`ZabbixId` failed for the opposite reason: one wrapper for every object said no more than `ulong` and cost a conversion.
The pre-1.0 review of the public surface asked for ids that carry their object, because after 1.0 changing the type of
every id is a break of every signature that holds one.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Choosing between class and struct](https://learn.microsoft.com/dotnet/standard/design-guidelines/choosing-between-class-and-struct) (Framework Design Guidelines) | A struct for a small, immutable value that logically represents a single value | §1 |
| [Operator overloads](https://learn.microsoft.com/dotnet/standard/design-guidelines/operator-overloads) (Framework Design Guidelines) | Provide an implicit conversion only where it loses nothing and cannot throw; an explicit one otherwise | §2 |
| [`ISpanParsable<TSelf>`](https://learn.microsoft.com/dotnet/api/system.ispanparsable-1), [`IUtf8SpanFormattable`](https://learn.microsoft.com/dotnet/api/system.iutf8spanformattable) | The BCL's parse and format contracts, which the SDK's other value types implement (ADR 0018) | §1 |
| [How to write custom converters](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/converters-how-to) (System.Text.Json) | A `[JsonConverter]` on a type is used by the source generator, so it works under Native AOT | §3 |

## Decision

### 1. One struct for each API object's id

Each API object with a client has its id type, generated beside its records: `ZabbixHostId`, `ZabbixHostGroupId`,
`ZabbixItemId`, `ZabbixTriggerId`, and so on, named for the object's read model. Each is a `readonly record struct` over
one `ulong` (`Value`), nominal rather than positional, as an id has no parts to deconstruct, and implements
`IZabbixId<TSelf>`: `IEquatable<TSelf>`, `IComparable<TSelf>`, `ISpanParsable<TSelf>`, `ISpanFormattable` and
`IUtf8SpanFormattable`. `IZabbixId<TSelf>` extends the non-generic `IZabbixId`, whose `Value` is what code that takes any
id reads (a PowerShell binding, a log line). `ToString()` writes the decimal number, as Zabbix does. An object whose ids
are another's shares its type: a problem's id is a `ZabbixEventId`, as `problem.get` keys problems by their event.

### 2. Conversions

- **From `ulong`, implicit.** A number loses nothing as an id, and a literal reads as before: `zabbix.Hosts[10084]`,
  `HostIds = [10084, 10085]`.
- **To `ulong`, explicit** (`(ulong)hostId`, or `hostId.Value`). An id read from the server stays typed, so it cannot go
  where another object's id belongs without a cast that says so.
- **Between two ids, none.** `Hosts.DeleteAsync(groupId)` with a `ZabbixHostGroupId` no longer compiles.

### 3. Where the types apply

The generator types an id field by the object it refers to:

1. the object's own id (`hostid` on a host's records, requests and get), its `idField` where the overlay names one;
2. the reviewed references (`references` in `schema/overlay.json`): `hostid` names a host everywhere, a template's
   `groupid` a template group;
3. the reviewed id types (`idTypes` in `schema/overlay.json`), which name what `references` leaves out because no
   cmdlet resolves it by name: `itemid`, `eventid`, `maintenanceid`, `mediatypeid`, … (`ids`), and one record's fields
   whose wire name says no object, as `configuration.export`'s `options.hosts` (`fields`).

A link request, whose one field is the id of the record it links (`TemplateGroupRequest`, `{ "groupid": … }`), takes
that record's id type, so `Groups = [new(group)]` and `Groups = [groupId]` both stay typed.

An id that names none of these, such as a sub-object's own id (`operationid`, `widgetid`, a dashboard page's) or a
polymorphic one (`objectid`, `resourceid`), stays `ulong`: there is no object to name. Lists follow their element
(`IReadOnlyList<ZabbixHostId>`), and so do the client's verbs: `DeleteAsync(ZabbixHostId)`, `FindAsync(ZabbixHostId)`,
`CreateAsync` returning `Task<ZabbixHostId>`, the indexers, and the tree's nodes (`ZabbixHostNode.Id` is a
`ZabbixHostId?`).

On the wire an id is still the string Zabbix sends; `ZabbixIdJsonConverter<TId>` reads a number or a string and
writes the string. The PowerShell cmdlets keep `-Id` and the other id parameters as `ulong`, as a script writes them,
and convert: a piped record's typed id binds as its number, the commands write numbers where they wrote ids, and the
module's type data serializes an id as its text, so `Export-Clixml`, a job or a remoting session hands on `"10084"`.

## Consequences

- Passing one object's id where another's belongs is a compile error. A number from outside, from a file or a
  command line, converts implicitly; one read from the server keeps its type.
- Every signature that holds an id changes once, before 1.0. Code that held an id in a `ulong` variable compiles where
  the id goes in; code that read one into a `ulong` needs `var`, the id type, or `.Value`.
- The typed LINQ query (ADR 0032) takes its id types from the same fields, so `h.HostId == 10084` and
  `h.GroupIds.Contains(groupId)` are typed as well.
