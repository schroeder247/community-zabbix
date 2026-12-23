<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# .NET recipes

The recipes share these two clients. Create each once, and reuse it.

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);
await using var wire = new ZabbixWireClient("zabbix.example");          // port 10051
```

**On this page:** [Hosts](#hosts) · [Problems](#problems) · [Values](#values) · [Maintenance](#maintenance) · [Agents](#agents) · [Applications with a host](#applications-with-a-host) · [Tests](#tests)

## Hosts

### Create a host with an interface, a tag and an item

```csharp
using System.Net;

ZabbixHostGroupId group = await zabbix.HostGroups.CreateAsync("Web servers");
ZabbixHostId host = await zabbix.Hosts.CreateAsync("web-01", [group], h =>
{
    h.Interfaces = [ZabbixInterface.Agent(IPAddress.Parse("10.0.0.11"))];
    h.Tags = [("env", "prod")];
});
await zabbix.Items.CreateAsync(host, new ZabbixItemKey<ulong>("app.requests"), ZabbixItemType.Trapper,
    item => item.TrapperHosts = [IPNetwork.Parse("10.0.0.0/8")]);          // who may send to it: on 8.0, only localhost otherwise
```

### Find hosts with a query

```csharp
var names = await zabbix.Hosts
    .Where(h => h.Status == ZabbixHostStatus.Enabled && h.VisibleName.StartsWith("web"))
    .OrderBy(h => h.HostName)
    .Select(h => new { h.HostId, h.HostName })
    .ToListAsync();
```

The query is one API request. A condition Zabbix can't express doesn't compile.

### Disable every host that matches, in batches

```csharp
await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-"))
    .WithBatchSize(50)
    .UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
```

### Read more objects than fit in memory

```csharp
await foreach (ZabbixItem item in zabbix.Items.EnumerateAsync(q => q.Monitored = true))
    Console.WriteLine($"{item.Name}: {item.LastValue}");
```

More: [The API client](../sdk/02-api-client.md), [Query with LINQ](../sdk/03-linq-queries.md), [The API at scale](../sdk/04-api-at-scale.md)

## Problems

### Acknowledge open problems by tag

```csharp
await zabbix.Problems
    .Where(p => p.Tags["team"] == "web" && !p.Acknowledged)
    .AcknowledgeAsync(ZabbixEventActions.Acknowledge | ZabbixEventActions.Message, r => r.Message = "on it");
```

### Tell one API error from another

```csharp
try
{
    await zabbix.HostGroups.CreateAsync("Web servers");
}
catch (ZabbixApiException e) when (e.Kind == ZabbixApiErrorKind.Validation)
{
    Console.WriteLine(e.Message);   // the method, then what the server said
}
```

## Values

### Send a value

```csharp
ZabbixItemKey<long> requests = new("app.requests");
ZabbixSenderResponse sent = await wire.SendAsync("web-01", requests, 42);
if (sent.HasFailures) Console.WriteLine($"{sent.Failed} of {sent.Total} refused");
```

### Read the latest value, and an hour of history

```csharp
double load = await zabbix.Hosts["web-01"].GetLastAsync(ZabbixItemKeys.Cpu.Load());

ZabbixItemNode item = zabbix.Hosts["web-01"].Items["system.cpu.load[all,avg1]"];
await foreach (ZabbixValue value in item.GetHistoryAsync(DateTimeOffset.UtcNow.AddHours(-1)))
    Console.WriteLine(value);
```

### Watch a host group

```csharp
await using ZabbixWatcher watcher = zabbix.HostGroups["Linux servers"].Watch(new ZabbixWatchPlan(TimeSpan.FromSeconds(30)));
await foreach (ZabbixValue changed in watcher)
    Console.WriteLine(changed);
```

### Read an item from an agent

```csharp
ZabbixAgentAnswer answer = await wire.GetAgentItemAsync("web-01", "agent.ping");
Console.WriteLine(answer.IsSupported ? answer.Value : $"not supported: {answer.Error}");
```

More: [The wire client](../sdk/05-wire-client.md), [Read and watch values](../sdk/06-read-and-watch-values.md)

## Maintenance

### Put a host group in maintenance for two hours

```csharp
using Community.Zabbix.Requests;

ZabbixHostGroup group = await zabbix.HostGroups["Web servers"].GetAsync();
DateTimeOffset start = DateTimeOffset.UtcNow;
TimeSpan length = TimeSpan.FromHours(2);

await zabbix.Maintenances.CreateAsync(new ZabbixMaintenanceCreateRequest("Patch web tier", start, start + length,
    [ZabbixMaintenancePeriod.OneTime(start, length)])
{
    Groups = [new(group)],
});
```

`ZabbixMaintenancePeriod.Daily`, `Weekly` and `Monthly` make periods that recur, such as
`ZabbixMaintenancePeriod.Weekly(new TimeOnly(22, 0), TimeSpan.FromHours(4), ZabbixWeekdays.Saturday)`. Give the maintenance an
end far enough away to recur in.

## Agents

### Send a measurement every 30 seconds

```csharp
using Community.Zabbix;

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zabbix.example")
    .AddPoll(new ZabbixItemKey<long>("app.memory"), TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false))
    .Build();
await agent.StartAsync();
Console.ReadLine();
```

### Answer an item key when the server asks for it

```csharp
using Community.Zabbix;

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zabbix.example")
    .AddItem(new ZabbixItemKey<string>("app.version"), () => "2.4.1")
    .Build();
await agent.StartAsync();
Console.ReadLine();
```

More: [Agents](../sdk/07-agents.md), [Custom items](../sdk/08-custom-items.md)

## Applications with a host

### Register a client and an agent

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddZabbixClients(builder.Configuration);               // Zabbix:Clients:{name} in appsettings.json
builder.Services.AddZabbixPushAgent("web-01")
    .AddServerActive("zabbix.example")
    .AddMeter("MyApp");                                                 // your System.Diagnostics.Metrics meter
builder.Services.AddHealthChecks().AddZabbixPushAgent("web-01");
await builder.Build().RunAsync();
```

More: [Configuration](../sdk/13-configuration.md)

## Tests

### Test code that calls the API, without a server

```csharp
using Community.Zabbix;
using Community.Zabbix.Testing;

var api = new FakeZabbixApi()
    .Reply(ZabbixApiMethod.HostGet, new[] { new ZabbixHost { HostId = 10084, HostName = "web-01" } });
await using ZabbixClient fake = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

IReadOnlyList<ZabbixHost> hosts = await fake.Hosts.GetAsync();
```

More: [Test your code](../sdk/16-testing.md)
