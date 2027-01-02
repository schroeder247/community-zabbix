<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 5. The wire client

**The .NET path** · Chapter 5 of 16 · Intermediate · Before this: [4. The API at scale](04-api-at-scale.md)

## Why it's included

The API manages configuration; it doesn't carry monitoring data. Values, agent checks and the server's own status travel
over the Zabbix protocol: framed messages on TCP port 10051 (the server's trapper) and 10050 (an agent). Zabbix ships
`zabbix_sender` and `zabbix_get` for this, but calling a command-line tool from an application loses types, error detail
and retries. `ZabbixWireClient` is those tools as a .NET client: it sends typed values, reads agents, and asks the server
for its status and queue, with TLS, HA failover and a retry policy that never sends a write twice.

## What it can do

| Task | Where |
| --- | --- |
| Send values to a server or proxy, and read what it accepted | [Send a value](#send-a-value) |
| Send low-level discovery data, so the server creates items for what your application finds | [Send discovery data](#send-discovery-data) |
| Fail over between the nodes of an HA cluster, and follow redirects | [HA nodes and redirects](#ha-nodes-and-redirects) |
| Retry only what is safe to send again | [Retry a call](#retry-a-call) |
| Read an item from an agent, as `zabbix_get` does | [Read an item from an agent](#read-an-item-from-an-agent) |
| Ask a server for its status, queue and statistics, and test items and expressions | [Ask a server for its status and queue](#ask-a-server-for-its-status-and-queue) |
| Register the client in an application with a host | [Register it in a host](#register-it-in-a-host) |

## Start here

`ZabbixWireClient` speaks the Zabbix protocol: framed messages over TCP. Use it to send values to a server or proxy, read an
item from an agent, and ask a server for its status and queue. To manage Zabbix's configuration, use
[`ZabbixClient`](02-api-client.md) instead, which speaks JSON-RPC to the frontend.

```bash
dotnet add package Community.Zabbix.Wire --prerelease
```

The client belongs to one server or proxy, and each read from an agent names the agent. You don't need the API or a host.

### What the examples need

The examples send to a host `web-01` and its trapper item `app.requests`, and write the server as `zabbix.example`: on the
[lab server](../start/lab.md), the trapper is `localhost` and the frontend `http://localhost:8080/`. Create the host and the
item once, with the API client of [chapter 2](02-api-client.md), in a program of their own. Chapters 6 to 9 use the same host.

```csharp
using System.Net;
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

// a group every new server has
ZabbixHostGroup group = await zabbix.HostGroups.GetByNameAsync("Linux servers");
await zabbix.Hosts.CreateAsync(
    "web-01",
    [group.GroupId!.Value],
    // the lab's agent: chapter 6 reads it
    host => host.Interfaces = [ZabbixInterface.Agent("zabbix-agent")]);
await zabbix.Hosts.ByName("web-01").Items.CreateAsync(
    new ZabbixItemKey<long>("app.requests"),
    ZabbixItemType.Trapper,
    // any sender: a lab server only
    item => item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")]);
```

The interface names the lab's own agent as the server reaches it: `zabbix-agent` among the four containers, and
`ZabbixInterface.Agent(IPAddress.Loopback, 10060)` in a codespace, where the containers share one network.
[Clean up](09-stores.md#clean-up) in chapter 9 deletes the host with its items: `await zabbix.Hosts.ByName("web-01").DeleteAsync();`.

## Send a value

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient("zabbix.example");

ZabbixItemKey<long> requests = new("app.requests");

ZabbixSenderResponse sent = await wire.SendAsync("web-01", requests, 42);

Console.WriteLine($"processed {sent.Processed}, failed {sent.Failed} of {sent.Total}");
```

```text
processed 1, failed 0 of 1
```

`failed 1` means the server refused the value: [Read the reply](#read-the-reply) lists the reasons. The usual one is an item made
a moment ago, which the server hasn't loaded yet, so send again a few seconds later.

A `ZabbixItemKey<T>` declares a key once, with its type, so passing `"ok"` here doesn't compile. To send several values in one call:

```csharp
ZabbixItemKey<string> status = new("app.status");

await wire.SendAsync(batch => batch
    .Add("web-01", requests, 42)
    .Add("web-02", status, "ok"));
```

Name the server as `host`, `host:port`, or `[ipv6]:port`. The port is 10051 unless you name another. The host and a trapper
item with that key must exist on the server.

`SendAsync` also takes `ZabbixValue` values, for items only known at run time and to say an item isn't supported, with
`IsSupported = false`. A `ZabbixValue` names its host and key as text and carries its own clock:

```csharp
ZabbixValue[] values =
[
    new ZabbixValue("web-01", "app.requests", 42, DateTimeOffset.UtcNow),
    // the reason
    new ZabbixValue("web-01", "app.status", "collector down", DateTimeOffset.UtcNow)
    {
        IsSupported = false
    },
];

ZabbixSenderResponse sent = await wire.SendAsync(values);
```

A large call goes in frames of at most `BatchSize` values and `MaxBatchBytes` bytes, each sent when the one before was answered.
`SendAsync(values, progress)` takes an `IProgress<ZabbixSenderResponse>`, and reports the counts so far after each answer.

### Read the reply

A returned `ZabbixSenderResponse` means the server took every frame.

| Member | What it holds |
| --- | --- |
| `Processed`, `Failed`, `Total` | The server's counts, summed over the frames |
| `HasFailures` | Whether `Failed` is above 0 |
| `Frames` | How many frames the call took |
| `TimeSpent`, `Info` | The server's own timing, and its raw `info` line |

A value the server refused isn't an exception; `Failed` counts it. If `Failed` is above 0, check that:

- Your address is in the item's allowed hosts (`trapper_hosts`). On Zabbix 8.0 a new trapper item's allowed hosts are
  `{$TRAPPER.ALLOWED_HOSTS}`, which is `127.0.0.1,::1` unless you change the macro, so a sender on another machine is refused
  until you do. An empty list denies every host on 8.0 and admits every host on 7.x.
- The host and the key exist.
- The value has the item's type.
- The server has loaded the item. A new item reaches its configuration cache at the next `CacheUpdateFrequency` refresh.

### Handle failures

Anything other than a counted success throws, so a value is never reported as delivered by mistake. What a call throws is the
last attempt's failure, after the client's retries. See [Retry a call](#retry-a-call).

| Exception | What happened | What the server took |
| --- | --- | --- |
| `ZabbixTrapperRefusedException` | The reply wasn't a counted success. `Response` and `Info` hold it. | Nothing |
| `SocketException` | No node could be reached. | Nothing |
| `AuthenticationException` | The TLS handshake was refused. | Nothing |
| `TimeoutException` | A deadline passed: a node's `Timeout`, or the call's `TotalTimeout`. | Unknown for the frame in flight |
| `IOException` | The connection was lost after the request was written, or a redirect couldn't be followed. | Nothing, for a redirect |
| `InvalidDataException` | The reply wasn't a frame, wasn't JSON, or was larger than `MaxPayloadBytes`. | Unknown |
| `ZabbixSenderIncompleteException` | A later frame failed after earlier ones were taken. | `Delivered` |
| `ZabbixSenderCanceledException` | The token was canceled after the first frame was taken. | `Delivered` |
| `ArgumentException` | One item alone is larger than `MaxBatchBytes`. | Nothing was sent |

The two partial failures carry `Delivered`, the answer for the frames taken, and `Unconfirmed`, the values the server didn't
confirm. Send `Unconfirmed` again, and nothing the server confirmed goes twice. Here `values` are the `ZabbixValue` values
above, and `cancellationToken` is your own:

```csharp
try
{
    ZabbixSenderResponse sent = await wire.SendAsync(values, cancellationToken);
    if (sent.HasFailures)
        Console.WriteLine($"the server refused {sent.Failed} of {sent.Total}");
}
catch (ZabbixSenderIncompleteException partial)
{
    await wire.SendAsync(partial.Unconfirmed, cancellationToken);
}
catch (ZabbixTrapperRefusedException refused) when (refused.IsPaused)
{
    // The server paused data collection and took nothing. Keep the values and send them later.
}
```

### Keep values through an outage

To batch, retry, and survive restarts, drain a store into the client with `DrainAsync` from `Community.Zabbix.Agent`. See
[Agents](07-agents.md#send-through-the-send-loop) and [Stores](09-stores.md).

## Send discovery data

Low-level discovery (LLD) lets Zabbix create items, triggers and graphs for things that come and go: queues, tenants, drives,
or any list your application knows. A discovery rule of type *Zabbix trapper* receives the list as JSON, one row of LLD
macros per thing, and the rule's item prototypes become one item each. `ZabbixDiscovery` writes those rows, so a send of a
`ZabbixItemKey<ZabbixDiscovery>` delivers them:

```csharp
ZabbixItemKey<ZabbixDiscovery> queuesFound = new("app.queue.discovery");
string[] queues = ["orders", "invoices", "emails"];

ZabbixDiscovery rows = ZabbixDiscovery.Create(queues, queue => [("{#QUEUE}", queue)]);
await wire.SendAsync("web-01", queuesFound, rows); // [{"{#QUEUE}":"orders"},…]

// an item the prototype app.queue.depth[{#QUEUE}] created
ZabbixItemKey<long> depth = new("app.queue.depth[orders]");
await wire.SendAsync("web-01", depth, 17);
```

The rule and its prototype are configuration, made once through the API ([2. The API client](02-api-client.md)) or in
the frontend:

```csharp
using System.Net;
using Community.Zabbix.Requests; // names the prototype's request

// any sender: a lab server only
IPNetwork[] anyone = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")];
ZabbixHost host = await zabbix.Hosts.GetByNameAsync("web-01");
ZabbixDiscoveryRuleId ruleId = await zabbix.DiscoveryRules.CreateAsync(
    host.HostId!.Value,
    "Queues",
    ZabbixItemType.Trapper,
    ZabbixItemKey.Parse("app.queue.discovery"),
    rule => rule.TrapperHosts = [.. anyone]);
await zabbix.ItemPrototypes.CreateAsync(new ZabbixItemPrototypeCreateRequest(
    host.HostId!.Value,
    ruleId,
    "Queue {#QUEUE}: depth",
    ZabbixItemType.Trapper,
    ZabbixItemKey.Parse("app.queue.depth[{#QUEUE}]"),
    ZabbixItemValueType.Unsigned)
{
    TrapperHosts = [.. anyone]
});
```

- Say who may send to the rule and to the items its prototypes make. Without `TrapperHosts`, Zabbix 8.0 takes values only from
  the addresses in its `{$TRAPPER.ALLOWED_HOSTS}` macro, the server's own machine, and refuses every other sender's.
- The server creates the discovered items when it processes the rows. Values for an item it hasn't created yet are refused
  (`Failed` counts them), so send the discovery first and the values after the server's next configuration refresh.
- Send the full list each time. A thing missing from a later list is marked lost, and the rule's lost-resource settings
  decide when its items are disabled and deleted.
- `ZabbixDiscovery.Create` takes any sequence and a function that gives each element's macros, as pairs of a
  `ZabbixLldMacroName` and its value. A string converts to the name: write the macro as Zabbix shows it, `{#QUEUE}`, or bare,
  `QUEUE`, which is written `{#QUEUE}`. A string that isn't an LLD macro's name, such as one in lower case, throws
  `FormatException`. `ZabbixDiscovery.Parse` reads the JSON back.
- An agent answers a discovery key the same way, when the server asks instead of you sending:
  [8. Custom items](08-custom-items.md#answer-a-discovery-item).

## HA nodes and redirects

Name the nodes of an HA cluster, or a proxy and its fallback, in order of preference: each `WithServer` adds the next node,
as a string or a `DnsEndPoint`. The constructors take Zabbix's own `;`-joined spelling, as configuration does:
`new ZabbixWireClient("zbx-server-01;zbx-server-02")`, or
`new ZabbixWireClient(new DnsEndPoint("zbx-server-01", 10051), new DnsEndPoint("zbx-server-02", 10051))`, which also takes an
`IPEndPoint`, such as a listener's `LocalEndPoints[0]`.

```csharp
using Community.Zabbix;

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zbx-server-01")
    .WithServer("zbx-server-02:10051")
    .WithTimeout(TimeSpan.FromSeconds(5))
    .Build();
```

- A client talks to one server or proxy. Each `WithServer` adds a node of it, so two calls name an HA cluster's two nodes, not
  two destinations. To send the same values to two separate servers, use two clients, or an agent's `AddServerActive`
  ([7. Agents](07-agents.md#send-to-several-destinations)).
- The API names the server's trapper: `ZabbixClient.GetTrapperNodesAsync` reads the active node's address and port from
  `hanode.get`, the frontend's own rule. The API's host is not the trapper's, so no node is guessed from it.

```mermaid
flowchart TD
    connect["Connect to the first node:<br/>TCP, then TLS"] -->|"connected"| write["Write the request,<br/>read the reply"]
    connect -->|"failed"| more{"Another node<br/>in the list?"}
    more -->|"yes"| next["Connect to that one"]
    next -->|"connected"| write
    next -->|"failed"| more
    more -->|"no"| failed["The attempt fails"]
    write -->|"an answer"| done["The call returns it"]
    write -->|"no answer"| failed
    write -->|"a redirect to a node"| target["Connect to that node alone,<br/>and write the request again"]
    target -->|"an answer"| done
    target -->|"a failure, or a second redirect"| failed
```

One attempt of `SendAsync` walks the list while it connects, and stops walking once it has written: a reply that doesn't come fails
the attempt, and a redirect is followed once, to the node it names. A redirect can also name no node: the client then starts over with
its own list, and the node that answered goes last.

- Within one attempt, the client tries the next node only when a connect or TLS handshake fails, never after the request is
  written.
- The node that answered stays first for the next call, and a failed first node moves behind the others, so a retry starts at the
  next node.
- `Timeout` applies to each node. The retries around the attempts, and the 30 seconds a whole call may take, are the client's
  resilience pipeline. See [Retry a call](#retry-a-call).

`SendAsync` follows a redirect, as `zabbix_sender` does. A server of an HA cluster or a proxy group answers with the address
of the node that takes the values, and the frame goes there, with the same TLS settings. That address can be outside your list:
read [What the wire's TLS checks](../../SECURITY.md#what-the-wires-tls-checks-and-what-it-does-not) before you rely on
redirects across a network you don't trust. If a redirect can't be followed, the call throws `IOException` and nothing was taken.
The server's own requests never go to a redirect's target: they keep to your nodes, and a node that fails one moves behind your
other nodes while the redirect stays first for the sends.

## Retry a call

Every call runs through the client's resilience pipeline, which Polly runs: up to three retries, from 2 seconds with exponential
backoff and jitter, within 30 seconds in all. Whether a call is sent again depends on whether the server could have received it:

| Request | Sent again after a failed attempt |
| --- | --- |
| Any request no node received, because the connect failed or the peer broke off the TLS handshake on every node | Yes |
| A read: `status.get`, `queue.get`, `zabbix.stats`, `expressions.evaluate`, and an agent's item other than `system.run` | Yes, even after the request was written |
| A write: `sender data`, `alert.send`, `report.test`, `item.test`, `history.push`, an agent's `system.run` item, which runs a command, and a request the client doesn't model | Never, once the request was written |
| Any request whose TLS handshake either end refused: a certificate, a pin, or a pre-shared key that doesn't match | Never |

The server's refusal and your cancellation are never retried. A refused handshake throws `AuthenticationException` at once:
another attempt would present the same certificate or key.

```csharp
using Community.Zabbix;

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zbx-server-01")
    .WithServer("zbx-server-02")
    .ConfigureResilience(resilience =>
    {
        resilience.Request.Retry.MaxRetryAttempts = 5;
        resilience.Request.TotalTimeout = TimeSpan.FromMinutes(1);
    })
    .Build();
```

- `ConfigureResilience` sets the client's `Resilience`. Its `Request.Retry` is Polly's `RetryStrategyOptions`, and its
  `Request.TotalTimeout` bounds a whole call. `Bind` reads them from a section with Polly's own keys,
  `"Resilience": { "Request": { "Retry": { "MaxRetryAttempts": 5 } } }`, and a registered client reloads them while it runs.
- A `Retry.ShouldHandle` you set narrows what the client retries and never widens it, so a write is never sent twice. To try
  each call once, narrow it to nothing: `Retry.ShouldHandle = _ => PredicateResult.False()`. Polly refuses
  `MaxRetryAttempts = 0`.
- `AddResilience` adds a strategy inside the retry, which runs once for each attempt: a circuit breaker, or a chaos fault in a
  test. A failure it raises counts as one the server may have received.
- A call that outlasts `TotalTimeout` throws `TimeoutException`, with Polly's exception inside. A strategy you added that refuses
  an attempt, such as an open circuit, makes the call throw `IOException`.
- A send loop's delivery through `DrainAsync` or `DeliverAsync` is one attempt. The loop's own `Upload` pipeline sends a batch
  again. See [Agents](07-agents.md#tune-how-an-agent-retries).
- `Build()` builds the pipeline once, so a setting Polly refuses fails there. A client you construct checks it at its first
  request.

## Read an item from an agent

Each read names the agent, so one client reads from many. It doesn't need a server.

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient();

ZabbixAgentAnswer answer = await wire.GetAgentItemAsync("web-01", "system.cpu.load[all,avg1]");

Console.WriteLine(answer.IsSupported ? answer.Value : $"not supported: {answer.Error}");
```

Name the agent as `host` or `host:port`, or pass a `DnsEndPoint`, which takes the key as a `ZabbixItemKey` rather than as text:
`GetAgentItemAsync(new DnsEndPoint("web-01", 10050), ZabbixItemKey.Parse("system.uname"))`. The port is
`ZabbixWireClient.DefaultAgentPort` (10050) unless the text names another, and a `DnsEndPoint` must name its port. The agent's
`Server` setting must allow your address.

A key the agent doesn't support is an answer with `Error` set, not an exception. A typed read, `GetAgentItemAsync(agent, key)`
with a `ZabbixItemKey<T>`, throws `ZabbixItemNotSupportedException` instead, with the same `Error`.
`ZabbixAgentRefusedException` means the agent refused the request as a whole, and its `Error` says why. Network, TLS, deadline,
and frame failures throw as they do for a send.

The client asks in JSON first and falls back to plaintext for an agent older than 7.0, which it remembers for that agent,
however you name it, for up to 1,024 agents. It reads the certificate and key of certificate TLS once, for the server and every
agent. The agent is told `CheckTimeout`, and a read may take that and one second more once connected, beyond the connection's
`Timeout`, as `zabbix_get` allows. When that is longer than the 30 seconds a call may take in all, a read from an agent gets the
longer time, so a slow check isn't cut short.

## Ask a server for its status and queue

The client sends the requests the web frontend sends to the server's trapper port. Most need an API token, which `WithToken` sets.
A `user.login` session's id works too. The token goes over TLS, or unencrypted only to a server on this machine (`localhost`,
`127.0.0.1`, `::1`). To any other server, a client with a token refuses its first request with `InvalidOperationException`,
before anything is sent, because the token would cross the network in clear with every request. `AllowUnencryptedCredentials()`
sends it anyway.

```csharp
using Community.Zabbix;

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zabbix.example")
    .WithToken(apiToken)
    // TLS: see TLS and PSK
    .WithCertificate("/etc/zabbix/client.crt", "/etc/zabbix/client.key", "/etc/zabbix/ca.crt")
    .Build();

await wire.PingAsync();
ZabbixServerStatus status = await wire.GetStatusAsync();
Console.WriteLine(
    $"{status.EnabledHostCount} hosts enabled, {status.RequiredPerformance:F1} new values per second");
foreach (ZabbixQueueDelays row in await wire.GetQueueAsync(ZabbixQueueOverview.ByProxy))
    Console.WriteLine(
        $"proxy {row.ProxyId}: {row.Delay5} overdue 5-10 s, {row.Delay600} over 10 min");
```

`wire.Queue` asks the same questions as a query, with what each one sends:

```csharp
int stuck = await wire.Queue
    .Where(q => q.Delay >= TimeSpan.FromMinutes(5) && q.Delay < TimeSpan.FromMinutes(10))
    .CountAsync();
IReadOnlyList<ZabbixQueuedItem> worst = await wire.Queue.Take(20).ToListAsync();
IReadOnlyList<ZabbixQueueDelays> byProxy = await wire.Queue.CountByAsync(q => q.Proxy);
```

| Query | Sends |
| --- | --- |
| `Queue.Where(q => q.Delay ...).CountAsync()` | `zabbix.stats` with `type: queue` and `from`/`to` in whole seconds, `from` inclusive and `to` exclusive. An empty range answers 0 without a request. Needs an address `StatsAllowedIP` admits. |
| `Queue.CountAsync()` | `zabbix.stats` with `type: queue` and no range. Needs an address `StatsAllowedIP` admits. |
| `Queue.Take(n).ToListAsync()` | `queue.get` with `type: details` and `limit: n` |
| `Queue.CountByAsync(q => q.ItemType)` or `q => q.Proxy` | `queue.get` with `type: overview` or `overview by proxy` |

The server counts a delay range and lists none, so `ToListAsync` on a range is a `CS0619` compile error.

| Method | What it asks | What it answers | What it needs |
| --- | --- | --- | --- |
| `PingAsync` | Whether the server is up and takes this session | Nothing | A session |
| `GetStatusAsync` | The "System information" counts | `ZabbixServerStatus`, with each proxy's in `Proxies` | A super admin's session, for the counts |
| `GetQueueAsync` | Overdue items, counted by delay | `ZabbixQueueDelays` rows | A super admin's session |
| `GetQueueDetailsAsync` | The most overdue items | `ZabbixQueueDetails` | A super admin's session |
| `GetStatisticsAsync` | The internal statistics of the server or proxy | `ZabbixServerStatistics` | An address `StatsAllowedIP` admits |
| `GetQueueSizeAsync` | How many items are overdue | A count | An address `StatsAllowedIP` admits |
| `TestItemAsync` | Runs an item's collection and preprocessing | `ZabbixItemTestResult` | An admin's session |
| `SendAlertAsync` | Sends a test message through a media type | `ZabbixAlertSendResult`, with a webhook's log | A session |
| `TestReportAsync` | Generates and sends a scheduled report | `ZabbixReportTestResult` | A session |
| `EvaluateExpressionsAsync` | Evaluates trigger expressions | `ZabbixExpressionResult` rows | A session |
| `SendRequestAsync` | Any request the client has no method for | The reply as the server sent it | What the request needs |

A `failed` reply throws `ZabbixServerRefusedException`, with the server's reason in `Info`. A reply that isn't its request's
shape throws `InvalidDataException`. A failed exchange throws what a send throws, with the request and the node in
`Exception.Data` (`Zabbix.Request`, `Zabbix.Node`).

### Read the server's statistics

`GetStatisticsAsync` reads `zabbix.stats`, the values of the server's or proxy's `zabbix[...]` items:

```csharp
ZabbixServerStatistics stats = await wire.GetStatisticsAsync();
Console.WriteLine(
    $"up {stats.Uptime}, write cache {stats.WriteCache?.History?.UsedPercent:F1}% used");
foreach ((string process, ZabbixProcessUtilization busy) in stats.Processes
    ?? new Dictionary<string, ZabbixProcessUtilization>())
{
    Console.WriteLine($"{process}: {busy.Busy?.Average:F1}% busy");
}
```

A server and a proxy answer different parts, and the parts change between versions. The record holds what every
component answers. The rest, such as a server's HA nodes (`ha`) and its proxies (`proxy`), is in
`((IZabbixAdditionalFields)stats).AdditionalFields`, as the server sent it.

### Test an item

`TestItemAsync` runs an item's collection and preprocessing, as the frontend's "Test" does. The request's fields are the
server's (`item.test` reads them by the item table's names): the item's type, value type and state are the API's
`ZabbixItemType`, `ZabbixItemValueType` and `ZabbixItemState`, and the other enumerations the API types are their numbers:

```csharp
ZabbixItemTestResult result = await wire.TestItemAsync(
    new ZabbixItemTestRequest(new ZabbixItemTestItem
    {
        ItemType = ZabbixItemType.Calculated, // a number without a name casts: (ZabbixItemType)15
        ValueType = ZabbixItemValueType.Float,
        Key = ZabbixItemKey.Parse("calc"), // any key: the server refuses a test without one
        Parameters = "1+1",
    }));
Console.WriteLine(result.Item?.Result ?? result.Item?.Error);                   // 2.000000
Console.WriteLine(result.Preprocessing?.Result ?? result.Preprocessing?.Error); // 2
```

Without a key, Zabbix 7.0 answers "Value was not provided for the preprocessing test."

A field the request doesn't model goes in `AdditionalFields`, by its wire name. `ZabbixWireJson.Options` reads and writes the
wire's records as the client does, so a request saved as JSON reads back as it was sent.

## Create a client

Each of these gives the same client:

| To | Use |
| --- | --- |
| Name the server and nothing else | `new ZabbixWireClient("zbx-server-01")`, or `new ZabbixWireClient()` for a client that only reads from agents |
| Set more than the server | `ZabbixWireClient.CreateBuilder()`, its verbs, and `Build()` |
| Share a client in an application with a host | `AddZabbixWireClient`, with the same verbs. See [Register it in a host](#register-it-in-a-host). |

The builder's verbs set what `ZabbixWireClientOptions` holds, in the order you call them:

| Verb | What it sets |
| --- | --- |
| `WithServer` | A node of the server or proxy, as text (`host` or `host:port`) or an `EndPoint`. Each call adds the next node of the same HA cluster, tried in the order you add them. |
| `WithToken` | The API token the server's requests carry. |
| `AllowUnencryptedCredentials` | Lets the token go unencrypted to a server that isn't a loopback host. |
| `WithPsk`, `WithCertificate` | TLS with a pre-shared key, given as bytes, or with certificates, as files or as an `X509Certificate2`. A later call replaces an earlier one. See [TLS and PSK](14-tls-and-psk.md). |
| `WithPeerCertificateIssuer`, `WithPeerCertificateSubject` | The issuer and subject the peer's certificate must carry. |
| `WithTimeout` | How long one attempt on one node may take. |
| `WithCompression` | Whether a request is compressed when that makes it smaller. |
| `WithBatchSize`, `WithCheckTimeout` | The most values one frame carries, and how long an agent may take to answer. |
| `ConfigureResilience`, `AddResilience` | How a call is retried, and a strategy that runs inside the retry. See [Retry a call](#retry-a-call). |
| `Configure` | Any option, through a delegate. |
| `Bind`, `BindConfiguration` | The options in a configuration section, keyed by their names: a section you hold, or the path of one in the host's configuration. |
| `UseLogging`, `UseTimeProvider`, `UseMeterFactory` | Where the client logs, the clock it reads, and the meters it counts on. Only the builder from `CreateBuilder()` has these: in a host, the client uses the host's. |

The connection verbs, `WithPsk` through `WithCompression`, are the ones the agents' and the proxies' builders have too. The two
resilience verbs are the push and active agents' and the active proxy's too.

- `Build()` checks the options with the rules a host checks at start. If they don't validate, it throws `InvalidOperationException`,
  with each failure in the `OptionsValidationException` inside.
- `Build()` runs once. To build another client, create another builder.
- You must dispose the client you build. The logger factory you pass to `UseLogging` stays yours.

## Set options

Set them with the builder's verbs, or pass `ZabbixWireClientOptions` to the constructor. A client's settings are fixed when it's built:
the constructor copies the options, so a later change to that object doesn't reach the client. The one exception is a registered
client's `Resilience`, which reloads with its configuration, as an `HttpClient`'s resilience handler does.

| Option | Default | Meaning |
| --- | --- | --- |
| `Server` | None | The server or proxy, or the nodes of one HA cluster. A client that only reads from agents doesn't need one. |
| `Token` | None | The API token the server's requests carry, which `WithToken` sets, or a `user.login` session's id. It's never logged. |
| `AllowUnencryptedCredentials` | `false` | Whether the token, an item test or a media type test may go over an unencrypted connection to a server that isn't a loopback host. |
| `BatchSize` | 250 (`DefaultBatchSize`) | The most values one frame carries. |
| `MaxBatchBytes` | 1 GiB (`DefaultMaxBatchBytes`) | The most bytes one frame's JSON payload carries, before compression. |
| `CheckTimeout` | 3 s | How long a read from an agent may take: whole seconds, 1 to 600. |
| `Connection` | See below | How the client connects, to the server and to every agent. |
| `Resilience` | 3 retries, within 30 s | How a call is retried: its `Request` pipeline. See [Retry a call](#retry-a-call). |

`ZabbixConnectionOptions` is the same for this client, the agents, and the proxies:

| Option | Default | Meaning |
| --- | --- | --- |
| `Timeout` | 10 s | One attempt on one node: connect, handshake, request, and reply. |
| `MaxPayloadBytes` | 16 MiB (`DefaultMaxPayloadBytes`), and 128 MiB for a proxy's configuration (`DefaultMaxLargePayloadBytes`) | The largest reply read, declared or inflated. A reply over it throws `InvalidDataException`. |
| `Compress` | `false` | Compress a request when that makes it smaller. |
| `Tls` | Unencrypted | Certificate or pre-shared-key TLS. See [TLS and PSK](14-tls-and-psk.md). |

A server passed to a constructor or to `WithServer` that doesn't parse throws `ArgumentException` there. Options that can't be
used, including a certificate file that can't be read, throw `InvalidOperationException` at the first request, with the reason
in the message and the cause inside. So does a request to the server when none is set, or when the token would go unencrypted to
another host.

## The link beneath the client

The client runs over a `ZabbixWireLink`, the way an `HttpClient` runs over a handler. The link holds the node list, the connection
options, and the walk from one node to the next. Build one yourself to wrap every exchange, for a log, a counter, or a fault
injector in a test, or to send a request the client doesn't model:

```csharp
using Community.Zabbix;
using Community.Zabbix.Protocol;

using var link = new ZabbixWireLink(
[
    ZabbixEndPoint.Parse("zbx-server-01"),
    ZabbixEndPoint.Parse("zbx-server-02")
]);
var real = link.AsExchange();
Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> logged =
    async (request, cancellationToken) =>
    {
        ReadOnlyMemory<byte> reply = await real(request, cancellationToken);
        Console.WriteLine($"{request.Length} bytes sent, {reply.Length} answered");
        return reply;
    };

await using var wire = new ZabbixWireClient(logged);
ZabbixServerStatistics stats = await wire.GetStatisticsAsync();
```

- An exchange is one request and its reply, as a `Func`: the payload goes in, and the reply's payload comes back unframed.
- `AsExchange(ZabbixExchangeOptions.FollowRedirects)` follows a proxy group's redirect once, and
  `ZabbixExchangeOptions.AcceptLargeReplies` takes a large reply such as a proxy configuration, up to 128 MiB unless you set
  `MaxPayloadBytes`. Combine the flags with `|`.
- `AsExchange(options, exchangeTimeout)` gives the request and its reply `exchangeTimeout` once a node is connected, as a proxy's
  configuration gets upstream's 600 seconds (`ZabbixProxyUplink.ConfigurationTimeout`). The connect and the handshake keep the
  connection's `Timeout`.
- A client built on an exchange sends everything over it. To also pass a token, logging, or a batch size, use
  `new ZabbixWireClient(exchange, options, loggers, time, meters)`. The options' `Server` then only names the other end in logs and
  failures, and the token isn't checked against `AllowUnencryptedCredentials`: the exchange decides how it connects, so give it TLS.
- A client built on an exchange retries as any client does. A failure the link raised before it wrote the request says so, and
  a decorator's own failure counts as one the server may have received, so a write isn't sent again after it.
- The client owns nothing it was given. You must dispose the link after the clients that use it, because the link holds what
  certificate mode read from its files.

## Lifetime and logging

The client is thread-safe and meant to be shared. Each call opens its own connection. Dispose a client you construct or build to
release what certificate mode read from its files. A client from a container is the container's: see
[Register it in a host](#register-it-in-a-host).

Without a logger factory, the client logs nowhere. Pass one to `UseLogging`, or to the constructor
`new ZabbixWireClient(options, loggers, time, meters)`. `AddConsole` comes from the `Microsoft.Extensions.Logging.Console`
package, which the wire's package doesn't bring: add it with `dotnet add package Microsoft.Extensions.Logging.Console`.

```csharp
using Microsoft.Extensions.Logging;
using Community.Zabbix;

using ILoggerFactory loggers = LoggerFactory.Create(logging => logging.AddConsole());

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zbx-server-01")
    .UseLogging(loggers)
    .Build();
```

The client logs under the category `Community.Zabbix.ZabbixWireClient`. Its metrics go to the meter factory you pass to
`UseMeterFactory` or to that constructor, and to the wire's own meter without one. See [Telemetry](15-telemetry.md) for its event ids,
spans, and metrics.

## Register it in a host

`AddZabbixWireClient` registers a client under a name. The container builds it, shares it, and disposes it, and the client logs
through the host's logging and counts on the host's meters. It calls `AddLogging()` and `AddMetrics()`, as `AddHttpClient` does,
so a client from a container of its own counts on that container's meters too. The host itself is the
`Microsoft.Extensions.Hosting` package, as in [chapter 1](01-quickstart.md#use-a-host): add it with
`dotnet add package Microsoft.Extensions.Hosting`.

```csharp
using Community.Zabbix;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddZabbixWireClient("prod")
    .WithServer("zbx-server-01")
    .WithServer("zbx-server-02")
    .WithTimeout(TimeSpan.FromSeconds(5));

using IHost app = builder.Build();
ZabbixWireClient wire = app.Services.GetRequiredService<IZabbixWireClientFactory>()
    .CreateClient("prod");
await wire.SendAsync("web-01", new ZabbixItemKey<long>("app.requests"), 42);
```

- `AddZabbixWireClient` returns an `IZabbixWireClientBuilder`, which takes the verbs of [Create a client](#create-a-client) except
  `UseLogging`, `UseTimeProvider`, and `UseMeterFactory`: the client uses the container's logging, clock, and meters.
- `IZabbixWireClientFactory.CreateClient(name)` returns the client registered under the name, built once and shared. It throws
  `KeyNotFoundException` for a name nobody registered, and `TryCreateClient` asks first.
- The container owns the client. A `Dispose` or `DisposeAsync` on the client it hands out leaves it running for everyone else, as
  disposing an `HttpClient` from `IHttpClientFactory` leaves its handler, and the container disposes it at shutdown.
- The client is also a keyed singleton: `[FromKeyedServices("prod")] ZabbixWireClient wire`.
- `AddZabbixWireClient()` without a name registers the unnamed client, which is also injected as plain `ZabbixWireClient`.
- Registering a name again continues setting up the same client.
- `Bind(builder.Configuration.GetSection("Wire"))` reads the options from a section you choose, keyed by their names: `Server`,
  `BatchSize`, `Connection:Timeout`, and the others in [Set options](#set-options). Keep the token out of the file.
- `AddZabbixWireClients(builder.Configuration)` registers every client the document's `Zabbix:WireClients` section names, each
  bound to its row: `builder.Services.AddZabbixWireClients(builder.Configuration)`. See
  [Configuration](13-configuration.md#choose-the-sections-to-bind).
- The options are checked when the host starts. Options that don't validate fail with `OptionsValidationException`.

On the host builder, `builder.AddZabbixWireClient("prod")` registers the same client and reads the host's configuration itself:
the row `Zabbix:WireClients:prod`, then `ConnectionStrings:prod`, the server as `host:port` with a cluster's nodes separated by
`;`, then the verbs you chain. `builder.AddZabbixWireClient()` registers the unnamed client, injected as plain
`ZabbixWireClient`, from the row `Zabbix:WireClient` and `ConnectionStrings:ZabbixWire`. See [Register from the host
builder](13-configuration.md#register-from-the-host-builder).

```csharp
builder.AddZabbixWireClient("prod").WithTimeout(TimeSpan.FromSeconds(5));
```

## Try it

**Exercise 5.1: Discover your drives.** Send one discovery row per fixed drive on your machine, with `{#DRIVE}` as the
drive's name, to a trapper discovery rule. Then send each drive's free space to the items its prototype created.

<details>
<summary>Hint</summary>

See [Send discovery data](#send-discovery-data). `DriveInfo.GetDrives()` lists the drives.

</details>

<details>
<summary>Solution</summary>

The rule and its prototype are configuration, so create them first, on the host `web-01` of
[What the examples need](#what-the-examples-need):

```csharp
using System.Net;
using Community.Zabbix;
using Community.Zabbix.Requests; // names the prototype's request

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

// any sender: a lab server only
IPNetwork[] anyone = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")];
ZabbixHost host = await zabbix.Hosts.GetByNameAsync("web-01");
ZabbixDiscoveryRuleId ruleId = await zabbix.DiscoveryRules.CreateAsync(
    host.HostId!.Value,
    "Drives",
    ZabbixItemType.Trapper,
    ZabbixItemKey.Parse("app.drive.discovery"),
    rule => rule.TrapperHosts = [.. anyone]);
await zabbix.ItemPrototypes.CreateAsync(new ZabbixItemPrototypeCreateRequest(
    host.HostId!.Value,
    ruleId,
    "Drive {#DRIVE}: free",
    ZabbixItemType.Trapper,
    ZabbixItemKey.Parse("app.drive.free[{#DRIVE}]"),
    ZabbixItemValueType.Unsigned)
{
    TrapperHosts = [.. anyone]
});
```

Then send. The server refuses the rows until it has loaded the rule, and the values until it has created the drives' items, so
each send repeats until the server takes it:

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient("zabbix.example");

DriveInfo[] drives =
[
    .. DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady)
];
ZabbixItemKey<ZabbixDiscovery> found = new("app.drive.discovery");

ZabbixSenderResponse sent;
do
{
    // the server loads the new rule at its next configuration refresh
    await Task.Delay(TimeSpan.FromSeconds(5));
    sent = await wire.SendAsync(
        "web-01",
        found,
        ZabbixDiscovery.Create(drives, drive => [("{#DRIVE}", drive.Name)]));
}
while (sent.Processed == 0);
Console.WriteLine($"discovery: processed {sent.Processed}, failed {sent.Failed}");

do
{
    // then it creates an item per drive from app.drive.free[{#DRIVE}]
    await Task.Delay(TimeSpan.FromSeconds(5));
    sent = await wire.SendAsync(batch =>
    {
        foreach (DriveInfo drive in drives)
            batch.Add(
                "web-01",
                new ZabbixItemKey<long>($"app.drive.free[{drive.Name}]"),
                drive.AvailableFreeSpace);
    });
}
while (sent.HasFailures);
Console.WriteLine($"values: processed {sent.Processed}, failed {sent.Failed}");
```

On a machine with 11 fixed drives, which a Linux container's mounts count as, it prints:

```text
discovery: processed 1, failed 0
values: processed 11, failed 0
```

Each drive's name becomes the `{#DRIVE}` macro, so the prototype's key `app.drive.free[{#DRIVE}]` becomes one item per drive.

</details>

**Exercise 5.2: Read an agent.** Read `system.uname` and `agent.version` from the [lab's agent](../start/lab.md), at
`localhost:10060`, and print `not supported` for a key the agent doesn't have.

<details>
<summary>Hint</summary>

See [Read an item from an agent](#read-an-item-from-an-agent).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient();
foreach (string key in new[] { "system.uname", "agent.version", "app.nothing" })
{
    ZabbixAgentAnswer answer = await wire.GetAgentItemAsync("localhost:10060", key);
    Console.WriteLine($"{key}: {(answer.IsSupported ? answer.Value : "not supported")}");
}
```

A key the agent doesn't have isn't an exception: the answer's `IsSupported` is
`false`, and its `Error` says why. The typed read, `GetAgentItemAsync(endpoint, ZabbixItemKey<T>)`, throws
`ZabbixItemNotSupportedException` instead.

</details>

## Check yourself

- You can tell, from a send's reply, how many values the server took and how many it refused.
- You know which requests a wire client retries, and which it never sends twice.
- You can feed a discovery rule from your application, and know when its new items accept values.

## Next

[6. Read and watch values](06-read-and-watch-values.md): read latest values and history as typed values, and watch them change.

Related:

- [TLS and PSK](14-tls-and-psk.md): encrypt the connection.
- [Agents](07-agents.md): collect, store, and send on a schedule.
- [Stores](09-stores.md): keep values until the server has them.
- [Items](08-custom-items.md): the keys an agent answers.
- [Troubleshooting](../reference/troubleshooting.md) and [Known limitations](../reference/known-limitations.md).
- The samples [SendValues](https://github.com/schroeder247/community-zabbix/blob/main/samples/SendValues/README.md), [ReadAgentItem](https://github.com/schroeder247/community-zabbix/blob/main/samples/ReadAgentItem/README.md), and
  [AskServer](https://github.com/schroeder247/community-zabbix/blob/main/samples/AskServer/README.md).
