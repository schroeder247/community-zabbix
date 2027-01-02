# Community.Zabbix.Sdk

The Community Zabbix SDK: `ZabbixClient` and `AddZabbixClient`, the JSON-RPC API over the platform's HTTP pipeline with generated
clients for Zabbix 7.0, 7.4 and 8.0, and the host/item tree and its watcher. The framed-TCP wire (`ZabbixWireClient`, TLS and PSK) is the
`Community.Zabbix.Wire` package.

```shell
dotnet add package Community.Zabbix.Sdk
```

```csharp
using Community.Zabbix;

string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!; // never a token in source
await using var zabbix = new ZabbixClient("https://zabbix.example/", token);

var hosts = await zabbix.Hosts
    .Where(h => h.VisibleName.Contains("web"))
    .OrderBy(h => h.VisibleName)
    .ToListAsync();
Console.WriteLine($"{hosts.Count} web hosts");

await foreach (ZabbixValue value in zabbix.Hosts.ByName("web-01").EnumerateLastValuesAsync())
    Console.WriteLine($"{value.Key} = {value.Value}");
```

A LINQ query is one API request, and a condition Zabbix can't express doesn't compile
([Query with LINQ](https://schroeder247.github.io/community-zabbix/docs/sdk/03-linq-queries.html)).

The address is the frontend's; the client calls its `api_jsonrpc.php`. `ZabbixClient.CreateBuilder()` builds a client with
more to set (`WithTimeout`, `ConfigureResilience`, `AddResilience`, `UseLogging`), and in an application with a host,
`AddZabbixClient("prod")` registers the same client with the same verbs, and `IZabbixClientFactory.CreateClient("prod")` returns it.
A client from the container is shared: disposing it leaves it running, and the container disposes it.

A client that logs in with a user name and password (a `NetworkCredential`) ends its session with `user.logout`
when it is disposed with `await using` or `DisposeAsync` (a container disposed asynchronously does this for the
clients it holds); the synchronous `Dispose` sends nothing and leaves the session to expire on the server.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: [The .NET path](https://schroeder247.github.io/community-zabbix/docs/sdk/01-quickstart.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
