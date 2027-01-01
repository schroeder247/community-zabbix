<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 15. Telemetry

**The .NET path** · Chapter 15 of 16 · Advanced · Before this: [14. TLS and PSK](14-tls-and-psk.md)

## Why it's included

When a send fails at 3 a.m., you need to know which server, which attempt and why. Every SDK component reports what
it does through .NET's standard diagnostics: `ILogger` for logs, `ActivitySource` for traces and `Meter` for metrics. They
reach OpenTelemetry, Application Insights or any other collector with no SDK-specific adapter. Secrets are redacted from
logs by the same mechanism ASP.NET Core uses.

## What it can do

| Task | Where |
| --- | --- |
| Collect traces, metrics and logs with OpenTelemetry | [Collect traces and metrics](#collect-traces-and-metrics), [Collect logs](#collect-logs) |
| Find the names of every source, meter, instrument and event | [Find a source or meter](#find-a-source-or-meter) |
| Build a dashboard and alerts from the SDK's own signals | [Build a dashboard](#build-a-dashboard), [Alert on log events](#alert-on-log-events) |
| See each retry, and keep secrets out of logs | [See a retry](#see-a-retry), [Redact logs](#redact-logs) |
| Run a local collector to try it | [Run a local collector](#run-a-local-collector) |

## Start here

Every package publishes its traces and metrics through `System.Diagnostics` and its logs through `ILogger`. Your application
decides what to collect and where to export it. `ZabbixTelemetryNames`, in the `Community.Zabbix` namespace of
`Community.Zabbix.Abstractions`, has the names to subscribe to, and every instrument, tag, event and span name the SDK writes.

```bash
dotnet add package OpenTelemetry.Exporter.OpenTelemetryProtocol   # brings OpenTelemetry
dotnet add package OpenTelemetry.Extensions.Hosting               # in an application with a host
dotnet add package Microsoft.Extensions.Telemetry                 # EnableRedaction, for Redact logs
dotnet add package Microsoft.Extensions.Compliance.Redaction      # AddRedaction and NullRedactor, for Redact logs
```

`Community.Zabbix.Sdk` brings the last two. An application that references only the wire client, the agents, or the proxies adds
them itself.

## Collect traces and metrics

```csharp
using Community.Zabbix;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using TracerProvider traces = Sdk.CreateTracerProviderBuilder()
    .AddSource(ZabbixTelemetryNames.Subscription).AddOtlpExporter().Build();            // "Community.Zabbix.*"
using MeterProvider metrics = Sdk.CreateMeterProviderBuilder()
    .AddMeter(ZabbixTelemetryNames.Subscription).AddOtlpExporter().Build();
```

- The sources and meters are process-wide, so these providers see every client and agent in the process.
- A builder's `UseMeterFactory` puts a client's or an agent's instruments on your `IMeterFactory`, as a host's container does.
  `AddZabbixWireClient` and `AddZabbixListener` call `AddLogging()` and `AddMetrics()`, as `AddHttpClient` does, and the agents'
  and proxies' registrations call `AddMetrics()`, so what a container builds counts on that container's meter factory.
  The wire client's constructor `new ZabbixWireClient(options, loggers, time, meters)` takes one too.
- The exporters read `OTEL_EXPORTER_OTLP_ENDPOINT` and the other `OTEL_*` variables.
- Every source and meter is named under `Community.Zabbix.`, so the wildcard picks up a layer added later.
- To take one layer only, name it: `AddSource(ZabbixTelemetryNames.Api)`.
- Every source and meter carries its library's version, so a backend tells which release emitted a span or a measurement.

## Collect logs

Hand your logger factory to each client and agent you build. A client or agent you give none logs nowhere, but its traces and metrics
still flow. This sample takes `Community.Zabbix.Sdk` for the client and `Community.Zabbix.Agent` for the agent:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Community.Zabbix;
using OpenTelemetry.Logs;

using ILoggerFactory loggers = LoggerFactory.Create(logging =>
{
    logging.EnableRedaction().AddOpenTelemetry(o => o.AddOtlpExporter());
    logging.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());         // secrets and item keys stay out
});

await using ZabbixClient client = ZabbixClient.CreateBuilder()
    .WithEndpoint("https://zabbix.example/")
    .WithToken(apiToken)
    .UseLogging(loggers)                                                              // where the client logs
    .Build();
await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .UseLogging(loggers)                                                              // where the agent logs
    .Build();
```

## Find a source or meter

| Name (`ZabbixTelemetryNames.`) | Spans | Instruments |
| --- | --- | --- |
| `Community.Zabbix.Api` (`Api`) | One client span per JSON-RPC call, named for the method (`jsonrpc` for a method the SDK doesn't know) | `rpc.client.call.duration` |
| `Community.Zabbix.Wire` (`Wire`) | `zabbix.wire.exchange`, `zabbix.wire.notify`, one per request `ZabbixWireClient` asks a server | `zabbix.wire.exchange.duration`, `zabbix.wire.failovers`, `zabbix.wire.redirects` |
| `Community.Zabbix.Listener` (`Listener`) | `zabbix.listener.request`, one server span per connection | `zabbix.listener.connection.duration`, `zabbix.listener.active_connections`, `zabbix.listener.rejected_connections`, `zabbix.listener.queued_connections`, `zabbix.listener.tls_handshake.duration`, `zabbix.listener.active_tls_handshakes`, `zabbix.listener.trapper.values` |
| `Community.Zabbix.Store` (`Store`) | None | `zabbix.store.pending`, `zabbix.store.dropped`, `zabbix.store.acknowledged` |
| `Community.Zabbix.Tree` (`Tree`) | `zabbix.tree.history.page`, `zabbix.tree.watcher.tick` | `zabbix.tree.operation.duration`, `zabbix.tree.watcher.polls`, `zabbix.tree.watcher.failures`, `zabbix.tree.watcher.dropped` |
| `Community.Zabbix.Agent` (`Agent`) | One per exchange (`active checks`, `agent data`) | `zabbix.agent.exchange.duration`, `zabbix.agent.values`, `zabbix.agent.meter.dropped` |
| `Community.Zabbix.Proxy` (`Proxy`) | `zabbix.proxy.config`, `zabbix.proxy.data`, `zabbix.proxy.tasks` (a passive proxy's `proxy tasks`) | `zabbix.proxy.operation.duration`, `zabbix.proxy.values` |
| `Community.Zabbix.PowerShell` (`PowerShell`) | One per command, named for it. One per session start and stop (`{kind}.start`, `{kind}.stop`), a child of the command's. One root span per handler invocation (`{kind}.invoke`), linked to its session's. | `zabbix.powershell.command.duration`, `zabbix.powershell.session.duration`, `zabbix.powershell.handler.duration`, `zabbix.powershell.handler.invocations` |

Each name in the tables below is a constant of `ZabbixTelemetryNames`: an instrument in `Instruments`, a `zabbix.` tag in `Tags`,
a span event in `Events`, and a span with a fixed name in `Spans`. Use them in a dashboard's code, a view, or a test, so a name the SDK
changes fails your build and not your dashboard:

```csharp
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Community.Zabbix;

using var values = new MetricCollector<long>(meters, ZabbixTelemetryNames.Agent, ZabbixTelemetryNames.Instruments.AgentValues);
// ... run the agent ...
object? outcome = values.LastMeasurement?.Tags[ZabbixTelemetryNames.Tags.AgentDeliveryOutcome];            // "delivered"
```

The attributes an OpenTelemetry convention defines, such as `server.address`, `error.type`, `rpc.method` and `network.type`, keep the
convention's names and have no constant here.

These hold across layers:

- Durations are histograms in seconds, with bucket boundaries from 5 ms to 60 s.
- A span and its duration sample carry the same tags, except the ones a span carries alone, below.
- A failure adds `error.type` to both and sets the span's status to that type, never to the message. A peer's refusal isn't
  attached as an exception, because its text echoes the request. A caller's cancellation isn't an error.
- An exchange with a peer carries `server.address` and `server.port`.
- A wire span carries `network.transport`, `zabbix.tls.mode`, and the Zabbix request as `rpc.method`. A request the protocol doesn't
  know, such as a name you pass to `SendRequestAsync`, is `_OTHER`: the span is then named `zabbix` and carries your text as
  `rpc.method_original`, and the duration doesn't, so a typo adds no series.
- A listener's connection instruments carry `network.transport`, `network.type` (`ipv4` or `ipv6`), `server.address` and `server.port`,
  as Kestrel's do. An IPv4 peer on a dual-stack socket (`ListenAnyIP`'s `[::]`) counts as `ipv4`. A certificate connection's duration
  and its handshake's duration carry `tls.protocol.version` (`1.2`, `1.3`).
- A listener span carries the peer as `client.address`. A metric doesn't, because a tag per peer has no bound.
- A counter and the span event for the same thing share one word: `zabbix.wire.failovers` counts what each `zabbix.wire.failover` event
  marks, and `zabbix.wire.redirects` each `zabbix.wire.redirect`. The counter's name is plural because it counts occurrences, as the
  OpenTelemetry naming rules ask of a counter with a unit such as `{failover}`.
- A proxy span carries the server as `network.peer.address` and `network.peer.port`, the configuration revision as
  `zabbix.proxy.config_revision`, and a page's count of values as `zabbix.proxy.page.values`. The duration sample doesn't: each would
  make a series per connection, per revision, or per page size.
- The API follows the OpenTelemetry JSON-RPC and RPC metrics semantic conventions, v1.45.0, in the next section.

## Read the API's attributes

The API's span and `rpc.client.call.duration` follow the OpenTelemetry
[JSON-RPC](https://github.com/open-telemetry/semantic-conventions/blob/v1.45.0/docs/rpc/json-rpc.md) and
[RPC metrics](https://github.com/open-telemetry/semantic-conventions/blob/v1.45.0/docs/rpc/rpc-metrics.md) semantic conventions,
v1.45.0. The JSON-RPC page is in Development there, so a later version can rename an attribute; the release notes say when.

| Attribute | Span | Duration |
| --- | --- | --- |
| `rpc.system.name` | `jsonrpc` | `jsonrpc` |
| `rpc.method` | The method, spelled as the SDK's catalogue (`ZabbixApiMethods`) spells it, or `_OTHER` for a method it doesn't know | The same |
| `rpc.method_original` | The caller's name, when it differs from `rpc.method`: a method the SDK doesn't know, or a known one in another case | Not set |
| `jsonrpc.protocol.version` | `2.0` | Not set |
| `jsonrpc.request.id` | The request's id, as a string | Not set: each call has its own |
| `rpc.status_code` | The JSON-RPC error code, as a string (`-32602`), on an error reply | The same |
| `error.type` | On failure: the JSON-RPC code for an error reply, otherwise a name such as `timeout` | The same |
| `zabbix.api.error.code`, `zabbix.api.error.kind` | On an error reply: the code as a number, and its kind (`validation`, `session_terminated`, `transient`, and others) | The same |
| `zabbix.api.batch.size` | For a call sent in a batch: how many calls the batch's one request carried | Not set |
| `server.address`, `server.port` | The API's host and port | The same |

`_OTHER` keeps a raw call to a mistyped method from adding a series to the histogram. The span keeps the caller's name.

A call sent in a batch (`ZabbixBatch`) is a span and a duration sample of its own, but they measure the batch's one request:
twenty calls of 50 ms in a batch are twenty samples of about one second. A method's percentiles move when a caller starts
batching it. The span's `zabbix.api.batch.size` tells a batched call from one sent alone; the duration sample doesn't carry
it, so batching adds no series.

Earlier builds wrote names that v1.45.0 changed. A dashboard or alert that reads them changes too:

| Earlier | Now | Where |
| --- | --- | --- |
| `rpc.response.status_code` | `rpc.status_code` | The span and the duration |
| `rpc.method` = the caller's name, for any method | `rpc.method` = `_OTHER`, and `rpc.method_original` on the span, for a method the SDK doesn't know | The span and the duration |
| The span named for the caller's method, for any method | The span named `jsonrpc`, for a method the SDK doesn't know | The span |
| None | `jsonrpc.protocol.version`, `jsonrpc.request.id` | The span |

## Read what changed

Earlier builds wrote these on the wire and the listener. A dashboard or alert that reads them changes too:

| Earlier | Now | Where |
| --- | --- | --- |
| `rpc.method` = the caller's text, for any request `ZabbixWireClient.SendRequestAsync` sends | `rpc.method` = `_OTHER` for a request the protocol doesn't know, and `rpc.method_original` = the caller's text on the span | `zabbix.wire.exchange.duration` and the server-wire span |
| The server-wire span named for the caller's text | The span named `zabbix`, for a request the protocol doesn't know | The span |
| No `network.type` | `network.type` = `ipv4` or `ipv6` | Every listener connection instrument, the connection span |
| `zabbix.listener.rejection` alone | `network.transport`, `network.type`, `server.address` and `server.port` beside it, the refused connection's local endpoint, as Kestrel's `kestrel.rejected_connections` carries them | `zabbix.listener.rejected_connections` |
| No `tls.protocol.version` | `tls.protocol.version` = `1.2` or `1.3`, for a certificate connection | `zabbix.listener.connection.duration`, `zabbix.listener.tls_handshake.duration`, the connection span |
| No version on the agent's, proxy's, listener's and PowerShell module's sources, and on the store's and trapper's meters | The library's version | The instrumentation scope |

A new tag splits a series in two where a query grouped by every tag. No instrument, tag or event was renamed.

## Build a dashboard

| Question | Instrument | Split by |
| --- | --- | --- |
| Is the API slow or failing? | `rpc.client.call.duration` | `rpc.method`, `error.type`, `zabbix.api.error.kind` |
| Is a backlog building? | `zabbix.store.pending` (records held, read at collection) | `zabbix.store.name` |
| Are values being lost? | `zabbix.store.dropped` | `zabbix.store.reason`: `refused`, `discarded`, `expired`, `drop_oldest`, `drop_newest`, `drop_write`, `faulted` |
| Do agents deliver? | `zabbix.agent.values` | `zabbix.agent.delivery.outcome`: `delivered`, `rejected`, `retried`, `held`, `returned`, `abandoned` |
| Do an application's meters fit in their keys? | `zabbix.agent.meter.dropped` (measurements an agent dropped) | `zabbix.agent.meter.reason`: `series_limit`, `invalid_key` |
| Is the HA pair moving? | `zabbix.wire.failovers`, `zabbix.wire.redirects` | |
| Who is knocking? | `zabbix.listener.rejected_connections` | `zabbix.listener.rejection`, `server.port` |
| Is a listener full? | `zabbix.listener.queued_connections` (connections waiting for a slot) | `server.port` |
| Are TLS handshakes slow or failing? | `zabbix.listener.tls_handshake.duration`, `zabbix.listener.active_tls_handshakes` | `zabbix.tls.accept` (`psk`, `cert`), `error.type` |
| What do trappers take? | `zabbix.listener.trapper.values` | `zabbix.listener.trapper.outcome`: `processed`, `failed` |
| What do proxies forward? | `zabbix.proxy.values` | `zabbix.proxy.outcome` (`uploaded`, `held`, `refused`, `unmapped`, `invalid`), `zabbix.proxy.kind` |
| Are proxy exchanges failing? | `zabbix.proxy.operation.duration` | `zabbix.proxy.operation` (`config`, `data`, `tasks`), `zabbix.proxy.mode`, `error.type` |
| Does a watch keep up? | `zabbix.tree.watcher.failures`, `zabbix.tree.watcher.dropped` | `zabbix.tree.scope` |

The tags are low-cardinality. A scope is a depth (`server`, `group`, `host`, `item`), never a name, and the store and proxy
names are the ones your application registered.

## Alert on log events

Every event has a fixed id in its layer's block. An id never moves between blocks and is never reused, so a query or an alert
can match on it. The category is the emitting type, as in `Community.Zabbix.ZabbixWireClient[1002]`.

| Ids | Layer |
| --- | --- |
| 1000–1399 | The wire: 10xx sends, 11xx the exchange, 12xx reads from an agent, 13xx the server's requests |
| 20xx, 21xx | The stores |
| 30xx–33xx | The agents and the send loop: 3010–3019 an agent's meters, 32xx the active agent, 33xx the lifecycle of an agent or proxy |
| 40xx | The API |
| 50xx | The tree |
| 60xx–63xx | The listeners: 61xx the trapper, 62xx the passive agent, 63xx the connector endpoint |
| 70xx | The proxies |
| 80xx–82xx | The .NET applications an agent reads: 80xx finding and naming them, 81xx their sessions, 82xx their instruments |
| 14xxx | The PowerShell modules |

[Log events](../reference/log-events.md) lists every event: its level, its name, what it means, and what to do.

These events are worth an alert:

| Id | What happened |
| --- | --- |
| 1002 | A server counted values as failed. |
| 1102 | An HA node couldn't be connected. |
| 2000 | A store's backend failed. |
| 2001 | A file store found a damaged or unfinished commit, and passed it over. |
| 2004 | A hybrid store couldn't save what memory held as it stopped. |
| 2100 | A store dropped records. |
| 3002, 3003, 3005 | An agent's source or loop faulted, or a poll cycle failed. |
| 3008 | Values were abandoned at stop. |
| 3011–3016 | An agent left out an application's instrument or series, or a push agent has meter values and no host. |
| 3103, 3108 | The send loop dropped a batch: its handler kept failing, or its retries stopped. |
| 3302, 3305 | An agent or proxy failed to stop, after a failed start or when it was disposed. |
| 6003 | A listener refused a connection. |
| 6005, 6007 | A listener's handler failed on a request. |
| 6102 | The trapper couldn't store values it received. |
| 6104 | The trapper answered an agent `failed` because it couldn't store some of its values; the agent sends them again. |
| 7001, 7002 | A proxy couldn't pull its configuration. |
| 7012 | The server disabled uploads. |
| 7019 | A proxy dropped a task's result. |
| 7023 | A proxy stopped with values in an in-memory store, which are lost. |
| 7030 | A proxy loop faulted. |
| 7040 | Rows the server refused were dropped. |
| 8102 | An agent lost its session with a .NET application ([.NET applications](10-dotnet-applications.md#events)). |

Every event logged at `Error` is here: each one lost work for good or stopped a component. A failure the next turn retries,
such as a watcher's tick (5003) or a delivery that threw (3100), is a `Warning`.

A refusal a peer can repeat at will (6002, 6003, 7020) is logged once an hour per peer or key and reason. Every occurrence still
counts on the instruments.

The standard resilience handler logs one `Polly[3] Execution attempt` line at `Information` for every API call, under your
application's `Polly` category. To quiet it, set `"Logging": { "LogLevel": { "Polly": "Warning" } }`. A failed try still logs at
`Warning` or `Error`.

## See a retry

The wire client, the agents, and the active proxy retry on Polly's resilience pipelines, which report through Polly's own telemetry: the
meter `Polly`, and logs under the category `Polly`. To collect the metrics, add the meter:

```csharp
using Community.Zabbix;
using OpenTelemetry;
using OpenTelemetry.Metrics;

using MeterProvider metrics = Sdk.CreateMeterProviderBuilder()
    .AddMeter("Polly").AddMeter(ZabbixTelemetryNames.Subscription).AddOtlpExporter().Build();
```

| Tag | What it holds |
| --- | --- |
| `pipeline.name` | The component and the role, as `{component}.{role}`: `ZabbixWireClient.Request`, `ZabbixActiveAgent.Config`, `ZabbixActiveProxy.Upload` |
| `pipeline.instance` | The component's name, with the destination when an agent has several: `web-01[zbx1:10051;zbx2:10051]` |
| `operation.key` | The request: `sender data`, `active checks`, `proxy config`, and the others |

- Polly logs each retry of these pipelines (`OnRetry`) and each attempt at `Debug`, because the component's own events already say what
  failed and what became of it. Your application's other pipelines keep the levels Polly gives them.
- A failover to the next HA node happens inside an attempt. It counts on `zabbix.wire.failovers`, not as a retry.
- The roles, their defaults, and how to tune them are in [Retry a call](05-wire-client.md#retry-a-call) and
  [Tune how an agent retries](07-agents.md#tune-how-an-agent-retries).

## Redact logs

```csharp
builder.Logging.EnableRedaction();
builder.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());
```

`EnableRedaction` turns redaction on for your application's logs, and `SetZabbixRedactors`, in `Community.Zabbix.Abstractions`, sets the
SDK's redactor for each class of `ZabbixDataClassifications`. Without them, a classified value still stays out of the message and the
state, because a plain logger drops it: the message shows `(null)` in its place, as in
`the server refused the active checks request: (null)`. `EnableRedaction` is in the `Microsoft.Extensions.Telemetry` package and
`AddRedaction` in `Microsoft.Extensions.Compliance.Redaction`, both of which `Community.Zabbix.Sdk` brings.

| Class | Attribute | What it holds | What the SDK's redactor does |
| --- | --- | --- | --- |
| `Secret` | `[ZabbixSecret]` | Tokens, passwords, and pre-shared keys: `ZabbixClientOptions.ApiToken`, `ZabbixListenerOptions.AllowedPsks`, `ZabbixConnectorOptions.BearerToken` | Erases it in every environment |
| `ItemKey` | `[ZabbixItemKeyData]` | Item keys | Keeps the name and masks the parameters (`ZabbixItemKeyRedactor`): `web.page.get[host,,user:password]` is logged as `web.page.get[***]` |
| `PeerText` | `[ZabbixPeerText]` | A server's, proxy's, or agent's own explanation | Writes `[redacted]` (`ZabbixPeerTextRedactor`), because Zabbix echoes the request into it |
| `Personal` | `[ZabbixPersonal]` | User names | Nothing: your fallback redactor handles it, as it handles any class without a redactor. The default fallback erases it |

- `SetZabbixRedactors` sets redactors for the SDK's classes and nothing else. The fallback, the logger's options, and every other
  library's classes stay yours.
- The item-key redactor reads a key with the logger's discriminator on or off, so a bare key keeps its name either way.
- Every package's application sets the redactors the same way: the extension is in `Community.Zabbix.Abstractions`.
- Exported spans aren't redacted, so they carry error types and never messages.

To see a class in full on a trusted sink, set a pass-through after the SDK's redactors:

```csharp
using Microsoft.Extensions.Compliance.Redaction;
using Community.Zabbix;

builder.Logging.EnableRedaction();
builder.Services.AddRedaction(redaction => redaction
    .SetZabbixRedactors()
    .SetRedactor<NullRedactor>(ZabbixDataClassifications.ItemKey));   // trusted sinks only
```

`ZabbixDataClassifications.PeerText` passed through the same way shows why a server refused a request: event 3201 then ends in
`host [web-01] not found:Reason` rather than `[redacted]`. The suffix is the parameter's name, which the logger gives a
redactor with each value. Without a logger, an agent's or a proxy's `Status.LastRefusal` holds the same text.

## Run a local collector

The Aspire Dashboard is an OTLP collector with a viewer for all three signals:

```bash
docker run --rm -d --name aspire-dashboard -p 18888:18888 -p 4317:18889 mcr.microsoft.com/dotnet/aspire-dashboard
export OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317
dotnet run --project <your app>
```

Open `http://localhost:18888`. The login token is in `docker logs aspire-dashboard`. `podman` takes the same arguments. Traces,
metrics, and structured logs appear under the application's service name.

## Zabbix 8.0's OpenTelemetry

Zabbix 8.0 receives OpenTelemetry data itself: a proxy takes OTLP over gRPC, the history backend must be ClickHouse, and items of
type "Telemetry query" read it. The SDK's agents send an application's meters to any Zabbix version as item values instead, with
no Collector and no ClickHouse; see [Send or answer your application's metrics](07-agents.md#send-or-answer-your-applications-metrics).

## In an application with a host

The host's own builder subscribes once, for every registration:

```csharp
using Community.Zabbix;
using OpenTelemetry;                                 // UseOtlpExporter

builder.Logging.EnableRedaction();
builder.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(ZabbixTelemetryNames.Subscription))      // "Community.Zabbix.*"
    .WithMetrics(m => m.AddMeter(ZabbixTelemetryNames.Subscription))
    .WithLogging()
    .UseOtlpExporter();                    // reads OTEL_EXPORTER_OTLP_ENDPOINT and the other OTEL_* variables
```

## Try it

**Exercise 15.1: See a retry.** Point a client at a port where nothing listens, collect its traces with a local collector, and
find the retries of one call.

<details>
<summary>Hint</summary>

See [See a retry](#see-a-retry) and [Run a local collector](#run-a-local-collector).

</details>

<details>
<summary>Solution</summary>

Each attempt is a `zabbix.wire.exchange` span of its own, and with no span around the call, each starts a trace of its own. Start
a span of your own around the call, and every attempt is its child, in one trace:

```csharp
using System.Diagnostics;
using System.Net.Sockets;
using Community.Zabbix;
using OpenTelemetry;
using OpenTelemetry.Trace;

using ActivitySource lab = new("Lab");
using TracerProvider traces = Sdk.CreateTracerProviderBuilder()
    .AddSource("Lab").AddSource(ZabbixTelemetryNames.Subscription).AddOtlpExporter().Build();

await using var wire = new ZabbixWireClient("localhost:10099");              // nothing listens here
using (Activity? call = lab.StartActivity("send one value"))
{
    try
    {
        await wire.SendAsync("web-01", new ZabbixItemKey<long>("app.requests"), 1);
    }
    catch (SocketException failure)
    {
        call?.SetStatus(ActivityStatusCode.Error, failure.Message);
    }
}
```

In the collector, the trace of `send one value` holds the four attempts of the wire client's default retry policy, each
`zabbix.wire.exchange` with an error status. A request your application already traces, such as an ASP.NET Core request, is that
span: its trace holds the retries with no span of your own.

</details>

## Check yourself

- Your application reports when it can't reach Zabbix, and you can see each retry.
- No secret appears in your logs.

## Next

[16. Test your code](16-testing.md): test code that uses the SDK without a Zabbix server.

Related:

- [The API client](02-api-client.md), [Listeners](12-listeners.md), [Proxies](11-proxies.md), and [Stores](09-stores.md): what
  the instruments count.
- [PowerShell](../powershell/02-connect-and-read.md): the modules' streams and sessions.
- [Known limitations](../reference/known-limitations.md#behaviour): item keys in logs, peer text, and refusals logged once an hour.
- [SECURITY.md](../../SECURITY.md): which secrets the SDK handles and how to report a leak.
- The [WorkerService sample](https://github.com/schroeder247/community-zabbix/blob/main/samples/WorkerService/README.md): a hosted application that exports its traces and metrics over OTLP.
