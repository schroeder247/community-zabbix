<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Ship agent plugins

One agent program runs on all your machines, and each team adds its own item keys without rebuilding it. This guide takes a
plugin from its first key to a second version and back.

## Why do it this way

| Your keys | Use |
| --- | --- |
| Belong to one application | [`AddItem`](../sdk/08-custom-items.md#answer-a-key-with-a-handler) in that application |
| Are shared by applications you build | A library with an [item provider](../sdk/08-custom-items.md#ship-a-set-of-keys-as-a-provider) |
| Have a release schedule of their own, apart from the agent's | A plugin |

A plugin costs you a check at every start and a restart at every upgrade. It runs in the agent's process, with the agent's
rights, so load only code you would run as the agent. It rules out Native AOT.

## How it works

```mermaid
flowchart TD
    settings["appsettings.json<br/>Path: releases/2.0.0"] --> agent["Your agent"]
    agent -- "loads at start" --> second
    subgraph releases["/opt/zabbix-dotnet/releases"]
        first["1.0.0/Spool/Spool.dll"]
        second["2.0.0/Spool/Spool.dll"]
    end
```

The agent loads `<Path>/<Name>/<Name>.dll` for each plugin its configuration lists. It can't unload one, so an upgrade is
another folder, a changed `Path` and a restart. The release before stays on disk, and going back is the same step.

## Write the plugin

```bash
dotnet new classlib -n Spool
```

`Spool.csproj` needs the abstractions to compile, and must not ship them, because the agent brings its own:

```xml
<ItemGroup>
  <PackageReference Include="Community.Zabbix.Abstractions" Version="1.0.0-rc.1" ExcludeAssets="runtime" />
</ItemGroup>
```

Target the .NET version the agent runs on, or an earlier one. The plugin counts the files in a folder, and reports its own version:

```csharp
using System.Globalization;
using Community.Zabbix;
using Microsoft.Extensions.Configuration;

[assembly: ZabbixPlugin(typeof(SpoolPlugin))]

public sealed class SpoolPlugin : ZabbixPluginEntry
{
    public override void Register(IZabbixItemsBuilder items, IConfiguration section)
        => items.AddItems(
            new SpoolItems(
                section["Folder"]
                    ?? throw new InvalidOperationException("Set the plugin's Folder.")));
}

public sealed class SpoolItems(string folder) : ZabbixItemProvider
{
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
    [
        new("spool.files", "Files waiting in the spool folder"),
        new("spool.version", "The plugin's version"),
    ];

    public override ValueTask<ZabbixAgentAnswer> GetValueAsync(
        ZabbixItemKey key,
        CancellationToken cancellationToken = default)
    {
        string value = key.Name == "spool.version"
            ? typeof(SpoolItems).Assembly.GetName().Version!.ToString(3)
            : Directory.EnumerateFiles(folder).Count().ToString(CultureInfo.InvariantCulture);
        return ValueTask.FromResult(ZabbixAgentAnswer.Supported(key, value));
    }
}
```

- **A missing setting throws at start,** so a bad release stops the agent at once, where you see it.
- **A missing folder throws in the check.** The item turns not supported, and the other keys go on.
- **Checks run at the same time,** so a provider must be safe to call from several threads.

## Publish a version

```bash
dotnet publish Spool -c Release -p:Version=1.0.0 -o /opt/zabbix-dotnet/releases/1.0.0/Spool
chown -R root:root /opt/zabbix-dotnet && chmod -R go-w /opt/zabbix-dotnet
```

On Linux and macOS, the agent refuses a plugin that another account could replace. Every file and every folder above it must
belong to root or to the agent's account, with no write access for others. On Windows nothing checks that, so set the folder's
access list yourself.

Choose the version for the people who own the items: a key removed or renamed, or a value in another unit, is a major version.

## Load it

The agent's project, made with `dotnet new worker`, needs the loader:

```bash
dotnet add package Community.Zabbix.Agent.Plugins --prerelease
```

```json
{
  "Zabbix": {
    "ActiveAgents": {
      "web": {
        "HostName": "web-01",
        "ServerActive": "zbx-server-01",
        "Plugins": {
          "Path": "/opt/zabbix-dotnet/releases/1.0.0",
          "Assemblies": [ "Spool" ],
          "Spool": { "Folder": "/var/spool/orders" }
        }
      }
    }
  }
}
```

```csharp
using Community.Zabbix;
using Microsoft.Extensions.Hosting;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.AddZabbixActiveAgent("web")
    .AddPlugins(builder.Configuration.GetSection("Zabbix:ActiveAgents:web:Plugins"));
await builder.Build().RunAsync();
```

`AddZabbixActiveAgent` doesn't read `Plugins` itself. Give the host two items of type *Zabbix agent (active)*, `spool.files` and
`spool.version`, the second with the value type *Character*.

## Upgrade and go back

1. Publish the next version beside the first, to `releases/2.0.0/Spool`.
2. Try it before the agent does. From a clone of this repository, [LoadPlugin.cs](https://github.com/schroeder247/community-zabbix/blob/main/samples/SingleFile/README.md) loads a plugin and
   asks it for a key. It passes no settings, so it suits a plugin that needs none. For one that does, start the agent on a test host.
3. Change `Path`, and restart the agent.
4. If it's wrong, change `Path` back and restart.

`Path` holds every plugin of a release, so copy the others into the folder too. An agent that lists two plugins finds both under
one `Path`.

## Know what is isolated

| | Isolated? |
| --- | --- |
| A plugin's own packages | Yes. Two plugins can use different versions of one |
| `Community.Zabbix.*` and the `Microsoft.Extensions` abstractions | No. The agent's copies are used. A plugin built against a later major version of the abstractions is refused |
| An exception in a check | Yes. That item turns not supported |
| A crash on a thread of its own, its memory, its rights | No. They're the agent's |

Put code you don't trust that far in a process of its own, with [the wire client](../sdk/05-wire-client.md).

## See it work

Ask the agent which release it runs. *Monitoring > Latest data* shows `spool.version` with `1.0.0`, and `2.0.0` after the upgrade.
A plugin that doesn't load stops the start with an `InvalidOperationException` that names the plugin and the reason
([Handle a plugin that won't load](../sdk/08-custom-items.md#handle-a-plugin-that-wont-load)).

## Before production

- **Publish in your pipeline and copy the folder.** Don't build on the machines.
- **Keep two releases,** the running one and the one before.
- **Raise one machine first,** and compare `spool.version` across the hosts.
- **Keep settings in the agent's configuration,** not in the plugin's folder, so an upgrade doesn't touch them. Secrets go
  [somewhere else again](secrets-and-rotation.md).
- **Buffer the restart** with `UseHybridStore`, so that values not yet sent outlive it.

## Clean up

Take the plugin out of `Assemblies`, restart the agent, and delete its folders. Delete the items on the server too, or they turn not
supported.

Related: [Load keys from plugins](../sdk/08-custom-items.md#load-keys-from-plugins) ·
[The ItemPlugin sample](https://github.com/schroeder247/community-zabbix/blob/main/samples/ItemPlugin/README.md) · [Move from Zabbix's tools](move-from-zabbix-tools.md)
