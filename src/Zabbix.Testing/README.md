# Community.Zabbix.Testing

A fake Zabbix API for testing code that uses the Community Zabbix SDK, with no Zabbix server. `FakeZabbixApi` answers the
API client by method, with the results and errors you give it, and records every call. It works with any test framework:
it records, and your test asserts. It takes the API client and nothing else, so your tests restore what your application
does and run on .NET alone. The fake server, for code that runs an agent or sends values, is in
[Community.Zabbix.Testing.Server](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Testing.Server/README.md).

```shell
dotnet add package Community.Zabbix.Testing
```

```csharp
using Community.Zabbix;
using Community.Zabbix.Testing;

var api = new FakeZabbixApi().Reply(
    ZabbixApiMethod.HostGet,
    new[] { new ZabbixHost { HostName = "web-01" } });
await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts
    .Where(h => h.HostName == "web-01")
    .ToListAsync();
// api.Calls holds the host.get call and the parameters the client wrote
```

`UseFakeApi` puts the fake where the client's connection would be, so the client's serialization, version gate, retries
and telemetry run as they do against a server, and nothing goes to a network. A result is written with the contract the
client reads the API with (`ZabbixJson.Options`), so a record arrives as the server would send it. `apiinfo.version`
answers the newest version the SDK describes, or the one you give `new FakeZabbixApi(version)`. A batch (`ZabbixBatch`) is
answered as that version answers one: 7.0 and 7.4 in the order of the calls, 8.0 the calls it has no answer for first.

`api.ReplyError(method, kind)` answers with the error the server writes for a `ZabbixApiErrorKind`,
`api.ReplyStatus(method, status)` with an HTTP status, and `call.ParametersAs<T>()` reads a recorded call's parameters as the
request record. [The testing chapter](https://github.com/schroeder247/community-zabbix/blob/main/docs/sdk/16-testing.md) shows
the fake beside a subclass of the client, a clock you move and the SDK's meters.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: [Test your code](https://schroeder247.github.io/community-zabbix/docs/sdk/16-testing.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
