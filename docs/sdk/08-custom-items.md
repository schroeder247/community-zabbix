<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 8. Custom items

**The .NET path** · Chapter 8 of 16 · Intermediate · Before this: [7. Agents](07-agents.md)

## Why it's included

An item key is the question the Zabbix server asks: `agent.ping`, `vfs.fs.size[/,pfree]`, `app.queue.depth[orders]`.
Zabbix's own agent answers keys about the operating system. The value of this SDK's agents is that you decide the
answers: any key, answered by C# code with full access to your application's state, its services and .NET's libraries.
This chapter covers every way to add keys, from one lambda to a plugin folder that operators extend without rebuilding
your application, and how to answer discovery keys so the server creates items for what your code finds.

## What it can do

| Task | Where |
| --- | --- |
| Answer a key with a typed lambda or a handler | [Answer a typed item](#answer-a-typed-item), [Answer a key with a handler](#answer-a-key-with-a-handler) |
| Answer a discovery key, so the server creates items for each thing found | [Answer a discovery item](#answer-a-discovery-item) |
| Add or replace keys while the agent runs | [Add a key while the agent runs](#add-a-key-while-the-agent-runs) |
| Ship a set of keys as a reusable provider | [Ship a set of keys as a provider](#ship-a-set-of-keys-as-a-provider) |
| Test a key without a server | [Try a key without a server](#try-a-key-without-a-server) |
| Load keys from a plugin folder | [Load keys from plugins](#load-keys-from-plugins) |
| Answer keys that only one platform has | [Keys for one platform](#keys-for-one-platform) |
| Use and restrict Zabbix's own keys, which every agent answers | [Bundled items](../reference/bundled-items.md) |

## Start here

An item key names what the Zabbix server wants from an agent: `agent.ping`, `vfs.fs.size[/,pfree]`, `app.queue.depth[orders]`. The
active and passive agents look up the key's name in one table, `Items`, and the handler there answers with a value or with the
reason the key isn't supported. The table is in the `Community.Zabbix.Agent` package.

```bash
dotnet add package Community.Zabbix.Agent --prerelease
```

```csharp
using Community.Zabbix;

ZabbixItemKey<string> version = new("app.version");

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")   // the host, as the server knows it
    .AddServerActive("zbx-server-01")
    .AddItem(version, () => "2.4.1")
    .Build();
await agent.StartAsync();
```

A `ZabbixItemKey<T>` declares a key once, with its type, so the handler can't answer with the wrong one.

The server asks for a key only when the host has an item for it: here, an item `app.version` of type "Zabbix agent (active)"
on `web-01`, created as [chapter 7](07-agents.md#answer-the-servers-active-checks) creates its items. The server's name,
`zbx-server-01`, is `localhost` on the [lab server](../start/lab.md).

Every way of adding keys ends in that table:

| To | Use |
| --- | --- |
| Answer one key | `AddItem` on the agent's builder |
| Add keys while the agent runs | `agent.Items.Add(…)` |
| Ship several keys as one unit | A `ZabbixItemProvider`, added with `AddItems`, or `agent.Items.Add(provider)` while the agent runs |
| [Load keys from a folder](#load-keys-from-plugins) | `AddPlugins(section)`, or `agent.Items.Register(items => items.AddPlugins(section))` while the agent runs |
| Try a key without a server | `agent.Items.AnswerAsync(key, timeout)` |
| Use the built-in keys: the four every agent answers, and [Zabbix's own keys](../reference/bundled-items.md) | `ZabbixItemDictionary.BuiltIn(hostname)`; `KeyRules`, `IncludeBundledItems` |

The push agent (`ZabbixPushAgent`) answers no keys. It sends the values its own polls and sources collect to trapper items. See
[Agents](07-agents.md#send-values-on-a-schedule).

## Answer a typed item

A delegate answers a key, its shape says what it needs, and the key's type fixes the type of the value it returns:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix;

ZabbixItemKey<long> queueDepth = new("app.queue.depth");
ZabbixItemKey<long> diskFree = new("app.disk.free");
ZabbixItemKey<long> pending = new("orders.pending");

ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder("web-01").AddServerActive("zbx-server-01");
builder.Services.AddSingleton<IOrderQueue, OrderQueue>();
builder
    .AddItem(queueDepth, () => Environment.ProcessorCount)                              // a value at hand
    .AddItem(diskFree, key => new DriveInfo(key[0]).AvailableFreeSpace)                 // app.disk.free[/]: the key's parameters
    .AddItem(pending, (IOrderQueue queue) => queue.Count);                              // a service from the agent's container

interface IOrderQueue
{
    long Count { get; }
}

sealed class OrderQueue : IOrderQueue
{
    public long Count => 0;
}
```

| Delegate | For |
| --- | --- |
| `Func<T>` | A value at hand: `() => queue.Count` |
| `Func<ZabbixItemKey, T>` | A key with parameters: `key => orders.Count(key[0])` |
| `Func<ZabbixItemKey, CancellationToken, ValueTask<T>>` | A read that waits on I/O, within the check's deadline: `(key, ct) => orders.CountAsync(key[0], ct)` |
| `Func<TService, T>` | A service from the agent's container: `(IOrderQueue queue) => queue.Count` |
| `Func<TService, CancellationToken, ValueTask<T>>` | A service, and a read that waits on I/O |

- `AddItem` returns the builder, so calls chain, and the same verbs are on the builder `AddZabbixActiveAgent` and
  `AddZabbixPassiveAgent` return.
- A service is resolved for each check in a scope of its own, as a web host does for a request, so a scoped service such as a
  `DbContext` works. A service the container doesn't have fails `Build()`.
- A parameter the key doesn't have, or one your code can't read, throws, which makes the answer "not supported", with the reason.
- The value is written as Zabbix reads it: `1` and `0` for a `bool`, seconds for a `TimeSpan`, and Unix seconds for a `DateTimeOffset`.

More than one service, or state kept between checks, is a [provider](#ship-a-set-of-keys-as-a-provider).

## Answer a discovery item

A discovery rule reads rows of LLD macros. `ZabbixDiscovery` writes them as Zabbix reads them, and a typed key answers with it:

```csharp
ZabbixItemKey<ZabbixDiscovery> queues = new("orders.queue.discovery");

builder.AddItem(queues, () => ZabbixDiscovery.Create(Queues.All, queue => [("{#QUEUE}", queue.Name), ("{#KIND}", queue.Kind)]));
```

The rule's item prototypes then take the macros: `orders.queue.depth[{#QUEUE}]`.

- **One row per element**, its macros in the order you give them: `[{"{#QUEUE}":"orders","{#KIND}":"fifo"}]`.
- **A macro is a `ZabbixLldMacroName`**, and each pair is `(ZabbixLldMacroName Macro, string? Value)`. A string converts to
  one: `"{#QUEUE}"`, or the bare `"QUEUE"`, which is written `{#QUEUE}`. Its name is upper-case letters, digits, dots, and
  underscores, as Zabbix reads one, and another name throws `FormatException` where it is written. A row that names one macro
  twice throws `ArgumentException` naming it.
- **A `null` value is written as an empty string**, because Zabbix leaves a macro whose value is `null` unexpanded.
- `ZabbixDiscovery.Parse` reads discovery JSON back, the array or the older `{"data":[…]}`, with numbers and Booleans as text.
  Two instances are equal when they hold the same rows, macros, and values in the same order.

An agent that answers an application's meters answers `dotnet.meter.discovery` with the same rows. See
[Agents](07-agents.md#discover-the-series).

## Answer a key with a handler

For a key named only at run time, give its name and answer with text, or with the whole answer:

```csharp
using Community.Zabbix;

ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddItem("app.version", _ => "2.4.1")                                     // text
    .AddItem("app.orders", async (key, ct) => (await Orders.CountAsync(ct)).ToString())    // asynchronous, within the deadline
    .AddItem("app.feature", (key, cancellationToken) => ValueTask.FromResult(
        Features.IsOn(key[0])
            ? ZabbixAgentAnswer.Supported(key, "1")
            : ZabbixAgentAnswer.NotSupported(key, $"no feature named {key[0]}")));   // the answer, not supported included
```

`Orders` and `Features` stand for your application's own code.

- A handler receives the whole key, a `ZabbixItemKey`, with its parameters (`key[0]`, `key.Parameters`).
- It answers text, also asynchronously, or a `ZabbixAgentAnswer` when it decides for itself that a key isn't supported.
- `agent.Items.Add` takes the same handlers while the agent runs. A handler named by text answers text, so to answer a number
  add a typed key, `agent.Items.Add(new ZabbixItemKey<double>("app.ratio"), () => 1.5)`, which writes it for the invariant
  culture.

The passive agent (`ZabbixPassiveAgent`, in `Community.Zabbix.Proxy`) has the same verbs and the same `Items`. See
[Agents](07-agents.md#answer-the-servers-polls).

## Add a key while the agent runs

```csharp
await agent.StartAsync();

agent.Items
    .Add("app.late", _ => "added after the start")            // answered from the next check on
    .Add(new ZabbixItemKey<long>("app.later"), () => 1);
agent.Items.Remove("app.late");                               // not supported from the next check on
```

The agent answers from `Items` as it stands at each check. `Items.Add` takes the delegates `AddItem` takes, except the ones that
take a service, and returns `Items`, so the calls chain. Each agent owns its table, and [one set of
rules](#the-rules-every-key-follows) holds for every key in it.

## Ship a set of keys as a provider

A `ZabbixItemProvider` is a set of keys that belong together, with a connection, settings, or a lifetime they share. It lists its
keys and answers them. A library implements it against `Community.Zabbix.Abstractions` alone:

```csharp
using System.Globalization;
using Community.Zabbix;

public sealed class QueueItems(IQueueReader queues) : ZabbixItemProvider    // IQueueReader: the library's own client
{
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
        [new("app.queue.depth", "Messages waiting in a queue") { TestKey = "app.queue.depth[orders]" }];

    public override async ValueTask<ZabbixAgentAnswer> GetValueAsync(ZabbixItemKey key, CancellationToken cancellationToken = default)
        => ZabbixAgentAnswer.Supported(key, (await queues.DepthAsync(key[0], cancellationToken)).ToString(CultureInfo.InvariantCulture));
}
```

`IQueueReader` and `QueueReader` stand for the library's own client. The active and passive agents' builders take the provider
with `AddItems`:

```csharp
using Community.Zabbix;

ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddItems(new QueueItems(new QueueReader("Server=mq-01")));       // a provider you built, which stays yours
```

A running agent that doesn't have the provider yet takes it through `Items` instead. Don't do both on one agent: the second
`QueueItems` lists a key name the first holds, and is refused.

```csharp
agent.Items.Add(new QueueItems(new QueueReader("Server=mq-01")));     // the same, while the agent runs
```

| On an agent's builder | Builds the provider | Who disposes it |
| --- | --- | --- |
| `AddItems(provider)` | You did | You: it stays yours |
| `AddItems(services => …)` | Your factory, from the agent's container | The agent's container |
| `AddItems<TProvider>()` | The agent's container, with constructor injection | The agent's container |

A constructor's parameters come from the agent's container, so you must register what the provider needs there first
(`builder.Services.AddSingleton<IQueueReader>(…)`).

- **A key name is one provider's.** `Items.Add` refuses a provider that lists a name already held, with `ArgumentException`,
  naming both providers, and adds none of its keys. Two providers of one builder that list one name fail `Build()`, or the host's
  start.
- **The table reads `Items` once**, when the provider is added. The agent asks `GetValueAsync` only for the names listed, with the
  whole key and its parameters.
- **Checks run concurrently.** A provider answers concurrent checks, so you must make it thread-safe.
- **`ZabbixItemDefinition`** names a key without parameters (`app.queue.depth`), says what it measures, and can give a whole key
  to try it with (`TestKey`), as Zabbix's loadable modules list their keys.

## Try a key without a server

```csharp
ZabbixItemDictionary table = ZabbixItemDictionary.BuiltIn("web-01").Add("app.version", _ => "2.4.1");
ZabbixAgentAnswer answer = await table.AnswerAsync(ZabbixItemKey.Parse("app.version"), TimeSpan.FromSeconds(3));
Console.WriteLine(answer.IsSupported ? answer.Value : answer.Error);     // 2.4.1
```

`AnswerAsync` answers as an agent does:

| The key | The answer |
| --- | --- |
| Has no handler | "This agent does not answer the key." |
| Has a handler that runs past the deadline | "The key did not answer before its deadline." |
| Has a handler that throws | Not supported, with its message |

To try a provider, call its own `GetValueAsync`. To test the whole path a server takes, start a passive agent on port `0` and call
[`ZabbixWireClient.GetAgentItemAsync`](05-wire-client.md#read-an-item-from-an-agent) on the loopback address.

## The rules every key follows

```mermaid
flowchart TD
    key["The server asks for a key"] --> rules{"Do KeyRules<br/>allow it?"}
    rules -->|"no"| refused["Not supported"]
    rules -->|"yes"| table{"Is its name<br/>in Items?"}
    table -->|"yes"| handler["Run the handler,<br/>within the deadline"]
    handler -->|"it answers"| value["The handler's answer"]
    handler -->|"it throws, or the<br/>deadline passes"| refused
    table -->|"no"| meter{"Does a meter of the agent<br/>answer the key?"}
    meter -->|"yes"| measured["The measured value"]
    meter -->|"no"| refused
```

`KeyRules` decide first, then the table, and then, on an active agent with meters, its instruments. A key that none of them answers
isn't supported, and neither is one whose handler throws or takes too long.

```csharp
agent.Items["agent.hostname"] = (key, cancellationToken) =>           // the indexer replaces; Add refuses a name held
    ValueTask.FromResult(ZabbixAgentAnswer.Supported(key, "web-01"));
```

- **One table.** `Items` behaves as a dictionary does. `Add` refuses a name held, with `ArgumentException`, and the indexer, like
  a PowerShell registration, replaces. A name has no parameters: use `app.queue.depth`, not `app.queue.depth[orders]`.
- **The built-in keys fill what's free.** When the agent starts, it adds the four keys every agent answers and, unless
  `IncludeBundledItems` is off, the [bundled items](../reference/bundled-items.md), under every name left free. So a key you
  added first answers instead of Zabbix's. After the start those names are held, so you must use the indexer to replace one.
- **Providers follow the same rule.** `Add(provider)` adds a provider's keys all or none.
- **Allowed keys.** The agent's `KeyRules`, Zabbix's `AllowKey` and `DenyKey` lines, decide which keys it answers. The builders'
  `AllowKey` and `DenyKey` verbs add them. A denied key is answered as one nobody answers, and `system.run` is denied unless a
  rule allows it.
- **Options.** The agent reads its options, `KeyRules` and `IncludeBundledItems` among them, when it starts. `Build()`, or
  `StartAsync` for an agent you construct, throws `InvalidOperationException` saying what to set when they don't validate.
- **Not supported.** A key with no handler isn't supported. A handler that throws makes the check not supported with its message
  (event 3211, logged the first time each key throws).
- **Meters come after.** An active agent with meters answers its instruments' keys for names the table doesn't hold, after
  `KeyRules`. See [Agents](07-agents.md#send-or-answer-your-applications-metrics).
- **Deadlines and concurrency.** Each check runs within the item's timeout, or the agent's `CheckTimeout` (3 s) for a key without
  one, which reaches the handler's cancellation token. The active agent runs up to `MaxConcurrentChecks` checks at once, each on
  its own, so a slow check delays only its own item.

## In an application with a host

The builders `AddZabbixActiveAgent` and `AddZabbixPassiveAgent` return have the verbs `CreateBuilder` has:

```csharp
ZabbixItemKey<string> version = new("app.version");

builder.Services.AddZabbixActiveAgent("web-01")
    .AddServerActive("zbx-server-01")
    .AddItems(new QueueItems(new QueueReader("Server=mq-01")))
    .AddItem(version, () => "2.4.1");
```

- Providers are added first and each `AddItem` then replaces, so your own answer wins whichever order you registered them in.
- A provider that lists a name another provider holds fails the agent's start.
- A delegate that takes a service resolves it from the application's container.
- An active and a passive agent of one name answer the same items, as one Zabbix agent does.
- To add a key while the agent runs, resolve the agent and do the same:
  `GetRequiredKeyedService<ZabbixActiveAgent>("web-01").Items.Add(…)`.

### Offer one registration for both agents

A library offers one registration through `IZabbixItemsBuilder`, which every active and passive agent's builder is. Name its
options after the agent, so two agents in one container keep their own. The factory form reads them for the agent the provider
belongs to:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Community.Zabbix;

public sealed class QueueOptions
{
    public string ConnectionString { get; set; } = "";
}

public static class QueueItemsRegistration
{
    public static TBuilder AddQueueItems<TBuilder>(this TBuilder builder, Action<QueueOptions> configure)
        where TBuilder : IZabbixItemsBuilder
    {
        string agent = builder.Name;
        builder.Services.Configure(agent, configure);                    // this agent's options
        builder.AddItems(services => new QueueItems(new QueueReader(
            services.GetRequiredService<IOptionsMonitor<QueueOptions>>().Get(agent).ConnectionString)));
        return builder;
    }
}
```

The caller writes `.AddQueueItems(o => o.ConnectionString = "Server=mq-01")` on either agent's builder, and the chain keeps its
type. On a running agent, `Items.Register` runs the same registration, in a small container that's released with the agent, and
returns `Items`:

```csharp
agent.Items.Register(items => items.AddQueueItems(o => o.ConnectionString = "Server=mq-01"));
```

## Load keys from plugins

A plugin is a class library an active or passive agent loads from a folder you name, as Zabbix's agent loads modules
(`LoadModulePath`, `LoadModule`). It adds item keys to the agent without the application referencing them. Loading is
in the `Community.Zabbix.Agent.Plugins` package.

```bash
dotnet add package Community.Zabbix.Agent.Plugins --prerelease
```

```csharp
using Community.Zabbix;

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddPlugins(new ZabbixPluginOptions { Path = "/opt/zabbix-dotnet/plugins", Assemblies = { "Queues" } })
    .Build();
await agent.StartAsync();
```

The agent loads `/opt/zabbix-dotnet/plugins/Queues/Queues.dll`, and answers the keys the plugin registers.

### Write a plugin

A plugin is a class library that references `Community.Zabbix.Abstractions`, holds
[item providers](#ship-a-set-of-keys-as-a-provider), and names its entry, which registers them:

```csharp
using Microsoft.Extensions.Configuration;
using Community.Zabbix;

[assembly: ZabbixPlugin(typeof(QueuePlugin))]

public sealed class QueuePlugin : ZabbixPluginEntry
{
    public override void Register(IZabbixItemsBuilder items, IConfiguration section)
        => items.AddItems(new QueueItems(new QueueReader(section["ConnectionString"])));
}
```

- The entry registers its providers as a library's registration does, so one library ships both ways.
- The entry needs a public parameterless constructor. The agent creates it once.
- `section` is the plugin's own section of the configuration, empty when it has none.
- A plugin's keys follow [the rules every key follows](#the-rules-every-key-follows). A name another provider holds is
  refused with `ArgumentException`.

### Publish a plugin to the folder

Reference `Community.Zabbix.Abstractions` with `ExcludeAssets="runtime"`, so the publish output leaves it out. A copy that's there
is ignored.

```xml
<PackageReference Include="Community.Zabbix.Abstractions" Version="1.0.0-rc.1" ExcludeAssets="runtime" />
```

Then publish to a subfolder named after the plugin:

```bash
dotnet publish Queues -c Release -o /opt/zabbix-dotnet/plugins/Queues
```

The folder holds one subfolder per plugin, `<Path>/<Name>/`, with the output of `dotnet publish` for the plugin's project, its
assembly `<Name>.dll` among it.

To try a plugin before you write an agent for it, publish the
[ItemPlugin sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/ItemPlugin) from a clone of the repository,
and load it with the single-file program `LoadPlugin.cs`, which builds an agent with the plugin and asks it for a key:

```bash
dotnet publish samples/ItemPlugin -o ~/zabbix-plugins/ItemPlugin
dotnet run samples/SingleFile/LoadPlugin.cs -- ~/zabbix-plugins ItemPlugin app.uptime
```

```text
Loaded ItemPlugin from /home/you/zabbix-plugins
app.uptime: 0
```

### Choose what loads

| `ZabbixPluginOptions` | Default | Meaning |
| --- | --- | --- |
| `Path` | None | The folder the plugins are in. Required when `Assemblies` names a plugin. |
| `Assemblies` | Empty | The plugins to load, each by its assembly's name, in order. A file in the folder that nothing lists is never opened. |

A configuration binder fills the options from a section's `Path` and `Assemblies`. Each plugin's settings go to `AddPlugins`
beside them: `AddPlugins(options, configuration)` gives each plugin the subsection of `configuration` named after it, and
`AddPlugins(options)` gives each an empty one. `AddPlugins(configuration)` reads the list and the settings from one section. A
running agent loads plugins through its `Items`: `agent.Items.Register(items => items.AddPlugins(section))`, which returns
`Items`.

### Load plugins in an application with a host

A section of the configuration holds the list and the settings. `Assemblies` is an array or a comma-separated list, and each
plugin's settings are the subsection named after it:

```json
{
  "Zabbix": {
    "ActiveAgents": {
      "web-01": {
        "ServerActive": "zbx-server-01",
        "Plugins": {
          "Path": "/opt/zabbix-dotnet/plugins",
          "Assemblies": [ "Queues" ],
          "Queues": { "ConnectionString": "Server=mq-01" }
        }
      }
    }
  }
}
```

```csharp
using Microsoft.Extensions.Configuration;

IConfigurationSection row = builder.Configuration.GetSection("Zabbix:ActiveAgents:web-01");
builder.Services.AddZabbixActiveAgent("web-01")
    .Bind(row)                                                            // ServerActive
    .AddPlugins(row.GetSection("Plugins"));
```

You must call `AddPlugins` yourself, on the active or passive agent's builder. `AddZabbixAgents` and `AddZabbixProxies` don't read
the `Plugins` section.

### Handle a plugin that won't load

`AddPlugins` loads the plugins when you call it, on a builder or in `Items.Register`. It throws `InvalidOperationException`,
saying why, so the agent doesn't start, when:

- A listed plugin is missing, doesn't load, or names no entry.
- A plugin was built against a later major version of `Community.Zabbix.Abstractions`.
- `Assemblies` names plugins and `Path` isn't set, or `Assemblies` lists a plugin twice or holds a name that isn't a folder name.
- A plugin's entry can't be created, or its `Register` fails.
- On Linux or macOS, other accounts can write to a plugin's files, or to a folder above it whose sticky bit doesn't stop them
  replacing the plugin, or an account other than root and the agent's own owns one of them.
- `AddPlugins(options, configuration)` finds no plugins in the options but the section's `Assemblies` is a comma-separated
  list, which a configuration binder leaves out: list each plugin as its own array element.

The permission check reads the file mode and owner, so it runs on Linux and macOS. On Windows, the folder's access list is what keeps a
plugin the agent's.

### Know what a plugin shares with the agent

- **Its dependencies are its own.** Each plugin has its own load context, so two plugins, or a plugin and the agent, can depend on
  different versions of one package. The SDK's assemblies (`Community.Zabbix.*`) and the `Microsoft.Extensions` abstractions,
  options, and primitives are the agent's when the agent has them.
- **Its process is the agent's**, with the agent's account. A handler that throws answers not supported, as any handler does. A
  crash on a thread of the plugin's own ends the process.
- **Nothing unloads.** To update a plugin, restart the process.
- **Native AOT is out.** Loading assemblies at run time rules it out, so an application that loads no plugins leaves the package
  out.

## Keys for one platform

A key that some systems can't answer stays a key on every system. Zabbix's agents answer it, on a system that can't, as not
supported with the reason, and the item turns not supported on the server with that text. Two patterns do the same in C#
([decisions](../design/decisions.md#platform-specific-code-is-annotated-guarded-and-answered)):

- **A portable provider that answers the reason.** It lists its keys on every system and calls the platform's API behind
  `OperatingSystem.IsWindows()`, or behind a field the platform analyzer reads as a guard: a
  `[SupportedOSPlatformGuard("windows")] bool _replication` set to `OperatingSystem.IsWindows() && settings.Replication`.
  Elsewhere it answers `ZabbixAgentAnswer.NotSupportedOn(key, "Windows")`, in the bundled items' words: "Answered on Windows
  only; this agent runs on Linux (x64)." The [LdapDirectory sample](../../samples/README.md#samples-for-one-system) does this.
- **A type for one system, behind a check.** A provider that works only on Windows carries `[SupportedOSPlatform("windows")]`,
  and the program checks `OperatingSystem.IsWindows()` before it creates one. The PerfCounters, WindowsServices and WmiQueries
  samples do this.

The platform analyzer makes the check part of the build: without it, every system fails the build with "CA1416: This call site
is reachable on all platforms. 'CounterItems' is only supported on: 'windows'." The analyzer is on by default, and the
repository holds CA1416 as an error.

## Try it

**Exercise 8.1: Discover your drives.** Answer a discovery key with one row per drive, and an item prototype's key with each
drive's free space. Compare it with [exercise 5.1](05-wire-client.md#try-it), which sends the same rows instead of answering them.

<details>
<summary>Hint</summary>

See [Answer a discovery item](#answer-a-discovery-item) and [Answer a typed item](#answer-a-typed-item).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix;

ZabbixItemKey<ZabbixDiscovery> drives = new("app.drive.discovery");
ZabbixItemKey<long> free = new("app.drive.free");

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zbx-server-01")
    .AddItem(drives, () => ZabbixDiscovery.Create(
        DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady),
        drive => [("{#DRIVE}", drive.Name)]))
    .AddItem(free, key => new DriveInfo(key[0]).AvailableFreeSpace)    // app.drive.free[{#DRIVE}]
    .Build();
await agent.StartAsync();
```

On the server, create a discovery rule of type *Zabbix agent (active)* with the key `app.drive.discovery`, and an item
prototype of the same type with the key `app.drive.free[{#DRIVE}]`, each with the interval the agent answers it on. A host
holds a key once, so the rule [exercise 5.1](05-wire-client.md#try-it) made with the same key goes first:

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests;   // names the prototype's request

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHostId hostId = (await zabbix.Hosts.GetByNameAsync("web-01")).HostId!.Value;
foreach (ZabbixDiscoveryRule sent in await zabbix.DiscoveryRules.ListAsync(q =>
{
    q.HostIds = [hostId];
    q.Filter.Key = [ZabbixItemKey.Parse("app.drive.discovery")];
}))
    await zabbix.DiscoveryRules.DeleteAsync(sent.ItemId!.Value);          // exercise 5.1's rule, and the items it discovered

ZabbixDiscoveryRuleId ruleId = await zabbix.DiscoveryRules.CreateAsync(hostId, "Drives", ZabbixItemType.ZabbixActive,
    ZabbixItemKey.Parse("app.drive.discovery"), rule => rule.Delay = TimeSpan.FromSeconds(30));
await zabbix.ItemPrototypes.CreateAsync(new ZabbixItemPrototypeCreateRequest(hostId, ruleId, "Drive {#DRIVE}: free",
    ZabbixItemType.ZabbixActive, ZabbixItemKey.Parse("app.drive.free[{#DRIVE}]"), ZabbixItemValueType.Unsigned)
{
    Delay = TimeSpan.FromSeconds(30),
});
```

The agent answers the prototype's items by their first parameter. Within two minutes, each drive has an item with its free
space: `await foreach (ZabbixValue value in zabbix.Hosts.ByName("web-01").EnumerateLastValuesAsync())` lists `app.drive.free[/]` and the others
with their values.

</details>

**Exercise 8.2: Test before you deploy.** Answer each of your keys without a server, and see what a key with the wrong parameters
answers.

<details>
<summary>Hint</summary>

See [Try a key without a server](#try-a-key-without-a-server).

</details>

<details>
<summary>Solution</summary>

```csharp
using System.Globalization;

ZabbixItemDictionary table = ZabbixItemDictionary.BuiltIn("web-01")
    .Add("app.version", _ => "2.4.1")
    .Add("app.drive.free", key => new DriveInfo(key[0]).AvailableFreeSpace.ToString(CultureInfo.InvariantCulture));

foreach (string key in new[] { "app.version", "app.drive.free[/]", "app.drive.free", "app.drive.free[/no/such/drive]", "app.nothing", "agent.ping" })
{
    ZabbixAgentAnswer answer = await table.AnswerAsync(ZabbixItemKey.Parse(key), TimeSpan.FromSeconds(3));
    Console.WriteLine($"{key}: {(answer.IsSupported ? answer.Value : "not supported: " + answer.Error)}");
}
```

On Linux it prints:

```text
app.version: 2.4.1
app.drive.free[/]: 54822490112
app.drive.free: not supported: index ('0') must be less than '0'. (Parameter 'index')
Actual value was 0.
app.drive.free[/no/such/drive]: not supported: Could not find the drive '/no/such/drive'. The drive might not be ready or might not be mapped.
app.nothing: not supported: This agent does not answer the key.
agent.ping: 1
```

A handler that throws answers not supported with the exception's message, which is what the server shows on the item. Check a
key's parameters yourself to give a clearer reason, as the CustomProxy sample's `SiteChecks` does with
`ZabbixAgentAnswer.NotSupported(key, reason)`.

</details>

## Check yourself

- You can answer a key with a lambda, a handler or a provider, and say when each fits.
- You know what the server sees when a key throws, and when a key isn't supported on a platform.
- You can restrict which of Zabbix's own keys an agent answers ([Bundled items](../reference/bundled-items.md#on-off-and-restricted)).

## Next

[9. Stores](09-stores.md): keep values until the server has them, across restarts.

Related:

- [Advanced guides](../guides/README.md): when to write an agent and when a proxy, with a complete solution for each.
- [Agents](07-agents.md): the active agent's schedule, upload, and sessions, the passive agent, and the push agent.
- [Plugins](#load-keys-from-plugins): item keys loaded from a folder.
- [Bundled items](../reference/bundled-items.md): Zabbix's own keys every agent answers, by family and platform.
- [PowerShell](../powershell/02-connect-and-read.md): the agent and proxy sessions.
- [Known limitations](../reference/known-limitations.md).
- The [ActiveAgent, PassiveAgent, ItemPlugin, PerfCounters, WindowsServices, WmiQueries, and LdapDirectory
  samples](../../samples/README.md).
