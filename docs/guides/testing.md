<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Test code that uses the SDK

Code that calls `ZabbixClient` or `ZabbixWireClient` can be tested without a server. Each client has a public seam for it:

| To test | Use | What runs |
| --- | --- | --- |
| Your code's logic, with the answers you choose | A subclass of `ZabbixClient` and of the object clients and nodes your code calls | Your code only |
| Your code and what the API client sends and reads | An `HttpMessageHandler` that answers the API's calls, given to `ConfigureHttpClientBuilder` | Your code and the API client, retries included |
| Your code and what the wire client sends and reads | The `ZabbixWireClient(exchange)` constructor, with an exchange that answers each request | Your code and the wire client, retries included |

The [ClientTests sample](../../samples/README.md) runs each of these as xunit tests.

## Fake the API client by subclass

`ZabbixClient`, its object clients such as `ZabbixHostClient`, and its nodes such as `ZabbixHostNode` each have a protected
constructor for a fake, and their members are virtual. Override the members your code calls:

```csharp
using Community.Zabbix.Requests;   // the override names the parameters type

ZabbixClient zabbix = new FakeZabbix();
IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.GetAsync(q => q.Output = [ZabbixHostFields.HostName]);
double load = await zabbix.Hosts["web-01"].GetLastAsync(ZabbixItemKeys.Cpu.Load());

sealed class FakeZabbix : ZabbixClient
{
    public override ZabbixHostClient Hosts { get; } = new FakeHosts();
}

sealed class FakeHosts : ZabbixHostClient
{
    public override Task<IReadOnlyList<ZabbixHost>> GetAsync(Action<ZabbixHostGetParameters> configure, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ZabbixHost>>([new ZabbixHost { HostName = "web-01" }]);

    public override ZabbixHostNode this[string name] => new FakeHost();
}

sealed class FakeHost : ZabbixHostNode
{
    public override Task<T> GetLastAsync<T>(ZabbixItemKey<T> key, CancellationToken cancellationToken = default)
        => Task.FromResult((T)(object)0.5);
}
```

- A client built by the protected constructor has nothing behind it. A member you don't override has no server to call, so override
  every member the code under test reaches.
- The records the API returns, such as `ZabbixHost`, have a public constructor and `init` properties, so a fake builds them.
- To test how your code handles an error, throw what the client throws:
  `new ZabbixApiException(-32500, "Application error.", "No permissions to referred object or it does not exist!", "item.get")`.
- A mocking library that creates subclasses overrides the same members.

## Answer the API client's HTTP calls

Give the client a handler that answers its HTTP requests. The client then runs as it does against a server: it builds each request,
reads each reply, and throws what it throws for a server's error.

```csharp
using System.Net;
using System.Text;
using System.Text.Json;

await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
    .WithEndpoint("https://zabbix.example/")
    .WithToken("test-token")
    .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => new HostsApi()))
    .Build();

IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.GetAsync(q => q.Output = [ZabbixHostFields.HostName]);

sealed class HostsApi : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using JsonDocument call = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        string method = call.RootElement.GetProperty("method").GetString()!;
        string id = call.RootElement.GetProperty("id").GetRawText();
        string reply = method == "host.get"
            ? $$"""{"jsonrpc":"2.0","result":[{"hostid":"10084","host":"web-01"}],"id":{{id}}}"""
            : $$"""{"jsonrpc":"2.0","error":{"code":-32601,"message":"Method not found.","data":"{{method}}"},"id":{{id}}}""";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
    }
}
```

- Every call is a POST of one JSON-RPC request. Its `method` is the API method, such as `host.get`, and its `params` are what your
  code asked for, so a test can check them.
- A reply carries the request's `id`, and either a `result` or an `error` object, as the server writes them.
- A primary handler given to `ConfigureHttpClientBuilder` takes the place of the client's connection. Everything above it still runs:
  the credential, the retries, and the timeouts.
- An `error` reply throws `ZabbixApiException` with its `code`. Only `-32603` is retried, so an application error fails at once. A
  5xx, 408 or 429 status is retried for a read, as the [retry rules](api-client.md#what-gets-retried) say. To test that without
  waiting, set `ConfigureResilience(r => r.Retry.Delay = TimeSpan.Zero)`.
- In a host, the same verb works on a registered client:
  `builder.Services.AddZabbixClient("prod").ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => new HostsApi()))`.

## Fake the wire client's exchange

`new ZabbixWireClient(exchange)` sends every request over the exchange you give it. The exchange takes the request's payload and
returns the reply's, both as JSON without the protocol's frame, so nothing listens and nothing connects:

```csharp
using System.Text;

List<string> requests = [];
using var wire = new ZabbixWireClient((payload, cancellationToken) =>
{
    requests.Add(Encoding.UTF8.GetString(payload.Span));
    return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(
        """{"response":"success","info":"processed: 1; failed: 0; total: 1; seconds spent: 0.000055"}"""));
});

ZabbixSenderResponse sent = await wire.SendAsync("web-01", new ZabbixItemKey<long>("app.requests"), 42);
// requests[0] is {"request":"sender data","data":[{"host":"web-01","key":"app.requests","value":"42",...}],...}
```

- The reply is what the server would answer. A send's `info` gives the counts `ZabbixSenderResponse` reads: answer `failed: 1` to
  test a refused value.
- An exception the exchange throws fails the call, after the retries the client would make over a network.
- To give the client options, logging, a clock or meters as well, use
  `new ZabbixWireClient(exchange, options, loggers, time, meters)`. With `Microsoft.Extensions.TimeProvider.Testing`'s
  `FakeTimeProvider` as the clock, a test moves time instead of waiting for it.
- `ZabbixSenderResponse` has a public constructor, for a fake of your own type that returns one.

## Limits

- `ZabbixClient` has no exchange constructor: its seam below the API is the HTTP handler.
- The SDK ships no fake server or scripted API. The handler and the exchange above are yours to write.

## See also

- [The API client](api-client.md): the client's verbs, its errors and its retries.
- [The wire client](wire-client.md#the-link-beneath-the-client): the exchange and the link beneath the client.
- The [ClientTests sample](../../samples/README.md): these seams as an xunit test project.
