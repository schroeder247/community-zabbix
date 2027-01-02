<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# ItemPlugin

A plugin an agent loads from a folder, and the item provider inside it, which answers the key `app.uptime`. This is a library,
not a program: it starts at `ZabbixPluginEntry`, and an agent whose application references `Community.Zabbix.Agent.Plugins`
loads it.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- No Zabbix server.

## Run it

A plugin is its project's `dotnet publish` output, in a subfolder named after it, so publish it to one. A build's output folder
isn't named after the plugin, and doesn't load. Then load it with the single-file program
[LoadPlugin.cs](../SingleFile/README.md), which builds an agent with the plugin and asks it for a key:

```bash
dotnet publish samples/ItemPlugin -o ~/zabbix-plugins/ItemPlugin
dotnet run samples/SingleFile/LoadPlugin.cs -- ~/zabbix-plugins ItemPlugin app.uptime
```

## Expected output

```text
Loaded ItemPlugin from /root/zabbix-plugins
app.uptime: 0
```

The first line names the folder with its full path, here the home directory of the user `root`, and the value is the seconds
since the plugin loaded. The published folder holds the plugin alone, `ItemPlugin.dll` with its `.deps.json`, `.pdb` and `.xml`:
the project references `Community.Zabbix.Abstractions` with `Private="false"` and `ExcludeAssets="runtime"`, since the agent
that loads the plugin brings that assembly. A plugin of your own references the package the same way, as
[Publish a plugin to the folder](../../docs/sdk/08-custom-items.md#publish-a-plugin-to-the-folder) shows.

## On the server

Nothing: the sample doesn't connect to a server. An agent that loads the plugin answers `app.uptime` for a host that has an item
with that key.

## Clean up

Delete the folder `~/zabbix-plugins`.

## Load it in an agent of your own

An agent names the folder above the plugin's, and the plugin:

```csharp
using Community.Zabbix;

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive("zabbix.example")
    .AddPlugins(new ZabbixPluginOptions
    {
        Path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "zabbix-plugins"),
        Assemblies = { "ItemPlugin" },
    })
    .Build();
await agent.StartAsync();

ZabbixAgentAnswer answer = await agent.Items.AnswerAsync(
    ZabbixItemKey.Parse("app.uptime"),
    TimeSpan.FromSeconds(3));
// app.uptime: 0, the seconds since the plugin loaded
Console.WriteLine($"app.uptime: {answer.Value}");
```

## Read next

[Load keys from plugins](../../docs/sdk/08-custom-items.md#load-keys-from-plugins) explains what this sample uses. The
[samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
