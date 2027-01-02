<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# SDK API reference

Every public type of the .NET SDK, generated from its XML documentation. Use this reference to look up exactly what a
member takes, returns and throws. To learn how the pieces fit together, start with the
[guides](../docs/README.md) or a [learning path](../docs/README.md).

Most types are in one namespace, `Community.Zabbix`. The records you send to the API are in `Community.Zabbix.Requests`,
the test doubles are in `Community.Zabbix.Testing`, and the EF Core store is in `Community.Zabbix.Storage.EntityFrameworkCore`.

## Namespaces

| Namespace | What lives there |
| --- | --- |
| `Community.Zabbix` | Clients, builders, options, exceptions, typed IDs, value types, agents, proxies, listeners, stores, and telemetry constants |
| `Community.Zabbix.Requests` | Generated API request, get-parameter, filter, and search records |
| `Community.Zabbix.Testing` | `FakeZabbixApi`, `FakeZabbixServer`, and test helpers |
| `Community.Zabbix.Storage.EntityFrameworkCore` | EF Core durable and hybrid store implementation |
| `Community.Zabbix.Hosting` | Low-level host integration helpers (`ZabbixSendLoop`, item assignment) |
| `Community.Zabbix.Protocol` | Exchange options and wire-link types (`ZabbixWireLink`, `ZabbixExchangeOptions`) |
| `Community.Zabbix.Items` | Bundled item providers (CPU, file, filesystem, network, process, system, web) |
| `Community.Zabbix.Proxy` | Proxy protocol request, response, configuration, and uplink types |
| `Community.Zabbix.Connector` | Connector NDJSON feed, record, and event types |

## Packages

| Package | Primary role |
| --- | --- |
| `Community.Zabbix.Abstractions` | Shared value types, typed IDs, keys, exceptions, and `ZabbixApiErrorKind` |
| `Community.Zabbix.Api` | Generated API models, enums, requests, and typed query metadata |
| `Community.Zabbix.Sdk` | `ZabbixClient`, 68 sub-clients, LINQ queries, batching, tree resources, and watcher |
| `Community.Zabbix.Wire` | `ZabbixWireClient` for sender, agent-get, status, statistics, and queue protocols |
| `Community.Zabbix.Agent` | `ZabbixPushAgent`, `ZabbixActiveAgent`, file/hybrid stores, and bundled items |
| `Community.Zabbix.Proxy` | `ZabbixActiveProxy`, `ZabbixPassiveProxy`, `ZabbixPassiveAgent`, listeners, and connector endpoint |
| `Community.Zabbix.Agent.DotNet` | Exposes .NET runtime/application metrics as agent items |
| `Community.Zabbix.Agent.Plugins` | Loads item providers from plugin folders |
| `Community.Zabbix.Agent.Storage.EntityFrameworkCore` | EF Core durable store backend for agents and proxies |
| `Community.Zabbix.Testing` | `FakeZabbixApi` and API client test doubles |
| `Community.Zabbix.Testing.Server` | `FakeZabbixServer` for testing agents and proxies without Zabbix |

## Start with these types

| To | Start at | Package |
| --- | --- | --- |
| Read and change Zabbix through its API | [ZabbixClient](xref:Community.Zabbix.ZabbixClient) | `Community.Zabbix.Sdk` |
| Send values, read an agent's item, ask a server for its status | [ZabbixWireClient](xref:Community.Zabbix.ZabbixWireClient) | `Community.Zabbix.Wire` |
| Send your application's values on a schedule | [ZabbixPushAgent](xref:Community.Zabbix.ZabbixPushAgent) | `Community.Zabbix.Agent` |
| Answer the server's active checks with your own code | [ZabbixActiveAgent](xref:Community.Zabbix.ZabbixActiveAgent) | `Community.Zabbix.Agent` |
| Answer the server's polls | [ZabbixPassiveAgent](xref:Community.Zabbix.ZabbixPassiveAgent) | `Community.Zabbix.Proxy` |
| Run a proxy | [ZabbixActiveProxy](xref:Community.Zabbix.ZabbixActiveProxy), [ZabbixPassiveProxy](xref:Community.Zabbix.ZabbixPassiveProxy) | `Community.Zabbix.Proxy` |
| Take values that senders push to you | [ZabbixListener](xref:Community.Zabbix.ZabbixListener) | `Community.Zabbix.Proxy` |
| Test code that uses the SDK, with no server | [FakeZabbixApi](xref:Community.Zabbix.Testing.FakeZabbixApi), [FakeZabbixServer](xref:Community.Zabbix.Testing.FakeZabbixServer) | `Community.Zabbix.Testing` |

## The API client, by task

`ZabbixClient` has one client per API object: `zabbix.Hosts` is a
[ZabbixHostClient](xref:Community.Zabbix.ZabbixHostClient), `zabbix.Items` an
[ZabbixItemClient](xref:Community.Zabbix.ZabbixItemClient), and so on for all 68. Each method's page says what it does,
which API method it calls, and links that method's page in the Zabbix manual.

| To | Look at |
| --- | --- |
| Create a client with timeouts, retries, a proxy or logging | [ZabbixClientBuilder](xref:Community.Zabbix.ZabbixClientBuilder), [ZabbixClientOptions](xref:Community.Zabbix.ZabbixClientOptions) |
| Read objects with LINQ | [ZabbixQuery](xref:Community.Zabbix.ZabbixQuery%604), from `zabbix.Hosts.Where(…)`: `OrderBy`, `Take`, `Include`, `ToListAsync`, `CountAsync` |
| Choose which fields come back | The query's `Select`, which gives a [ZabbixProjection](xref:Community.Zabbix.ZabbixProjection%603) |
| Read more objects than fit in memory | `await foreach` over a query |
| Read one object | A client's `GetAsync` and `FindAsync`, such as [ZabbixHostClient](xref:Community.Zabbix.ZabbixHostClient)'s |
| Set the API's own parameters instead | A client's `ListAsync` with a lambda, [ZabbixOutput](xref:Community.Zabbix.ZabbixOutput), and each record's `Zabbix…Fields` class |
| Work with one host, its items and its latest values | [ZabbixHostResource](xref:Community.Zabbix.ZabbixHostResource), from `zabbix.Hosts.ByName("web-01")` |
| Watch new values as they arrive | [ZabbixWatcher](xref:Community.Zabbix.ZabbixWatcher), [ZabbixWatchPlan](xref:Community.Zabbix.ZabbixWatchPlan) |
| Send several calls in one request | [ZabbixBatch](xref:Community.Zabbix.ZabbixBatch) |
| Export and import configuration | [ZabbixConfigurationClient](xref:Community.Zabbix.ZabbixConfigurationClient) |
| Send values through the API | [ZabbixHistoryClient](xref:Community.Zabbix.ZabbixHistoryClient) |
| Handle errors | [ZabbixApiException](xref:Community.Zabbix.ZabbixApiException), [ZabbixNotFoundException](xref:Community.Zabbix.ZabbixNotFoundException), [ZabbixVersionException](xref:Community.Zabbix.ZabbixVersionException) |
| Write or read records as the API does | [ZabbixJson](xref:Community.Zabbix.ZabbixJson) |

## Values and items

| To | Look at |
| --- | --- |
| Declare an item's key once, with the type of its values | [ZabbixItemKey&lt;T&gt;](xref:Community.Zabbix.ZabbixItemKey%601) |
| Hold a value of any item, with its host, key and time | [ZabbixValue](xref:Community.Zabbix.ZabbixValue) |
| Answer item keys with your own code | [ZabbixItemProvider](xref:Community.Zabbix.ZabbixItemProvider) |
| Load an agent's item keys from a plugin | [ZabbixPluginEntry](xref:Community.Zabbix.ZabbixPluginEntry) |
| Keep unsent values until the server has them | [ZabbixStore&lt;T&gt;](xref:Community.Zabbix.ZabbixStore%601), [ZabbixMemoryStore&lt;T&gt;](xref:Community.Zabbix.ZabbixMemoryStore%601), [ZabbixEntityFrameworkStore&lt;T&gt;](xref:Community.Zabbix.Storage.EntityFrameworkCore.ZabbixEntityFrameworkStore%601) |
| Encrypt a connection with a pre-shared key or a certificate | [ZabbixTlsOptions](xref:Community.Zabbix.ZabbixTlsOptions) |

## Find the type for a Zabbix object

The API's objects map to types by name. For an object such as `host`:

| What | Type | Example |
| --- | --- | --- |
| The client | `Zabbix{Object}Client` | `ZabbixHostClient`, as `zabbix.Hosts` |
| What a get returns | `Zabbix{Object}` | `ZabbixHost` |
| A get's parameters | `Zabbix{Object}GetParameters`, in `Community.Zabbix.Requests` | `ZabbixHostGetParameters` |
| What a create or update takes | `Zabbix{Object}{Method}Request`, in `Community.Zabbix.Requests` | `ZabbixHostCreateRequest` |
| The fields an output, a select or a sort can name | `Zabbix{Object}Fields` | `ZabbixHostFields.VisibleName` |
| A field's set of values | An enum named for the field | `ZabbixHostStatus`, `ZabbixItemType`, `ZabbixSeverity` |

The name of a method's API call, such as `host.get`, is in its summary, so searching this reference for an API method
finds its SDK method.

For the PowerShell modules, see the command reference for
[Community.Zabbix](../docs/reference/Community.Zabbix/README.md),
[Community.Zabbix.Agent](../docs/reference/Community.Zabbix.Agent/README.md) and
[Community.Zabbix.Proxy](../docs/reference/Community.Zabbix.Proxy/README.md).
