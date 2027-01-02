<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0020. A start that doesn't wait on the Zabbix server

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amended by:** [0025](0025-review-of-the-finished-shape.md), for §1: the trapper opens with the start when the proxy has one.
- **Amends:** [0014](0014-connection-resilience.md) §3 (the first `active checks` and the first `proxy config` are no
  longer part of the start)

## Context

This section describes the code as this record found it, before the decision.

[0014](0014-connection-resilience.md) §3 made the first `active checks` and the first `proxy config` one attempt, "so a
server that is down doesn't hold up the host's start". One attempt still holds it up:

- `ZabbixHostedComponent.StartingAsync` forwards to the component. In that phase the active agent awaits its first
  item list (`ZabbixActiveAgentDestination.cs`, `RefreshFirstAsync`), and the active proxy its first configuration
  (`ZabbixActiveProxy.cs`, `PullFirstConfigAsync`, "the first configuration before the port opens").
- An attempt walks the cluster's nodes, up to `nodes × Timeout`, with `Timeout` 10 seconds. Once connected, the proxy's
  pull may take `ConfigurationTimeout`, 600 seconds.
- Every hosted service's `StartingAsync` and `StartAsync` run before the web server starts. An ASP.NET Core
  application with an agent serves nothing until a Zabbix server answers or the walk times out.

These two are the only components that wait at start today. 0014's source table weighed resilience documents and no
hosting document.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Generic host](https://learn.microsoft.com/dotnet/core/extensions/generic-host), [`Host.cs`](https://github.com/dotnet/runtime/blob/main/src/libraries/Microsoft.Extensions.Hosting/src/Internal/Host.cs) | Start runs `StartingAsync`, `StartAsync` and `StartedAsync` of every hosted service, in registration order, and then `ApplicationStarted` | Context, §1 |
| [Background tasks with hosted services](https://learn.microsoft.com/aspnet/core/fundamentals/host/hosted-services) | `StartAsync` should be short: nothing after it starts until it completes, and it runs before the server starts | §1 |
| [`BackgroundService`](https://github.com/dotnet/runtime/blob/release/10.0/src/libraries/Microsoft.Extensions.Hosting.Abstractions/src/BackgroundService.cs) | In .NET 10 `StartAsync` runs `ExecuteAsync` on `Task.Run` and returns a completed task | §1 |
| [.NET Aspire, client integrations](https://github.com/microsoft/aspire/blob/main/src/Components/README.md) | An integration that connects at start-up does it behind a switch (`DisableAutoActivation`) | §2 |
| [Health checks in ASP.NET Core](https://learn.microsoft.com/aspnet/core/host-and-deploy/health-checks) | Checks run on every probe; tags select the checks of each endpoint, readiness and liveness among them | §3 |
| [Polly: retry](https://www.pollydocs.org/strategies/retry.html) | Retry is not for periodic work: the first strategy is the outermost, and a cadence stays a timer (as 0014 §3 cites) | §1 |

Zabbix's own proxy was not read for the order of its trapper and its first configuration: the pinned sources hold the
PHP frontend and `create/src/schema.tmpl`, not the proxy's C code. §1 decides the order on the SDK's own ground.

## Decision

### 1. The first exchange is the loop's first turn

- The active agent's first `active checks` becomes the first turn of its refresh loop, and the active proxy's first
  `proxy config` the first turn of its configuration loop. Each turn runs on the `Config` pipeline, so a failure backs
  off from the first delay, as 0014 §4 has every later turn do.
- `StartingAsync` builds the store, the link and the pipelines, and makes no call. `StartAsync` starts the loops and
  returns.
- The standalone path does the same: `await agent.StartAsync()` returns once the loops run, as 0010 has the hosted and
  the standalone component behave alike.
- The active agent's send loop runs from the start, so values a poll or meter source produces are stored while the
  item list is still on its way, as they are when a later refresh fails.
- The proxy's trapper opens at start. Until the first configuration is admitted the proxy's admission is empty: a
  trapped value is refused with "failed", as for a host the server never named, and `active checks` fails for every
  host. Senders and agents then retry as they do against any proxy that doesn't know them.
- The push agent and the passive components made no call at start before this record, and don't change.

*Amended by [0025](0025-review-of-the-finished-shape.md) §6:* The trapper, when the proxy has one, opens with the start and answers `failed` until the first configuration is admitted.

*Amended December 2026:* it answers the whole request `failed`, not each value. An agent whose request was answered `success` dropped
the values counted as failed in it, so a proxy that had just restarted lost what its agents sent until the server configured it.

### 2. Who needs the old order asks for it

One option, with one name, on each component that waited at start before this record:

```csharp
public sealed class ZabbixActiveAgentOptions
{
    /// <summary>Whether StartAsync waits for the first item list. False by default.</summary>
    public bool WaitForServerAtStart { get; set; }
}

public sealed class ZabbixProxyOptions
{
    /// <summary>
    /// Whether an active proxy's StartAsync waits for the first configuration. False by default.
    /// </summary>
    public bool WaitForServerAtStart { get; set; }
}
```

- When set, `StartAsync` awaits the first turn, as `StartingAsync` did before this record, and a failure of that turn fails the
  start. The host's `StartupTimeout` and the token bound the wait. The wait ends with the server's first answer, a refusal
  included: a server that doesn't know the host yet has answered.
- The options bind from configuration (`"WaitForServerAtStart": true`), and are read once, at start.
- A passive proxy reads no configuration at start, so the option has no effect there, and its summary says so.
- A batch job or a test that needs the item list before it continues sets the option. A web application leaves it.
- `Start-ZbxActiveAgent` and `Start-ZbxActiveProxy` set it by default, since a command finishes its action, and take
  `-NoWait` to leave it unset. The wait has a bound: `-Timeout`, a `TimeSpan`, 30 seconds unless given. When it passes,
  the command stops the session it started and ends with a timeout error that names the server. `-NoWait` returns at
  once, and the two can't be given together.

### 3. Readiness is the health check's

The components' health check already reports Degraded with "nothing delivered since the start". It gains the same
for a component that has had no item list or no configuration since the start, so an orchestrator that probes
readiness sees the wait the start no longer shows.

## Rejected

- **Keep the start as it is and document it.** The application's own endpoints would still wait on a server it
  doesn't depend on to serve them.
- **Waiting in `StartedAsync`.** It runs before `ApplicationStarted` too, so it holds up the same signal.
- **A start timeout of a few seconds.** Any number is wrong for some fleet: a cluster of five nodes at 10 seconds
  each already takes 50.
- **`BackgroundService` for the components.** They need all six lifecycle phases (`IHostedLifecycleService`), which
  their shutdown order relies on; only the start's call moves.
- **On by default, a switch to turn it off**, as Aspire's auto-activation. Aspire activates a client to fail fast on a
  bad configuration; here the options validator already fails `Build()` and the start on that, and the server's
  absence is not a bad configuration.
- **A name per component** (`WaitForConfigurationAtStart` on the proxy). One name lets a document, a guide and a
  command say the same thing for both.
- **The trapper opening only when the first configuration arrives.** The port would open at a time nobody can
  predict, and a sender would see a refused connection where an empty admission answers it.
- **No wait in the PowerShell commands**, as in C#. A script's next line expects the session the command started to
  be working; `-NoWait` serves the script that doesn't.

## Consequences

- Behaviour changes: `host.StartAsync()` and `agent.StartAsync()` return before the server has answered. Code that
  read the item list or the configuration right after the start sets the option.
- A failed first exchange is logged and retried by the loop, and no longer fails the start. A wrong host name shows
  in the log and the health check, not as an exception from `StartAsync`.
- The proxy's trapper opens with its start, earlier than before this record, and refuses values until the first configuration.
- `Start-ZbxActiveAgent` and `Start-ZbxActiveProxy` keep waiting, and gain `-NoWait`.
- The guides for the agents and proxies say when the first exchange happens and how to wait for it.
