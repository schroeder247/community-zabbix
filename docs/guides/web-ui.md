<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Manage agents and proxies on a web page

The SDK's agents and proxies are objects in your program, so your program can also be their console: a page that sets them up, changes
them while they run, and shows what they do. This guide explains the design of a sample you can run and change,
[BlazorConsole](https://github.com/schroeder247/community-zabbix/tree/main/samples/BlazorConsole).

## Why do it this way

Zabbix's frontend manages the server's side: which hosts and proxies exist, and which items they have. It can't start your agent, change
the port it listens on, or say why it isn't connected. That's what this page is for:

- An engineer at a site sees whether the proxy there works, with no access to the server.
- A person adds an agent for one more application without editing a file or restarting the service that runs the others.
- Whoever writes a new item reads it on the page, before the server has a host for it.

Don't build one for a single agent whose settings never change. Its configuration file, its log and a
[health check](../sdk/07-agents.md#add-a-health-check) are enough. Don't show history either: Zabbix and Grafana do that.

## How it works

One process holds the page and everything it manages. Blazor's interactive server mode runs the page's C# in that process, so a page
reads the agent object itself, and there's no protocol between them.

```mermaid
flowchart LR
    browser["Browser"] --> page["The page"]
    subgraph process["Your application"]
        page --> manager["The list of agents and proxies"]
        manager --> agents["Agents"]
        manager --> proxies["Proxies"]
    end
    agents --> server["Zabbix server"]
    proxies --> server
```

This is also the limit of the design. The page manages the agents and proxies of its own process. Zabbix's own agents, and SDK agents in
other processes, offer no way to start or change them from outside. For several machines, run the application on each.

### Choose the kind

| Kind | Who connects | Give it |
| --- | --- | --- |
| `ZabbixActiveAgent` | The agent, to ask for its items and send values | The server |
| `ZabbixPassiveAgent` | The server, to poll | A port, and who may poll |
| `ZabbixPushAgent` | The agent, to send what your code reads | The server, and a schedule |
| `ZabbixActiveProxy` | The proxy, to fetch its configuration and send values | The server, a port, and who may connect |
| `ZabbixPassiveProxy` | The server, to bring the configuration and fetch values | A port, who may connect, and the server's version |

## Treat all five alike

Every agent and proxy is a `ZabbixComponent`: it has a name, starts and stops. One list holds them all, and only the code that builds
one needs to know its kind:

```csharp
using System.Net;
using Community.Zabbix;

string server = Environment.GetEnvironmentVariable("ZABBIX_SERVER")!;

List<ZabbixComponent> running =
[
    ZabbixActiveAgent.CreateBuilder("sample-web-01")
        .AddServerActive(server)
        .AddItem("app.version", _ => "2.4.1")
        .Build(),
    ZabbixActiveProxy.CreateBuilder("sample_site")
        .WithServer(server)
        .ListenLocalhost(10052)
        .AllowPeer(IPAddress.Loopback)
        .Build(),
];
foreach (ZabbixComponent component in running)
    await component.StartAsync();

await Task.Delay(TimeSpan.FromSeconds(10));
foreach (ZabbixComponent component in running)
    Console.WriteLine($"{component.Name}: {StateOf(component)}");

foreach (ZabbixComponent component in running)
    await component.DisposeAsync();

static string StateOf(ZabbixComponent component)
{
    ZabbixComponentStatus? status = component switch
    {
        ZabbixActiveAgent agent => agent.Status,
        ZabbixActiveProxy proxy => proxy.Status,
        _ => null,
    };
    return status switch
    {
        null => "running",
        { Fault: { } fault } => fault.Message,
        { LastRefusal: { } reason } => $"refused: {reason}",
        { LastConfigured: null } => "waiting for the server",
        _ => $"{status.DeliveredCount} values delivered",
    };
}
```

**Show the server's own words.** `LastRefusal` says why the server turned an agent or proxy down, such as a host it doesn't know. It
tells a person more than "not connected".

**Know what each kind can't say.** A passive agent never learns whether the server was satisfied, so its page shows the answers it gave.
A passive proxy asks for no configuration, so its `LastConfigured` stays `null`: read its `Configuration` instead.

## Change one while it runs

Settings are fixed when an agent or a proxy is built, so new settings mean a new one. The order of the steps decides what a typing
mistake costs:

1. Build the next one. The SDK checks the settings here and says what's wrong, while the old one still runs.
2. Stop the old one, which frees its port. A proxy first sends what it holds.
3. Start the next one. If its port is taken, start the old settings again.
4. Save the settings, once they work.

`ManagedComponent` in the sample does this, for one agent or proxy at a time: the others never notice.

## Read an item on request

An agent's `Items` answers a key as a server's request would, with the same rules and the same time limit. The table is live, so you can
also replace an answer with one that takes a note first, and the page can list what the agent read:

```csharp
using System.Net;
using Community.Zabbix;

await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder("sample-passive-01")
    .AllowPeer(IPAddress.Loopback)
    .AddItem("app.disk.free", key => new DriveInfo(key[0]).AvailableFreeSpace)
    .Build();

var answer = agent.Items["app.disk.free"];
agent.Items["app.disk.free"] = async (key, cancellationToken) =>
{
    ZabbixAgentAnswer given = await answer(key, cancellationToken);
    Console.WriteLine($"{key} = {given.Value ?? given.Error}");
    return given;
};

ZabbixAgentAnswer now = await agent.Items.AnswerAsync(
    ZabbixItemKey.Parse("app.disk.free[/]"),
    TimeSpan.FromSeconds(10),
    CancellationToken.None);
Console.WriteLine(now.IsSupported);
```

## List what a proxy takes in

A proxy's values come from agents and senders, through its store. Wrap the rule by which the store takes them:

```csharp
using Community.Zabbix;

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("sample_site")
    .WithServer(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!)
    .UseStore(context => new ZabbixMemoryStore<ZabbixValue>(
        context.Policy with
        {
            Admit = value =>
            {
                if (context.Policy.Admit?.Invoke(value) == false)
                    return false; // the proxy's own rule comes first
                Console.WriteLine($"{value.HostName} {value.Key} = {value.Value}");
                return true;
            },
        },
        context.LoggerFactory,
        context.TimeProvider,
        context.MeterFactory))
    .Build();
```

The rule runs for every value, so keep it quick: note the value, and let the page read your notes once a second.

## See it work

Create LabSetup's objects, start the application, and open `http://localhost:5011`:

```bash
dotnet run --project samples/LabSetup -- --address 172.18.0.1
dotnet run --project samples/BlazorConsole
```

Stop `sample_site`, and start it again. Give it a name the server doesn't know, and read the refusal. Then add a push agent named
`sample-push-01`, and watch its values arrive. The sample was run against Zabbix 7.0.33, with all five kinds.

## Before production

- **Keep the page on its own machine**, as the sample does, until it has a sign-in and HTTPS. Whoever opens it can open ports and read
  items there.
- **Keep keys off the page.** The sample takes each pre-shared key from the environment, and shows only what isn't secret.
- **Refuse the keys you don't need.** An agent answers Zabbix's own keys too, unless you turn them off or deny them with `DenyKey`.
- **Bound every list.** The sample keeps the newest 200 values and log lines of each agent and proxy.
- **Put the values on disk** if losing them at a crash matters ([Stores](../sdk/09-stores.md)).

## Clean up

This guide's programs change nothing on the server's configuration. Delete LabSetup's objects with
`dotnet run --project samples/LabSetup -- --cleanup`.

Next: the chapters behind this guide, [Agents](../sdk/07-agents.md) and [Proxies](../sdk/11-proxies.md).
