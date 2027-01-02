# Community.Zabbix.Wire

The Zabbix framed-TCP wire: the frame and the exchange (with the HA node walk and proxy-group redirects), TLS with
certificates and PSK, the Polly resilience pipelines that retry around each attempt and never send a committed write
twice, and `ZabbixWireClient` over it, which sends values (what `zabbix_sender` does), reads an item from an
agent (what `zabbix_get` does) and asks a server (its trapper requests: queue, status, item test, alert test, expression
evaluation, statistics), reading each reply into a record such as `ZabbixServerStatus`. It does not need the JSON-RPC
API package.

```shell
dotnet add package Community.Zabbix.Wire
```

```csharp
using Community.Zabbix;

// or "zabbix.example", on 10051
await using var wire = new ZabbixWireClient("zabbix.example:10051");
ZabbixSenderResponse response = await wire.SendAsync(
    "web-01",
    new ZabbixItemKey<long>("app.queue.depth"),
    17);
Console.WriteLine($"processed {response.Processed}, failed {response.Failed}");
```

`ZabbixWireClient.CreateBuilder().WithServer("zbx-1").WithServer("zbx-2")` sets more than the server, such as an HA cluster's nodes, a token,
TLS and the retries (`ConfigureResilience`), and `AddZabbixWireClient("prod")` registers a named client in a host with the same verbs. The container owns the client it
hands out, so disposing it leaves it running for the rest of the application.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: [The wire client](https://schroeder247.github.io/community-zabbix/docs/sdk/05-wire-client.html) · [TLS and PSK](https://schroeder247.github.io/community-zabbix/docs/sdk/14-tls-and-psk.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
