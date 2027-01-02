<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Analyzer diagnostics

`Community.Zabbix.Api` ships an analyzer that checks your code against the Zabbix server you talk to, as the .NET
platform compatibility analyzer ([CA1416](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1416))
checks it against an operating system. Name the server's version in the project file:

```xml
<PropertyGroup>
  <ZabbixServerVersion>7.0</ZabbixServerVersion>
</PropertyGroup>
```

With no `ZabbixServerVersion` nothing is checked; the SDK still refuses a call the connected server can't serve with a
`ZabbixVersionException`, before sending. The release table is `src/Zabbix.Analyzers/AnalyzerReleases.Unshipped.md`.

## ZBX2001

**A member arrived in a later Zabbix version than the project targets** (warning). The member, or the type it belongs to,
carries `[ZabbixSupported("8.0")]` and the project targets an older server:

```text
warning ZBX2001: 'ZabbixHost.Field' needs Zabbix 8.0 or later; this project targets Zabbix 7.0 (ZabbixServerVersion)
```

Raise `ZabbixServerVersion` when every server you talk to is that new. When only some code paths reach a newer
server, mark the calling method or type with the same attribute; the analyzer then trusts it, as CA1416 trusts
`[SupportedOSPlatform]`:

```csharp
[ZabbixSupported("8.0")]
static Task UseTheNewApiAsync(ZabbixClient client, CancellationToken cancellationToken)
    => Task.CompletedTask; // here, members that arrived in 8.0 raise no ZBX2001
```

## ZBX2002

**A member is gone in the Zabbix version the project targets** (warning). The member carries
`[ZabbixUnsupported("7.4")]` and the project targets that version or later. The message names what to use instead when
there is something. Code that only runs against older servers says so with `[ZabbixUnsupported]` of the same version.

## ZBX2003

**ZabbixServerVersion is not a Zabbix version** (warning). Write `major.minor`, such as `7.0` or `8.0` (a patch, `8.0.3`,
is ignored). Nothing is checked until it reads.

## ZBX2004

**A query's tag conditions can't be sent in one Zabbix get** (warning). This rule needs no `ZabbixServerVersion`: it
reads a LINQ `Where` on any Zabbix client. A tag filter has one evaluation type for the whole get, so Zabbix takes tags
ANDed with each other, one tag's conditions ORed, or everything ORed, and nothing else. A condition outside those
shapes type-checks, and `Where` throws an `ArgumentException` when it runs
([ADR 0032, section 5](adr/0032-typed-linq-query.md)). The analyzer reports it where it is written, with the same reason:

```csharp
zabbix.Hosts.Where(h => h.Tags["env"] == "prod" || h.Tags["env"] != "test");
```

```text
warning ZBX2004: Zabbix's tag filter ORs only what a tag has or matches: '||' with '!=', DoesNotContain, DoesNotExist or an '&&' inside can't be sent
```

| Written | Why it can't be sent | Write instead |
| --- | --- | --- |
| `Tags["env"] == "a" \|\| Tags["env"] != "b"`, or `\|\|` with `DoesNotContain` or `DoesNotExist()` | Zabbix ORs only what a tag has or matches | `&&`, or read the wider set and filter in .NET |
| `Tags["env"] == "a" && Tags["env"] == "b"` | One tag's positive conditions are ORed, never ANDed | `\|\|` for either value; `!=` and `DoesNotContain` may be ANDed with each other |
| `(Tags["env"] == "a" \|\| Tags["team"] == "b") && Tags["tier"] == "1"` | The get is And/Or or Or as a whole | Two reads, or filter in .NET |
| `Tags["env"].Exists()` beside another condition on `env` | `Exists()` overrides the other condition | Drop one of them |
| `Tags["env"].Contains("")` or `DoesNotContain("")` beside another tag condition | Zabbix reads an empty text as `Exists()` or `DoesNotExist()`, so the condition is refused | `Exists()` or `DoesNotExist()` |
| Two tag filters of one get (an APM get's resource attributes and span attributes) joined with `\|\|` | Separate tag filters are ANDed | `&&` |

The analyzer follows one expression: tag conditions joined by `&&` and `||`, with other conditions ANDed between them.
A tag's name is compared only when it is a constant. These stay run-time refusals: a condition held in a variable or
returned by a method, conditions in separate `Where` calls on one query (they are ANDed too), and the other shapes of
section 5 (one glue per get, one negation per get, a `*` in a search text, and `== ""`).

## ZBX2005

**A call added to a batch is made on another client** (warning). `ZabbixBatch.Add` gives its lambda a client that holds each
request for the batch. A call made on another client compiles, and is sent at once in a request of its own:

```csharp
await using ZabbixBatch batch = zabbix.CreateBatch();
batch.Add(_ => zabbix.Hosts.ListAsync());        // ZBX2005: sent at once, not with the batch
batch.Add(z => z.Hosts.ListAsync());             // held for the batch
```

```text
warning ZBX2005: 'zabbix' isn't the client the batch gives this lambda, so the call is sent on its own, at once: make it on the lambda's parameter
```

The rule also reports a service or a resource kept in a variable (`_ => hosts.ListAsync()`), when the lambda doesn't use its own
client. It doesn't follow a call into a method of your own.
