# Community.Zabbix.Abstractions

The contracts every package of the Community Zabbix SDK shares: the value record `ZabbixValue` and its clock, the item key, the
options, the credential, the API transport (`IZabbixTransport`), the API error kinds, the data classifications, the
telemetry names, and the item contract an agent answers keys through (`ZabbixItemProvider`, `ZabbixAgentAnswer`, the
plugin entry, and `ZabbixDiscovery`, the rows a discovery item answers). Reference it to implement a transport, to write item providers or a plugin, or to code against the SDK
without its implementation. The item contract is in the root namespace, `Community.Zabbix`
([the custom items chapter](https://github.com/schroeder247/community-zabbix/blob/main/docs/sdk/08-custom-items.md)); the store contract
is in `Community.Zabbix.Agent`, the wire's endpoints and TLS options in `Community.Zabbix.Wire`.

```shell
dotnet add package Community.Zabbix.Abstractions
```

```csharp
using Community.Zabbix;

var value = new ZabbixValue("web-01", "system.cpu.load[all,avg1]", "0.42", DateTimeOffset.UtcNow);
Console.WriteLine(
    $"{value.HostName} {value.Key.Name}({value.Key.Parameters[0]}) = {value.Value} at {value.Clock}");
```

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: [Overview](https://schroeder247.github.io/community-zabbix/docs/start/overview.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
