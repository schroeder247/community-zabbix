<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 16. Test your code

**The .NET path** · Chapter 16 of 16 · Advanced · Before this: [15. Telemetry](15-telemetry.md)

## Why it's included

Code that talks to Zabbix is hard to test against a real server: tests need a server per run, they are slow, and
failures such as a refused value or a timeout are hard to produce on demand. Every SDK client has a public seam for tests,
and two packages provide fakes: `FakeZabbixApi` answers API calls from memory, and `FakeZabbixServer` speaks the Zabbix
protocol on a loopback port. Tests run in milliseconds, with no network, and can produce any failure the real server can.

## What it can do

| Task | Where |
| --- | --- |
| Replace a client with a subclass, and throw what it throws | [Replace a client](#replace-a-client) |
| Answer API calls from an in-memory fake | [Fake the server](#fake-the-server) |
| Run an agent against a fake server | [Run an agent against a fake server](#run-an-agent-against-a-fake-server) |
| Control time and read telemetry in a test | [Control time and read telemetry](#control-time-and-read-telemetry) |

```mermaid
flowchart LR
    sut["Your code under test"]
    sut --> api["FakeZabbixApi<br/>(in-memory JSON-RPC)"]
    sut --> srv["FakeZabbixServer<br/>(local trapper / active / passive)"]
    sut --> time["FakeTimeProvider<br/>(deterministic clocks & polling)"]
    sut --> met["MetricCollector<br/>(assert meters & counters)"]
```

## Start here

Code that calls `ZabbixClient` or `ZabbixWireClient`, or runs an agent, can be tested without a Zabbix server. Each has a public
seam for it, and none needs a mocking library: a fake is a subclass, a handler or a listener of your own, or one of the
package fakes: `FakeZabbixApi` in `Community.Zabbix.Testing`, which takes the API client alone, and `FakeZabbixServer` in
`Community.Zabbix.Testing.Server`, which is made of the listener and so takes ASP.NET Core's shared framework.

| To test | Use | What runs |
| --- | --- | --- |
| Your code's logic, with the answers you choose | A subclass of `ZabbixClient` and of the object clients and resources your code calls | Your code only |
| Your code and what the API client sends and reads | `FakeZabbixApi`, given to `UseFakeApi`, or an `HttpMessageHandler` of your own given to `ConfigureHttpClientBuilder` | Your code and the API client, retries included |
| Your code and what the wire client sends and reads | The `ZabbixWireClient(exchange)` constructor, with an exchange that answers each request | Your code and the wire client, retries included |
| Your code that runs an agent | `FakeZabbixServer`, or a `ZabbixListener` of your own, on a loopback port | Your code and the agent, its store and its connection |

The [ClientTests sample](../../samples/README.md) runs each of these as xunit tests, and the snippets below come from it.

To follow along, make a test project and add the packages the snippets use:

```bash
dotnet new xunit -o MyApp.Tests
cd MyApp.Tests
dotnet add package Community.Zabbix.Testing --prerelease           # FakeZabbixApi; brings Community.Zabbix.Sdk
dotnet add package Community.Zabbix.Testing.Server --prerelease    # FakeZabbixServer; brings the agents and the listener
dotnet add package Microsoft.Extensions.TimeProvider.Testing       # FakeTimeProvider
dotnet add package Microsoft.Extensions.Diagnostics.Testing        # AddFakeLogging, MetricCollector
```

Each snippet is the body of a test: put it in a `[Fact]` method that returns `Task`, with its `using` lines at the top of the
file and any class it declares beside the test class. A test project has no implicit `using` for `Microsoft.Extensions.*`, so
the snippets list those they need. A snippet that shows no `using` line needs `using Community.Zabbix;` alone. Run the tests with
`dotnet test`.

## Replace a client

`ZabbixClient`, its object clients such as `ZabbixHostClient`, and its resources such as `ZabbixHostResource` each have a protected
constructor for a fake, and their members are virtual. Override the members your code calls:

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests; // the override names the parameters type

ZabbixClient zabbix = new FakeZabbix();
IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts
    .Where(h => h.Status == ZabbixHostStatus.Enabled)
    .ToListAsync();
double load = await zabbix.Hosts.ByName("web-01").GetLastAsync(ZabbixItemKeys.Cpu.Load());

sealed class FakeZabbix : ZabbixClient
{
    public override ZabbixHostClient Hosts { get; } = new FakeHosts();
}

sealed class FakeHosts : ZabbixHostClient
{
    public override Task<IReadOnlyList<ZabbixHost>> ListAsync(
        ZabbixHostGetParameters parameters,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ZabbixHost>>([new ZabbixHost { HostName = "web-01" }]);

    public override ZabbixHostResource ByName(string name) => new FakeHost();
}

sealed class FakeHost : ZabbixHostResource
{
    public override Task<T> GetLastAsync<T>(
        ZabbixItemKey<T> key,
        CancellationToken cancellationToken = default)
        => Task.FromResult((T)(object)0.5);
}
```

- A client built by the protected constructor has nothing behind it. A member you don't override has no server to call, so override
  every member the code under test reaches.
- A query reads through its client's `ListAsync(parameters)`, as every other form of `ListAsync` does, so that one override answers
  them all. `await foreach` over a query reads through `EnumerateAsync(parameters)`, and `CountAsync` through
  `LongCountAsync(parameters)`. The fake returns its records whatever the query's conditions are: `parameters` holds them, if your
  fake is to apply them.
- The records the API returns, such as `ZabbixHost`, have a public constructor and `init` properties, so a fake builds them with an
  initializer. Every type a client returns can be built this way, or by a public constructor or a subclass, so the SDK has no
  model factory.
- `Watch` returns a `ZabbixWatcher`, an abstract class. A fake resource's `Watch` returns a subclass that yields the values the test
  chooses and sets `FailedPollCount` and `LastPollFailure`, so code that reports a failed poll is tested without a server.

### Throw what the client throws

To test how your code handles an error, throw what the client would. Each exception's constructor or factory that takes its data is
public:

```csharp
Exception[] failures =
[
    new ZabbixApiException(
        -32500,
        "Application error.",
        "No permissions to referred object or it does not exist!",
        "item.get"),
    ZabbixNotFoundException.ForName("host", "web-03"),
    ZabbixNotFoundException.ForId("host", 10084UL),
    new ZabbixVersionException(
        ZabbixApiMethod.CepRuleGet,
        new Version(7, 0),
        ZabbixApiMethods.All[ZabbixApiMethod.CepRuleGet]),
];
```

- `ZabbixApiException` reads its `Kind`, `Reason` and `ParameterPath` from the code and the detail, as it does for a server's answer.
- `ZabbixVersionException` takes the method's row of `ZabbixApiMethods.All`, and sets `Since`, `RemovedIn`, `Replacement` and the
  message from it. `new ZabbixVersionException(version, field)` takes a refused field's row instead.
- `ZabbixNotFoundException.ForName` and `ForId` set `ObjectType` and `Name` or `Id`. They are factories because an exception's
  constructors take the message first; `new ZabbixNotFoundException(message, null)` is the plain form.

## Fake the server

Below a client, a fake answers what a server would. The client then runs as it does in production: it builds each request, reads
each reply, retries, and throws what it throws for a server's error.

### Answer the API client from a fake API

`Community.Zabbix.Testing` has `FakeZabbixApi`, which answers the API client by method and records every call. `UseFakeApi`
puts it where the client's connection would be:

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests;
using Community.Zabbix.Testing;

var api = new FakeZabbixApi()
    .Reply(ZabbixApiMethod.HostGet, new[]
    {
        new ZabbixHost
        {
            HostId = 10084,
            HostName = "web-01",
            VisibleName = "Web 1"
        }
    })
    .ReplyError(ZabbixApiMethod.ItemGet, ZabbixApiErrorKind.PermissionOrNotFound);
await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

var hosts = await zabbix.Hosts.Select(h => new { h.HostName, h.VisibleName }).ToListAsync();
ZabbixApiCall call = api.Calls.Single(call => call.Method == ZabbixApiMethod.HostGet);
// get.Output holds HostName and VisibleName
ZabbixHostGetParameters get = call.ParametersAs<ZabbixHostGetParameters>();
```

- `Reply` writes the result with `ZabbixJson.Options`, the contract the client reads the API with, so a record arrives as the
  server sends it. A type the contract doesn't describe fails when you give it. A `JsonElement` is written as it is.
- `Reply(method, parameters => …)` makes the result from each call's `params`.
- `ReplyError(method, kind)` answers with the `error` object the server writes for that `ZabbixApiErrorKind`, which the client
  throws as `ZabbixApiException` with that `Kind`, so a test names the kind and not the server's text.
  `ReplyError(method, code, message, data)` writes any other error. A method you gave no answer is answered `-32601`, as a
  server answers a method it doesn't have.
- `ReplyStatus(method, status)` answers with an HTTP status and no body, as a proxy in front of the frontend does. The client
  retries a read on `503` and sends a write once. A batch that holds a call of that method gets the status, and `Calls` records
  every call in it.
- `call.Parameters` is the `params` the client wrote, as JSON. `call.ParametersAs<T>()` reads them as the request record,
  through `ZabbixJson.Options`, so a test compares typed fields.
- `apiinfo.version` answers the newest version the SDK describes. `new FakeZabbixApi(new Version(7, 0, 32))` answers that one,
  and the client's version gate refuses what 7.0 doesn't have, as it would against that server.
- `UseFakeApi` sets the client's endpoint to a loopback address and needs no token. Nothing goes to a network.


### Answer the API client's HTTP calls

To answer at the HTTP layer yourself, a status code or a body no server writes, give the client a handler of your own:

```csharp
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix;

await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
    .WithEndpoint("https://zabbix.example/")
    .WithToken("test-token")
    .ConfigureHttpClientBuilder(http =>
        http.ConfigurePrimaryHttpMessageHandler(() => new HostsApi()))
    .Build();

IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts
    .Where(h => h.HostName == "web-01")
    .ToListAsync();

sealed class HostsApi : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using JsonDocument call = JsonDocument.Parse(
            await request.Content!.ReadAsStringAsync(cancellationToken));
        string method = call.RootElement.GetProperty("method").GetString()!;
        string id = call.RootElement.GetProperty("id").GetRawText();
        string reply = method == "host.get"
            ? $$"""{"jsonrpc":"2.0","result":[{"hostid":"10084","host":"web-01"}],"id":{{id}}}"""
            : $$"""{"jsonrpc":"2.0","error":{"code":-32601,"message":"Method not found.","data":"{{method}}"},"id":{{id}}}""";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(reply, Encoding.UTF8, "application/json")
        };
    }
}
```

- Every call is a POST of one JSON-RPC request. Its `method` is the API method, such as `host.get`, and its `params` are what your
  code asked for, so a test can check them.
- A reply carries the request's `id`, and either a `result` or an `error` object, as the server writes them.
- A primary handler given to `ConfigureHttpClientBuilder` takes the place of the client's connection. Everything above it still runs:
  the credential, the retries, and the timeouts.
- An `error` reply throws `ZabbixApiException` with its `code`. Only `-32603` is retried, so an application error fails at once. A
  5xx, 408 or 429 status is retried for a read, as the [retry rules](02-api-client.md#what-gets-retried) say. To test that without
  waiting, set `ConfigureResilience(r => r.Retry.Delay = TimeSpan.Zero)`.
- In a host, the same verb works on a registered client:
  `builder.Services.AddZabbixClient("prod").ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => new HostsApi()))`.

### Fake the wire client's exchange

`new ZabbixWireClient(exchange)` sends every request over the exchange you give it. The exchange takes the request's payload and
returns the reply's, both as JSON without the protocol's frame, so nothing listens and nothing connects:

```csharp
using System.Text;
using Community.Zabbix;

List<string> requests = [];
using var wire = new ZabbixWireClient((payload, cancellationToken) =>
{
    requests.Add(Encoding.UTF8.GetString(payload.Span));
    return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(
        """{"response":"success","info":"processed: 1; failed: 0; total: 1; seconds spent: 0.000055"}"""));
});

ZabbixSenderResponse sent = await wire.SendAsync(
    "web-01",
    new ZabbixItemKey<long>("app.requests"),
    42);
// requests[0] is:
// {"request":"sender data","data":[{"host":"web-01","key":"app.requests","value":"42",...}],...}
```

- The reply is what the server would answer. A send's `info` gives the counts `ZabbixSenderResponse` reads: answer `failed: 1` to
  test a refused value.
- An exception the exchange throws fails the call, after the retries the client would make over a network.
- To give the client options, logging, a clock or meters as well, use
  `new ZabbixWireClient(exchange, options, loggers, time, meters)`.
- `ZabbixSenderResponse` has a public constructor, for a fake of your own type that returns one.

### Run an agent against a fake server

An agent connects to a server, so a test gives it one. `FakeZabbixServer`, in `Community.Zabbix.Testing.Server`, listens on a
loopback port the system picks, answers `sender data`, `agent data` and `active checks` as the server's trapper does, and
records each value it takes:

```csharp
using Community.Zabbix;
using Community.Zabbix.Testing;

await using var server = new FakeZabbixServer();
// an active agent's check
server.AddItem("web-01", ZabbixItemKey.Parse("app.queue[orders]"), TimeSpan.FromSeconds(30));
await server.StartAsync();

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive(server.EndPoint)
    .AddPoll(new ZabbixItemKey<long>("app.busy.hosts"), TimeSpan.FromMinutes(1), () => 2)
    .Configure(options => options.Send.BatchSize = 1)
    .Build();
await agent.StartAsync();

// Once the agent has delivered a value, server.Received holds it: HostName "web-01", Key.Name
// "app.busy.hosts", Value "2".
```

- `AddItem` gives an active agent of that host its checks. The agent's `agent data` names each by the id the checks gave it,
  and `Received` holds it by host and key.
- `Received` is a copy, read when you read it. Wait for the agent's own signal, such as its delivered count below, before you
  read it.
- `Refuse("web-01")` makes that host one the server doesn't know, from then on, and answers it as a server does: a sender's values of
  that host fail, counted in `failed` beside the frame's other values; its agent's data is answered `success` with nothing taken,
  so the agent doesn't send it again; and its active checks get `"response":"failed"`. Those two answers name the host in their
  `info`, in the fake's own words. An agent's value names its item by the id the checks gave it, whichever host that item is of,
  as the server takes it.
- `new FakeZabbixServer(time)` stamps a value that carries no clock, and measures the trapper's "seconds spent", on the
  `TimeProvider` you give it. Without one it uses the system's clock.
- A proxy's side of the server, `proxy config` and `proxy data`, isn't answered.

### Answer as you choose on a loopback listener

To answer as the fake server doesn't, a slow reply or a frame of your own, run a `ZabbixListener` on a loopback port. A
`ZabbixTrapper` as its handler answers `sender data` and `agent data` as the server does, and writes each value it takes to a
channel the test reads:

```csharp
using System.Net;
using System.Threading.Channels;
using Community.Zabbix;

Channel<ZabbixValue> received = Channel.CreateUnbounded<ZabbixValue>();
var trapper = new ZabbixTrapper(received.Writer);
await using ZabbixListener server = ZabbixListener.CreateBuilder()
    .Listen(IPAddress.Loopback, 0)
    .AllowPeer(IPAddress.Loopback)
    .OnRequest(trapper.Handler.Invoke)
    .Build();
await server.StartAsync();
var bound = (IPEndPoint)server.LocalEndPoints[0];

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive(new DnsEndPoint(bound.Address.ToString(), bound.Port))
    .AddPoll(new ZabbixItemKey<long>("app.busy.hosts"), TimeSpan.FromMinutes(1), () => 2)
    .Configure(options => options.Send.BatchSize = 1)
    .Build();
await agent.StartAsync();

ZabbixValue sent = await received.Reader.ReadAsync();
// sent.HostName is "web-01", sent.Key.Name is "app.busy.hosts", sent.Value is "2"
```

- Port `0` lets the system pick a free port, so tests run side by side. `LocalEndPoints` says which, once the listener has started.
- The listener refuses a peer it doesn't allow: `AllowPeer(IPAddress.Loopback)` lets the agent in.
- A batch of one goes as soon as it's collected. With the default batch, the agent waits for `Send.FlushInterval` first.
- To test a refusal, answer with a handler of your own:
  `.OnRequest((request, cancellationToken) => ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes("""{"response":"failed","info":"host [web-01] not found"}""")))`.
  The agent drops the batch, logs a warning and counts the values `rejected`.
- An active agent connects the same way. Its first request is `active checks`, which a handler of yours answers with the items to
  collect; a `ZabbixTrapper` answers the `agent data` that follows.

## Control time and read telemetry

Every client, agent, proxy and listener builder has `UseTimeProvider`, `UseLogging` and `UseMeterFactory`. A test gives them a clock
it moves and logging and meters it reads, from `Microsoft.Extensions.TimeProvider.Testing` and
`Microsoft.Extensions.Diagnostics.Testing`:

```csharp
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Community.Zabbix;

await using ServiceProvider services = new ServiceCollection()
    .AddLogging(logging => logging.AddFakeLogging())
    .AddMetrics()
    .BuildServiceProvider();
IMeterFactory meters = services.GetRequiredService<IMeterFactory>();
using var values = new MetricCollector<long>(
    meters,
    ZabbixTelemetryNames.Agent,
    ZabbixTelemetryNames.Instruments.AgentValues);
var time = new FakeTimeProvider();

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    // the loopback listener above, or a FakeZabbixServer's EndPoint
    .AddServerActive(new DnsEndPoint(bound.Address.ToString(), bound.Port))
    .AddPoll(new ZabbixItemKey<long>("app.busy.hosts"), TimeSpan.FromMinutes(1), () => 2)
    .Configure(options => options.Send.BatchSize = 1)
    .UseTimeProvider(time)
    .UseLogging(services.GetRequiredService<ILoggerFactory>())
    .UseMeterFactory(meters)
    .Build();
await agent.StartAsync();

await values.WaitForMeasurementsAsync(1); // the first poll, delivered
time.Advance(TimeSpan.FromMinutes(1));    // the next poll, without waiting a minute
await values.WaitForMeasurementsAsync(2);
var logged = services.GetFakeLogCollector().GetSnapshot();
```

- `FakeTimeProvider` moves only when the test calls `Advance` or `SetUtcNow`. The agent's polls, its send loop's flush, an active
  agent's heartbeats and configuration refreshes, and the retries' delays all wait on it.
- A poll collects when the agent starts, then on each interval of its clock. Wait for a value to be delivered before you move the
  clock past a timeout of the exchange in flight, or the exchange times out.
- `MetricCollector<T>` listens to one instrument of the meters a factory made, so tests side by side don't count each other's
  values. The meters and instruments are listed in [Telemetry](15-telemetry.md).
- `AddFakeLogging()` keeps every record. A record's `Level`, `Id` and `Message` are what the SDK logged; the event ids never move.

## Limits

- `ZabbixClient` has no exchange constructor: its seam below the API is the HTTP handler, which `UseFakeApi` fills.
- The testing packages have no fake of the wire client's exchange: the exchange above is yours to write.
- The fakes record and assert nothing, so they work with any test framework. A test reads `Calls` and `Received`.

## Try it

**Exercise 16.1: Test without a server.** Write a test of code that reads a host, and make it pass with no Zabbix server. Then make
the fake answer with an error, and test that your code handles it.

<details>
<summary>Hint</summary>

See [Answer the API client from a fake API](#answer-the-api-client-from-a-fake-api) and
[Throw what the client throws](#throw-what-the-client-throws).

</details>

<details>
<summary>Solution</summary>

The code under test, and two xunit tests of it, in a project that references `Community.Zabbix.Testing`:

```csharp
using Community.Zabbix;
using Community.Zabbix.Testing;
using Xunit;

public static class HostReport
{
    public static async Task<string> DescribeAsync(ZabbixClient zabbix, string name)
    {
        try
        {
            ZabbixHost host = await zabbix.Hosts.GetByNameAsync(name);
            return $"{host.HostName} ({host.VisibleName})";
        }
        catch (ZabbixApiException e) when (e.Kind == ZabbixApiErrorKind.PermissionOrNotFound)
        {
            return $"{name}: no access";
        }
    }
}

public class HostReportTests
{
    [Fact]
    public async Task Describes_a_host()
    {
        FakeZabbixApi api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.HostGet, new[]
            {
                new ZabbixHost
                {
                    HostId = 10084,
                    HostName = "web-01",
                    VisibleName = "Web 1"
                }
            });
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        Assert.Equal("web-01 (Web 1)", await HostReport.DescribeAsync(zabbix, "web-01"));
        Assert.Single(api.Calls);
    }

    [Fact]
    public async Task Says_when_the_server_refuses()
    {
        FakeZabbixApi api = new FakeZabbixApi().ReplyError(
            ZabbixApiMethod.HostGet,
            ZabbixApiErrorKind.PermissionOrNotFound);
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        Assert.Equal("web-01: no access", await HostReport.DescribeAsync(zabbix, "web-01"));
    }
}
```

`dotnet test` runs both:

```text
Passed!  - Failed:     0, Passed:     2, Skipped:     0, Total:     2
```

The client sends each call to the fake as it would to a server: it builds the request, reads the reply, and throws the
`ZabbixApiException` of an error, so the code under test runs as it does in production, with no network.

</details>

**Exercise 16.2: Test an hour in a moment.** An agent sends the number of waiting orders once an hour. Test that it sends at the start
and again an hour later, with no Zabbix server and without waiting.

<details>
<summary>Hint</summary>

See [Run an agent against a fake server](#run-an-agent-against-a-fake-server) and
[Control time and read telemetry](#control-time-and-read-telemetry).

</details>

<details>
<summary>Solution</summary>

The test project references `Community.Zabbix.Testing.Server`, `Microsoft.Extensions.TimeProvider.Testing` and
`Microsoft.Extensions.Diagnostics.Testing`:

```csharp
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Time.Testing;
using Community.Zabbix;
using Community.Zabbix.Testing;
using Xunit;

public static class OrderReport
{
    public static ZabbixPushAgentBuilder Agent(EndPoint server, Func<long> waiting)
        => ZabbixPushAgent.CreateBuilder("orders-01")
            .AddServerActive(server)
            .AddPoll(new ZabbixItemKey<long>("app.orders.waiting"), TimeSpan.FromHours(1), waiting);
}

public class OrderReportTests
{
    [Fact]
    public async Task Sends_the_waiting_orders_every_hour()
    {
        await using var server = new FakeZabbixServer();
        await server.StartAsync();
        await using ServiceProvider services = new ServiceCollection().AddMetrics()
            .BuildServiceProvider();
        IMeterFactory meters = services.GetRequiredService<IMeterFactory>();
        using var delivered = new MetricCollector<long>(
            meters,
            ZabbixTelemetryNames.Agent,
            ZabbixTelemetryNames.Instruments.AgentValues);
        var time = new FakeTimeProvider();
        long waiting = 3;

        await using ZabbixPushAgent agent = OrderReport.Agent(server.EndPoint, () => waiting)
            // a value goes as soon as it's collected
            .Configure(options => options.Send.BatchSize = 1)
            .UseTimeProvider(time)
            .UseMeterFactory(meters)
            .Build();
        await agent.StartAsync();
        await delivered.WaitForMeasurementsAsync(1);

        waiting = 5;
        time.Advance(TimeSpan.FromHours(1));
        await delivered.WaitForMeasurementsAsync(2);

        Assert.Equal(["3", "5"], server.Received.Select(value => value.Value));
    }
}
```

The test moves the agent's clock, so the hour passes at once. Each wait is for the agent's own count of delivered values and not for
a fixed delay, so the test is as fast as the machine, and the clock never moves while an exchange is in flight.

</details>

## Check yourself

- Your tests run without a network.
- You can test how your code handles each failure the client can throw.

**Scenario check 1:** You want to test that your code still gets its hosts when the frontend answers 503 once and then recovers. Do
you override `ListAsync` in a fake `ZabbixHostClient`, or answer the HTTP calls?

<details>
<summary>Answer</summary>

Answer the HTTP calls, with [a handler of your own](#answer-the-api-clients-http-calls) that gives the status first and the hosts
after it. The retry is in the client beneath `ListAsync`, so an override replaces the very code you want to run. `ReplyStatus` of
`FakeZabbixApi` runs the real client too, but gives every call the status, so use it to test what your code does when the retries
run out. A write is sent once either way.

</details>

**Scenario check 2:** A test starts a push agent on a `FakeTimeProvider` and at once advances the clock by a minute, to get the
second value. Sometimes the first value is lost to a timeout. Why?

<details>
<summary>Answer</summary>

The exchange's timeout runs on the same clock. If the first value is still on its way when the clock jumps, a minute has passed for
that exchange too, and it times out. Wait until the agent has counted the value delivered, and then advance.

</details>

**Scenario check 3:** A test calls `Refuse("web-01")` on a `FakeZabbixServer` and waits for the active agent of that host to send
its data again. It waits forever. Is the fake wrong?

<details>
<summary>Answer</summary>

No. A Zabbix server answers the data of an agent whose host it doesn't know with `success` and takes nothing, so the agent is done
with it, and the fake does the same. To test a retry, make the exchange fail: answer `failed` from
[a listener of your own](#answer-as-you-choose-on-a-loopback-listener).

</details>

## Next

You've finished the .NET path. From here:

- [The .NET API reference](https://schroeder247.github.io/community-zabbix/api/): every public type and member.
- [The PowerShell path](../powershell/README.md): the same server from a shell, for scripts and administration.
- [Architecture](../design/architecture.md) and the [decision records](../adr/README.md): how the SDK is built, and why.

Related:

- [The API client](02-api-client.md): the client's verbs, its errors and its retries.
- [The wire client](05-wire-client.md#the-link-beneath-the-client): the exchange and the link beneath the client.
- [Telemetry](15-telemetry.md): the meters, instruments and log events a test reads.
- The [ClientTests sample](../../samples/README.md): these seams as an xunit test project.
- [`Community.Zabbix.Testing`](../../src/Zabbix.Testing/README.md) and
  [`Community.Zabbix.Testing.Server`](../../src/Zabbix.Testing.Server/README.md): the packages' pages.
