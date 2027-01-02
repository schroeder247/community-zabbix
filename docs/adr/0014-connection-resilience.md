<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0014. Connection policies on Polly: fail over inside an attempt, retry around it, never send a committed write twice

- **Status:** Accepted; amended 2026-11-29 (§4: a refused TLS handshake isn't retried on `Request`; the modules retry only when asked); amended 2026-12-21 (§6: the API client's writes and long methods have default deadlines of their own)
- **Date:** 2026-11-28
- **Amended by:** [0020](0020-start-without-the-server.md), for §3: the first `active checks` and the first `proxy config` are no longer part of the start.
- **Amends:** [0006](0006-protocol-split.md) §2 (`Zabbix.Wire` takes Polly); [0013](0013-builders-verbs-and-typed-values.md) §2 (two verbs, `ConfigureResilience` and `AddResilience`, on every builder that connects to a server).

## Context

The maintainer asked for the connections the agents, the proxies and the wire client make to a server to follow the model
Microsoft ships for resilience, as the API client already does. An inventory found five policies, each written by hand:

| Connection | What it does on a failure |
| --- | --- |
| The API client (HTTP) | Microsoft's standard resilience handler with a read-only gate. A `Retry.ShouldHandle` given to `ConfigureResilience` replaces the gate, so a `host.create` can then be sent twice. |
| The wire client | Fails over across an HA cluster's nodes at connect and handshake, never after the write. No retry, no backoff, no total deadline: each node has its own `Timeout`. |
| The send loop (push agent, active agent uploads) | Retries until delivered, 0.5 to 30 seconds, exponential with jitter, on a pipeline it builds itself: no telemetry, no reload, nothing to configure but two durations in `ZabbixSendOptions`. |
| The active agent's `active checks` | A failure, or a server that doesn't know the host, waits for the next 5-second tick. |
| The active proxy's `proxy config` and `proxy data` | A failed turn waits for the next tick (10 seconds and 1 second). |

Upstream (7.0.31) backs off: the agent waits 2 seconds after a failed refresh and doubles the wait up to 60
(`active_checks.c`, `RETRY_INTERVAL_MIN` and `RETRY_INTERVAL_MAX`), and the proxy asks for its configuration again every
10 seconds within a 600-second exchange (`proxyconfig.c`). The server drops an `agent data` or `proxy data` value it
already has, by the session's last value id (`proxy.c`), so those two are safe to send again; `sender data` carries no
id and isn't.

## What the sources say

| Source | Rule | What it decides |
| --- | --- | --- |
| [Resilience in .NET](https://learn.microsoft.com/dotnet/core/resilience/) | `services.AddResiliencePipeline(key, (builder, context) => …)` registers a pipeline, resolved through `ResiliencePipelineProvider<TKey>`; registration brings telemetry, the container's `TimeProvider`, and reloads through `context.EnableReloads<TOptions>(name)` | One registration per pipeline, in the component's container |
| [HTTP resilience](https://learn.microsoft.com/dotnet/core/resilience/http-resilience) | One standard pipeline (rate limiter, total timeout, retry, circuit breaker, attempt timeout), tuned with `Configure`; avoid stacking handlers; `AddResilienceHandler` adds your own | A standard pipeline per connection, `ConfigureResilience` to tune it, `AddResilience` to add to it |
| [Polly: dependency injection](https://www.pollydocs.org/advanced/dependency-injection.html), [telemetry](https://www.pollydocs.org/advanced/telemetry.html) | The registry's builder and instance names tag the metrics (`pipeline.name`, `pipeline.instance`, `operation.key`) and logs | Telemetry names |
| [Polly: retry](https://www.pollydocs.org/strategies/retry.html), [pipelines](https://www.pollydocs.org/pipelines/) | The first strategy added is the outermost; retry is not for periodic work | Cadences stay timers; the pipeline only spaces the re-asks after a failure |
| [gRPC retries](https://learn.microsoft.com/aspnet/core/grpc/retries) | A call is retried only until it's committed | Unsent or committed decides a write |
| [SqlClient configurable retry logic](https://learn.microsoft.com/sql/connect/ado-net/configurable-retry-logic) | Connection retry and command retry are separate; retry only commands that are safe to repeat | Failover inside an attempt, retry around it; a table of requests safe to repeat |
| [`HttpRequestError`](https://learn.microsoft.com/dotnet/api/system.net.http.httprequesterror) | Name resolution, connection and TLS failures happen before the request is sent | An unsent API write may be retried |
| [Azure `RetryOptions`](https://learn.microsoft.com/dotnet/api/azure.core.retryoptions) | A client's retry is values on its options | The policy is options a section binds, not code |

## Decision

### 1. Fail over inside an attempt, retry around it

An attempt is one walk of the destination's nodes plus the write, the read and the parse. The walk stays as upstream
writes it (`commshigh.c`): the nodes in order, failover at connect or handshake, sticky to the node that answered, and the
node that failed rotated to the back, so the next attempt starts at the next node. A pipeline wraps the attempt and never
runs inside the walk; there is no hedging. This is how connection setup sits below `AddStandardResilienceHandler`.

### 2. Unsent or committed decides a write

The link marks a failure that happened before a byte of the request was written. A failure without the mark, a
decorator's own included, counts as committed. A committed request is retried only when it's a read or the server drops
the repeat (table below).

### 3. One pipeline per component, name and role

| Role | Used by | Retries | Delay | Total |
| --- | --- | --- | --- | --- |
| `Request` | the wire client | 3 | 2 s, exponential, jitter | 30 s |
| `Config` | the active agent's `active checks`, the active proxy's `proxy config` | until success | 2 s to 60 s, exponential, jitter | none |
| `Upload` | the push agent's `sender data`, the active agent's `agent data`, the active proxy's `proxy data` | until delivered | 0.5 s to 5 s, exponential, jitter | none |

`Request` matches the HTTP standard pipeline's retry and total. `Config` is upstream's agent backoff, with jitter so a
fleet doesn't ask in step. `Upload` starts as the send loop's backoff did and waits at most 5 seconds. Its cap was 30
seconds until December 2026, when a stress test with a server that was down for 35 seconds showed what that costs: an
active proxy went on dropping its oldest values for up to 30 seconds after the server was back, because its buffer was
full and its next try far off. Upstream's data sender asks again every second. Each pipeline is registered with
`AddResiliencePipeline` under a `ZabbixPipelineKey` (the component's type, its name, the role, and the destination when an
agent has several), and each destination gets its own instance. The first `active checks` and the first `proxy config`
at start are one attempt, so a server that is down doesn't hold up the host's start; a failure there is the pipeline's
first outcome, and the next ask waits the first delay. The heartbeat, the listeners and the trapper get no pipeline. The
standard pipelines have no circuit breaker or rate limiter: each loop sends one request at a time, and the walk routes
around a dead node.

### 4. The gate

Which outcomes are retried is decided first by an internal gate and then by the caller's `ShouldHandle`, joined with
"and": a caller can narrow the gate and never widen it. The gate retries:

- a request that was unsent;
- a committed read (`active checks`, `proxy config`, `status.get`, `queue.get`, `zabbix.stats`, `expressions.evaluate`, an
  agent's item other than `system.run`, which runs a command and goes again only unsent) or a request the server
  de-duplicates (`agent data`, `proxy data`);
- on `Config`, any failure and any refusal: an unreadable reply, a timeout, a host or proxy the server doesn't know, a
  version it refuses, as upstream's agent backs off on any failed refresh. A refusal's text is the only way to tell
  refusals apart, and a proxy refused for its version takes the server's version on the next pull;
- on `Upload`, a send loop's delivery answered `Retried` or `Held`, the push agent's committed `sender data` included: the
  store promises at-least-once delivery, so a lost reply can repeat values. An active proxy sends only a failed exchange
  through `Upload`; a page the server refuses or holds goes again at the next tick, as upstream's data sender does.

When a send loop's retries run out, which happens only when a caller sets a finite `MaxRetryAttempts` or narrows
`ShouldHandle`, the loop drops the batch and logs it, as it drops a batch whose handler keeps failing. A proxy keeps its
pages leased for the next tick.

It never retries a committed `sender data`, `alert.send`, `report.test`, `item.test` or `history.push` on `Request`, a
per-value failure, a server that is shutting down, or a cancellation. On `Request` it also doesn't retry a TLS handshake
either end refused (a certificate, a pin or a pre-shared key that doesn't match): the next attempt would meet the same
refusal. The PowerShell modules' one-shot commands retry only when asked, as `Invoke-RestMethod` does
(`-MaximumRetryCount`, `-RetryIntervalSec`), within the same gate. The request's name is the pipeline's operation key.

The API client keeps its standard handler, and its gate becomes the same join: a `Retry.ShouldHandle` given to
`ConfigureResilience` narrows the read-only gate instead of replacing it, and a write that was never sent (a name
resolution, connection or TLS failure) is retried. Its `AddResilience` takes `AddResilienceHandler`'s delegate and adds
to a second handler inside the standard one, so what it adds runs once for each attempt and the buffering handler stays
innermost.

### 5. Two verbs

```csharp
public interface IZabbixResilienceBuilder
{
    string Name { get; }
    IServiceCollection Services { get; }
}

extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixResilienceBuilder
{
    public TBuilder ConfigureResilience(Action<ZabbixResilienceOptions> configure);
    public TBuilder AddResilience(
        Action<ResiliencePipelineBuilder, AddResiliencePipelineContext<ZabbixPipelineKey>>
            configure);
}
```

The wire client's, the push agent's, the active agent's and the active proxy's builders implement
`IZabbixResilienceBuilder`, as they implement `IZabbixConnectionBuilder`. `ConfigureResilience` is the
`AddStandardResilienceHandler().Configure(…)` of these connections: it tunes the standard pipelines through
`ZabbixResilienceOptions`, whose `Request`, `Config` and `Upload` are each a `ZabbixPipelineOptions`: Polly's
`RetryStrategyOptions` and a total timeout. A send loop run on its own takes the same options in
`ZabbixSendLoopContext.Resilience`. The options are the component's `Resilience`, so `Bind` reads them from a section with Microsoft's own keys, and
they reload while the component runs. `AddResilience` is the `AddResilienceHandler`: one more strategy for each attempt,
inside the retry (a circuit breaker, a chaos fault). It adds and never replaces the gate.

There is no verb that adds the standard pipeline: every component starts with it, as `AddZabbix` adds its handler, so a
second could only stack. To stop retrying, narrow the gate to nothing (`Retry.ShouldHandle = _ => PredicateResult.False()`);
Polly refuses `MaxRetryAttempts = 0`. `ZabbixSendOptions.RetryDelay` and `MaxRetryDelay` move to
`Resilience.Upload.Retry`.

A strategy's refusal to run an attempt reaches a wire caller as the exceptions the wire already throws: the total
timeout as a `TimeoutException` and any other refusal, such as an open circuit, as an `IOException`, each with Polly's
exception inside, so refusals and failures stay [two families](../design/decisions.md#refusals-and-failures-are-two-families).

```csharp
ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive(cluster => cluster.AddNode("zbx-1").AddNode("zbx-2"))
    .ConfigureResilience(resilience => resilience.Upload.Retry.MaxDelay = TimeSpan.FromMinutes(1))
    .Build();

services.AddZabbixActiveAgent("web-01")
    .AddServerActive(cluster => cluster.AddNode("zbx-1").AddNode("zbx-2"))
    .Bind(section) // "Resilience": { "Config": { "Retry": { "MaxDelay": "00:02:00" } } }
    .AddResilience((pipeline, _) => pipeline.AddCircuitBreaker(
        new CircuitBreakerStrategyOptions()));
```

### 6. Timeouts

The API client's standard handler keeps its deadlines for a read: 10 seconds an attempt, 30 seconds in all, with the
retries between them. Those are the handler's defaults for a call between services, and two kinds of API call don't fit
them:

- **A write.** Zabbix's frontend asks PHP for a `max_execution_time` of at least 300 seconds (`CFrontendSetup.php`,
  `MIN_PHP_MAX_EXECUTION_TIME`), and PHP doesn't notice that the client stopped waiting. A write cut at 10 seconds is
  reported as failed and then committed. The gate (§4) never sends it again, so nothing is gained by cutting it early.
- **A long read.** A read cut at 10 seconds is transient to the gate, so it is sent again while PHP and the database
  still run the first copy, up to the total: the heaviest query, two or three times at once.

So a call's deadline is the first of these that applies, and it replaces both the attempt and the total timeout, so
the call is tried once within it:

| Call | Deadline | Where it's set |
| --- | --- | --- |
| A method `ZabbixClientOptions.Timeouts` names | the value | `WithTimeout(method, timeout)`, `Timeouts:<method>` |
| `configuration.import`, `configuration.importcompare`, `configuration.export`, `history.clear`, and `massadd`, `massupdate`, `massremove` and `propagate` of hosts, host interfaces, templates and their groups | 300 seconds, PHP's least `max_execution_time` | the defaults `Timeouts` starts with |
| `history.get`, `trend.get` | 100 seconds | the defaults `Timeouts` starts with |
| Any other method that isn't safe to send twice (`ZabbixApiMethods.IsIdempotent`), one the model doesn't know included | 100 seconds | `ZabbixClientOptions.WriteTimeout` |
| Any other read | the standard handler's attempt and total | `ConfigureResilience`, `Resilience:` |

100 seconds is `HttpClient.Timeout`'s default and Azure SDK's `RetryOptions.NetworkTimeout`. The defaults are entries of
the options, not rules in the pipeline: a caller reads them, changes one, or removes one to put its method back on the
general deadlines. `WithTimeout(timeout)`, and the modules' `-TimeoutSec`, which calls it, is the caller's one deadline
for every call: it sets the attempt and total timeouts and `WriteTimeout`, and removes each default still in place, so
no call outlasts what the caller asked for. "Still in place" is a fact the table keeps and not a comparison of values:
an entry a verb, a configuration section or a `Configure` delegate wrote is the caller's and stays, also when it holds
the value the default has. A batch has the sum of its
calls' deadlines, up to a ceiling ([0027](0027-json-rpc-batch.md)): 300 seconds, or the longest deadline one of its
calls has when that is longer. Zabbix runs a batch in one PHP request, and `max_execution_time`, 300 seconds as Zabbix
is installed, ends that request as a whole, so the sum of 200 writes' 100 seconds (over five hours) is a wait no frontend
answers after, and a stalled one would hold the caller for all of it. There is no option for the ceiling: a server
whose frontend runs longer is one whose long methods have a longer timeout, `WithTimeout(method, …)` or
`WithTimeout(timeout)`, and a batch that holds such a call follows it.

A light read keeps 10 seconds because retrying it is what makes a restart of the frontend invisible, and a `host.get`
wide enough to pass it is the caller's to name. Raising the attempt for every read was rejected: a server that is down
would then take as long to report as the slowest call is allowed.

On the wire, `Connection.Timeout` stays the deadline for one node, and the
`Request` total bounds a whole call. The loops have no total: they retry until stopped. `proxy config` gets upstream's
600 seconds for the exchange after the connect, so a large configuration isn't cut at the connect's 10 seconds and then
asked for again forever.

### 7. Telemetry

Registration brings Polly's metrics and logs. The builder's name is `{component}.{role}` (`ZabbixActiveAgent.Upload`)
and the instance is the component's name, with the destination when it has several. The wire's
`zabbix.wire.failovers` and the agents' own events stay. Polly's retry event is logged at Debug for these pipelines, as
the loops already log the outcome. An application that exports metrics adds the meter `Polly`.

### 8. Without a container, and AOT

`AddZabbix…` registers the pipelines, and `CreateBuilder` runs that registration in its private container
([0013](0013-builders-verbs-and-typed-values.md) §1). A component built with a constructor gets the same pipelines from
the same internal factory. `Build()` builds each pipeline once, so a bad setting fails there. Polly's assemblies are
trim- and AOT-compatible, and the AOT smoke test publishes a component that retries.

### 9. Packages

`Zabbix.Wire` takes `Polly.Core`, which has no dependencies, and `Polly.Extensions`, which needs only logging and
options abstractions already in its closure, at 8.4.2, the version Microsoft's resilience packages are built on. It
doesn't take `Microsoft.Extensions.Resilience`, whose six further packages add an enricher an application can add
itself, and `Zabbix.Agent` drops it: its send loop retries on the wire's pipelines. 0006 §2 changes accordingly: Polly
comes off `Zabbix.Wire`'s forbidden list, and `DesignConformanceTests` follows.

## Consequences

- A failed `active checks` or `proxy config` backs off as upstream does, instead of asking every tick.
- A wire call fails after up to 30 seconds instead of after one walk: `Send-ZbxData` and a script that expects a fast
  failure wait longer.
- A lost reply to the push agent's `sender data` repeats values, as it did before; the store's promise is at-least-once.
- `Resilience` reloads while a component runs, as the API client's resilience handler does: the one exception to 0013's
  rule that a component is fixed once built, because Microsoft's pipelines reload by design.
- Retries stack if a caller adds another: a retry in `AddResilience`, or a resilient exchange handed to
  `ZabbixProxyUplink`. A send loop that delivers through a wire client doesn't stack: each delivery is one attempt, and
  only the loop's `Upload` retries.

## Alternatives considered

- **Polly inside the walk**, retrying each node. Rejected: the walk is upstream's, and a retry per node multiplies a
  dead cluster's wait by its size.
- **`Microsoft.Extensions.Resilience` in `Zabbix.Wire`.** Rejected for its closure; Polly's own registration gives the same
  pipelines, telemetry and reloads.
- **A caller's `ShouldHandle` that replaces the gate**, as `HttpStandardResilienceOptions` allows. Rejected: replacing it
  sends a committed write twice, the failure this decision exists to prevent.
- **One options type for each component.** Rejected: the roles are the same wherever they appear, so one type with three
  roles keeps one verb for every builder; each component reads the roles it uses, and its documentation says which.
