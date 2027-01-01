# Community.Zabbix.Api

The Zabbix JSON-RPC API's vocabulary as records: every enum, object, parameter set and request of Zabbix 7.0, 7.4 and
8.0, generated at build time from the API description extracted from the Zabbix source. Each member carries the
versions that have it. `Community.Zabbix.Sdk` sends and receives these records; reference this package alone to share the model.
The records' wire form needs the SDK's JSON contract (its converters and options): serialize them through
`Community.Zabbix.Sdk`'s `ZabbixJson.Options`, and send a request record, not a read record.
A record with a page in the web frontend implements `IZabbixFrontendPage`, which the SDK's `ZabbixFrontend.UriFor` takes.

```shell
dotnet add package Community.Zabbix.Api
```

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests;   // the requests and parameters, when a caller names one

var request = new ZabbixHostGetParameters
{
    Output = ZabbixOutput.Extend,
    Limit = 10,
};
Console.WriteLine(ZabbixApiMethods.All.Count);   // the methods the description knows, with their versions
```

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: [The API client](https://schroeder247.github.io/community-zabbix/docs/sdk/02-api-client.html) · [Analyzer diagnostics](https://schroeder247.github.io/community-zabbix/docs/analyzer-diagnostics.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
