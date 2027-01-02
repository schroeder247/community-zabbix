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
ulong groupId = (await zabbix.HostGroups.ListAsync(q => q.Filter.Name = ["Linux"]))[0].GroupId!.Value;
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
| [`ISpanParsable<TSelf>`](https://learn.microsoft.com/dotnet/api/system.ispanparsable-1), [`IUtf8SpanParsable<TSelf>`](https://learn.microsoft.com/dotnet/api/system.iutf8spanparsable-1), [`IUtf8SpanFormattable`](https://learn.microsoft.com/dotnet/api/system.iutf8spanformattable) | The BCL's parse and format contracts, which the SDK's other value types implement (ADR 0018) | §1 |
| [How to write custom converters](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/converters-how-to) (System.Text.Json) | A `[JsonConverter]` on a type is used by the source generator, so it works under Native AOT | §3 |

## Decision

### 1. One struct for each API object's id

Each API object with a client has its id type, generated beside its records: `ZabbixHostId`, `ZabbixHostGroupId`,
`ZabbixItemId`, `ZabbixTriggerId`, and so on, named for the object's read model. Each is a `readonly record struct` over
one `ulong` (`Value`), nominal rather than positional, as an id has no parts to deconstruct, and implements
`IZabbixId<TSelf>`: `IEquatable<TSelf>`, `IComparable<TSelf>`, `ISpanParsable<TSelf>`, `ISpanFormattable`,
`IUtf8SpanParsable<TSelf>` and `IUtf8SpanFormattable`. `IZabbixId<TSelf>` extends the non-generic `IZabbixId`, whose `Value` is what code that takes any
id reads (a PowerShell binding, a log line). `ToString()` writes the decimal number, as Zabbix does. An object whose ids
are another's shares its type: a problem's id is a `ZabbixEventId`, as `problem.get` keys problems by their event.

### 2. Conversions

- **From `ulong`, implicit.** A number loses nothing as an id, and a literal reads as before: `zabbix.Hosts.ById(10084)`,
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

4. the parts (`idTypes.parts`): a part of an object that Zabbix keys by its own id but reads through its owner, such as
   an action's operation (`ZabbixActionOperationId`), a dashboard's page and widget, a map's element, link and shape (and an element's URL, a link's trigger), an
   HTTP test's step and a value map's mapping. 36 in all; each has its id type, though no client reads it alone.

An id whose object another field says (`objectid` beside `object`, an audit entry's `resourceid`, a page
target's `Id` beside its `Kind`) stays `ulong`: no one type names it. Typed accessors sit beside an event's and a
problem's (`ZabbixEvent.TriggerId`, `ZabbixProblem.ItemId`, …): each reads the id as its kind's type, and is `null` for
another kind. A map element needs none: the server names what it stands for by its own id field (`ZabbixMapElement.Elements`). A conformance test lists each
of these and fails when any other public member of any package, or any module parameter, holds a raw `ulong` id
(`DesignConformanceTests.Every_public_id_an_object_owns_is_its_objects_id_type`,
`ModuleShapeTests.Every_module_id_an_object_owns_is_its_objects_id_type`). Lists follow their element
(`IReadOnlyList<ZabbixHostId>`), and so do the client's verbs: `DeleteAsync(ZabbixHostId)`, `FindAsync(ZabbixHostId)`,
`CreateAsync` returning `Task<ZabbixHostId>`, the `ById` methods, and the tree's resources (`ZabbixHostResource.Id` is a
`ZabbixHostId?`).

On the wire an id is still the string Zabbix sends; `ZabbixIdJsonConverter<TId>` reads a number or a string and
writes the string. The id types live in `Community.Zabbix.Abstractions`, so the wire, agent and proxy libraries use them
too: a proxy's configuration is keyed by `ZabbixHostId` and `ZabbixItemId`, and its history, task, discovery and
connector records carry typed ids. Those protocols write an id as a JSON number, as the server does, so their records
name `ZabbixIdNumberJsonConverter<TId>` on each id.

The PowerShell commands type `-Id` and the other id parameters the same way (`Get-ZbxHost -Id` takes `ZabbixHostId[]`).
PowerShell binds a number, a decimal text, an `Import-Csv` column and a piped record's typed id to it, through the id's
conversion from `ulong` and its `Parse`; an id of 0 is refused on the commands that change or remove objects. The
module's type data serializes an id as its text, so `Export-Clixml`, a job or a remoting session hands on `"10084"`.

## Consequences

- Passing one object's id where another's belongs is a compile error. A number from outside, from a file or a
  command line, converts implicitly; one read from the server keeps its type.
- Every signature that holds an id changes once, before 1.0. Code that held an id in a `ulong` variable compiles where
  the id goes in; code that read one into a `ulong` needs `var`, the id type, or `.Value`.
- The typed LINQ query (ADR 0032) takes its id types from the same fields, so `h.HostId == 10084` and
  `h.GroupIds.Contains(groupId)` are typed as well.
