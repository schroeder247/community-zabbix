<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 1. Your first program

**The .NET path** · Chapter 1 of 16 · Beginner · Before this: [Run a lab server](../start/lab.md)

## Why it's included

The SDK has many parts, and this chapter shows how the main ones fit together before later chapters cover each in depth.
In about fifteen minutes you use both clients, the API client for configuration and the wire client for monitoring data,
and then an agent. Each step names the chapter that covers it fully.

## What you'll build

In this walk-through, you build a program that connects to a Zabbix server, creates a host with a trapper item, sends it a value,
reads the value back, handles an error, and cleans up. Then you watch values, run an agent, and answer item keys. Last, you
register the same pieces in an application with a host.

The [GettingStarted sample](https://github.com/schroeder247/community-zabbix/blob/main/samples/GettingStarted/Program.cs)
also accepts configuration from `ZABBIX_URL`, `ZABBIX_API_TOKEN` and `ZABBIX_SERVER`, and prints usage when inputs are missing.
Both versions track the objects they create and attempt cleanup if a later step fails.

> [!CAUTION]
> Provided "as is", without warranty of any kind: use at your own risk. The programs create and delete objects on the server
> you give them. Run them against a lab server, not production.

## Prerequisites

- The .NET 10 or .NET 11 SDK: the packages carry a build for each.
- A Zabbix 7.0, 7.4, or 8.0 server you may create objects on. To run one, see [Run a lab server](../start/lab.md).
- An API token with write access to hosts. In the frontend, go to *Users > API tokens > Create API token*. Save it to a file named
  `zabbix.token`, and keep it out of your source. A [codespace](../start/lab.md#use-a-codespace) has one already, in
  `~/.zabbix-lab/token`. The exercise solutions, the later chapters and the samples read the token from the `ZABBIX_API_TOKEN`
  environment variable instead, which [Run a lab server](../start/lab.md#point-the-samples-and-scripts-at-it) sets.

The pages write the server as `https://zabbix.example/` and `zabbix.example:10051`, and the agents' server as `zbx-server-01`.
On the lab server, use `http://localhost:8080/`, `localhost:10051` and `localhost`.

## Create the project

For this release candidate, use a local package feed. Install the SDK pinned by `global.json` (11.0.101,
roll-forward disabled) and ensure NuGet can reach nuget.org. From a working directory outside the repository, run

```bash
dotnet new console -o Hello
```

Stay in the parent directory and follow [Use your own build](../start/install.md#use-your-own-build) to pack the checkout,
configure the feed and add `Community.Zabbix.Sdk` (the API client) and `Community.Zabbix.Wire` (the sender).
Then run `cd Hello`. Keep the private package cache set for the session. For later packages on this path,
replace `--prerelease` with `--version 1.0.0-rc.1` when using this build.

## Connect

Replace `Program.cs` with this program. It takes the frontend's address, the token file, and the server's trapper address.
The sections up to [Run it](#run-it) each add to it, in order.

```csharp
using System.Net;
using Community.Zabbix;

var endpoint = new Uri(args[0]);                               // https://zabbix.example/
string token = (await File.ReadAllTextAsync(args[1])).Trim();  // zabbix.token
string trapper = args[2];                                      // zabbix.example:10051

await using var zabbix = new ZabbixClient(endpoint, token);
Console.WriteLine($"Zabbix API {await zabbix.GetApiVersionAsync()}");
```

The address is the frontend's, and the client calls its `api_jsonrpc.php`. To log in with a user name and password instead of a
token, pass a `NetworkCredential`. The SDK reads the server's version once, and checks known methods, get options and explicitly refused
request fields before sending them. A failed check throws `ZabbixVersionException`. The server validates other fields.

## Create a host and an item

Open a `try` block and keep it open through [Handle an error](#handle-an-error). Save each id as soon as the server
returns it. That way the program can remove the new group even if creating the host fails.

```csharp
string hostName = "gs-web-01";
ZabbixHostGroupId? groupId = null;
ZabbixHostId? hostId = null;
IReadOnlyList<ZabbixHost> hosts;
try
{
    groupId = await zabbix.HostGroups.CreateAsync("Getting started");
    hostId = await zabbix.Hosts.CreateAsync(hostName, [groupId.Value]);
    ZabbixItemKey<ulong> requests = new("app.requests");                 // the item's key, and the type of its values
    await zabbix.Items.CreateAsync(hostId.Value, requests, ZabbixItemType.Trapper, item =>
    {
        item.Name = "Requests";
        item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("::/0")];   // who may send to it
    });
    Console.WriteLine($"created {hostName} ({hostId})");
```

- `ZabbixClient` has one client per API object, 68 in all: `zabbix.Hosts`, `zabbix.Items`, and so on.
- `CreateAsync` takes the fields the API requires, and returns the new id. An item's key comes from a `ZabbixItemKey<T>`, declared
  once with the type of the item's values: its key is the key's text, and a `ulong` makes it a numeric (unsigned) item. The item is
  named after its key unless the lambda names it, and the lambda sets the other fields.
- `TrapperHosts` lists who may send to the item: an `IPAddress` or an `IPNetwork` each, or `ZabbixPeer.Parse` for a DNS name. The two
  blocks here accept everyone, so use them only on a lab server. On 8.0, an item created through the API accepts only localhost unless
  you set this.

## Read it back

Read objects with LINQ. `Where` states what to select, and `ToListAsync` sends the query, as one API request.

```csharp
    hosts = await zabbix.Hosts
        .Where(h => h.HostName == hostName)
        .ToListAsync();
    foreach (ZabbixHost host in hosts)
        Console.WriteLine($"host:   {host.HostId} {host.HostName}");

    var items = await zabbix.Items
        .Where(i => i.HostId == hostId.Value)
        .ToListAsync();
    Console.WriteLine($"items:  {string.Join(", ", items.Select(i => i.Key))}");
```

`==` matches exactly, and `Contains` matches part of a text, whatever its case. [Chapter 3](03-linq-queries.md) covers the rest:
sorting, limits, choosing fields, and changing what a query selects.

## Send a value

Send the item a value over the Zabbix protocol, as `zabbix_sender` does. The server learns about a new item at its next
configuration refresh (`CacheUpdateFrequency`), and counts a value sent before then as failed. So the program repeats the send until
the server processes it, for two minutes at most: a server that never takes the value (a wrong host name, an item it doesn't know,
a sender its `TrapperHosts` refuses) ends the wait, as Ctrl+C does, and the clean-up still runs.

```mermaid
sequenceDiagram
    participant App as Your program
    participant API as Zabbix API
    participant Server as Zabbix server
    App->>API: create the host and the item
    API-->>App: their ids
    App->>Server: send 42
    Server-->>App: processed 0, failed 1
    Note over Server: the next configuration refresh<br/>loads the item
    App->>Server: send 42 again
    Server-->>App: processed 1, failed 0
```

The API answers as soon as the item is stored, and the server fails the value until its refresh has loaded the item. If the refresh
comes before the first send, that send is already processed.

The item's `ZabbixItemKey<T>` sends the value too. Passing anything but a `ulong` here doesn't compile.

```csharp
    using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    Console.CancelKeyPress += (_, press) =>
    {
        press.Cancel = true;
        stop.Cancel();
    };

    await using var wire = new ZabbixWireClient(trapper);
    ZabbixSenderResponse sent;
    try
    {
        do
        {
            sent = await wire.SendAsync(hostName, requests, 42UL, stop.Token);
            if (sent.Processed == 0) await Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
        }
        while (sent.Processed == 0);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        Console.WriteLine("sent:   the server took no value: check the host's name, the item, and its TrapperHosts");
        return 1;
    }
    Console.WriteLine($"sent:   processed={sent.Processed} failed={sent.Failed}");
```

## Read the value

Read it back with the same item. `FindLastAsync` returns the value as a `ulong` with its time, or `null` when the item has no value yet.
The server writes history asynchronously, so the program tries for a while.

```csharp
    for (int attempt = 0; attempt < 30; attempt++)
    {
        if (await zabbix.Hosts.ByName(hostName).FindLastAsync(requests) is { } last)
        {
            Console.WriteLine($"read:   {last.Value} at {last.Clock:u}");
            break;
        }
        await Task.Delay(TimeSpan.FromSeconds(1));
    }
```

## Handle an error

When the server answers with an error, the call throws `ZabbixApiException`. Use `Kind` to tell errors apart, rather than reading the
message.

```csharp
    try
    {
        await zabbix.HostGroups.CreateAsync("Getting started");
    }
    catch (ZabbixApiException duplicate)
    {
        Console.WriteLine($"error:  {duplicate.Kind}: {duplicate.Message}");
    }
```

The SDK retries reads on a transient failure, and retries a write only when it never left, because the connection failed before
it was sent. See [Troubleshooting](../reference/troubleshooting.md) for the other failures.

## Clean up

Close the outer `try` here. The `finally` block runs even when the send returns exit code 1 on cancellation.
Delete only the ids this run created, host first. Deleting the host also removes its items.
Cleanup uses the API independently of the canceled send token and requires a reachable server.

```csharp
    return 0;
}
catch (ZabbixApiException refused)
{
    Console.Error.WriteLine($"refused: {refused.Kind}: {refused.Message}");
    return 1;
}
finally
{
    if (hostId is { } host) await zabbix.Hosts.DeleteAsync(host);
    if (groupId is { } group) await zabbix.HostGroups.DeleteAsync(group);
    Console.WriteLine(groupId is null ? "created nothing" : "deleted");
}
```

## Run it

```bash
dotnet run -- https://zabbix.example/ zabbix.token zabbix.example:10051
```

Against the lab server, that is `dotnet run -- http://localhost:8080/ zabbix.token localhost:10051`.

On Zabbix 7.0.32, it prints this. Only the version, the ids, and the time differ on 7.4 and 8.0.

```text
Zabbix API 7.0.32
created gs-web-01 (11961)
host:   11961 gs-web-01
items:  app.requests
sent:   processed=1 failed=0
read:   42 at 2026-09-28 04:40:29Z
error:  Validation: hostgroup.create: Invalid params. Host group "Getting started" already exists.
deleted
```

## Open an object's page

Every object has a page in the web frontend. Add this after the program reads the host:

```csharp
ZabbixFrontend frontend = await zabbix.GetFrontendAsync();
Console.WriteLine(frontend.UriFor(hosts[0]));                         // the host's form
Console.WriteLine(frontend.UriFor(hosts[0], ZabbixPageView.Latest));  // its latest data
```

If the frontend isn't at the API's address, set `ZabbixClientOptions.FrontendUri`.

## Watch values

`Watch` turns the tree into a stream. Each tick reads the history written since the last one, for a host, a group, or the whole
server, and yields each new value once.

```csharp
using var watchFor = new CancellationTokenSource(TimeSpan.FromMinutes(5));
await using ZabbixWatcher watcher = zabbix.HostGroups.ByName("Zabbix servers").Watch(new ZabbixWatchPlan(TimeSpan.FromSeconds(30)));
try
{
    await foreach (ZabbixValue changed in watcher.WithCancellation(watchFor.Token))
        Console.WriteLine(changed);
}
catch (OperationCanceledException)
{
    Console.WriteLine($"stopped: {watcher.SucceededPollCount} polls, {watcher.FailedPollCount} failed, {watcher.DroppedCount} dropped");
}
```

`Zabbix servers` is the group of the server's own host, which every new server has and which collects values from the start.
The program prints each value as it arrives, and a summary when its five minutes end:

```text
ZabbixValue { HostName = Zabbix server, Key = zabbix[version], Value = 7.0.32, Clock = 12/21/2026 21:06:56 +00:00, IsSupported = True }
```

A group whose hosts collect nothing, such as `Linux servers` on a new server, prints only the summary.

A failed tick doesn't end the watcher. A group that doesn't exist yet counts in `FailedPollCount`, and the next tick tries
again. A one-time read, such as `EnumerateLastValuesAsync`, of a name that matches nothing throws `ZabbixNotFoundException`. To check
first, call `ExistsAsync`.

## Run an agent

A push agent samples on a schedule and sends what it collects, keeping each value in a store until the server has it. Add the package:

```bash
dotnet add package Community.Zabbix.Agent --prerelease
```

The agent sends to a host and a trapper item that must exist on the server, as `zabbix_sender`'s values must. This one sends to
`gs-web-01` and its item `app.requests`, which the first program deletes when it ends: run it again with the body of the
[cleanup block](#clean-up) empty (keep `finally { }`), or create them in the frontend, before you start the agent. While they exist, the first program stops at
its first create, because the group is already there. [Delete what you kept](#delete-what-you-kept) removes them when you've finished.

Replace `Program.cs` with this program. It runs until you press Enter, and disposing the agent sends what it still holds.

```csharp
using Community.Zabbix;

long handled = 0;                                                                 // your application counts its requests here
ZabbixItemKey<long> requests = new("app.requests");

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("gs-web-01")    // the host, as Zabbix knows it
    .AddServerActive("zbx-server-01")
    .AddPoll(requests, TimeSpan.FromSeconds(30), () => Interlocked.Read(ref handled))
    .Build();
await agent.StartAsync();

Console.ReadLine();
```

`AddServerActive` takes the server's trapper address, and the port when it isn't 10051: `localhost` on the lab server. The program
prints nothing. In the frontend, under *Monitoring > Latest data*, `gs-web-01`'s *Requests* item gets a new value every 30 seconds
(a 0, since nothing adds to `handled` here), after the agent's first send.

If your application already counts things with `System.Diagnostics.Metrics`, the agent can send those instead, histograms
included:

```csharp
using System.Diagnostics.Metrics;
using Community.Zabbix;

Meter meter = new("MyApp");
Counter<long> requests = meter.CreateCounter<long>("app.requests");

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("gs-web-01")
    .AddServerActive("zbx-server-01")
    .AddMeter("MyApp")
    .Build();
await agent.StartAsync();

requests.Add(1);
Console.ReadLine();
```

The agent sends each instrument to the item whose key is the instrument's name, so the counter's total, 1, arrives in `app.requests`.

See [7. Agents](07-agents.md) for several servers, the send loop, and the stores.

## Answer item keys

The server can also name the keys it wants. An active agent asks which keys its host has, and answers them. Replace `Program.cs`:

```csharp
using Community.Zabbix;

ZabbixItemKey<string> version = new("app.version");
ZabbixItemKey<long> diskFree = new("app.disk.free");

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("gs-web-01")
    .AddServerActive("zbx-server-01")
    .AddItem(version, () => "2.4.1")
    .AddItem(diskFree, key => new DriveInfo(key[0]).AvailableFreeSpace)          // key[0]: the / in app.disk.free[/]
    .Build();
await agent.StartAsync();

Console.ReadLine();
```

On the server, `gs-web-01` must have items of type "Zabbix agent (active)" with these keys, each with the interval the agent
collects it on. Create them once, in the frontend or with the API client from a program of their own:

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixItemKey<string> version = new("app.version");
ZabbixItemKey<long> diskFree = new("app.disk.free");
ZabbixHostResource host = zabbix.Hosts.ByName("gs-web-01");
await host.Items.CreateAsync(version, ZabbixItemType.ZabbixActive, item => item.Delay = TimeSpan.FromSeconds(30));
await host.Items.CreateAsync(diskFree.With("/"), ZabbixItemType.ZabbixActive, item => item.Delay = TimeSpan.FromSeconds(30));
```

The agent prints nothing. The server hands out a new item after its next configuration refresh, so within a minute or two
*Monitoring > Latest data* shows `2.4.1` for `app.version` and the free bytes of `/` for `app.disk.free[/]`. See
[8. Custom items](08-custom-items.md) for keys added while the agent runs, a library's keys, and PowerShell scriptblocks.

## Use a host

In an ASP.NET Core application or a worker service, the container builds these pieces, hands them to the classes that ask, and disposes
them. Add the host's package:

```bash
dotnet add package Microsoft.Extensions.Hosting
```

Replace `Program.cs` with this program, which registers a server by name:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddZabbixClient("prod")
    .WithEndpoint("https://zabbix.example/")
    .WithToken(File.ReadAllText("zabbix.token").Trim());
builder.Logging.EnableRedaction();
builder.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());   // erases the token from logs

using IHost app = builder.Build();
ZabbixClient zabbix = app.Services.GetRequiredService<IZabbixClientFactory>().CreateClient("prod");
Console.WriteLine($"API version: {await zabbix.GetApiVersionAsync()}");
```

To read the same options from `appsettings.json`, replace the `AddZabbixClient` call with `AddZabbixClients`:

```csharp
builder.Services.AddZabbixClients(builder.Configuration);
```

```json
{
  "Zabbix": {
    "Clients": {
      "prod": { "Endpoint": "https://zabbix.example/" }
    }
  }
}
```

Keep the token out of the file: set `Zabbix__Clients__prod__ApiToken` in the environment or in user secrets.

The wire client registers by name too, with the verbs of its builder. Add this before `builder.Build()`:

```csharp
builder.Services.AddZabbixWireClient("prod").WithServer("zabbix.example:10051");
```

Then `app.Services.GetRequiredService<IZabbixWireClientFactory>().CreateClient("prod")` returns it.

An agent is a hosted service in the same application. Add this before `builder.Build()`, and end the program with
`await app.RunAsync()`:

```csharp
long handled = 0;    // the application's request count, which its endpoints add to
builder.Services.AddZabbixPushAgent("gs-web-01")
    .AddServerActive("zbx-server-01")
    .AddPoll(new ZabbixItemKey<long>("app.requests"), TimeSpan.FromSeconds(30), () => Interlocked.Read(ref handled));
builder.Services.AddHealthChecks().AddZabbixPushAgent("gs-web-01");
```

The API's standard resilience handler logs one `Polly` line per call at `Information`. To quiet it, raise the `Polly` category to
`Warning`.

## Try it

**Exercise 1.1: Send a number with a fraction.** Create a trapper item that keeps floats, and send it `0.5`. The solution adds
the item to `gs-web-01`: run the first program without its clean-up first, so the host is there. It is a whole `Program.cs`, and
it needs both packages of [Create the project](#create-the-project).

<details>
<summary>Hint</summary>

The type you give `ZabbixItemKey<T>` decides the item's value type, and what a send of that key accepts. See
[Create a host and an item](#create-a-host-and-an-item).

</details>

<details>
<summary>Solution</summary>

```csharp
using System.Net;
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixItemKey<double> ratio = new("app.ratio");                     // double: a float item
ZabbixHost host = await zabbix.Hosts.GetByNameAsync("gs-web-01");
await zabbix.Items.CreateAsync(host.HostId!.Value, ratio, ZabbixItemType.Trapper, item =>
    item.TrapperHosts = [IPNetwork.Parse("0.0.0.0/0")]);            // a lab only: anyone may send

await using var wire = new ZabbixWireClient("zabbix.example:10051");
ZabbixSenderResponse sent = await wire.SendAsync("gs-web-01", ratio, 0.5);
Console.WriteLine($"processed={sent.Processed} failed={sent.Failed}");
```

`ZabbixItemKey<double>` makes the item a float item, and a send of the key takes a `double`. If `failed=1`, the server
doesn't know the new item yet: send again after its next configuration refresh, as [Send a value](#send-a-value) does.

</details>

### Delete what you kept

The agents and the exercise use the host that a run without the clean-up leaves on the server. When you've finished with it,
and with [exercise 4.3](04-api-at-scale.md#try-it), which writes to it too, delete it and its group:

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

await zabbix.Hosts.ByName("gs-web-01").DeleteAsync();              // its items go with it
await zabbix.HostGroups.ByName("Getting started").DeleteAsync();
```

## Check yourself

- You can say when to use `ZabbixClient` and when to use `ZabbixWireClient`.
- Your token stays out of your source.
- You know why the first value sent to a new item can fail, and what to do about it.
- You branch on an error's `Kind`, not on its message.

## Next

[2. The API client](02-api-client.md): every way to connect, read, change and handle errors, in depth.
