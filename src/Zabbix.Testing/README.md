# Community.Zabbix.Testing

Fakes for testing code that uses the Community Zabbix SDK, with no Zabbix server. `FakeZabbixApi` answers the API client
by method, with the results and errors you give it, and records every call. `FakeZabbixServer` listens on a loopback port
and answers an agent's or a sender's values and an active agent's checks as the server's trapper does, and records every
value it takes. Both work with any test framework: they record, and your test asserts.

```shell
dotnet add package Community.Zabbix.Testing
```

```csharp
using Community.Zabbix;
using Community.Zabbix.Testing;

var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, new[] { new ZabbixHost { HostName = "web-01" } });
await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.GetAsync(q => q.Output = [ZabbixHostFields.HostName]);
// api.Calls holds the host.get call and the parameters the client wrote
```

`UseFakeApi` puts the fake where the client's connection would be, so the client's serialization, version gate, retries
and telemetry run as they do against a server, and nothing goes to a network. A result is written with the contract the
client reads the API with (`ZabbixJson.Options`), so a record arrives as the server would send it. `apiinfo.version`
answers the newest version the SDK describes, or the one you give `new FakeZabbixApi(version)`. A batch (`ZabbixBatch`) is
answered as that version answers one: 7.0 and 7.4 in the order of the calls, 8.0 the calls it has no answer for first.

```csharp
using Community.Zabbix.Testing;

await using var server = new FakeZabbixServer();
await server.StartAsync();

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServer(server.EndPoint)
    .AddPoll(new ZabbixItemKey<long>("app.busy.hosts"), TimeSpan.FromMinutes(1), () => 2)
    .Build();
await agent.StartAsync();
// server.Received holds each value the agent delivered
```

An active agent gets the checks `server.AddItem("web-01", key, delay)` gave its host, and `server.Refuse("web-01")` answers
that host as a server answers one it doesn't know: nothing it sends is taken, and its active checks fail. `new FakeZabbixServer(timeProvider)` runs the server on your clock. A
proxy's side of the server isn't answered. `api.ReplyError(method, kind)` answers with the error the server writes for a
`ZabbixApiErrorKind`, `api.ReplyStatus(method, status)` with an HTTP status, and `call.ParametersAs<T>()` reads a recorded
call's parameters as the request record. [The testing guide](https://github.com/schroeder247/community-zabbix/blob/main/docs/guides/testing.md) shows the
fakes beside a subclass of the client, a clock you move and the SDK's meters.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/KNOWN-LIMITATIONS.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: https://github.com/schroeder247/community-zabbix (README, docs/GETTING-STARTED.md).

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
