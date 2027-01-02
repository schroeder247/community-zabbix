# Community.Zabbix.Agent.Plugins

Plugins for agents built with the Community Zabbix SDK: item providers an agent loads from a folder you name, as Zabbix's
own agent loads modules. Each plugin is listed by name and loaded into a context of its
own, so plugins can depend on different versions of one package; a file in the folder that nothing lists is never
opened. It takes the item contract in `Community.Zabbix.Abstractions` and nothing else, and works with the active and
the passive agent alike. Loading assemblies at run time rules out native AOT, so an application that loads no plugins
leaves this package out.

```shell
dotnet add package Community.Zabbix.Agent.Plugins
```

```csharp
using Community.Zabbix;

// /opt/zabbix-dotnet/plugins/SqlServer/ holds the plugin's dotnet publish output, SqlServer.dll
// among it.
await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddPlugins(
        new ZabbixPluginOptions
        {
            Path = "/opt/zabbix-dotnet/plugins",
            Assemblies = { "SqlServer" }
        })
    .Build();
await agent.StartAsync();
```

`AddPlugins(configuration.GetSection("Zabbix:ActiveAgents:web-01:Plugins"))` on the agent's builder, the one
`CreateBuilder` or `AddZabbixActiveAgent` returns, reads the same list (`Path`, `Assemblies`) and each plugin's settings under
its name. A running agent loads plugins through its items: `agent.Items.Register(items => items.AddPlugins(…))`.

A plugin is a class library that references `Community.Zabbix.Abstractions`, implements `ZabbixItemProvider` and names
its `ZabbixPluginEntry` with `[assembly: ZabbixPlugin(typeof(…))]` (namespace `Community.Zabbix`). A listed plugin that
cannot be loaded stops the agent from starting, and on Linux and macOS a plugin whose files other accounts can write, or
another account than root or the agent's own owns, is refused, as is one under a folder they could replace it from. [The custom items chapter](https://github.com/schroeder247/community-zabbix/blob/main/docs/sdk/08-custom-items.md#load-keys-from-plugins)
shows a plugin end to end.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: not compatible, because it loads plugin assemblies at run time. An application that doesn't load plugins stays compatible.

Documentation: [Custom items and plugins](https://schroeder247.github.io/community-zabbix/docs/sdk/08-custom-items.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
