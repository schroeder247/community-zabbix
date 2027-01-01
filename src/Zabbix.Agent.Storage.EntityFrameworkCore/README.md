# Community.Zabbix.Agent.Storage.EntityFrameworkCore

A durable store for the Community Zabbix SDK on EF Core: one table per store, the record's properties as its columns, and a leased
batch kept until its destination acknowledges it, so a restart loses nothing. It is tested on PostgreSQL and SQLite;
another relational EF Core provider (SQL Server, for example) is expected to work but is not tested. It builds on the store contract in `Community.Zabbix.Agent` and needs nothing of `Community.Zabbix.Proxy`. The
store is in the `Community.Zabbix.Storage.EntityFrameworkCore` namespace, and the builder verb `UseEntityFrameworkStore` in
`Community.Zabbix`, beside the other verbs.

```shell
dotnet add package Community.Zabbix.Agent.Storage.EntityFrameworkCore
```

```csharp
using Microsoft.EntityFrameworkCore;            // UseNpgsql, from the provider's package (Npgsql.EntityFrameworkCore.PostgreSQL)
using Community.Zabbix;                         // UseEntityFrameworkStore, beside the other builder verbs

string buffer = Environment.GetEnvironmentVariable("ZABBIX_BUFFER")!;          // the database's connection string
await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddPoll(new ZabbixItemKey<long>("app.memory"), TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false))
    .UseEntityFrameworkStore(db => db.UseNpgsql(buffer))                        // one table per destination
    .Build();
await agent.StartAsync();
```

In an application with a host, `builder.Services.AddZabbixPushAgent("web-01")` registers the same class, and its builder takes
the same `UseEntityFrameworkStore`. A proxy's builder, from `Community.Zabbix.Proxy`, takes it too, for the proxy's history. A
store of your own construction goes to `UseStore((policy, loggers, time, meters) => …)`.

Prerequisites: the .NET runtime, and the EF Core 10 or later provider package of your database, such as `Npgsql.EntityFrameworkCore.PostgreSQL` or `Microsoft.EntityFrameworkCore.Sqlite`.

Requires .NET 10 or .NET 11: the package carries a build for each (`net10.0`, `net11.0`). Works with Zabbix 7.0, 7.4 and 8.0 ([known limitations](https://github.com/schroeder247/community-zabbix/blob/main/docs/reference/known-limitations.md)).

Trimming and native AOT: not compatible, because EF Core builds its model by reflection.

Documentation: [Stores](https://schroeder247.github.io/community-zabbix/docs/sdk/09-stores.html) · [Storage and durability spec](https://schroeder247.github.io/community-zabbix/docs/specs/storage-and-durability.html) · [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) · [Issues](https://github.com/schroeder247/community-zabbix/issues)

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
