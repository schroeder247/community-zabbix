# Community.Zabbix.Agent

Zabbix agents in a .NET application, built with their builders or registered as hosted services on the generic host, with the same
verbs: `ZabbixPushAgent` with its poll source and its send loop (retry and backoff on a Polly pipeline, HA failover at connect),
`ZabbixActiveAgent` (Zabbix's `active checks`, each item on its own update interval, a `ZabbixInterval`, and a refresh that backs off
as Zabbix's agent does), items answered by delegates and providers, an application's `System.Diagnostics.Metrics` meters sent by
the push agent and answered by the active agent (`AddMeter`, with histograms and `dotnet.meter.discovery`), the agent health
check; and the store every agent and proxy buffers in: `ZabbixStore<T>` (a
`ChannelWriter<T>` and an `IAsyncEnumerable<T>` with an acknowledged face), `ZabbixMemoryStore<T>`, `ZabbixFileStore` (files on disk),
`ZabbixHybridStore<T>` (memory that spills to disk) and `ZabbixPersistentStore<T>`, the base of a durable store (`Community.Zabbix.Agent.Storage.EntityFrameworkCore` is one on EF Core).

```shell
dotnet add package Community.Zabbix.Agent
```

```csharp
using Community.Zabbix;

ZabbixItemKey<long> memory = new("app.memory");

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddPoll(memory, TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false))
    .Build();
await agent.StartAsync();
```

In an application with a host, `builder.Services.AddZabbixPushAgent("web-01")` registers the same class as a hosted service and
returns a builder with the same verbs, and `builder.Services.AddHealthChecks().AddZabbixPushAgent("web-01")` adds its health check.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: compatible, and checked by a native AOT publish that roots the whole library.

Documentation: https://github.com/schroeder247/community-zabbix (README, docs/sdk/01-quickstart.md).

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
