<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0021. What the root namespace holds: what a caller names, and requests one level down

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amended by:** [0025](0025-review-of-the-finished-shape.md), for §3: the rule's test, and the testing package's verb.
- **Amends:** [0002](0002-package-ids.md) decision 3 and its 2026-11-03 amendment ("the package boundary is not a
  namespace boundary" stays; the root namespace gains a rule for what it holds)

## Context

This section describes the code as this record found it, before the decision.

[0002](0002-package-ids.md) put every package's public types in `Community.Zabbix`, with layers beneath it
(`Hosting`, `Diagnostics`, `Protocol`, `Listening`, `Connector`, `PowerShell`). It weighed the guideline on a company
prefix, and not the rule on how many types a main namespace holds.

At `ff8dd22`, `Zabbix.Api` declares 1,192 public types, all in `Community.Zabbix`: 419 `…Request`, 66 `…Parameters`,
78 `…Filter`, 55 `…Search`, 146 `…Fields`, 8 results, and about 417 records and enums. The other libraries add 291.
`using Community.Zabbix;` brings about 1,480 types into every file and every completion list.

Of those, 607 (the requests, parameters, filters and searches) are reached through a lambda or a target-typed `new`,
and a caller seldom names them:

```csharp
await zabbix.Hosts.CreateAsync("web-02", [linux], h => h.Tags = [("env", "prod")]);   // ZabbixHostCreateRequest, unnamed
var hosts = await zabbix.Hosts.ListAsync(q => q.Filter.Status = [ZabbixHostStatus.Enabled]);   // three more, unnamed
```

The documents name a request type 19 times (`new ZabbixItemTestRequest` 15 of them), and the PowerShell help and
examples 7 times as a cast (`[Community.Zabbix.ZabbixHostCreateRequest]`).

A namespace can't move after 1.0 without breaking every caller who names a type in it.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Azure SDK design guidelines for .NET](https://azure.github.io/azure-sdk/dotnet_introduction.html) (`dotnet-namespaces-*`, `dotnet-problems-too-many-types`) | Few types in the main namespace; models in a `.Models` namespace when there are many | §1 |
| [Framework design guidelines digest](https://github.com/dotnet/runtime/blob/main/docs/coding-guidelines/framework-design-guidelines-digest.md) | Each feature area has one obvious entry type a caller starts from | §1 |
| [Names of namespaces](https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-namespaces) | `<Company>.<Product>[.<Feature>][.<Subnamespace>]`; plural names where natural; a namespace doesn't share a name with a type in it | §1, §2 |
| [Framework design guidelines, extension methods](https://learn.microsoft.com/dotnet/standard/design-guidelines/extension-methods) | Extensions go in the namespace of the feature they belong to | §3 |
| [Options pattern guidance for library authors](https://learn.microsoft.com/dotnet/core/extensions/options-library-authors), "Namespace guidance" | Registration methods are named `Add{Service}`. Consider a namespace that clearly identifies the package; don't use `Microsoft.Extensions.DependencyInjection` in a package that isn't Microsoft's | §3 |
| [Breaking change rules](https://github.com/dotnet/runtime/blob/main/docs/coding-guidelines/breaking-change-rules.md) | Moving a type to another namespace breaks source and binaries | Consequences |

## Decision

### 1. The rule

- **`Community.Zabbix` holds what a caller names:** every component and client, its builder interface and builder, its
  options, its `Add…`, `Map…` and verb extensions, the typed values (`ZabbixItemKey`, `ZabbixPort`, …), the records a
  read returns, the enums, the `…Fields` catalogues, the exceptions and the resources.
- **A sub-namespace holds what a caller reaches through a lambda, a target-typed `new` or a handler's parameter,** and
  the layers an application doesn't use directly.
- A type that is both named often and reached through a lambda goes by the first: it stays in the root.

### 2. Requests, parameters, filters and searches move to `Community.Zabbix.Requests`

```csharp
namespace Community.Zabbix.Requests;

public sealed partial record ZabbixHostCreateRequest { /* … */ }
public sealed partial record ZabbixHostGetParameters { /* … */ }
public sealed partial record ZabbixHostFilter { /* … */ }
public sealed partial record ZabbixHostSearch { /* … */ }
```

- The generator writes every `…Request`, `…Parameters`, `…Filter` and `…Search` type into `Community.Zabbix.Requests`.
  None had a hand-written partial when this record was written; the clients' hand-written partials that build requests add the `using`.
- Call sites that pass a lambda or a target-typed `new` don't change. A caller who names a request adds
  `using Community.Zabbix.Requests;`.
- The read records, their enums, the `…Fields` catalogues and the eight result types stay in the root: a caller names
  them in a declaration (`IReadOnlyList<ZabbixHost> hosts`) and in an output list.
- `Requests` is plural and names no type, so it meets the namespace guideline.
- The PowerShell modules add no type accelerator. The help and the examples cast with the full name:
  `[Community.Zabbix.Requests.ZabbixHostCreateRequest]@{ host = 'web-02' }`.

### 3. The sub-namespaces that exist, checked against the rule

| Namespace | Holds | Under the rule |
| --- | --- | --- |
| `Community.Zabbix.Listening` | The listener's request and conversation types | Stays, with only the two handler types; [0019](0019-listening.md) §3 moves the five types a caller constructs to the root |
| `Community.Zabbix.Connector` | The connector's parsing and records | The records a handler receives stay; `MapZabbixConnector` is in the root since [0017](0017-host-entry-points.md) §4 |
| `Community.Zabbix.Hosting`, `.Protocol`, `.Diagnostics`, `.Items`, `.Proxy`, `.Storage`, `.DotNet` | Layers below the components | Stay; a public type a caller names in an ordinary program moves to the root, found by the test below |
| `Community.Zabbix.PowerShell…` | The modules' assemblies | Unchanged: a script names cmdlets, not namespaces |

Every `Add…`, `Map…`, `CreateBuilder` and verb extension class is in the root, whatever package it comes from.

*Amended by [0025](0025-review-of-the-finished-shape.md) §1:* ADR 0021's rule is held by `Every_type_a_caller_names_is_in_the_root_namespace`: outside the root there is no public exception, extension class or class of constants, and no type that a root entry point's parameters, a handler's parameters and result, or their type arguments make a caller write; `Community.Zabbix.Listening` holds no public type, and `.Hosting`, `.Protocol`, `.Items`, `.Proxy` and `.Connector` are layers a caller opts into with a `using`. Every verb extension class is in the root, except the testing package, whose `UseFakeApi` stays with its fakes in `Community.Zabbix.Testing`, as ADR 0022 §3 sketched.

## Rejected

- **A: every generated type into `Community.Zabbix.Models`.** It meets Azure's rule most literally, but nearly every
  file that reads a host then needs a second `using`, for `ZabbixHost` and `ZabbixHostStatus`. The rule here keeps the
  types a caller names where the first `using` reaches them.
- **C: keep one namespace, and record the Azure rule as weighed.** It costs nothing now, and leaves 607 types a caller
  seldom names in every completion list for good, since a namespace can't move after 1.0.
- **`Community.Zabbix.Api` for the requests.** It is also an assembly's name, and that assembly's other public types
  (`ZabbixApiMethod`, the read records) stay in the root; one name meaning two things misleads.
- **Moving the `…Fields` catalogues too.** They are named at every call that lists an output
  (`q.Output = [ZabbixHostFields.HostId]`).
- **Type accelerators for the casts in the help.** An accelerator is process-wide state that outlives the module, and
  it is added through reflection on an engine type that isn't public API. Seven casts don't need one.

## Consequences

- Breaking in namespace only, for the 607 moved types. Callers that use a lambda or a target-typed `new` compile
  unchanged; those that name a request add one `using`.
- The PowerShell help's and examples' casts become `[Community.Zabbix.Requests.ZabbixHostCreateRequest]`.
- `docs/design/decisions.md` gains the rule, and the guides that name a request add the `using`.
