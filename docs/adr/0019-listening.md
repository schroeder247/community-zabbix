<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0019. Where a component listens: Kestrel's `Listen` verbs, and the listener in the root namespace

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amended by:** [0025](0025-review-of-the-finished-shape.md), for §1: an active proxy's trapper is off until a `Listen…` verb or `UseTrapper` asks for one.
- **Amends:** [0013](0013-builders-verbs-and-typed-values.md) §2 (a `Listen…` row in the verb table; `UseSocketTransport`
  and the proxies' `WithTrapper` go); [0002](0002-package-ids.md), 2026-11-03 amendment (the listener's entry types
  leave `Community.Zabbix.Listening`)

## Context

This section describes the code as this record found it, before the decision.

Five components accept connections: the listener, the passive agent, both proxies (their trapper) and the push agent's
trapper. They say where to listen in four ways:

- The listener: `UseSocketTransport(IPEndPoint)` and `UseSocketTransport(int port)`, which binds
  `new IPEndPoint(IPAddress.Any, port)`, IPv4 only.
- The proxies and the push agent: `WithTrapper(int port)` and `WithTrapper(IPEndPoint)`, each with an
  `Action<ZabbixListenerOptions>` twin, and `WithTrapper(IConfiguration)`.
- The push agent's trapper takes its peers only as text inside that delegate:
  `.WithTrapper(10051, o => o.AllowedPeers.Add("10.0.0.0/8"))`. Its builder isn't an `IZabbixPeersBuilder`, so
  `AllowPeer(IPNetwork)` doesn't reach it.
- The passive agent has no verb: `Configure(o => o.Address = "127.0.0.1")`.

`ZabbixListenerOptions` holds one `Address` and one `Port`, and `ZabbixListener.LocalEndPoint` one endpoint. There is
no loopback shortcut, and no way to listen on two addresses, which Zabbix's own agent does.

`UseSocketTransport` also breaks 0013 §2's own meaning: `Use…` picks the one component of its kind, and an endpoint
isn't a component.

`ZabbixListener.CreateBuilder()` returns `Community.Zabbix.Listening.ZabbixListenerBuilder`, while its interface,
options, verbs and `AddZabbixListener` are in `Community.Zabbix`. Every other component with a `CreateBuilder` is in the
root namespace, so the listener alone needs a second `using`. [0017](0017-host-entry-points.md) §4 already moved
`MapZabbixConnector`.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [`KestrelServerOptions`](https://github.com/dotnet/aspnetcore/blob/main/src/Servers/Kestrel/Core/src/KestrelServerOptions.cs) | `Listen(IPAddress, int)`, `Listen(IPEndPoint)`, `Listen(EndPoint)`, `ListenLocalhost(int)` and `ListenAnyIP(int)`, each with an `Action<ListenOptions>` twin. Each call adds an endpoint. `ListenLocalhost` listens on `::1` and `127.0.0.1`, and doesn't support port 0. `ListenAnyIP` listens on `[::]`, or on `0.0.0.0` where IPv6 isn't supported. The only overloads that take a string are `ListenUnixSocket(string socketPath)` and `ListenNamedPipe(string pipeName)` | §1 |
| [`IPAddress` class, .NET 10](https://learn.microsoft.com/dotnet/api/system.net.ipaddress?view=net-10.0) | `IsIPv4MappedToIPv6` "gets whether the IP address is an IPv4-mapped IPv6 address"; `MapToIPv4()` maps it to an IPv4 address | §1 |
| [`zabbix_agentd` configuration](https://www.zabbix.com/documentation/8.0/en/manual/appendix/config/zabbix_agentd) | `ListenIP` is "a comma-delimited list", default `0.0.0.0`; `ListenPort` is one port, default 10050 | §1 |
| [`SqlServerDbContextOptionsBuilderExtensions`](https://github.com/dotnet/efcore/blob/main/src/EFCore.SqlServer/Extensions/SqlServerDbContextOptionsBuilderExtensions.cs) | `UseSqlServer(…, Action<SqlServerDbContextOptionsBuilder>? sqlServerOptionsAction)`: a nested builder configures one part | §2 |
| [Framework design guidelines, extension methods](https://learn.microsoft.com/dotnet/standard/design-guidelines/extension-methods) | Put extensions in the namespace of the feature they belong to | §3 |
| [Options pattern guidance for library authors](https://learn.microsoft.com/dotnet/core/extensions/options-library-authors), "Namespace guidance" | Registration methods are named `Add{Service}`. Consider a namespace that clearly identifies the package; don't use `Microsoft.Extensions.DependencyInjection` in a package that isn't Microsoft's | §3 |
| [Names of namespaces](https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-namespaces) | `<Company>.<Product>[.<Feature>]`; a namespace groups types by feature | §3 |

## Decision

### 1. `Listen…` on every builder that accepts connections

```csharp
extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPeersBuilder   // the listener, the passive agent, both proxies, a trapper
{
    public TBuilder Listen(IPEndPoint endPoint);
    public TBuilder Listen(IPAddress address, int port);
    public TBuilder ListenLocalhost(int port);
    public TBuilder ListenAnyIP(int port);
}

public class ZabbixListenerOptions
{
    public IList<IPEndPoint> EndPoints { get; }          // new: what the Listen… verbs add
    public string Address { get; set; } = "0.0.0.0";     // Zabbix's ListenIP: a comma-delimited list
    public int Port { get; set; }                        // Zabbix's ListenPort
    public IReadOnlyList<IPEndPoint> GetEndPoints();     // replaces ToEndPoint()
}
```

- The verbs carry Kestrel's meaning: each call adds one endpoint with its own port. Calling a verb never throws for
  a second port.
- `ListenLocalhost` adds `127.0.0.1` and `::1` at the port, and refuses port 0, as Kestrel's does.
- `ListenAnyIP` adds `[::]` at the port. An endpoint at `[::]` binds one socket for both families, or `0.0.0.0` where
  the host has no IPv6, as Kestrel's does.
- A configuration document keeps Zabbix's own spelling: `Address`, a comma-delimited list as `ListenIP` is, and one
  `Port`. When `EndPoints` is empty, `GetEndPoints()` expands every address at that port; when it isn't, the
  endpoints are used and `Address` and `Port` are not read.
- The peer check compares an IPv4-mapped IPv6 address (`IsIPv4MappedToIPv6`) as its IPv4 address (`MapToIPv4()`), so
  `AllowPeer(IPAddress.Parse("10.0.0.5"))` admits that peer when it reaches a dual-stack `[::]` socket.
- The running `ZabbixListener` exposes `LocalEndPoints`, an `IReadOnlyList<EndPoint>`, one per bound socket, with the
  port the platform picked for port 0. `LocalEndPoint` goes: several sockets have no one endpoint.
- The verbs go into `ZabbixPeersBuilderExtensions` beside `AllowPeer` and `AllowPsk`, through the interface's
  internal `ConfigureListener`.
- There is no `Action<ListenOptions>` twin: TLS and timeouts are the component's, set by `WithPsk`,
  `WithCertificate` and `WithTimeout`, not one endpoint's.

| Was | Is |
| --- | --- |
| `UseSocketTransport(IPEndPoint)` | `Listen(IPEndPoint)` |
| `UseSocketTransport(int port)` | `ListenAnyIP(port)`, which now includes IPv6 |
| A proxy's `WithTrapper(int port)`, `WithTrapper(IPEndPoint)`, their `Action<ZabbixListenerOptions>` twins and `WithTrapper(IConfiguration)` | `Listen…` on the proxy's builder, which turns its trapper on: `.ListenAnyIP(10051).AllowPeer(…)`. A document's `Trapper` section binds through the proxy's `Bind` |
| `Configure(o => o.Address = …)` on a passive agent | `Listen…` |
| `ZabbixListenerOptions.ToEndPoint()` | `GetEndPoints()` |
| `ZabbixListener.LocalEndPoint` | `LocalEndPoints` |

`services.AddZabbixSocketTransport()` stays: it registers Kestrel's socket transport, which is a component.

*Amended by [0025](0025-review-of-the-finished-shape.md) §6:* An active proxy opens its trapper only when a `Listen…` verb on its builder, or `UseTrapper = true` (a document row's `UseTrapper` key), asks for one; a passive proxy always opens it, whatever `UseTrapper` says.

### 2. A push agent's trapper is a nested builder

```csharp
public interface IZabbixTrapperBuilder : IZabbixPeersBuilder, IZabbixConnectionBuilder;   // Name and Services

extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPushAgentBuilder
{
    public TBuilder WithTrapper(Action<IZabbixTrapperBuilder> configure);
    public TBuilder WithTrapper(int port);                // WithTrapper(t => t.ListenAnyIP(port))
    public TBuilder WithTrapper(IConfiguration section);  // unchanged
}

agent.WithTrapper(t => t.ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .AllowPsk("relay", key));
```

- The trapper's builder has the agent's `Name` and `Services`, and writes the agent's `ZabbixListenerOptions`. The
  `Allow…`, `Listen…` and connection verbs then reach it with no copy.
- An agent still has one trapper. A second `WithTrapper` applies after the first, so its `Listen…` calls add
  endpoints.
- The `WithTrapper(int, Action<ZabbixListenerOptions>)`, `WithTrapper(IPEndPoint)` and
  `WithTrapper(IPEndPoint, Action<ZabbixListenerOptions>)` forms go.
- `IZabbixTrapperBuilder` is declared in `Zabbix.Proxy`, beside `IZabbixPeersBuilder` and
  `ZabbixTrapperAgentBuilderExtensions`.

### 3. The listener's entry types are in the root namespace

The types a caller constructs move to `Community.Zabbix`: `ZabbixListener`, `ZabbixListenerBuilder`, `ZabbixTrapper`,
`ZabbixTrapperSource` and `ZabbixPassiveCheckResponder`. The types a caller meets as a handler's parameters,
`ZabbixRequest` and `ZabbixConversationContext`, stay in `Community.Zabbix.Listening`: a lambda doesn't name them.

This is the rule [0021](0021-namespaces.md) states for the whole SDK. One `using Community.Zabbix;` then reaches every
component's `CreateBuilder`, `Add…`, `Map…` and the types they return.

## Rejected

- **One port for every address**, as Zabbix's `ListenPort` has it, with a verb that throws for a second port. A verb
  named after Kestrel's should mean what Kestrel's means; Zabbix's spelling stays where Zabbix's users write it, in the
  configuration document.
- **Kestrel's `Action<ListenOptions>` twin on each verb.** Kestrel's endpoints each have their own TLS and pipeline; a
  Zabbix component has one TLS setting and one handler, as upstream's agent has.
- **`Listen` that replaces**, so one address per component. Upstream's agent lists several, and `ListenLocalhost` needs
  two.
- **Keeping `UseSocketTransport(endPoint)` beside `Listen`.** Two verbs for one thing is what 0013 §2 removed.
- **`ListenAnyIP` as IPv4 only**, as `UseSocketTransport(int)` was. `Listen(IPAddress.Any, port)` remains for IPv4
  alone.
- **Keeping `LocalEndPoint` as the first of `LocalEndPoints`.** With several sockets "the first" is an order nobody
  chose, and a caller who read it would miss the others.
- **Keeping the proxies' `WithTrapper` beside `Listen…`.** Two verbs would say where one trapper listens.
- **Moving `ZabbixRequest` and `ZabbixConversationContext` too.** They are reached through a delegate, and the root
  stays for what a caller names.

## Consequences

- Breaking: `UseSocketTransport(endPoint)`, `UseSocketTransport(int)`, every form of the proxies' `WithTrapper`, the
  push agent's endpoint forms, `ZabbixListenerOptions.ToEndPoint()` and `ZabbixListener.LocalEndPoint` go; five types
  change namespace; `ZabbixListenerOptions.Address` is a list.
- `ListenAnyIP` listens on IPv6 too, so a test that dialled `127.0.0.1` still connects, and one that read the bound
  address as `0.0.0.0` reads `[::]`.
- The guides `listeners.md`, `zabbix-agents.md` and the proxies' guide change their examples; the modules'
  `-ListenAddress` takes a list.
- An application written for upstream's `ListenIP=127.0.0.1,10.0.0.5` binds the same addresses from configuration.
