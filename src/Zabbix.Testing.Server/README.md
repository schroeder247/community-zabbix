# Community.Zabbix.Testing.Server

A fake Zabbix server for testing code that uses the Community Zabbix SDK, with no Zabbix server. `FakeZabbixServer` listens
on a loopback port, answers an agent's or a sender's values and an active agent's checks as the server's trapper does, and
records every value it takes. It works with any test framework: it records, and your test asserts. It's made of the SDK's
listener (Community.Zabbix.Proxy), so a test that uses it runs on the ASP.NET Core shared framework. The fake API, for code
that calls the API, is in
[Community.Zabbix.Testing](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Testing/README.md).

```shell
dotnet add package Community.Zabbix.Testing.Server
```

```csharp
using Community.Zabbix;
using Community.Zabbix.Testing;

await using var server = new FakeZabbixServer();
await server.StartAsync();

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive(server.EndPoint)
    .AddPoll(new ZabbixItemKey<long>("app.busy.hosts"), TimeSpan.FromMinutes(1), () => 2)
    .Build();
await agent.StartAsync();
// server.Received holds each value the agent delivered
```

The server listens on a port the system picks, so tests run side by side, and lets in loopback peers only. An active agent
gets the checks `server.AddItem("web-01", key, delay)` gave its host, and `server.Refuse("web-01")` refuses that host as a
server refuses one it doesn't know. `new FakeZabbixServer(timeProvider)` runs the server on your clock. A proxy's side of the
server isn't answered. [The testing chapter](https://github.com/schroeder247/community-zabbix/blob/main/docs/sdk/16-testing.md)
shows the fake beside a loopback listener of your own, a clock you move and the SDK's meters.

Prerequisites: the ASP.NET Core runtime, which the .NET SDK includes, and a test project on the test framework of your choice; no other package.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: [Test your code](https://schroeder247.github.io/community-zabbix/docs/sdk/16-testing.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
