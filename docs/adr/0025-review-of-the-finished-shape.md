<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0025. What the review of the finished shape changed

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amends:** [0006](0006-protocol-split.md) §2 (the tree has no public interfaces);
  [0013](0013-builders-verbs-and-typed-values.md) §2 (`OnRequest` and `OnConnection`);
  [0015](0015-dotnet-measures-as-items.md) §4 and [0024](0024-health-reports-and-telemetry.md) §1 (the verb is
  `AddHealthReports`); [0017](0017-host-entry-points.md) §1 (the clients' rows, the connector's door);
  [0019](0019-listening.md) §1 (an active proxy's trapper is off until asked for); [0020](0020-start-without-the-server.md)
  §1 (a proxy's trapper opens with the start when it has one); [0021](0021-namespaces.md) §3 (the rule's test, the
  testing package); [0023](0023-powershell-round-2.md) §3, §4, §5 and its bases (sessions, the watch job, `-Key`, closed
  bases); [0024](0024-health-reports-and-telemetry.md) §2 and §4 (telemetry names, the wire's method, the listener's tags)

## Context

Records 0017 to 0024 gave the SDK the shape it should keep at 1.0. Once they were built, the public surface was read
again as a whole, in four parts: the API client, the push plane (wire, agents, proxies, listeners), the PowerShell
modules, and what cuts across them (namespaces, spellings, telemetry, packaging). Each part was read against
Microsoft's guidance for library authors, Microsoft's own libraries, the OpenTelemetry conventions and the Zabbix
sources, and against these records. Nothing was run; every finding cites the file and line it read.

The reading found 47 things: 14 of shape (a type, a name or a signature that freezes at 1.0), 8 defects and 25 points
of polish. What matters for the record:

- ADR 0021's rule had no test, and types a caller must name were still in layer namespaces.
- The health-check extensions took different parameter lists, the API client's check reported an expired token as
  healthy after 30 seconds, and the agents' builders had an `AddHealthChecks` that did the reverse of Microsoft's.
- The watcher was an interface that had to grow; a failed poll's exception was lost; a watch job never ended `Failed`.
- Some exceptions took a datum first and the message second, and two constructors differed only where `null` binds both.
- A wire request's name went unbounded onto a metric; telemetry names were internal constants; the listener lacked
  Kestrel's tags.
- `OnRequest` had two contracts under one name; an active proxy opened a trapper nobody asked for.
- The cmdlet bases were an undeclared public extension point; a handler's key name and an item key shared `-Key`; the
  copy commands merged several sources into one copy; some `-Session` parameters didn't take the pipeline.
- One concept had several spellings: `document` and `settings` for a configuration, `hostName` for a component's name,
  `Time`, `At` and `Stored` for instants, `Servers` for the API clients' map.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Names of namespaces](https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-namespaces) (Framework Design Guidelines) | Organize the hierarchy of namespaces around groups of related technologies; infrastructure namespaces are rarely imported in common applications | §1 |
| [Health checks in ASP.NET Core](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks) | A library's extension takes its own data, then an optional `name`, an optional `failureStatus` and optional `tags`; a failing check returns `context.Registration.FailureStatus` | §2 |
| [`HealthChecksBuilderDelegateExtensions.cs`](https://raw.githubusercontent.com/dotnet/aspnetcore/main/src/HealthChecks/HealthChecks/src/DependencyInjection/HealthChecksBuilderDelegateExtensions.cs) (dotnet/aspnetcore) | `AddCheck(name, check, tags = null, timeout = default)`: `timeout` follows `tags` | §2 |
| [Interface design](https://learn.microsoft.com/dotnet/standard/design-guidelines/interface) (Framework Design Guidelines) | Do not add members to an interface that has shipped; in general, choose classes rather than interfaces in reusable libraries | §3 |
| [Unit testing and mocking with the Azure SDK](https://learn.microsoft.com/dotnet/azure/sdk/unit-testing-mocking) | Each client offers a protected constructor for inheritance in tests, and all public client members are virtual | §3 |
| [`JobState`](https://learn.microsoft.com/dotnet/api/system.management.automation.jobstate) | `Failed`: an error was encountered while the job ran; `Stopped`: the job was cancelled | §3 |
| [Framework design guidelines digest](https://github.com/dotnet/runtime/blob/main/docs/coding-guidelines/framework-design-guidelines-digest.md) (dotnet/runtime) | Be consistent in the ordering and naming of parameters; related overloads keep one parameter order; exception messages are clear and actionable | §4, §8 |
| [JSON-RPC semantic conventions, v1.45.0](https://github.com/open-telemetry/semantic-conventions/blob/v1.45.0/docs/rpc/json-rpc.md) | An instrumentation that turns a method into `_OTHER` must set `rpc.method_original` to the original | §5 |
| [Kestrel metrics](https://raw.githubusercontent.com/open-telemetry/semantic-conventions/main/docs/dotnet/dotnet-kestrel-metrics.md) (semantic conventions) | `kestrel.connection.duration` and `kestrel.tls_handshake.duration` recommend `network.type` and `tls.protocol.version` | §5 |
| [Strongly encouraged development guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/strongly-encouraged-development-guidelines) (PowerShell) | Every parameter set has a parameter that takes pipeline input; a parameter used by several cmdlets keeps one type | §7 |
| [.NET Aspire, client integrations](https://github.com/microsoft/aspire/blob/main/src/Components/README.md) | An integration has an `Add…` extension on `IHostApplicationBuilder` and a constant section name; a named instance reads a section under it | §8 |

## Decision

### 1. Namespaces: ADR 0021's rule has its test

- `Every_type_a_caller_names_is_in_the_root_namespace` holds the rule: outside `Community.Zabbix` (and `.Requests`)
  there is no public exception, extension class or class of constants, and no type that a root entry point's
  parameters, a handler's parameters and result, or their type arguments make a caller write.
- The rule also reads what a root type a caller builds takes in its public constructors and settable properties, with
  their type arguments. By it `ZabbixSendProgress`, `ZabbixSendOutcome` and the proxy page's row types are in the root
  too, beside `ZabbixTelemetryNames`, the proxy's task, configuration, statistics and discovery types, the listener's
  request and conversation, the connector's options and record, the component health check and the stores.
- `Community.Zabbix.Listening` holds no public type. `.Hosting`, `.Protocol`, `.Items`, `.Proxy` and `.Connector` are
  layers a caller opts into with a `using`.
- The verb test also reads verbs on a generic `TBuilder` receiver.
- One reviewed exception: the testing package keeps `UseFakeApi` with its fakes in `Community.Zabbix.Testing`, as
  Microsoft's testing packages keep theirs in a `.Testing` namespace.
- A document test refuses a `using Community.Zabbix.<Sub>;` in a guide or sample that uses no type of that namespace.

The review proposed a rule over signatures only; constructors and settable properties were added when a caller
building a progress report or a proxy page still had to import a layer.

### 2. Health checks

- Every `IHealthChecksBuilder` extension takes `name`, `failureStatus`, `tags`, `timeout` after its component's name,
  all optional, then `configure` where the component has thresholds. The API client's check keeps its component name
  optional, since the unnamed client is the common case.
- The API client's check holds a refused credential (an expired or unknown token, a refused login or second factor, a
  terminated session) as a failure until a later call with the credential succeeds. The idle probe stays
  `apiinfo.version`, which sends no credential and never clears it. The review proposed probing with
  `user.checkAuthentication`; that sends the credential on every idle probe and prolongs a session, so it was not built.
- The agents' builders turn the application's health reports into items with `AddHealthReports`, not
  `AddHealthChecks`, which on a service collection registers checks.

### 3. The watcher is a class

- `Watch` returns `ZabbixWatcher`, an abstract class with a protected constructor. Its members are abstract: none has a
  useful default, and a member added later can be virtual with one. The review proposed a concrete class with virtual
  members; abstract keeps a test's subclass honest about every member.
- `IZabbixNode`, `IZabbixReadable` and `IZabbixWatchable` are deleted, not made internal: nothing consumed them, and
  internal interfaces under public virtual members fail CA2119. Reads and `Watch` are virtual members of `ZabbixResource`
  and `ZabbixClient`.
- `LastPollFailure` keeps the latest failed tick's exception until a tick succeeds. It is written before
  `FailedPollCount` counts the failure, so a reader that sees the count move sees the failure.
- `ZabbixWatchJob` derives from `Job2`, because only `Job2` may set a state with its reason. A watch whose reader fails
  ends `Failed` with the exception as `JobStateInfo.Reason`; a failed read is an error record that carries the read's
  own exception and category.
- `Start-ZbxWatch` takes `-MaxItems`, `-RefreshInterval` and `-AllowedLateness`. Not `-Plan`: a hashtable doesn't bind
  to the record. Not `-FullMode`: the job's own output always sheds the oldest, so a second policy would conflict.

### 4. Exceptions take their message first

- An exception's constructors take its message as their first text, and no two of them differ only by one
  reference-typed parameter in the same place.
- Data that would put another text first is a public static factory named `For…`:
  `ZabbixNotFoundException.ForName` and `ForId`, `ZabbixServerRefusedException.ForRequest`,
  `ZabbixTrapperRefusedException.ForResponse`, `ZabbixAgentRefusedException.ForKey`,
  `ZabbixItemNotSupportedException.ForKey`, `ZabbixSenderCanceledException.ForBatch`,
  `ZabbixSenderIncompleteException.ForBatch`, `ZabbixProxyRefusedException.ForRequest` and the module's
  `ZabbixParameterException.ForParameter`.
- `ZabbixVersionException`'s reason with a version is `(string? message, Version serverVersion, Exception? innerException)`.
  The review proposed `(Version, string)`, which would differ from `(Version, ZabbixApiField)` only in one
  reference-typed place.
- The standard constructors' `message` and `innerException` are nullable, as `System.Exception`'s are.
- `Exception_constructors_take_the_message_first_and_never_differ_by_one_nullable_place` holds every library, and a
  module test holds the three module assemblies.

### 5. Telemetry

- Every instrument, `zabbix.` tag, span event and fixed span name is a public constant of `ZabbixTelemetryNames`
  (`Instruments`, `Tags`, `Events`, `Spans`) in `Community.Zabbix`. Each layer's telemetry reads them, the PublicAPI
  files record their values, and a conformance test holds the instruments the layers create to `Instruments`. The
  samples and guides use them.
- A server-wire request outside the protocol's list is `rpc.method` = `_OTHER` on the duration, and the span is named
  `zabbix` with the caller's text as `rpc.method_original`, as the API client does.
- The listener's connection instruments carry `network.type`, and certificate connections' durations
  `tls.protocol.version`, as Kestrel's do; an IPv4-mapped address counts as `ipv4`.
- Every activity source and meter carries its library's version.
- A counter keeps the conventions' plural beside its singular span event: `zabbix.wire.failovers` (unit `{failover}`)
  and the event `zabbix.wire.failover`. The review proposed one singular name; the conventions' naming page asks a
  counter of a non-unit to be plural and lets a metric and an event share a stem.
- A history page's row count is on its span only, not on `zabbix.tree.operation.duration`, where it made a series per
  page size.

### 6. Proxies and listeners

- A listener's builder answers a request with `OnRequest` (one frame in, one out) and a connection with `OnConnection`
  (a conversation of several frames).
- An active proxy opens its trapper only when a `Listen…` verb on its builder, or `UseTrapper = true` (a row's
  `UseTrapper` key), asks for one. A passive proxy always opens it, whatever `UseTrapper` says. The review kept the
  default `true`; ADR 0019 already said off until asked, and that wins. A trapper asked for without an allowed peer fails
  at start, naming `AllowPeer` and `UseTrapper`.
- The connector has two doors on the host builder: `builder.AddZabbixConnector()` binds `Zabbix:Connector`, and
  `builder.AddZabbixConnector(name)` binds `Zabbix:Connectors:{name}`. A connector has no builder, so both return the
  host's builder.
- `BindConfiguration(path)` on a builder whose container has no `IConfiguration`, such as a `CreateBuilder`'s, throws at the call,
  naming `Bind(section)`. That holds for every component, the API client included.

### 7. PowerShell

- The cmdlet base classes are public with `private protected` constructors and machinery; only their parameters are
  API. The generated commands override them as `private protected` too.
- `-Key` has one type, `ZabbixItemKey`, on every command but `New-ZbxNetworkDiscoveryCheck`'s OID. A handler's key
  name is `-KeyName`, with no `-Key` alias: the module's alias rule refuses a former spelling, and nothing has shipped.
  `Port`, `InterfacePort` and `Timeout` stay on the reviewed list: the API's macro-taking `ZabbixPort` and
  `ZabbixDuration` beside a listener's port number and a command's wait.
- `Copy-ZbxHost` and `Copy-ZbxTemplate` call the SDK's copy (`ZabbixHostResource.CopyAsync`, the new
  `ZabbixTemplateClient.CopyAsync`) and refuse a second source for one `-NewName`.
- Every `-Session` takes the session by value, never by property name. `Test-ZbxAgentItem`'s optional `-Session` is
  the exception: its pipeline carries keys.

### 8. One spelling per concept

- A method that navigates a configuration takes `configuration`; a component's own section is `section`.
- A component is `name` on `CreateBuilder` and on its doors.
- An instant of Zabbix's is `Clock`, any other `Timestamp`.
- The API clients' map is `Zabbix:Clients`; the unnamed client's row is `Zabbix:Client`, beside it. The unnamed wire
  client's row is `Zabbix:WireClient`, beside `Zabbix:WireClients`, and its connection string `ConnectionStrings:ZabbixWire`,
  since `ConnectionStrings:Zabbix` is the API client's URL. The review left the unnamed rows to the build: they follow
  the map's spelling, singular.
- A `Parse` that refuses text throws `FormatException`; a JSON document's throws `JsonException`.
- `DesignConformanceTests.Spellings.cs` holds the parameter names, the instants and `Parse`.

## Rejected

- **A concrete watcher with virtual members.** Every member would need a default that means nothing.
- **Internal tree interfaces.** CA2119 refuses them under public virtual members, and nothing used them.
- **`-Key` as an alias of `-KeyName`.** An alias for a former spelling hides the change the type made.
- **Probing the API client's health with the credential.** It extends the session it reports on.
- **Singular counter names.** The conventions ask for the plural.
- **Keeping `Zabbix:Server` for the unnamed client.** It would be the one row named after the server, not the client.

## Consequences

Every break, for C#:

- `IZabbixWatcher`, `IZabbixNode`, `IZabbixReadable` and `IZabbixWatchable` are gone; `Watch` returns `ZabbixWatcher`.
- Types move to `Community.Zabbix` from `.Diagnostics`, `.Proxy`, `.Listening`, `.Connector`, `.Hosting`, `.Protocol`
  and `.Storage`.
- `AddHealthChecks()` on an agent's builder is `AddHealthReports()`; the health-check extensions gain `timeout`, which
  moves `configure` one place right.
- The exceptions' data constructors are `For…` factories; `ZabbixVersionException(string, Version)` is
  `(string?, Version, Exception?)`.
- A server-wire request the protocol doesn't know records `_OTHER`; the listener's instruments gain tags; a history
  page's duration loses its row count.
- `OnRequest(conversation)` is `OnConnection`; `UseTrapper` is `false` by default.
- `ZabbixValue.Time` and `ZabbixSample<T>.Time` are `Clock`, `ZabbixSendProgress.At` and `ZabbixStoreEntry<T>.Stored`
  are `Timestamp`; `document` and `settings` parameters are `configuration` or `section`; `CreateBuilder(hostName)` is
  `CreateBuilder(name)`; `ZabbixConfigurationSections.Servers` is `Clients`, so a row is `Zabbix:Clients:{name}`;
  `ZabbixEndPoint.Parse` throws `FormatException`.

For scripts:

- `New-`, `Register-` and `Unregister-ZbxAgentHandler -Key` is `-KeyName`; `ZabbixAgentHostItemStatus.Key` is a
  `ZabbixItemKey`; `Unregister-ZbxAgentHandler` no longer takes key names by value.
- `-InterfaceId` is `-Interface` (with the old name as an alias).
- `Copy-ZbxHost` and `Copy-ZbxTemplate` copy one source per `-NewName`.
- `ZabbixWatchJob` derives from `Job2`; a watch whose reader fails ends `Failed`.
- No code outside the modules can derive from the cmdlet bases.

Also:

- The API client names itself in `User-Agent`; the option is `ApplicationName`, verb `WithApplicationName`, not
  `UserAgentApplicationId`, because a public `…Id` is a `ulong` in this SDK.
- Each change has a conformance test, so a later change that undoes one fails the build's tests.
- Nothing has shipped: every break lands before 1.0.
