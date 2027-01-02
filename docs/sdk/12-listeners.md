<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 12. Listeners

**The .NET path** · Chapter 12 of 16 · Advanced · Before this: [11. Proxies](11-proxies.md)

## Why it's included

Sometimes Zabbix data needs to flow into your application rather than out of it: values that `zabbix_sender` scripts
push at a site, or the stream of events and history that a Zabbix 7.0+ connector posts. A listener accepts those
connections with the server's own protocol, so existing scripts and connectors work unchanged, and hands the data to your
code, to a store, or on to the server.

## What it can do

| Task | Where |
| --- | --- |
| Relay values from `zabbix_sender` and other senders through your application | [Relay values from senders](#relay-values-from-senders) |
| Limit who may connect, and require TLS | [Choose who may connect](#choose-who-may-connect), [Accept encrypted connections](#accept-encrypted-connections) |
| Receive a Zabbix connector's stream of events and history | [Receive a connector's stream](#receive-a-connectors-stream) |
| Build a listener of your own from the protocol pieces | [Build your own from the pieces](#build-your-own-from-the-pieces) |

## Start here

A listener takes connections from Zabbix peers. Use a trapper to take values from `zabbix_sender` and pass them on, and the
connector endpoint to take the stream a Zabbix connector posts. Both are in `Community.Zabbix.Proxy`, which brings
`Community.Zabbix.Agent` with it. The [passive agent](07-agents.md) and the [proxies](11-proxies.md) are listeners too.

```bash
dotnet add package Community.Zabbix.Proxy --prerelease
```

Listeners bind sockets through Kestrel's socket transport. They start no web host, and leave a web application's own Kestrel
settings alone. Only the connector endpoint runs in a web application.

## Relay values from senders

```csharp
using System.Net;
using Community.Zabbix;

await using ZabbixPushAgent relay = ZabbixPushAgent.CreateBuilder("relay")
    .AddServerActive("zbx-server-01")
    .WithTrapper(t => t.ListenAnyIP(10051)
        .AllowPeer(IPNetwork.Parse("10.0.0.0/8")))                  // required: an empty list is refused
    .Build();
await relay.StartAsync();
```

Values sent to port 10051 by anyone in `10.0.0.0/8` go into the agent's store and on to `zbx-server-01`. The trapper is one of the
[push agent's](07-agents.md) sources:

- It starts after the agent and stops before it, and goes with the agent.
- What it reported as processed reaches the store before the agent drains, unless the drain window closes first (event 3008).
- A later `WithTrapper` for the same agent sets up the same trapper. It applies after the earlier call, so its `Listen…` calls
  add endpoints.

The [RelayHost sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/RelayHost) runs a relay in a worker
service, its server and its trapper set up from `appsettings.json`. Point `zabbix_sender` at a relay, and active agents at a
[proxy](11-proxies.md). A trapper reads rows by host and key, which is how `zabbix_sender` names them. An active agent of 4.4 or
later names its items by id, which only a proxy can resolve, because a proxy holds the server's configuration. Its rows count as
failed at a relay.

## Choose who may connect

Every listener fails closed: it needs a list of who may connect.

```csharp
builder.WithTrapper(t => t.ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))             // a CIDR block
    .AllowPeer(IPAddress.Parse("192.0.2.10"))             // an address
    .AllowPeer("zbx-01.example"));                        // a DNS name
```

- `AllowedPeers` reads as Zabbix's `Server=` setting does: IP addresses, CIDR blocks, and DNS names, one per entry or
  comma-separated. `IPNetwork` and `IPAddress` are in `System.Net`.
- You must write out "everyone", as `0.0.0.0/0,::/0`.
- A name is resolved on each connection, and the operating system's resolver caches it. A name that doesn't resolve matches nothing
  (event 6006).
- An empty list is refused. `Build()`, and `StartAsync` on a listener you construct, throw `InvalidOperationException` saying
  what to set, and a host's validation at start throws `OptionsValidationException`.
- The builders of a passive agent, a proxy, a listener and a push agent's trapper take its peers typed:
  `AllowPeer(IPNetwork.Parse("10.0.0.0/8"))`, `AllowPeer(IPAddress)`, or `AllowPeer("zbx-01.example")` for a DNS name. Each
  call adds one entry to `AllowedPeers`.

Each connection is checked in this order, and then gets one framed request and its reply:

1. The per-peer limit
2. The peer list
3. The listener's concurrency limit
4. The protection it arrives with (`TlsAccept`)

A refused connection is closed without a reply. It's logged once per peer and reason an hour (event 6003), and counted on
`zabbix.listener.rejected_connections` with its reason: `peer_limit`, `peer_not_allowed`, `listener_full`,
`unencrypted_not_allowed`, `tls_not_allowed`, or `connection_refused`. A connection whose `Timeout` passes before it's served is
logged the same way, with the reason `timeout`.

A connection that waits for a slot under `MaxConcurrentConnections` is counted on `zabbix.listener.queued_connections` until it
gets one. Each TLS handshake is counted on `zabbix.listener.active_tls_handshakes` while it runs and timed on
`zabbix.listener.tls_handshake.duration`, with its kind in `zabbix.tls.accept` and `error.type` when it fails. These are
Kestrel's `kestrel.queued_connections`, `kestrel.active_tls_handshakes` and `kestrel.tls_handshake.duration`, under the
listener's name.

## Accept encrypted connections

```csharp
builder.WithTrapper(t => t.ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .AllowPsk("web-01", Convert.FromHexString(File.ReadAllText("web-01.psk").Trim())));   // unencrypted connections are refused
```

- For certificate mode, set `o.Tls = new ZabbixTlsOptions { CertificateFile = …, KeyFile = …, CaFile = … }`. Leave `Tls.Mode`
  unset, because `TlsAccept` decides.
- The builders of a passive agent, a proxy, a listener and a push agent's trapper take a peer's key as bytes:
  `AllowPsk("web-01", key)` adds it to `AllowedPsks` as hex. A listener that took only unencrypted connections, its default,
  then takes pre-shared-key ones only.
- In options, `TlsAccept` says which protections are accepted and `AllowedPsks` maps an identity to its hex key.
- A credential the accept set never uses, such as a key set while `TlsAccept` stays `Unencrypted`, fails validation.

See [TLS and PSK](14-tls-and-psk.md), and [Security](../../SECURITY.md) for what the TLS checks and what it doesn't.

## Set a listener's options

A listener reads `ZabbixListenerOptions` once, at start. A configuration reload doesn't rebind a port or change a running listener's
peers. A push agent's trapper's verbs write these options under the agent's name, and a proxy's are its `Trapper`.

| Option | Default | Meaning |
| --- | --- | --- |
| `EndPoints` | None | Where to bind, a socket each: what the `Listen` verbs add. When it has any, `Address` and `Port` aren't read. |
| `Address`, `Port` | `0.0.0.0`, 10051 (10050 for a passive agent) | Where to bind without `EndPoints`, as Zabbix's `ListenIP` and `ListenPort`: `Address` is one address or a comma-delimited list, each bound at `Port`. Port `0` lets the platform pick. |
| `AllowedPeers` | None (required) | Who may connect. |
| `MaxConnectionsPerPeer` | 16 | Beyond it, a peer's connection is refused, not queued. |
| `MaxConcurrentConnections` | 256 | Beyond it, as many again wait for a slot, and the rest are refused. |
| `Timeout` | 30 s | One request, connect to reply. |
| `MaxPayloadBytes` | 16 MiB | The largest frame accepted. A passive proxy takes its server's configuration up to 128 MiB, or up to this when it's higher. |
| `Compress` | `false` | Whether replies are compressed. |
| `TlsAccept` | `Unencrypted` | A set of `ZabbixTlsAcceptModes`: `Unencrypted`, `Psk`, `Certificate`. |
| `Tls`, `AllowedPsks` | None | The certificate files, or PSK identities and their hex keys. |

A relay's intake buffer holds as many values as each of the push agent's stores: its `MaxItems`, 100,000 unless set.

## Read what a trapper answers

A trapper reads `sender data` and `agent data` frames and answers as a server does: `success`, with the processed, failed, and total
counts and the seconds spent in `info`. A sender reads it as [Read the reply](05-wire-client.md#read-the-reply) shows.

| A row | Counts as |
| --- | --- |
| Names a host and a key that parses, and the writer behind the trapper kept the value | Processed |
| Carries no value | Processed, and nothing is written |
| Names no host or key, or its key doesn't parse | Failed |
| Has an `ns` outside its range, or is marked not supported and gives no reason | Failed |
| The writer didn't keep it: a full intake buffer (the push agent's `MaxItems`), or a store that refused it | Failed |

- A proxy's trapper writes straight to the proxy's store. Over a durable store, a value counts as processed only once it's committed.
- A relay's trapper writes to its intake buffer, and the agent moves values from there to the store. A value counts as processed once
  it's in the buffer, so a store's refusal or a failed commit doesn't reach the sender.
- An agent reads only `response`, and drops what it sent on `success`. So `agent data` with a value the writer had no room for (a full
  store, in `Wait` and in `DropWrite` mode alike: the agent still holds the value, so turning it away loses nothing), or
  whose commit failed, is answered `failed` with the same counts in `info` (event 6104), and the agent sends the frame again. The
  agent's session moves only over the values before the first one that wasn't stored, so the copies of those are dropped as
  duplicates and the rest are stored then. A value a rule refused still counts as failed in a `success`, since sending it again
  changes nothing. `sender data` is always answered `success` with the failed count, which is what `zabbix_sender` reads.
- A frame that isn't a trapper request is answered `failed`, with `the request is not sender data` in `info` (event 6101).
- The counts are `zabbix.listener.trapper.values`, tagged `processed` or `failed`.

## Receive a connector's stream

A Zabbix connector (`New-ZbxConnector`, or `connector.create`) streams item values and events as newline-delimited JSON over HTTP.
`MapZabbixConnector` maps the endpoint it posts to, in a `Microsoft.NET.Sdk.Web` project, and writes each record into a channel.
`AddZabbixConnector` registers who may post, under a name the endpoint takes. On the host builder, `builder.AddZabbixConnector(name)`
binds the row `Zabbix:Connectors:{name}`, and the endpoint reads it again after a reload, so a rotated token needs no restart:

The server streams only when it runs connector workers. Its `StartConnectors` setting is 0 by default, and the server then logs
`connectors cannot be used without connector workers` and posts nothing, so the endpoint stays silent. Set `StartConnectors=1` or
more in `zabbix_server.conf`, or `ZBX_STARTCONNECTORS=1` on Zabbix's server container, and restart the server.

```csharp
using System.Threading.Channels;
using Community.Zabbix;
using Community.Zabbix.Connector;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddZabbixConnector("events");                                              // Zabbix:Connectors:events: BearerToken, AllowedPeers
WebApplication app = builder.Build();

Channel<ZabbixConnectorRecord> records = Channel.CreateBounded<ZabbixConnectorRecord>(
    new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.Wait });    // Wait paces the server and loses nothing
app.MapZabbixConnector("/zabbix/connector", "events", records.Writer);
await app.RunAsync();
```

`builder.Services.AddZabbixConnector` registers the same options from code or a section you pass, with or without a name.

Read `records.Reader`. Each record is a `ZabbixConnectorValue` (an item value: `ItemId`, `Host`, `Type`, `Value`, `Clock`) or a
`ZabbixConnectorEvent` (an event: `EventId`, `Name`, `Severity`, `Hosts`, `Tags`). A value's `Value` is its text, as the API's
`history.get` answers it, and a log value's `Timestamp` is a `DateTimeOffset`.

In code, `AllowPeer` adds to `AllowedPeers` as a listener's verb does: an `IPNetwork`, an `IPAddress`, or a DNS name.

```csharp
builder.Services.AddZabbixConnector(options => options
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .AllowPeer("zbx-01.example"));
```

The endpoint fails closed: options with no `BearerToken`, no `AllowedPeers`, and no explicit `AllowAnonymous = true` fail
validation, with `OptionsValidationException`, when the host starts and when the endpoint is mapped. With a token and a peer list,
a request needs both. The peer is the connection's remote address, so behind a reverse proxy, configure forwarded headers.

- `MapZabbixConnector` without `AddZabbixConnector` throws `InvalidOperationException` that names it.
- `builder.AddZabbixConnector()` binds the row `Zabbix:Connector`, and `builder.AddZabbixConnector(name)` the row
  `Zabbix:Connectors:{name}`; on the service collection, `AddZabbixConnector(section)` binds a section you choose.
- `AddZabbixConnector(name, …)` and `MapZabbixConnector(pattern, name, …)` register and map more than one connector.
- `MapZabbixConnector(pattern, sink, options)` reads options you build once, and needs no `AddZabbixConnector`.
- It returns a `ZabbixConnectorEndpointConventionBuilder`, so `.RequireAuthorization()` and your other conventions apply. The
  endpoint stays out of the API description, and the SDK maps nothing by default.

To take the records in your own code, give a handler. The answer is 200 once it returns, and 503 when it throws (event 6304). Its
first parameter can be a service, which comes from the request's scope:

```csharp
using Community.Zabbix;
using Community.Zabbix.Connector;

app.MapZabbixConnector("/zabbix/events", async (IReadOnlyList<ZabbixConnectorRecord> batch, CancellationToken cancellationToken) =>
{
    foreach (ZabbixConnectorEvent problem in batch.OfType<ZabbixConnectorEvent>())
        await Console.Out.WriteLineAsync(problem.Name.AsMemory(), cancellationToken);
});
```

With a service, name its type. The endpoint resolves it from the request's scope for each batch:

```csharp
using Community.Zabbix;
using Community.Zabbix.Connector;

builder.Services.AddScoped<ProblemDesk>();
// ...
app.MapZabbixConnector<ProblemDesk>("/zabbix/problems", (desk, batch, cancellationToken) => desk.OpenAsync(batch, cancellationToken));

sealed class ProblemDesk
{
    public ValueTask OpenAsync(IReadOnlyList<ZabbixConnectorRecord> batch, CancellationToken cancellationToken)
        => ValueTask.CompletedTask;          // open a ticket for each ZabbixConnectorEvent
}
```

```mermaid
flowchart TD
    post["The server posts a batch"] --> peer{"Is the peer in<br/>AllowedPeers?"}
    peer -->|"no"| r403["403"]
    peer -->|"yes"| token{"Is the bearer<br/>token right?"}
    token -->|"no"| r401["401"]
    token -->|"yes"| parse{"Is every line<br/>a record?"}
    parse -->|"no"| r400["400, and nothing<br/>is delivered"]
    parse -->|"yes"| deliver{"Did the channel or<br/>the handler take it?"}
    deliver -->|"no"| r503["503"]
    deliver -->|"yes"| r200["200"]
```

The endpoint checks the peer, then the token, then the whole body, and only then delivers the records. A check you didn't configure,
the peers or the token, lets the request through.

| Reply | When | What the server does |
| --- | --- | --- |
| 200 | Every record is in the channel | Moves on |
| 400 | A line is neither an item value nor an event, and nothing is written (event 6301) | Logs the `error` and drops the batch |
| 401 | The bearer token is missing or wrong (event 6303) | Doesn't retry |
| 403 | The peer is outside `AllowedPeers` (event 6303) | Doesn't retry |
| 503 | The channel completed while records were being written (event 6302), or the handler threw (event 6304) | Sends the whole body again |

Delivery is at least once. The server sends a body again after a 503 or a transport failure, so de-duplicate by `ItemId` and `Clock`,
or by `EventId`.

Outside ASP.NET Core, `ZabbixConnectorFeed.ReadAsync(body, cancellationToken)` reads the records from any stream, a request body or
a file, as they arrive. `ZabbixConnectorFeed.Parse` reads one line or a whole body at once. A line that's neither an item value nor
an event throws `JsonException`.

## Build your own from the pieces

The classes above are built from public pieces, and each works on its own. Here, a listener of your own runs a trapper:

```csharp
using System.Net;
using System.Threading.Channels;
using Community.Zabbix;

Channel<ZabbixValue> values = Channel.CreateBounded<ZabbixValue>(
    new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.Wait });

await using ZabbixListener listener = ZabbixListener.CreateBuilder()
    .Listen(IPAddress.Loopback, 0)                                   // port 0: the platform picks one
    .AllowPeer(IPAddress.Loopback)
    .OnRequest(new ZabbixTrapper(values.Writer).Handler)
    .Build();
await listener.StartAsync(cancellationToken);                        // binds the port and starts accepting
Console.WriteLine(string.Join(", ", listener.LocalEndPoints));
```

- The listener, its builder, the trapper and the responder are in `Community.Zabbix`, with every component's `CreateBuilder`,
  and so are a handler's parameters, `ZabbixRequest` and `ZabbixConversationContext`: a handler that takes services types every
  parameter, and needs no other `using` to do it.
- `Listen`, `ListenLocalhost` and `ListenAnyIP` are Kestrel's verbs, and mean what Kestrel's mean: each call adds an endpoint, a
  socket of its own on Kestrel's socket transport, with its own port. `Listen` takes an `IPEndPoint`, or an `IPAddress` and a
  port. `ListenLocalhost(port)` binds `127.0.0.1` and `::1`, and refuses port `0`. `ListenAnyIP(port)` binds `[::]`, which takes
  IPv4 peers too, or `0.0.0.0` on a host without IPv6; `Listen(IPAddress.Any, port)` is IPv4 alone. You don't build the
  transport yourself.
- A peer that reaches `[::]` over IPv4 arrives as `::ffff:10.0.0.5`, and the allowed list reads it as `10.0.0.5`.
- The `Listen` verbs, `AllowPeer` and `AllowPsk` are the verbs a passive agent and a proxy have too. The connection verbs every
  component has set how a connection is protected and timed: `WithPsk` and `WithCertificate` give the listener the key or the
  certificate it presents, and `WithTimeout` and `WithCompression` set its deadline and its replies' compression. `Configure`
  and `Bind` set any other option, and `UseLogging`, `UseTimeProvider`, and `UseMeterFactory` set its logging, clock, and
  meters.
- The builder holds a container of its own, `Services`, as a proxy's and an agent's builders do: the verbs write the listener's
  options there, and the listener that `Build()` returns owns that container and disposes it.
- A request must start with Zabbix's `ZBXD` header. A request without one is refused: Zabbix's own daemons read it as plain text,
  so `echo agent.ping | nc host 10050` answers from a Zabbix agent and not from a listener here. `zabbix_get`, `zabbix_sender`,
  servers, proxies and agents always send the header.
- A `ZabbixRequest` carries the frame's `Payload`, the `Peer` that sent it, and `Security`: how the connection is protected, and
  the PSK identity or the certificate's issuer and subject the peer proved
  ([Accept TLS on a listener](14-tls-and-psk.md#accept-tls-on-a-listener)).
- `OnRequest` takes a handler, one frame in and one out: a `ZabbixRequest` in, the reply's payload out. `OnConnection` takes a
  conversation, `(ZabbixConversationContext conversation, CancellationToken ct) => …`, which owns the connection after its first
  frame, for a protocol of several frames. A conversation that throws is logged and ends its connection. A later call of either
  replaces the one before. Either can take a service from the listener's container as its first parameter,
  `(IntakeQueue queue, ZabbixRequest request, CancellationToken ct) => …`, resolved for each connection in a scope of its own
  that ends with it. A service the container doesn't have is refused when the listener is built, naming it and the verb.
- `Build()` checks the options with the rules the listener checks at start, and throws `InvalidOperationException` saying what to
  set. It runs once.
- `StartAsync` binds the ports and starts accepting. After it, `LocalEndPoints` names each bound socket, so a listener on port
  `0` reports the port it got. `StopAsync` stops accepting, waits for the connections in flight until its token is cancelled, and
  releases the ports.
- A listener you construct, `new ZabbixListener(options, handler)`, binds on Kestrel's socket transport as `CreateBuilder`'s does,
  and so does `new ZabbixTrapperSource(options)`. Each also takes your logging, clock and meters:
  `new ZabbixListener(options, handler, loggers, time, meters)`.
- To bring a transport of your own, such as an in-memory one in a test, construct the listener with it:
  `new ZabbixListener(options, handler, transport)`.

| Piece | What it does |
| --- | --- |
| `ZabbixListener` | Serves one framed request per connection through a handler, which receives a `ZabbixRequest` (`Payload`, `Peer`, `Security`) and returns the reply's payload. A handler that throws is answered `failed` (event 6005). `CreateBuilder`, and a constructor without a transport, build one on Kestrel's socket transport; the other constructors take an `IConnectionListenerFactory` of your own. |
| `ZabbixConversationContext` | A connection that a conversation takes whole, for a protocol of several frames: `OnConnection`, or a constructor's conversation. `ZabbixConversationContext.Reply(handler)` is the one-frame case. |
| `ZabbixTrapper` | `Handler` writes each value into a `ChannelWriter<ZabbixValue>`. Give it a channel in `BoundedChannelFullMode.Wait` mode: a channel that drops reports a dropped value as kept. |
| `ZabbixTrapperSource` | Pairs the trapper with its listener: a push agent's `WithTrapper`. `StartAsync` and `StopAsync` run it on its own, and its stop completes what `ReadAllAsync` reads. Read its values once. |
| `ZabbixPassiveCheckResponder` | `Handler` answers keys from a `ZabbixItemDictionary` table. `ZabbixPassiveAgent` pairs it with its listener. |
| `ZabbixProxyUplink` | The active proxy's side of the server conversation, over any exchange, one payload in and one out ([the link](05-wire-client.md#the-link-beneath-the-client)). `GetConfigurationAsync(held)` pulls `proxy config` and merges it into the configuration held, over the constructor's configuration exchange when it's given one: `link.AsExchange(ZabbixExchangeOptions.AcceptLargeReplies, ZabbixProxyUplink.ConfigurationTimeout)` gives a large configuration upstream's 600 seconds once connected, `UploadAsync(page, backlog, proxyDelay)` sends a `proxy data` page, with `ZabbixProxyBacklog.More` when more waits behind it and the age of the oldest value left behind as a `TimeSpan`, and `ProbeAsync` asks a server that disabled uploads whether it has enabled them. |
| `ZabbixProxyAdmission` | `CreateAsync(configuration, protocol)` creates the admission rule for a configuration, `GetRefusalReason` says why a value is refused, `GetConnectionRefusalReason` why a host doesn't accept a connection, and `CreateWriter` writes what one request admits to a store. |
| `ZabbixProxyDataProviders` | Asks providers for pages and merges them. |
| `ZabbixListenerOptions.ParseAllowedPeers()` | Reads `AllowedPeers` as the listeners read it, so you can check a list before you use it. Each entry is a `ZabbixPeer`: its `Network` is an address or a block as an `IPNetwork`, and its `HostName` a name the listener resolves at each connection. |

## In an application with a host

```csharp
builder.Services.AddZabbixPushAgent("relay")
    .AddServerActive("zbx-server-01")
    .WithTrapper(t => t.ListenAnyIP(10051).AllowPeer(IPNetwork.Parse("10.0.0.0/8")));
```

- The registration creates the same classes, and the host runs them: the trapper is a hosted service, registered after the agent,
  so it starts after it and stops before it. See [Agents](07-agents.md#in-an-application-with-a-host).
- An agent has one trapper. A later `WithTrapper` for the same agent applies after the earlier call, so its `Listen…` calls
  add endpoints.
- An agent's `WithTrapper(configure)` hands `configure` an `IZabbixTrapperBuilder`, with the agent's name and container. It takes
  the `Listen…` verbs, `AllowPeer`, `AllowPsk`, and the connection verbs `WithPsk`, `WithCertificate` and `WithTimeout`, which
  set what the trapper presents to a sender and leave the agent's own connection alone. `WithTrapper(port)` is
  `WithTrapper(t => t.ListenAnyIP(port))`, and `WithTrapper(section)` binds a document row's `Trapper` section.
- An active proxy opens no trapper unless you ask for one: a `Listen` verb on its builder, `.ListenAnyIP(10051).AllowPeer(…)`,
  turns it on and says where it listens, and so does `UseTrapper` set to `true`, which a document row's `UseTrapper` key sets. A
  passive proxy always opens its trapper, since its server reaches it there. The trapper's other options are the proxy options'
  `Trapper`, which `Configure` sets and the document row's `Trapper` section binds.
- Every registration calls `AddZabbixSocketTransport`, which registers the transport under its own service key,
  `ZabbixListener.TransportKey`. To replace it, register another `IConnectionListenerFactory` under that key. A class you construct
  builds the transport itself.
- `AddZabbixListener(name)` registers a listener of your own under a name, with the verbs `CreateBuilder` has, and the host binds
  it at start and closes it at stop. The container owns it: `GetRequiredKeyedService<ZabbixListener>(name)` shares it.

```csharp
using System.Net;
using System.Threading.Channels;
using Community.Zabbix;

Channel<ZabbixValue> intake = Channel.CreateBounded<ZabbixValue>(
    new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.Wait });

builder.Services.AddZabbixListener("intake")
    .ListenAnyIP(10052)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .OnRequest(new ZabbixTrapper(intake.Writer).Handler);
```

From a configuration file, `AddZabbixProxies` registers every `Zabbix:PushAgents:{name}:Trapper` subsection, whose port is 10051 unless
it names another, and every `Zabbix:PassiveAgents:{name}` and `Zabbix:Proxies:{name}` row. See [Configuration](13-configuration.md).

```csharp
builder.Services.AddZabbixProxies(builder.Configuration);
```

On the host builder, `builder.AddZabbixListener(name)` binds the row `Zabbix:Listeners:{name}`, then the verbs you chain. A listener
reads no connection string, and its `OnRequest` is still yours to set. See
[Register from the host builder](13-configuration.md#register-from-the-host-builder).

```csharp
builder.AddZabbixListener("intake").OnRequest(new ZabbixTrapper(intake.Writer).Handler);
```

`AddZabbixListener(name)` on `services.AddHealthChecks()` adds `zabbix-listener-{name}`, with the `zabbix` and `listener` tags. It's
healthy while the listener accepts connections, and reports `failureStatus`, `Unhealthy` unless you pass another, before the host
starts it and after it stops. `name`, `failureStatus`, `tags` and `timeout` are the parameters every Zabbix health check takes, in
that order, as `AddCheck` has them.

```csharp
builder.Services.AddHealthChecks().AddZabbixListener("intake");
```

## Limits

- A peer's repeated refusal is logged once an hour, and every occurrence is counted.
- A listener refuses credentials it wouldn't use.
- The proxies have [limits](11-proxies.md#limits) of their own.

[Known limitations](../reference/known-limitations.md#behaviour) has each of these in full.

## Try it

**Exercise 12.1: Relay a site's senders.** Run the RelayHost sample, point `zabbix_sender` at it, stop the server, and watch
the values arrive when it comes back.

<details>
<summary>Hint</summary>

See [Relay values from senders](#relay-values-from-senders) and
[Keep values through an outage](05-wire-client.md#keep-values-through-an-outage).

</details>

<details>
<summary>Solution</summary>

Run `dotnet run --project samples/LabSetup` for the host `sample-web-01` with its trapper item `app.requests`, then run the
relay against the lab:

```bash
dotnet run --project samples/RelayHost
```

`dotnet run` starts the sample in the Development environment, where its trapper listens on port 10062, so it doesn't take
the server's 10051, and admits `127.0.0.1`. In another terminal, send a value, stop the server, send three more, and start it
again:

```bash
zabbix_sender -z 127.0.0.1 -p 10062 -s sample-web-01 -k app.requests -o 1
docker stop zabbix-server
for v in 2 3 4; do zabbix_sender -z 127.0.0.1 -p 10062 -s sample-web-01 -k app.requests -o $v; done
docker start zabbix-server
```

The relay answers every send `processed: 1`, also while the server is down: it took the value into its store. The relay logs
each delivery to the server as `dbug:` lines of `Community.Zabbix.ZabbixWireClient`, from "Sending" (event 1000) to "Sent …
processed" (event 1001). While the server is away, each attempt fails with the socket's exception (event 1003) and is followed
by a warning that says when the next one comes (event 3104). Once the server is back, the item's history holds all four values,
each at the time the relay received it. Without `zabbix_sender` on your machine, send with the SendValues sample instead:
`ZABBIX_SERVER=127.0.0.1:10062 dotnet run --project samples/SendValues -- sample-web-01 app.requests 1`.

</details>

**Exercise 12.2: See what a full buffer answers.** Run a trapper of your own over a channel that holds two values, and send it three.
Then make room, and send the third again. This needs no server.

<details>
<summary>Hint</summary>

See [Build your own from the pieces](#build-your-own-from-the-pieces) and [Read what a trapper answers](#read-what-a-trapper-answers).

</details>

<details>
<summary>Solution</summary>

```csharp
using System.Net;
using System.Threading.Channels;
using Community.Zabbix;

Channel<ZabbixValue> intake = Channel.CreateBounded<ZabbixValue>(
    new BoundedChannelOptions(2) { FullMode = BoundedChannelFullMode.Wait });

await using ZabbixListener listener = ZabbixListener.CreateBuilder()
    .Listen(IPAddress.Loopback, 0)                                   // the platform picks a port
    .AllowPeer(IPAddress.Loopback)
    .OnRequest(new ZabbixTrapper(intake.Writer).Handler)
    .Build();
await listener.StartAsync();

await using var wire = new ZabbixWireClient(listener.LocalEndPoints[0]);
List<ZabbixValue> values = [.. Enumerable.Range(1, 3).Select(number =>
    new ZabbixValue("intake-01", "lab.order", number, DateTimeOffset.UtcNow))];

ZabbixSenderResponse sent = await wire.SendAsync(values);
Console.WriteLine($"processed {sent.Processed}, failed {sent.Failed}");

while (intake.Reader.TryRead(out ZabbixValue? value)) Console.WriteLine($"took {value.Value}");

sent = await wire.SendAsync([values[2]]);
Console.WriteLine($"processed {sent.Processed}, failed {sent.Failed}");
```

```text
processed 2, failed 1
took 1
took 2
processed 1, failed 0
```

The trapper offers each value to the channel and doesn't wait, so a full channel makes the value count as failed and the sender
learns of it at once. That's why the channel is in `Wait` mode: one that drops would take the third value, lose one, and the trapper
would answer `processed 3`. The reply has counts and no names, so a real sender sends the whole batch again, or keeps its batches small.

</details>

## Check yourself

- You can choose between a relay and a proxy for a remote site, and say which keys a relay can't take, and why.
- You can restrict a listener to the peers that should reach it.

## Next

[13. Configuration](13-configuration.md): bind everything from `appsettings.json`.

Related:

- [Proxies](11-proxies.md): the active and passive proxies.
- [Agents](07-agents.md): the passive agent, and the push agent a trapper feeds.
- [Stores](09-stores.md): what a trapper's values go into.
- [TLS and PSK](14-tls-and-psk.md): certificates and pre-shared keys on both sides of the wire.
- [Telemetry](15-telemetry.md): the listener's instruments and log events.
- [Security](../../SECURITY.md): the TLS rules and the listeners' threat model.
- [Troubleshooting](../reference/troubleshooting.md) and [Known limitations](../reference/known-limitations.md).
- The [PassiveAgent sample](../../samples/README.md).
