<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0017. Every door a host offers: the host builder, HTTP, health checks and endpoints

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amended by:** [0025](0025-review-of-the-finished-shape.md), for §1: the clients' rows are `Zabbix:Clients:{name}` and `Zabbix:Client`, and the connector has a door.
- **Amends:** [0013](0013-builders-verbs-and-typed-values.md) §1 (a fourth way in, on the host builder) and §2 (the
  `On…` verbs gain a form that takes a service)

## Context

[0013](0013-builders-verbs-and-typed-values.md) gave every component the same three ways in: a constructor,
`CreateBuilder(…)` and `services.AddZabbix…(name)`. A review of the public surface against Microsoft's guidance for
library authors and against Microsoft's own libraries found the doors an ASP.NET Core or worker application expects
and doesn't find:

- Nothing extends `IHostApplicationBuilder`, so an application names its configuration section by hand, and nothing
  reads `ConnectionStrings:{name}`.
- A proxy, a client certificate or custom trust has no verb on the API client. The route that exists replaces the
  SDK's primary handler, which drops its connection lifetime while the handler's infinite lifetime stays: the client
  then stops following DNS.
- The agents and proxies ship health checks and the client doesn't. The shipped checks take `failureStatus` and
  don't report it.
- An application that puts a resilience handler on every `HttpClient` wraps the SDK's, outside the gate that keeps a
  write from being sent twice.
- `MapZabbixConnector` is a member of `Community.Zabbix.Connector.ZabbixConnectorFeed`, returns the interface and
  takes its options as an instance.
- A proxy's or a listener's handler can't take a service from the container, as an item's can.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Options pattern guidance for library authors](https://learn.microsoft.com/dotnet/core/extensions/options-library-authors) | A library outside Microsoft keeps its `Add…` methods out of the `Microsoft.Extensions.DependencyInjection` namespace; overloads take an `Action<TOptions>`, a configuration section, or a section path | §1, §2 |
| [.NET Aspire, client integrations](https://github.com/microsoft/aspire/blob/main/src/Components/README.md) | A client integration is one call on `IHostApplicationBuilder` that takes a name: it binds a section, reads `ConnectionStrings:{name}`, and adds a health check, on by default with a switch | §1, §3 |
| [System.ClientModel, configuration and dependency injection](https://github.com/Azure/azure-sdk-for-net/blob/main/sdk/core/System.ClientModel/src/docs/ConfigurationAndDependencyInjection.md) | `AddClient<TClient, TSettings>(this IHostApplicationBuilder host, string sectionName)` and a keyed twin | §1 |
| [IHttpClientFactory guidance](https://learn.microsoft.com/dotnet/core/extensions/httpclient-factory) | Two lifetimes exist: factory clients used briefly, or a long-lived client on a `SocketsHttpHandler` with `PooledConnectionLifetime`. A library doesn't depend on the factory's default primary handler | §2 |
| [Build resilient HTTP apps](https://learn.microsoft.com/dotnet/core/resilience/http-resilience) | The standard handler retries every HTTP method, and a client has one resilience handler: `RemoveAllResilienceHandlers` removes those the defaults added | §2 |
| [Health checks in ASP.NET Core](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks) | A library ships an `IHealthCheck` and an `IHealthChecksBuilder` extension with `name`, `failureStatus` and `tags`; a failing check reports `context.Registration.FailureStatus`. Checks run on every probe, so a check answers from what it already knows | §3 |
| [Routing in ASP.NET Core](https://learn.microsoft.com/aspnet/core/fundamentals/routing), guidance for library authors | A library adds endpoints with `Map…` on `IEndpointRouteBuilder`, returns a sealed type that implements `IEndpointConventionBuilder`, and never maps by default. Microsoft's own `Map…` methods throw naming the missing `Add…` | §4 |
| ASP.NET Core's `MapHub<T>`, `MapGrpcService<T>`, `MapHealthChecks` (dotnet/aspnetcore) | The extension classes are in the namespace a caller already imports, and a route pattern carries `[StringSyntax("Route")]` | §4 |

Aspire is read here for its conventions only. The SDK takes no Aspire dependency.

## Decision

### 1. A door on the host builder

Every `services.AddZabbix…(name)` has a twin on `IHostApplicationBuilder`, in the `Community.Zabbix` namespace, that
returns the same builder:

```csharp
builder.AddZabbixClient("prod");                       // IZabbixClientBuilder: the same verbs follow
builder.AddZabbixPushAgent("web-01").AddMeter("Orders");
```

- It binds the component's section of the `Zabbix` document under its name (`Zabbix:Servers:prod` for a client), bound
  and not copied, so a reload reaches the options monitor.
- It then applies `ConnectionStrings:{name}` where the component connects to one server: an absolute URL, or
  `Endpoint=…;ApiToken=…` for a client, and Zabbix's own `host:port` spelling, nodes separated by `;`, for a wire
  client, an agent or an active proxy.
- The verbs chained on the returned builder apply last.
- A component that ends with no server fails at start, naming both places it looked.
- A builder gains a section-path form, `BindConfiguration("Zabbix:Agents:web-01")`, read from the host's configuration.
- The packages reference `Microsoft.Extensions.Hosting.Abstractions` only. Telemetry stays the application's own
  `AddSource` and `AddMeter` lines with `ZabbixTelemetryNames`: the SDK references no OpenTelemetry package.

*Amended by [0025](0025-review-of-the-finished-shape.md) §8 and §6:* The API clients' row is `Zabbix:Clients:{name}`, not `Zabbix:Servers:{name}`, and the unnamed client's `Zabbix:Client`. `builder.AddZabbixConnector(name)` binds `Zabbix:Connectors:{name}`.

### 2. The client's HTTP

- The client keeps one long-lived `SocketsHttpHandler` with a pooled connection lifetime, and gains verbs that change
  that handler in place: `WithProxy(IWebProxy)`, `WithClientCertificate(X509Certificate2)` and
  `ConfigureSocketsHttpHandler(Action<SocketsHttpHandler>)`. `ConfigureHttpClientBuilder` stays for everything else,
  and its documentation says that a primary handler given there takes over connection lifetime and DNS.
- The client's registration removes the resilience handlers an application's `ConfigureHttpClientDefaults` added
  before it adds its own, so one handler decides what's sent again, behind the gate that reads the method. A test
  runs the client under such defaults.
- An endpoint parameter carries `[StringSyntax(StringSyntaxAttribute.Uri)]`.

### 3. Health checks

- The client gets `AddZabbixClient(this IHealthChecksBuilder, string clientName = "", string? name = null,
  HealthStatus? failureStatus = null, IEnumerable<string>? tags = null, TimeSpan? timeout = null)`, with the
  parameter order of the agents' checks. It answers from the client's own traffic, and probes only when the client has
  been idle, with `apiinfo.version`, which takes no credential and prolongs no session. A call the server refused for
  its credential (`NotAuthorized`, `SessionTerminated`) is a failure: the application can't use the client until the
  credential is replaced.
- Every check the SDK ships reports `context.Registration.FailureStatus` when it fails.
- A proxy's check reports the worse of its listener and its status, and a listener has a check of its own,
  `AddZabbixListener`.
- The host-builder door adds no health check by itself: an application adds checks where it adds its others.

### 4. Endpoints

- `MapZabbixConnector` moves to `ZabbixConnectorEndpointRouteBuilderExtensions` in the `Community.Zabbix` namespace.
  Its pattern carries `[StringSyntax("Route")]`, and it returns a sealed `ZabbixConnectorEndpointConventionBuilder`.
- `services.AddZabbixConnector(…)` registers the connector's options, named and reloadable, and `MapZabbixConnector`
  throws naming it when it's missing.
- The connector's options take the peers verbs a listener has (`AllowPeer`), inside `AddZabbixConnector(options => …)`.
- Beside the overload that writes to a `ChannelWriter<ZabbixConnectorRecord>`, an overload takes a handler, which may
  take a service from the request's scope.
- The SDK maps nothing by default.

### 5. Handlers that take a service

`OnTask`, `OnStatistics`, `OnQueue`, `OnConfiguration`, `OnRequest` and `AddProvider` gain the forms `AddItem` has: a
delegate whose first parameter is a service, resolved in a scope that ends asynchronously when the handler returns.

## Rejected

- **`Add…` in `Microsoft.Extensions.DependencyInjection` or `Microsoft.Extensions.Hosting`.** ASP.NET Core's own
  libraries do it for discoverability, and Microsoft's guidance for library authors asks packages outside Microsoft
  not to. One `using Community.Zabbix;` already brings every door.
- **A health check, tracing and metrics added by the host-builder door, with switches to turn them off.** That is
  Aspire's convention for its own integrations, which also own the application's telemetry pipeline. Here the
  application owns both.
- **Taking an `HttpClient` from the caller.** The client would no longer own its handler's lifetime, its redirect
  rule or its connection cap, and each of those is part of what keeps a credential and a write safe.

## Consequences

- Breaking: `MapZabbixConnector`'s class and return type change, and it needs `AddZabbixConnector`.
- `Zabbix.Sdk` references `Microsoft.Extensions.Hosting.Abstractions` and
  `Microsoft.Extensions.Diagnostics.HealthChecks`; the push-plane packages reference the former where they don't yet.
- The guides gain a host-builder section for each component, the client's guide a proxy and certificate section,
  and `samples/` a minimal API that takes a keyed client, maps the connector and reports health.
