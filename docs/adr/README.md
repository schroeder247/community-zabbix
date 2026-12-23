<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Architecture decision records

An architecture decision record (ADR) is a short document that records one decision that shapes the repository or the
design — its context, the decision itself, and its consequences — so a later reader can see why things are the way they
are without reconstructing the discussion. ADRs are numbered in the order they are written (`0001-…`, `0002-…`), four
digits and a kebab-case title; a number is never reused. An accepted ADR is not rewritten: a later decision that changes
it is a new ADR whose status says which one it supersedes, and the old one's status is changed to "Superseded by NNNN".

An ADR yields to Microsoft's published guidance: where a decision here disagrees with the Framework Design Guidelines,
the library guidance, the Microsoft.Extensions documentation or the PowerShell cmdlet development guidelines, the
guidance wins, and the ADR gains a dated amendment that cites it ([the precedence rule](../design/decisions.md#precedence)).

| ADR | Decision |
| --- | --- |
| [0001](0001-repository-layout.md) | The SDK is the repository root, a standard .NET layout; an earlier, unreleased line is archived outside it. |
| [0002](0002-package-ids.md) | The packages, their assemblies and the root namespace are the `Community.Zabbix.*` family (amended). |
| [0003](0003-powershell-module-split.md) | The PowerShell surface is three modules, `Community.Zabbix`, `Community.Zabbix.Agent` and `Community.Zabbix.Proxy` (amended); the two siblings require `Community.Zabbix`. |
| [0004](0004-conventions.md) | The tree follows Microsoft's own repository conventions, each rule held by the build or a test. |
| [0005](0005-documentation-set.md) | The documentation is written for users; the engineering record is kept out of the tree, in the maintainer's archive (amended). |
| [0006](0006-protocol-split.md) | One package per protocol, one identity with two views, `Zabbix.Data` reserved, and the Zabbix sources pinned. |
| [0007](0007-container-free-runners.md) | Every entry point works without a container: clients that ask only for what connecting needs, and a `ZabbixRunner` for the hosted components. Superseded in part by [0010](0010-agent-proxy-client-classes.md) (§3 to §5). |
| [0008](0008-item-providers-and-plugins.md) | Agents answer keys from item providers: a contract in `Zabbix.Abstractions`, providers registered from code, and plugins loaded from a folder the configuration names. |
| [0009](0009-bundled-items.md) | Agents answer Zabbix's own keys out of the box, from the .NET libraries, the OS's own files and a short list of documented OS calls, below every other key, with Zabbix's `AllowKey` and `DenyKey` rules. |
| [0010](0010-agent-proxy-client-classes.md) | Clients, agents and proxies are classes you construct: one lifecycle (`ZabbixComponent`), one table of keys (`Items`), registrations that call the constructors, and what a reader names in the root namespace. |
| [0011](0011-documentation-structure.md) | The documentation follows Microsoft's structure and voice: the README's sections, guides as tasks, `samples/`, and tests that compile every sample and resolve every link |
| [0012](0012-typed-bcl-fluent-api.md) | The public API is typed, built on the BCL, and fluent: `ZabbixItem<T>`, `AddMeter`, BCL types at the surface, and a fluent generated API |
| [0013](0013-builders-verbs-and-typed-values.md) | One builder shape for every component, one meaning per verb, delegates and generics for items, lambdas for writes, and types for what was text |
| [0014](0014-connection-resilience.md) | Connections to a server retry on Polly pipelines: failover inside an attempt, retry around it, and a committed write never sent twice |
| [0015](0015-dotnet-measures-as-items.md) | What .NET already measures becomes items: meters (histograms included), health checks, the runtime, ADO.NET databases, and Zabbix's own keys from packages |
| [0016](0016-dotnet-application-monitoring.md) | .NET applications are monitored as Zabbix monitors Java: an agent attaches over the diagnostics port, one template discovers each application, and keys follow .NET's own names |
| [0017](0017-host-entry-points.md) | Every door a host offers: a twin of each registration on the host builder, verbs for the client's proxy and certificate, a health check for the client, `MapZabbixConnector` in ASP.NET Core's shape, and handlers that take a service |
| [0018](0018-typed-values.md) | Typed values that freeze at 1.0: one parsing and formatting contract, the one `IPAddress` has; `default` decided for every struct; facts as nominal records; `history.push` takes values; nodes by name; `EnumerateAsync` where the API has a moving filter; weekday and month flags |
| [0019](0019-listening.md) | Where a component listens: Kestrel's `Listen…` verbs on every builder that accepts connections, a push agent's trapper as a nested builder, and the listener's entry types in the root namespace |
| [0020](0020-start-without-the-server.md) | A start that doesn't wait on the Zabbix server: the first exchange is the loop's first turn, `WaitForServerAtStart` for who needs the old order, and readiness in the health check |
| [0021](0021-namespaces.md) | The root namespace holds what a caller names; requests, parameters, filters and searches move to `Community.Zabbix.Requests` |
| [0022](0022-testing.md) | Testing code that uses the SDK: a guide and a sample first, every exception and result buildable, then `Community.Zabbix.Testing` |
| [0023](0023-powershell-round-2.md) | The modules before 1.0: owners by name, id or object; the module's logic in the SDK; sessions by object; a watch as a job; grammar parameters typed |
| [0024](0024-health-reports-and-telemetry.md) | Health reports as items, the listener's connection instruments shaped like Kestrel's, registrations that register what they use, and the API's telemetry to the JSON-RPC convention |
| [0025](0025-review-of-the-finished-shape.md) | What the review of the finished shape changed: the namespace rule's test, one health-check parameter list, the watcher as a class, exceptions that take their message first, telemetry names as constants, `OnConnection`, closed cmdlet bases, one spelling per concept |
| [0026](0026-agent-configuration-file-source.md) | A Zabbix agent's configuration file as a configuration source: `AddZabbixAgentFile` reads `zabbix_agentd.conf` and `zabbix_agent2.conf` as the agents do into the agents' rows, the last of a repeated parameter wins and an unknown one is refused |
| [0027](0027-json-rpc-batch.md) | A JSON-RPC batch on the API client: Zabbix runs an array of calls, each in its own transaction, so `CreateBatch` sends typed calls in one request and each reads its own result or error, matched by id |
| [0028](0028-module-load-context.md) | A load context of the module's own: the OTLP export and the OpenTelemetry SDK load apart, from the module folder's `dependencies/`; the SDK's types, what their public members take and what the SDK's assemblies reference stay in the default context, where a script's type names resolve |
| [0029](0029-target-frameworks.md) | The newest LTS and the newest STS: every package builds for `net10.0` and `net11.0` with one public API, the suites run on both, the modules and samples stay on the LTS, the build moves to the .NET 11 SDK, and the `net11.0` build takes what .NET 11 does better |
| [0030](0030-learning-paths.md) | Two learning paths over the same pages: one for .NET developers and one for PowerShell administrators, after shared Zabbix concepts and a lab server, each level a list of what to learn, read, try, and check, and the PowerShell path free of C# |
| [0031](0031-human-centred-views.md) | Views for a person, data on the object: no view shows an id, a hash or a secret; a table leads with the name; a row the server keys by id carries the name; a record names the object it belongs to; every type a command writes has a view |
| [0032](0032-typed-linq-query.md) | A typed query over a get: LINQ's names on each client, a lambda per clause that sees only what the get can filter, search or sort, operators only where Zabbix has a meaning for them, and the rest a compile error |
| [0033](0033-enumerate-by-ids.md) | `EnumerateAsync` on every get with ids: a first page of 5,000, and when it is full the ids, in the caller's sort and limit, then the rest 5,000 ids a page, so 48 more list reads stream as the four with a cursor do |
| [0034](0034-typed-ids.md) | An id says which object it names: one id type per API object (`ZabbixHostId`), implicit from `ulong`, explicit back, none between two; the module's ids stay numbers |
| [0035](0035-documentation-structure.md) | One site, two learning paths of numbered chapters: `docs/start`, `docs/sdk`, `docs/powershell` and `docs/reference`, each chapter opening with why its part is included and what it can do, the README and the wiki pointing to the site (amended) |
| [0036](0036-readme-wiki-site.md) | One job each: the README introduces, the wiki answers one task or question at a time from pages kept in `docs/wiki/`, the site teaches and holds the reference |
| [0037](0037-advanced-guides.md) | Advanced guides beside the chapters: `docs/guides/` solves one real problem a page with several parts of the SDK, opening with why and when not to |
| [0038](0038-hybrid-store.md) | A hybrid store: memory in front of any durable store, as Zabbix's `ProxyBufferMode=hybrid`, with a file store of the SDK's own as the default disk half and no new dependency |
| [0039](0039-powershell-helpers-and-sessions.md) | A `New-` helper builds every part of a Zabbix object as a typed record, one for each piped object; one set of commands serves every kind of session, and one both kinds of proxy |
