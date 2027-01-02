# Community.Zabbix.Proxy

The receiving edges of the Community Zabbix SDK on Kestrel's connection layer: the listener, the trapper (values in), the passive
agent (keys answered), the active and passive proxy (`proxy data`/`proxy config`), and the connector endpoint for a
web application. No web host is started by the listeners.

```shell
dotnet add package Community.Zabbix.Proxy
```

```csharp
using System.Net;
using Community.Zabbix;

// A trapper that relays what it takes to zbx-server-01:
await using ZabbixPushAgent relay = ZabbixPushAgent.CreateBuilder("relay")
    .AddServerActive("zbx-server-01")
    .WithTrapper(t => t.ListenAnyIP(10051).AllowPeer(IPNetwork.Parse("10.0.0.0/8")))
    .Build();
await relay.StartAsync();

// A passive agent that answers the server's polls:
await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder("web-01")
    .AllowPeer(IPNetwork.Parse("10.0.0.0/24"))
    .AddItem("app.version", _ => "2.4.1")
    .Build();
await agent.StartAsync();

// An active proxy that reports to an HA cluster:
await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    .WithServer("zbx-server-01")
    .WithServer("zbx-server-02")
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .Build();
await proxy.StartAsync();
```

`ZabbixPassiveProxy.CreateBuilder("dmz-proxy").WithVersion("7.4")` builds the passive proxy, and `ZabbixListener.CreateBuilder()` a
listener of your own. In an application with a host, `AddZabbixPassiveAgent`, `AddZabbixActiveProxy`, `AddZabbixPassiveProxy` and
`AddZabbixListener` register the same classes and return a builder with the verbs `CreateBuilder` has, and
`services.AddHealthChecks().AddZabbixActiveProxy("proxy-01")` and its siblings add their health checks.

Prerequisites: the ASP.NET Core runtime, which holds the Kestrel layer the listeners use (in a container, the `aspnet` image rather than `runtime`); no other package.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: [Proxies](https://schroeder247.github.io/community-zabbix/docs/sdk/11-proxies.html) · [Listeners](https://schroeder247.github.io/community-zabbix/docs/sdk/12-listeners.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
