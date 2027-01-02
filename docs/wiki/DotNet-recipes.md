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

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);
await using var wire = new ZabbixWireClient("zabbix.example"); // port 10051
```

**On this page:** [Hosts](#hosts) · [Problems](#problems) · [Values](#values) · [Audits and reporting](#audits-and-reporting) · [Configuration files](#configuration-files) · [Maintenance](#maintenance) · [Agents](#agents) · [Applications with a host](#applications-with-a-host) · [Tests](#tests)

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
await zabbix.Items.CreateAsync(
    host,
    new ZabbixItemKey<ulong>("app.requests"),
    ZabbixItemType.Trapper,
    // who may send to it: on 8.0, only localhost otherwise
    item => item.TrapperHosts = [IPNetwork.Parse("10.0.0.0/8")]);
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
await zabbix.Hosts
    .Where(h => h.VisibleName.StartsWith("tmp-"))
    .WithBatchSize(50)
    .UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
```

### Keep hosts in step with an inventory file

```csharp
using System.Net;
using Community.Zabbix.Requests;

// inventory.csv: Name,IP,Location
Dictionary<string, string[]> wanted = File.ReadLines("inventory.csv")
    .Skip(1)
    .Select(line => line.Split(','))
    .ToDictionary(row => row[0], StringComparer.Ordinal);
if (wanted.Count == 0)
    throw new InvalidDataException("inventory.csv lists no hosts, so nothing was changed.");

ZabbixHostGroupId group = (await zabbix.HostGroups.GetByNameAsync("Web servers")).GroupId!.Value;
IReadOnlyList<ZabbixHost> managed = await zabbix.Hosts
    .Where(h => h.Tags["source"] == "inventory")
    .ToListAsync();
HashSet<string> known = [.. managed.Select(h => h.HostName!)];

List<ZabbixHostCreateRequest> missing =
[
    .. wanted.Values
        .Where(row => !known.Contains(row[0]))
        .Select(row => new ZabbixHostCreateRequest(row[0], [group])
        {
            Interfaces = [ZabbixInterface.Agent(IPAddress.Parse(row[1]))],
            Tags = [("source", "inventory")],
            InventoryMode = ZabbixHostInventoryMode.Manual,
            Inventory = new() { Location = row[2] },
        }),
];
List<ZabbixHostUpdateRequest> changes =
[
    .. managed.Select(h => wanted.TryGetValue(h.HostName!, out string[]? row)
        ? new ZabbixHostUpdateRequest(h.HostId!.Value)
        {
            Status = ZabbixHostStatus.Enabled,
            InventoryMode = ZabbixHostInventoryMode.Manual,
            Inventory = new() { Location = row[2] },
        }
        // gone from the file
        : new ZabbixHostUpdateRequest(h.HostId!.Value) { Status = ZabbixHostStatus.Disabled }),
];

if (missing.Count > 0)
    await zabbix.Hosts.CreateAsync(missing);
if (changes.Count > 0)
    await zabbix.Hosts.UpdateAsync(changes);
Console.WriteLine($"created {missing.Count}, updated or disabled {changes.Count}");
```

A host that leaves the file is disabled, not deleted, so its history stays and its return only enables it. The `source` tag marks
the hosts the file owns: hosts without it are never changed. A host in the file that exists without the tag makes the create fail
before anything changes. An interface's address is set only when the host is created.

### Read more objects than fit in memory

```csharp
await foreach (ZabbixItem item in zabbix.Items.Where(i => i.Monitored))
    Console.WriteLine($"{item.Name}: {item.LastValue}");
```

`await foreach` reads the query 5,000 objects at a time, and holds one page in memory.

### Store a password in a secret or a vault macro

```csharp
ZabbixHostId host = (await zabbix.Hosts.GetByNameAsync("web-01")).HostId!.Value;

await zabbix.UserMacros.CreateAsync(
    host,
    "{$DB.PASSWORD}",
    Environment.GetEnvironmentVariable("DB_PASSWORD")!,
    macro => macro.Type = ZabbixMacroType.Secret);

await zabbix.UserMacros.CreateAsync(
    host,
    "{$SHOP.PASSWORD}",
    "secret/zabbix:password", // where it is, not what it is
    macro => macro.Type = ZabbixMacroType.Vault);
```

Zabbix stores a secret macro's value and never returns it. A vault macro holds only the path and the key, here in HashiCorp
Vault's form, and the Zabbix server reads the value from the vault that its own configuration names. Use either in an item as
`{$DB.PASSWORD}`.

More: [The API client](../sdk/02-api-client.md), [Query with LINQ](../sdk/03-linq-queries.md), [The API at scale](../sdk/04-api-at-scale.md)

## Problems

### Acknowledge open problems by tag

```csharp
await zabbix.Problems
    .Where(p => p.Tags["team"] == "web" && !p.Acknowledged)
    .AcknowledgeAsync(
        ZabbixEventActions.Acknowledge | ZabbixEventActions.Message,
        r => r.Message = "on it");
```

### Tell one API error from another

```csharp
try
{
    await zabbix.HostGroups.CreateAsync("Web servers");
}
catch (ZabbixApiException e) when (e.Kind == ZabbixApiErrorKind.Validation)
{
    Console.WriteLine(e.Message); // the method, then what the server said
}
```

## Values

### Send a value

```csharp
ZabbixItemKey<long> requests = new("app.requests");
ZabbixSenderResponse sent = await wire.SendAsync("web-01", requests, 42);
if (sent.HasFailures)
    Console.WriteLine($"{sent.Failed} of {sent.Total} refused");
```

### Read the latest value, and an hour of history

```csharp
double load = await zabbix.Hosts.ByName("web-01").GetLastAsync(ZabbixItemKeys.Cpu.Load());

ZabbixHostItemResource item = zabbix.Hosts.ByName("web-01")
    .Items.ByKey("system.cpu.load[all,avg1]");
await foreach (ZabbixValue value in item.EnumerateHistoryAsync(DateTimeOffset.UtcNow.AddHours(-1)))
    Console.WriteLine(value);
```

### Watch a host group

```csharp
await using ZabbixWatcher watcher = zabbix.HostGroups.ByName("Linux servers")
    .Watch(new ZabbixWatchPlan(TimeSpan.FromSeconds(30)));
await foreach (ZabbixValue changed in watcher)
    Console.WriteLine(changed);
```

### Read an item from an agent

```csharp
ZabbixAgentAnswer answer = await wire.GetAgentItemAsync("web-01", "agent.ping");
Console.WriteLine(answer.IsSupported ? answer.Value : $"not supported: {answer.Error}");
```

### Read hourly trends

```csharp
ZabbixHostItemResource item = zabbix.Hosts.ByName("web-01")
    .Items.ByKey("system.cpu.load[all,avg1]");
await foreach (ZabbixTrend trend in item.EnumerateTrendsAsync(TimeSpan.FromDays(7)))
    Console.WriteLine($"{trend.Hour:u} avg={trend.Average:F2} max={trend.Maximum:F2}");
```

More: [The wire client](../sdk/05-wire-client.md), [Read and watch values](../sdk/06-read-and-watch-values.md)

## Audits and reporting

### Audit unsupported items

```csharp
await foreach (ZabbixItem item in zabbix.Items
    .Where(i => i.State == ZabbixItemState.NotSupported)
    .Include(i => i.Hosts))
{
    Console.WriteLine($"{item.Hosts?[0].HostName} {item.Key}: {item.Error}");
}
```

Streaming the query with `await foreach` keeps memory constant even when thousands of items fail at once.

### List disabled hosts

```csharp
foreach (ZabbixHost host in await zabbix.Hosts
    .Where(h => h.Status == ZabbixHostStatus.Disabled)
    .OrderBy(h => h.HostName)
    .ToListAsync())
{
    Console.WriteLine($"{host.HostName}: {host.Description}");
}
```

A disabled host collects nothing and raises no problem, so a forgotten one is a gap nobody sees.

### Find the noisiest triggers of the week

```csharp
DateTimeOffset since = DateTimeOffset.UtcNow.AddDays(-7);
IReadOnlyDictionary<ulong, long> problems = await zabbix.Events
    .Where(e => e.Clock >= since && e.Value == ZabbixTriggerValue.Problem)
    .CountByObjectAsync(); // trigger id, number of problems

List<KeyValuePair<ulong, long>> noisiest =
[
    .. problems.OrderByDescending(count => count.Value).Take(10)
];
IReadOnlyDictionary<ZabbixTriggerId, ZabbixTrigger> triggers = await zabbix.Triggers
    .Where(t => t.TriggerId.In(noisiest.Select(count => new ZabbixTriggerId(count.Key))))
    .Include(t => t.Hosts)
    .ToDictionaryAsync(t => t.TriggerId!.Value);

foreach ((ulong id, long count) in noisiest)
    // a deleted trigger leaves its events behind
    if (triggers.TryGetValue(id, out ZabbixTrigger? trigger))
        Console.WriteLine($"{count,6} {trigger.Hosts?.FirstOrDefault()?.HostName}: {trigger.Name}");
```

The server does the counting, so no event is read. For the whole database's history, see
[Explore the Zabbix database](../guides/explore-the-database.md).

### Report SLA compliance

```csharp
using Community.Zabbix.Requests;

IReadOnlyList<ZabbixSla> slas = await zabbix.Slas
    .Where(s => s.Name == "Business hours SLA")
    .ToListAsync();
if (slas is [{ SlaId: { } slaId }, ..])
{
    ZabbixSliReport report = await zabbix.Slas.GetSliAsync(
        new ZabbixSlaGetSliRequest(slaId) { Periods = 4 });
    foreach (var (period, service, sli) in report.Cells())
    {
        Console.WriteLine($"{period.PeriodFrom:d} service {service}: "
            + $"SLI {sli.Sli:F2}%, down {sli.Downtime}, error budget {sli.ErrorBudget}");
    }
}
```

`Cells` gives each service's SLI in each period. The server sends them by position, in `Sli`. An SLI of -1 means the period has no data. A negative error budget is overspent.

## Configuration files

### Export and compare a template (GitOps dry run)

```csharp
using Community.Zabbix.Requests;

IReadOnlyList<ZabbixTemplate> templates = await zabbix.Templates
    .Where(t => t.HostName == "Linux by Zabbix agent")
    .ToListAsync();
if (templates is [{ TemplateId: { } templateId }, ..])
{
    string yaml = await zabbix.Configuration.ExportAsync(
        new ZabbixConfigurationExportRequest(
            ZabbixConfigurationFormat.Yaml,
            new() { Templates = [templateId] }));
    ZabbixConfigurationComparison diff = await zabbix.Configuration.ImportCompareAsync(
        new ZabbixConfigurationImportRequest(
            ZabbixConfigurationFormat.Yaml,
            yaml,
            new() { Templates = new() { CreateMissing = true, UpdateExisting = true } }));
    Console.WriteLine(diff.Templates is null ? "No template changes" : "Template drift detected");
}
```

Inspect `diff` before calling `ImportAsync`, especially before enabling `DeleteMissing` on any rule.

## Maintenance

### Put a host group in maintenance for two hours

```csharp
using Community.Zabbix.Requests;

ZabbixHostGroup group = await zabbix.HostGroups.GetByNameAsync("Web servers");
DateTimeOffset start = DateTimeOffset.UtcNow;
TimeSpan length = TimeSpan.FromHours(2);

await zabbix.Maintenances.CreateAsync(new ZabbixMaintenanceCreateRequest(
    "Patch web tier",
    start,
    start + length,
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
    .AddPoll(
        new ZabbixItemKey<long>("app.memory"),
        TimeSpan.FromSeconds(30),
        () => GC.GetTotalMemory(false))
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
// Zabbix:Clients:{name} in appsettings.json
builder.Services.AddZabbixClients(builder.Configuration);
builder.Services.AddZabbixPushAgent("web-01")
    .AddServerActive("zabbix.example")
    .AddMeter("MyApp"); // your System.Diagnostics.Metrics meter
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
    .Reply(
        ZabbixApiMethod.HostGet,
        new[] { new ZabbixHost { HostId = 10084, HostName = "web-01" } });
await using ZabbixClient fake = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

IReadOnlyList<ZabbixHost> hosts = await fake.Hosts.ListAsync();
```

More: [Test your code](../sdk/16-testing.md)
