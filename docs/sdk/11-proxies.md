<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 11. Proxies

**The .NET path** · Chapter 11 of 16 · Advanced · Before this: [10. .NET applications](10-dotnet-applications.md)

## Why it's included

A Zabbix proxy collects on behalf of a server: at a remote site, behind a firewall, or to spread load. Zabbix's own
proxy is a C program configured by files. The SDK's proxies are .NET classes that speak the same protocol, so a server
treats them as proxies, and you can extend them in C#. Add checks no Zabbix agent can run, answer the server's tasks
with your own code, keep data in your own store, and run the proxy inside an existing service. The custom checks and
discovery data a proxy uploads are processed by the server like any other proxy's.

## What it can do

| Task | Where |
| --- | --- |
| Run an active proxy that connects out to the server, or to an HA cluster | [Run an active proxy](#run-an-active-proxy) |
| Run a passive proxy that the server connects to | [Run a passive proxy](#run-a-passive-proxy) |
| Take values from agents and senders at a remote site | [Send values to a proxy](#send-values-to-a-proxy) |
| Keep values through a server outage | [Keep values through an outage](#keep-values-through-an-outage) |
| Run checks of your own, and upload discovery data and other records | [Handle tasks and add your own data](#handle-tasks-and-add-your-own-data) |
| Encrypt the proxy's connections | [Encrypt a proxy's connections](#encrypt-a-proxys-connections) |

## Start here

A proxy takes values from agents and senders, keeps them, and passes them to a server. `ZabbixActiveProxy` connects out to the
server, and `ZabbixPassiveProxy` waits for the server to connect to it. Both are in `Community.Zabbix.Proxy`, which brings
`Community.Zabbix.Agent` with it.

```mermaid
flowchart LR
    agents["Agents and senders<br/>at the site"] -- "values (trapper)" --> proxy["Your proxy<br/>and its store"]
    proxy -- "active: connects out,<br/>gets configuration, uploads" --> server["Zabbix server"]
    server -. "passive: connects in,<br/>pushes configuration, pulls values" .-> proxy
```

```bash
dotnet add package Community.Zabbix.Proxy
```

You must create the proxy on the server first, with the same name. A proxy starts, stops, and disposes as an [agent](07-agents.md) does.

## Run an active proxy

```csharp
using System.Net;

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    .WithServer("zbx-server-01")
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .Configure(o => o.OfflineBuffer = TimeSpan.FromHours(24))
    .Build();
await proxy.StartAsync();
```

- `CreateBuilder` takes the proxy's name as the server knows it.
- `WithServer` sets the server the proxy reports to.
- `ListenAnyIP` opens the proxy's trapper, where agents and senders reach it, and says where it listens: here 10051 on every
  interface. Without a `Listen…` verb an active proxy opens no trapper and only uploads what its providers and stores hold.
- `AllowPeer` says who may reach the trapper: an `IPNetwork`, an `IPAddress`, or a DNS name. A trapper that names no peer fails
  the start, and the message names `AllowPeer` and `UseTrapper`. It follows the rules in
  [Choose who may connect](12-listeners.md#choose-who-may-connect).
- `Build()` checks the options with the rules a host checks at start, and throws `InvalidOperationException` saying what to set.

For its configuration, the proxy:

- Pulls `proxy config` at once when it starts and every `ConfigurationInterval`, and merges each delta into what it holds.
- Makes no call to the server in `StartAsync`, which returns once the proxy runs, so an application's own endpoints don't wait on
  Zabbix. The trapper, when it has one, opens with the start. Until the first configuration arrives, every value sent to it is refused with "failed",
  `active checks` fails for every host, the proxy's health check reports Degraded, and `Status.LastConfigured` is `null`. A batch
  job or a test that needs the configuration before it goes on sets `WaitForServerAtStart`: `StartAsync` then waits for the server's
  first answer. A configuration is admitted before it returns. A refusal, such as the closed connection of a server that doesn't
  know the proxy yet, ends the wait too, and the proxy asks again with backoff; `Status.LastRefusal` holds what the server said
  until a configuration is admitted. No answer at all is asked for again on the `Config`
  pipeline, so the wait ends with the server's first answer, the host's `StartupTimeout`, or the cancellation of the start's token.
  `Start-ZbxActiveProxy` waits by default, up to `-Timeout` (30 seconds), and `-NoWait` returns at once.
- Keeps what it holds when a pull fails (event 7001).
- Announces `Version` until a server refuses it and names its own, which the proxy adopts (events 7002, 7003).
- Pulls again on its `Config` pipeline after a pull fails or is refused, from 2 seconds and doubling up to 60, with jitter, until the
  server answers, rather than at the next `ConfigurationInterval`.
- Gives a pull 600 seconds once it's connected, as Zabbix's proxy does, so a large configuration isn't cut at the connection's
  `Timeout`. The connect and the TLS handshake keep `Timeout`.

A server that doesn't know the proxy, or doesn't allow its address or encryption, closes the connection without an answer (event
7002). A proxy you just created reaches the server's configuration cache at the next `CacheUpdateFrequency` refresh.

A new item can lose its first values. Once the server's cache holds a host, `proxy config` gives the proxy that host's items from the
database, including an item the cache doesn't hold yet. Until the cache's next refresh, the server drops a value for that item and
still answers the proxy with `success`, so the proxy can't tell. If you need an item's first values, you must wait one
`CacheUpdateFrequency` after you create the item before you send them.

For its values, the proxy:

- Leases a page of at most `PageSize` values from its store every `DataInterval`, and sends it with ids that rise through its
  session: the store's sequences, or the next ids above every id it sent when a provider's rows went higher. When more values
  are waiting, the next page goes at once.
- Treats only the server's `success` as an acknowledgement. A failed or refused page stays leased and goes again unchanged (events
  7016, 7011), and the server's `last_id` drops what it already has. A failed exchange goes again on the proxy's `Upload`
  pipeline, from 0.5 seconds and doubling up to 30, with jitter. A refused page goes again at the next `DataInterval`.
- Holds its history while the server answers `upload: disabled` (`IsHeld`, event 7012); task results still go up with the probe it asks with.
- Drops a value whose item has left the configuration (event 7014).

### Report to an HA cluster

```csharp
using System.Net;

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    .WithServer("zbx-server-01").WithServer("zbx-server-02")                    // one cluster: its nodes, in the order they're tried
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .Build();
```

A proxy reports to one server or one HA cluster, as Zabbix's proxy does. Each `WithServer` adds the next node of
that server, as a string or a `DnsEndPoint`, as Zabbix's `Server` key lists them; its `;`-joined spelling belongs in a bound
`Server` setting. A `,` in a bound `Server` setting fails at start, as Zabbix's proxy refuses it. The proxy walks the nodes as [the wire client](05-wire-client.md#ha-nodes-and-redirects) does, but it never
follows a redirect.

### Tune how an active proxy retries

```csharp
using System.Net;

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    .WithServer("zbx-server-01").WithServer("zbx-server-02")
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .ConfigureResilience(resilience => resilience.Config.Retry.MaxDelay = TimeSpan.FromMinutes(5))
    .Build();
```

An active proxy has two resilience pipelines, which Polly runs: `Config` for `proxy config`, and `Upload` for `proxy data`.
`ConfigureResilience` and `AddResilience` tune them as they tune an agent's, `Bind` reads them from the proxy's `Resilience`, and they
reload while the proxy runs. See [Tune how an agent retries](07-agents.md#tune-how-an-agent-retries). A passive proxy connects to
no one, so it has none.

## Run a passive proxy

```csharp
using System.Net;

await using ZabbixPassiveProxy proxy = ZabbixPassiveProxy.CreateBuilder("dmz-proxy")
    .WithVersion("7.4")                                           // the server's major.minor
    .AllowServer("zbx-server-01")                                 // only the server may push config and pull data
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))                     // the agents and senders that report here
    .Build();
await proxy.StartAsync();
```

One listener answers the server, the agents, and the senders:

- A passive proxy requires `AllowServer`, Zabbix's `Server=` line: each call adds an address, a network or a DNS name. Only
  the server may push `proxy config` and pull `proxy data` and `proxy tasks`; anyone else is answered `failed` (event 7035).
  The listener admits the server beside the peers `AllowPeer` admits.
- The server pushes `proxy config`. The proxy merges it and answers `success`.
- The server pulls `proxy data`, one page per visit, and `proxy tasks`.
- Only the server's `success` acknowledges a page. An unacknowledged page is the next pull's, with the same ids.
- Agents and senders send values as they do to an active proxy.

You must set the server's version with `WithVersion`. No server message tells a passive proxy the server's version, and a server
never configures a proxy of another major.minor. Without it, `Build()` throws `InvalidOperationException`, and a host fails at start.

### Read what a proxy is doing

Both proxies have the same members:

| Member | What it holds |
| --- | --- |
| `Configuration` | The configuration held now, which `Admission` admits values by. |
| `Status` | Its store, the pages the server took, and its faults, as an agent's `Status` reports them. A passive proxy asks for no configuration, so its `LastConfigured` stays `null`: to know it has one, read `Configuration`. |
| `IsHeld` | Whether the server has disabled uploads and the proxy holds its history. |
| `Session` | The session the server de-duplicates the proxy's history on, one per process. |
| `Listener` | The trapper's listener once the proxy has started: its local endpoint and the connections in flight. |
| `Store`, `DiscoveryStore`, `AutoregistrationStore`, `AvailabilityStore`, `TasksStore` | Where the proxy keeps each kind of record until the server has it. |

## Send values to a proxy

Point `zabbix_sender` and agents at the proxy's trapper, as you would point them at a server. The proxy takes a value by Zabbix's
own rules:

- The value's host and literal key must name an enabled item of a monitored host.
- `sender data` goes to trapper items, or to HTTP agent items that allow traps. `agent data` goes to active agent items.
- For `sender data`, the peer must be in the item's `trapper_hosts`. An empty list admits everyone on a 7.x protocol, and denies
  everyone from 8.0. A DNS name in it is looked up when the proxy takes a configuration and again at each pull, and a lookup that
  fails keeps the addresses the last one found.

A refused value counts as failed in the proxy's answer, and as `refused` on `zabbix.proxy.values` (event 7020). The proxy answers
agents' `active checks` from its configuration, and offers a host it doesn't know to the server's autoregistration, as Zabbix's
proxy does: an `auto registration` row with the host's name, `host_metadata`, address and port, once every 120 seconds unless one
of them changes. It takes an agent's `active check heartbeat` without a reply. See
[Read what a trapper answers](12-listeners.md#read-what-a-trapper-answers).

## Keep values through an outage

```csharp
using System.Net;
using Microsoft.EntityFrameworkCore;

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    .WithServer("zbx-server-01")
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .UseEntityFrameworkStore(db => db.UseNpgsql(connectionString))
    .Build();
```

- History is in memory, capped by `MaxItems` and `FullMode`, unless the builder chooses a store.
- `UseEntityFrameworkStore`, from the `Community.Zabbix.Agent.Storage.EntityFrameworkCore` package, puts history in a database,
  which keeps unacknowledged pages across a restart. `UseStore` takes a store of your own, and `UseMemoryStore` goes back to memory. They're
  the push agent's verbs too. See [Stores](09-stores.md).
- A value older than `OfflineBuffer` is dropped as `expired`.
- At stop, an active proxy has `DrainTimeout` to send what it holds.

## Handle tasks and add your own data

```csharp
using System.Net;

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    .WithServer("zbx-server-01")
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .OnTask((task, cancellationToken) => ValueTask.FromResult(task.Type == ZabbixProxyTaskType.RemoteCommand
        ? ZabbixProxyTaskResult.Completed(task, "done")
        : null))                                                  // a check-now task has no result
    .Build();
```

| Verb | On | What it does |
| --- | --- | --- |
| `OnTask` | Both | Runs a task the server hands back, and returns the result to upload, or `null` for a task that has none, such as check-now. `ZabbixProxyTaskResult.Completed(task, output)` and `Failed(task, error)` make the result, with the type that answers the task's kind and the task's clock, time to live and parent. Tasks run one at a time, apart from the exchange that brought them, so a long command holds no upload; the handler's token is the proxy's stopping. Without it, tasks are only logged (event 7015). A handler that throws is logged (event 7018), and a remote command is reported as failed. |
| `AddProvider` | Both | Adds a page of your own values to each upload. A provider that throws is skipped for that turn (event 7017). |
| `OnConfiguration` | Passive | Can veto a pushed configuration: return `ZabbixProxyConfigurationVerdict.Refuse(reason)`, or `ZabbixProxyConfigurationVerdict.Accepted` to take it. A veto keeps the configuration held, and the server reads the reason (event 7032). A handler that throws keeps it too, and is logged (event 7034). |
| `OnStatistics` | Both | Answers `zabbix.stats` for the internal statistics: the handler takes the request, a `ZabbixProxyStatisticsRequest`, and returns a `ZabbixServerStatistics`, written as the wire client reads it. Without it, the reply's `data` is empty. |
| `OnQueue` | Both | Answers `zabbix.stats` for the queue (the request's `Type` is `Queue`): the handler takes the request, with the queue's `From` and `To`, and returns the count. Without it, the reply's `data` is empty. |

A later `OnTask`, `OnConfiguration`, `OnStatistics`, or `OnQueue` replaces an earlier one, and each `AddProvider` adds one. A proxy's handlers are set when
it's built.

### Take a service in a handler

Each of these verbs also takes a delegate whose first parameter is a service from the proxy's container. The service is resolved
for each call in a scope of its own, which ends when the handler returns, so a scoped service such as a `DbContext` works:

```csharp
using System.Net;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddScoped<ITaskRunner, TaskRunner>();
builder.Services.AddZabbixActiveProxy("proxy-01")
    .WithServer("zbx-server-01")
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .OnTask((ITaskRunner runner, ZabbixProxyTask task, CancellationToken cancellationToken) => runner.RunAsync(task, cancellationToken));
await builder.Build().RunAsync();

interface ITaskRunner
{
    ValueTask<ZabbixProxyTaskResult?> RunAsync(ZabbixProxyTask task, CancellationToken cancellationToken);
}

sealed class TaskRunner : ITaskRunner
{
    public ValueTask<ZabbixProxyTaskResult?> RunAsync(ZabbixProxyTask task, CancellationToken cancellationToken)
        => ValueTask.FromResult<ZabbixProxyTaskResult?>(null);
}
```

- Write the service's type on the lambda's first parameter, and the compiler infers it.
- A service the container doesn't have fails the start, with an `InvalidOperationException` that names the service and the verb.
- The same forms are on `CreateBuilder`'s builder, whose `Services` is the proxy's own container.

A provider's history rows go with their `Sequence` while it rises above every id the proxy has sent in its session, and with the
next id otherwise. The server drops a row whose id isn't above the last one it took in the session, and still answers `success`,
so whatever ids a provider gives, none of its values or the proxy's own is lost. A page sent again because its exchange failed
goes with the ids it went with, so the server still drops what it already has.

A proxy that runs checks of its own writes each answer to `Store`, a `ZabbixValue` for the item's host and key, with
`IsSupported = false` and the reason when the key isn't supported. The store numbers, keeps, and resends those values, as it does
the trapper's. It takes a value for any enabled item of a monitored host in the configuration, whatever the item's type: the
rules above for the item's type and `trapper_hosts` apply to what the trapper receives, before the store. The
[CustomProxy sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/CustomProxy) checks its External
check items so, each on its interval, and its
[PowerShell twin](https://github.com/schroeder247/community-zabbix/tree/main/samples/PowerShellProxy) does it from a data
provider.

`DiscoveryStore`, `AutoregistrationStore`, `AvailabilityStore`, and `TasksStore` on the proxy are where you write other rows to
upload. They're in memory, and `null` before start and after stop. Write a discovery result with `ZabbixProxyDiscovery.WriteAsync`.

A refused page that carries rows other than history is split: the history goes first, then each kind alone. Rows the server refuses
on their own are dropped (event 7040) and counted as `invalid` on `zabbix.proxy.values`.

## Encrypt a proxy's connections

```csharp
using System.Net;

byte[] key = Convert.FromHexString(File.ReadAllText("/etc/zabbix/dmz-proxy.psk").Trim());   // a TLSPSKFile holds the key as hex

await using ZabbixPassiveProxy proxy = ZabbixPassiveProxy.CreateBuilder("dmz-proxy")
    .WithVersion("7.4")
    .AllowServer("zbx-server-01")
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .WithPsk("dmz-proxy", key)                                    // the server connects with the proxy's key
    .AllowPsk("web-01", web01Key)                                 // an agent connects with its own
    .Build();
```

- `WithPsk` sets the proxy's own identity and key, Zabbix's `TLSPSKIdentity` and `TLSPSKFile`. An active proxy connects to its
  server with them, and a passive proxy takes its server's connections with them. In the server's settings for the proxy, the
  same identity and key must be allowed.
- `WithCertificate`, `WithPeerCertificateIssuer`, `WithPeerCertificateSubject`, `WithTimeout` and `WithCompression` are the other
  connection verbs, the wire client's and the agents' too. On a passive proxy they set the trapper its server connects to.
  `ConfigureResilience` and `AddResilience` are an active proxy's only.
- `AllowPsk` lets an agent or a sender connect with its own identity and key, as an entry of the trapper's `AllowedPsks`.
- A key is 16 to 256 bytes. The options keep it as the hex digits a `TLSPSKFile` holds.
- A trapper that took only unencrypted connections, its default, takes pre-shared-key connections only after either verb. To take
  both, set `TlsAccept` with `Configure` after it. See [TLS and PSK](14-tls-and-psk.md).

## Set options

`Configure` sets any option, in order with the other verbs, and `Bind` sets them from a configuration section. A proxy you construct
with `new ZabbixActiveProxy(options)` or `new ZabbixPassiveProxy(options)` reads `Options` when it starts. Options that can't be used
make `Build()` throw `InvalidOperationException`, or `StartAsync` on a proxy you construct, saying what to set.

| Option | Default | Meaning |
| --- | --- | --- |
| `Name` | None | The proxy's name as the server knows it. Required on a class you construct. A registration's name takes its place. |
| `Server` | None | Active only. The server, or the nodes of one HA cluster joined by `;`, as Zabbix's `Server` spells them. `WithServer` sets it. |
| `Connection` | See [Set options](05-wire-client.md#set-options) | Active only. How the proxy connects to the server. |
| `Version` | 7.4.0 when active, none when passive | `major.minor[.patch]`. Required on a passive proxy. `WithVersion` sets it from a `Version` or from Zabbix's spelling. |
| `ConfigurationInterval` | 10 s | Active only. How often to pull the configuration. A running proxy reads it again after each pull. |
| `WaitForServerAtStart` | `false` | Active only. Whether `StartAsync` waits for the server's first answer to `proxy config`. Read once, at start. |
| `DataInterval` | 1 s | Active only. How often to send history when no more is waiting. |
| `PageSize` | 1000 | The most values one page carries: 1 to 100,000. |
| `OfflineBuffer` | 1 hour | How long history is kept when it can't be sent: 1 to 720 hours. |
| `DrainTimeout` | 30 s | Active only. How long a stopping proxy tries to send what it holds. |
| `Resilience` | `Config` and `Upload` | Active only. How a pull and a page that failed are asked for and sent again. See [Tune how an active proxy retries](#tune-how-an-active-proxy-retries). |
| `MaxItems` | 100,000 | The store's cap, in values. |
| `FullMode` | `DropOldest` | What a full store does. See [Stores](09-stores.md#set-a-policy). |
| `Trapper` | Port 10051 | The listener for agents and senders, and for the server on a passive proxy. The `Listen…` verbs, `AllowPeer`, and `AllowPsk` set it. See [Set a listener's options](12-listeners.md#set-a-listeners-options). |
| `UseTrapper` | `false` | Active only. `true` opens the trapper, as a `Listen…` verb does; a document row sets it with its `UseTrapper` key. `false` opens no trapper: the proxy takes nothing from agents or senders, and uploads what its providers and stores hold, as Zabbix's with `StartTrappers=0`. The trapper's options aren't validated then, so it needs no allowed peers. A passive proxy always opens its trapper. |

## In an application with a host

`AddZabbixActiveProxy` and `AddZabbixPassiveProxy` register a proxy under its name and return its builder, with the verbs
`CreateBuilder` has. The host validates the options, starts the proxy, and stops it.

```csharp
using System.Net;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.Services.AddZabbixActiveProxy("proxy-01")
    .WithServer("zbx-server-01")
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"));

builder.Services.AddZabbixPassiveProxy("dmz-proxy")
    .WithVersion("7.4")
    .AllowServer("zbx-server-01")
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"));

builder.Services.AddHealthChecks()
    .AddZabbixActiveProxy("proxy-01")
    .AddZabbixPassiveProxy("dmz-proxy");

await builder.Build().RunAsync();
```

- The proxy is a keyed service under its name: `GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01")`, or
  `GetRequiredKeyedService<ZabbixPassiveProxy>("dmz-proxy")`. Registering a name again continues setting up the same proxy.
- The container owns the proxy. Disposing the one you resolve leaves it running, and the container disposes it at shutdown.
- `UseStore` also takes the container, as `(provider, policy, loggers, time, meters)`.
- `AddZabbixActiveProxy` and `AddZabbixPassiveProxy` on `services.AddHealthChecks()` add `zabbix-active-proxy-{name}` or
  `zabbix-passive-proxy-{name}`, with the `zabbix` and `proxy` tags, unless you pass a `name` and `tags` of your own. An active
  proxy's check reports its uploads as an agent's check does, and a passive proxy's its store and the pages the server took. Each
  also reads the proxy's listener, an active proxy's trapper once it runs, and reports the worse of the two. Both take
  `failureStatus` and `timeout` as the agents' checks do, and the thresholds of the store through `configure`:
  `configure: o => o.DegradedFillFraction = 0.5`.
- Options that can't be used throw `OptionsValidationException` at start.

From a configuration file, `AddZabbixProxies` registers every `Zabbix:Proxies:{name}` row and chooses the class by the row's `Mode`
key, `Active` (the default) or `Passive`, as Zabbix's `ProxyMode` does. See [Configuration](13-configuration.md).

```csharp
builder.Services.AddZabbixProxies(builder.Configuration);
```

On the host builder, `builder.AddZabbixActiveProxy(name)` and `builder.AddZabbixPassiveProxy(name)` read the host's configuration
themselves: the row `Zabbix:Proxies:{name}`, then, for an active proxy, `ConnectionStrings:{name}` as its `Server`, then the verbs
you chain. `builder.AddZabbixProxies()` registers every row this way. See
[Register from the host builder](13-configuration.md#register-from-the-host-builder).

```csharp
builder.AddZabbixActiveProxy("proxy-01").ListenAnyIP(10051).AllowPeer(IPNetwork.Parse("10.0.0.0/8"));
```

The [ProxyHost sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/ProxyHost) runs an active proxy in a worker
service, and the [PassiveProxyHost sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/PassiveProxyHost) a
passive proxy, with a database for its values and a service from the container for its tasks.

## Limits

- Proxies keep agent sessions in memory, and answer every `active checks` request in full.
- Proxies forward raw values, with no preprocessing, and keep no log read positions.
- A passive proxy needs the server's version, from `WithVersion`.

[Known limitations](../reference/known-limitations.md#behaviour) has each of these in full.

## Try it

**Exercise 11.1: Check something no agent can.** Add a check of your own to the CustomProxy sample, such as a TLS
certificate's days to expiry, and see its values arrive on the server.

<details>
<summary>Hint</summary>

See [Run an active proxy](#run-an-active-proxy) and [Handle tasks and add your own data](#handle-tasks-and-add-your-own-data).

</details>

<details>
<summary>Solution</summary>

Add a provider to the sample's table that answers `site.tls.days[<site>]` from the site's certificate:

```csharp
using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

internal sealed class CertificateChecks(Inventory inventory, TimeProvider time) : ZabbixItemProvider
{
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
    [
        new("site.tls.days", "Days until a site's TLS certificate expires; negative once it has."),
    ];

    public override async ValueTask<ZabbixAgentAnswer> GetValueAsync(ZabbixItemKey key, CancellationToken cancellationToken = default)
    {
        if (key.Parameters.Count != 1) return ZabbixAgentAnswer.NotSupported(key, "The key takes a site's name: site.tls.days[example].");
        if (!inventory.TryGet(key[0], out Site? site)) return ZabbixAgentAnswer.NotSupported(key, $"No site is named {key[0]} in the inventory.");
        if (site.Url.Scheme != Uri.UriSchemeHttps) return ZabbixAgentAnswer.NotSupported(key, $"{site.Name} isn't served over HTTPS.");

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(site.Url.Host, site.Url.Port, cancellationToken);
        // Read the certificate whatever its state: an expired one must still answer, with a negative count.
        await using var tls = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, (_, _, _, _) => true);
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = site.Url.Host }, cancellationToken);
        using X509Certificate2 certificate = new(tls.RemoteCertificate!);
        double days = (certificate.NotAfter.ToUniversalTime() - time.GetUtcNow().UtcDateTime).TotalDays;
        return ZabbixAgentAnswer.Supported(key, Math.Floor(days).ToString(CultureInfo.InvariantCulture));
    }
}
```

Then add it to the table in `SiteChecks.CreateTable`, `.Add(new CertificateChecks(inventory, time))`, and a third item prototype
to `Setup.RunAsync`:

```csharp
new ZabbixItemPrototypeCreateRequest(hostId, ruleId, "{#SITE}: certificate expires in", ZabbixItemType.External,
    ZabbixItemKey.Parse("site.tls.days[{#SITE}]"), ZabbixItemValueType.Float)
{
    Delay = checks,
    Units = "d",
},
```

The scheduler checks every External check item whose key the table answers, so nothing else changes. After the next discovery,
each HTTPS site's item shows its days to expiry, and a plain-HTTP site's is not supported, with the reason. The item keeps
floats because Zabbix has no signed integer type, and an expired certificate's count is negative.

</details>

## Check yourself

- You can choose between a relay, an active proxy, and a passive proxy for a remote site.
- You know what your proxy does with its values while the server is down.
- You can add a check of your own and upload its results.

## Next

[12. Listeners](12-listeners.md): take values from senders and connectors.

Related:

- [Listeners](12-listeners.md): who may connect, what a trapper answers, and the proxy protocol's building blocks.
- [Stores](09-stores.md): keep history across a restart.
- [TLS and PSK](14-tls-and-psk.md): certificates and pre-shared keys on both sides of the wire.
- [Telemetry](15-telemetry.md): the proxy's instruments and log events.
- [Security](../../SECURITY.md): the TLS rules and the listeners' threat model.
- [Troubleshooting](../reference/troubleshooting.md) and [Known limitations](../reference/known-limitations.md).
