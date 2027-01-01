<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0024. Health reports as items, and telemetry to the conventions

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amended by:** [0025](0025-review-of-the-finished-shape.md), for §1 (the verb is `AddHealthReports`), §2 (the listener's tags) and §4 (public names, the wire's method, versions, plurals).
- **Amends:** [0015](0015-dotnet-measures-as-items.md) §4 (what it left open: the active and passive agents' source of
  a report, an overall status key, the first report); [0006](0006-protocol-split.md) §2 (`Zabbix.Wire` takes the
  logging and metrics packages)

## Context

This section describes the code as this record found it, before the decision.

- **Health.** [0015](0015-dotnet-measures-as-items.md) §4 decided that `AddHealthChecks()` on an agent's builder
  exposes the application's health checks as items, `dotnet.health.*`, and that on the push agent it registers an
  `IHealthCheckPublisher`. It isn't built: no type in `src/` implements `IHealthCheckPublisher`, and the guide still says
  "a worker publishes them through an `IHealthCheckPublisher`". 0015 doesn't say where a polled key on the active or
  passive agent gets its report, and has no key for the report's overall status.
- **The listener's instruments.** The listener has `zabbix.listener.connection.duration`,
  `zabbix.listener.active_connections` and `zabbix.listener.rejected_connections`. It queues connections
  (`QueueLimit = MaxConcurrentConnections`) and does TLS handshakes of two kinds, and counts neither.
- **Registrations.** `AddZabbixWireClient` and `AddZabbixListener` read `ILoggerFactory`, `TimeProvider` and
  `IMeterFactory` with `GetService` and register none. Without a factory the wire falls back to a process-wide meter
  (`ZabbixWireTelemetry.Shared`), so two containers share one series. The agents' and proxies' registrations call
  `AddMetrics()` and `TryAddSingleton(TimeProvider.System)`.
- **The API's telemetry.** `ZabbixApiTelemetry` tags span and histogram with `rpc.system.name`, `rpc.method`,
  `server.address`, `server.port`, and a failure with `rpc.response.status_code`. `rpc.method` is the caller's string,
  so a raw call to any name becomes a metric dimension. `jsonrpc.protocol.version` and `jsonrpc.request.id` are never set.
  Its summary calls the RPC conventions "a release candidate".

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Health checks in ASP.NET Core](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks), "Health Check Publisher" | An `IHealthCheckPublisher` receives a `HealthReport` on a schedule (`HealthCheckPublisherOptions`: `Delay` 5 s, `Period` 30 s, `Timeout`, `Predicate`), for push-based monitoring systems. Checks otherwise run on every probe, so a check answers from cached state | §1 |
| [`HealthCheckPublisherOptions.Predicate`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.diagnostics.healthchecks.healthcheckpublisheroptions.predicate) | `public Func<HealthCheckRegistration, bool>? Predicate { get; set; }`. When null the publisher service runs every registered check; the predicate is evaluated each period | §1 |
| [`HealthStatus`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.diagnostics.healthchecks.healthstatus) | `Unhealthy` 0, `Degraded` 1, `Healthy` 2, ordered from least to most healthy | §1 |
| [Kestrel metrics](https://github.com/open-telemetry/semantic-conventions/blob/main/docs/dotnet/dotnet-kestrel-metrics.md) | A server counts `kestrel.queued_connections`, `kestrel.tls_handshake.duration` and `kestrel.active_tls_handshakes` beside its connection duration, active and rejected connections | §2 |
| [Metrics instrumentation](https://learn.microsoft.com/dotnet/core/diagnostics/metrics-instrumentation) | With dependency injection a meter comes from `IMeterFactory`; a host registers the factory, `AddMetrics()` otherwise | §3 |
| [`HttpClientFactoryServiceCollectionExtensions`](https://github.com/dotnet/runtime/blob/main/src/libraries/Microsoft.Extensions.Http/src/DependencyInjection/HttpClientFactoryServiceCollectionExtensions.cs) | `AddHttpClient` registers what it uses: `AddLogging()`, `AddOptions()`, `AddMetrics()` | §3 |
| [JSON-RPC semantic conventions, v1.45.0](https://github.com/open-telemetry/semantic-conventions/blob/v1.45.0/docs/rpc/json-rpc.md) (the latest release, 2 November; the [current page](https://opentelemetry.io/docs/specs/semconv/rpc/json-rpc/) reads the same) | Status: Development. The client span's attributes are listed below. `rpc.method` is opt-in: method names are unbounded, so a general-purpose instrumentation doesn't set it by default and lets the user configure the known methods. One that maps a method to `_OTHER` must set `rpc.method_original`. Every JSON-RPC error code is an error | §4 |
| [RPC metrics, v1.45.0](https://github.com/open-telemetry/semantic-conventions/blob/v1.45.0/docs/rpc/rpc-metrics.md) | `rpc.client.call.duration`, a histogram in `s`, Stable, with `rpc.system.name` (required), `error.type` (on failure), and `rpc.method`, `rpc.status_code`, `server.address`, `server.port` (conditionally required) | §4 |
| [Semantic conventions releases](https://github.com/open-telemetry/semantic-conventions/releases) | v1.45.0 renamed `rpc.response.status_code` to `rpc.status_code`; v1.39.0 introduced `rpc.response.status_code` and renamed `rpc.system` to `rpc.system.name` | §4 |
| [Metrics instrumentation](https://learn.microsoft.com/dotnet/core/diagnostics/metrics-instrumentation), "Multi-dimensional metrics" | Beware of very large or unbounded combinations of tag values: a customer id as a tag can mean billions. Under 1000 combinations for one instrument is likely safe, and for a histogram 10 to 100 times fewer | §4 |

The JSON-RPC client span's attributes in v1.45.0:

| Attribute | Requirement level | Stability |
| --- | --- | --- |
| `rpc.system.name` | Required (`jsonrpc`) | Stable |
| `error.type` | Conditionally required: if and only if the operation failed | Stable |
| `jsonrpc.protocol.version` | Conditionally required: if other than the default `1.0` | Development |
| `rpc.method_original` | Conditionally required: if different from `rpc.method` | Stable |
| `rpc.status_code` | Conditionally required: when available | Stable |
| `server.port` | Conditionally required: if applicable and `server.address` is set | Stable |
| `jsonrpc.request.id` | Recommended | Development |
| `network.peer.address`, `network.peer.port` | Recommended | Stable |
| `server.address` | Recommended | Stable |
| `rpc.method` | Opt-in | Stable |
| `rpc.request.header.<key>`, `rpc.response.header.<key>`, `rpc.response.trailer.<key>` | Opt-in | Release candidate |

## Decision

### 1. Health reports, as 0015 §4 decided, with its open points settled

0015 §4's verb, keys and privacy rule stand. The verb is `AddHealthChecks`, on every agent builder:

```csharp
extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixItemsBuilder        // the active and passive agents
{
    public TBuilder AddHealthChecks();
    public TBuilder AddHealthChecks(Func<HealthCheckRegistration, bool>? predicate);
}

extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPushAgentBuilder
{
    public TBuilder AddHealthChecks();
    public TBuilder AddHealthChecks(Func<HealthCheckRegistration, bool>? predicate);
}
```

- Every agent's verb registers one internal `IHealthCheckPublisher`, once per container, which keeps the last report.
  The application's `HealthCheckPublisherOptions` set the schedule.
- The push agent sends each report it receives. The active and passive agents answer the keys from the publisher's
  last report, and run no check on a poll.
- Before the first report, the keys answer "not supported" with the reason "no health report yet", as an agent
  answers an item it can't read yet.
- One key joins 0015's table: `dotnet.health.status` with no parameter, the report's overall status as
  `HealthStatus`'s own number (0 unhealthy, 1 degraded, 2 healthy), so a trigger on the application's health needs no
  discovery.
- The predicate has the type of `HealthCheckPublisherOptions.Predicate`, `Func<HealthCheckRegistration, bool>?`, and
  selects checks for the items only. The publisher's own `Predicate` stays the application's.
- The form without a predicate exposes every check, as a null predicate does. It is an overload, not a default
  argument, as the repository's overload rule asks of every public method of the agents' libraries.

*Amended by [0025](0025-review-of-the-finished-shape.md) §2:* The agents' verb is `AddHealthReports`, not `AddHealthChecks`, which on a service collection registers checks.

### 2. The listener's connection instruments, shaped like Kestrel's

| Instrument | Kind | Unit | Tags |
| --- | --- | --- | --- |
| `zabbix.listener.queued_connections` | UpDownCounter | `{connection}` | `network.transport`, `server.address`, `server.port` |
| `zabbix.listener.tls_handshake.duration` | Histogram | `s` | those, `zabbix.tls.accept`, and `error.type` on failure |
| `zabbix.listener.active_tls_handshakes` | UpDownCounter | `{handshake}` | those, `zabbix.tls.accept` |

They live in `ZabbixListenerTelemetry` beside the three that exist, and `ZabbixTelemetryNames` lists them.

*Amended by [0025](0025-review-of-the-finished-shape.md) §5:* The listener's connection instruments carry `network.type`, and certificate connections' durations `tls.protocol.version`, as Kestrel's (semantic conventions v1.45.0); an IPv4-mapped address counts as `ipv4`.

### 3. Registrations register what they use

`AddZabbixWireClient` and `AddZabbixListener` call `AddLogging()`, `AddMetrics()` and
`TryAddSingleton(TimeProvider.System)`, as `AddHttpClient` and the agents' registrations do. A component built from a
container then always has that container's meter factory, and the process-wide meter is only for a component
constructed without one.

`Zabbix.Wire` references `Microsoft.Extensions.Logging` and `Microsoft.Extensions.Diagnostics`, which `Zabbix.Agent`
and `Zabbix.Sdk` already reference. 0006 §2's table of `Zabbix.Wire`'s dependencies gains them, and
`DesignConformanceTests` follows.

### 4. The API's telemetry, to the JSON-RPC convention

| Attribute | Span | Histogram (`rpc.client.call.duration`) |
| --- | --- | --- |
| `rpc.system.name` | `jsonrpc` | `jsonrpc` |
| `rpc.method` | The method when `ZabbixApiMethods.TryGet` knows it, otherwise `_OTHER` | The same |
| `rpc.method_original` | The caller's name, when `rpc.method` is `_OTHER` | Not set |
| `jsonrpc.protocol.version` | `2.0` | Not set |
| `jsonrpc.request.id` | The request's id | Not set: unbounded |
| `rpc.status_code` | The JSON-RPC error code, as a string, on an error reply | The same |
| `error.type` | On failure only, as before | The same |
| `server.address`, `server.port` | As before | As before |

- The names are exactly those v1.45.0 lists as current. `rpc.status_code` replaces `rpc.response.status_code`, which
  v1.45.0 renamed.
- The JSON-RPC convention is in Development, so the names follow v1.45.0 and live in one internal constants class,
  `ZabbixRpcConventions` in `Zabbix.Abstractions`, with the version in its summary. The API's and the wire's telemetry
  read them from there, and a later version changes that class.
- The SDK knows Zabbix's methods, so it sets `rpc.method` by default, where the convention asks a general-purpose
  instrumentation not to. The catalogue is the configured list of known methods the convention asks for.

*Amended by [0025](0025-review-of-the-finished-shape.md) §5:* Every instrument, `zabbix.` tag, span event and fixed span name is a public constant of `ZabbixTelemetryNames` (`Instruments`, `Tags`, `Events`, `Spans`) in `Community.Zabbix`; each layer's telemetry reads them, the PublicAPI files record their values, and a conformance test holds the instruments the layers create to `Instruments`. A server-wire request outside the protocol's list is `rpc.method` = `_OTHER`, the span named `zabbix` with the caller's text as `rpc.method_original`, as §4 does for the API. Every activity source and meter carries `ZabbixLayerTelemetry.ScopeVersion` of its library. A counter keeps the conventions' plural (`zabbix.wire.failovers`, unit `{failover}`) beside its singular span event (`zabbix.wire.failover`).

## Rejected

- **`AddHealthReports()`, a new verb name.** 0015 named it `AddHealthChecks`, on a different receiver from
  `services.AddHealthChecks()`, as `AddMeter` sits beside `AddMetrics`.
- **Keys named `health.status` without the `dotnet.` prefix.** 0015 keeps every SDK key under `dotnet.`, so a template
  never collides with an application's own keys.
- **Running the checks on each poll** on the active and passive agents. Checks run on every call, and a fleet polling
  every 30 seconds would run each check that often per server.
- **A status scale of the SDK's own** (1 healthy, 0 not). `HealthStatus`'s numbers are what an application already
  sees in its own report and logs.
- **Leaving the wire's registration as it is**, and documenting that the application must call `AddMetrics()`. A
  forgotten call shares one series across containers without an error.
- **Tagging the histogram with the caller's method name.** A raw call to a mistyped name would add a series for good.
- **Keeping `rpc.response.status_code` until the convention is stable.** v1.45.0 renamed it; keeping a withdrawn
  name pins the SDK to v1.39.0–v1.44.0 for no reader.

## Consequences

- Additive: the health verb, four keys and three instruments are new.
- Changed: the API's failure attribute is renamed `rpc.status_code`; a dashboard that grouped by
  `rpc.response.status_code` changes. A raw call to an unknown method records `_OTHER` on the histogram.
- `Zabbix.Wire`'s closure gains two packages that every host already has.
- A later version of the convention is one class to change and one entry in the release notes.
- The agents guide replaces "a worker publishes them through an `IHealthCheckPublisher`" with the verb; the telemetry
  guide lists the new instruments and attributes and the convention's version; the application template
  ([0016](0016-dotnet-application-monitoring.md)) gains `dotnet.health.status`.
