<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Move from Zabbix's tools

Scripts that start `zabbix_sender`, `zabbix_get` or `curl`, and a Zabbix agent with its configuration file, move to .NET one at
a time. This guide gives the order, and the checks that show nothing was lost on the way.

## Why do it this way

Move a script when starting a process per value costs you: parsing its output, quoting its arguments, losing the value when the
server is away. In a .NET program, the answer is an object and a failure is an exception.

Keep what works. A cron job with one `zabbix_sender` line gains little. Keep Zabbix's agent on a machine that needs its plugins, its
log items or its `UserParameter` scripts. An agent of the SDK is for a machine where your own application answers keys.

[Coming from Zabbix's tools](https://github.com/schroeder247/community-zabbix/wiki/Coming-from-Zabbix-tools) maps each tool's options, to PowerShell too. This page doesn't repeat it.

## How it works

```mermaid
flowchart LR
    sender["zabbix_sender"] --> wire["ZabbixWireClient"]
    get["zabbix_get"] --> wire
    raw["JSON-RPC with curl"] --> api["ZabbixClient"]
    agent["zabbix_agent2<br/>and its file"] --> active["ZabbixActiveAgent<br/>reads the same file"]
    wire & api & active --> same["Same server, same items, same keys"]
```

Nothing changes on the server, so the old tool and your program can run side by side. The exception is an agent: run one agent for a
host name at a time.

## Replace zabbix_sender and zabbix_get

```bash
dotnet add package Community.Zabbix.Wire --prerelease
```

This program sends a tab-separated file of host, key and value, then reads an item from an agent:

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!);

ZabbixValue[] values = [.. File.ReadLines("values.tsv")
    .Select(line => line.Split('\t', 3))
    .Select(part => new ZabbixValue(part[0], part[1], part[2], DateTimeOffset.UtcNow))];
ZabbixSenderResponse reply = await wire.SendAsync(values);
Console.WriteLine($"{reply.Processed} processed, {reply.Failed} failed");

ZabbixAgentAnswer load = await wire.GetAgentItemAsync("web-01", "system.cpu.load[all,avg1]");
Console.WriteLine(load.IsSupported ? load.Value : $"not supported: {load.Error}");
return reply.HasFailures ? 1 : 0;
```

- **A failed value isn't an exception.** The server answers how many it didn't take and not which, as it does to `zabbix_sender`.
- **A value isn't sent twice.** A write that may have reached the server isn't repeated, so a lost answer is your decision.
- **For values that must arrive,** use a [push agent](../sdk/07-agents.md#send-values-on-a-schedule), which keeps them until the server has
  them.

## Replace raw JSON-RPC

Move the call as it is first. Then give it types, one method at a time:

```csharp
using System.Text.Json;
using Community.Zabbix;

await using var zabbix = new ZabbixClient(Environment.GetEnvironmentVariable("ZABBIX_URL")!, Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

// The params of the old script, unchanged.
JsonElement raw = await zabbix.SendAsync(ZabbixApiMethod.HostGet, """{"output":["hostid","host"],"filter":{"status":0}}""");
Console.WriteLine($"{raw.GetArrayLength()} hosts");

// The same call with types.
IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled).ToListAsync();
Console.WriteLine($"{hosts.Count} hosts");
```

The client sends the token in the `Authorization` header, retries a read, and throws `ZabbixApiException` for an error the old
script had to look for in the answer. If the script logs in with `user.login`, [create a token](least-privilege-automation.md)
for it instead.

## Replace an agent

### Check the keys

First find out which of the host's keys an agent of the SDK answers under the file's key rules. Run this on the agent's machine. It
doesn't touch the running agent:

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
dotnet add package Community.Zabbix.Agent --prerelease
dotnet add package Microsoft.Extensions.Configuration
```

```csharp
using Community.Zabbix;
using Microsoft.Extensions.Configuration;

const string path = "/etc/zabbix/zabbix_agent2.conf";
IConfiguration file = new ConfigurationBuilder().AddZabbixAgentFile(path, "web").Build();
string row = file["Zabbix:ActiveAgents:web:HostName"] is null ? "Zabbix:PassiveAgents:web" : "Zabbix:ActiveAgents:web";
string hostName = file[$"{row}:HostName"]!;

ZabbixItemDictionary answers = ZabbixItemDictionary.BuiltIn(hostName);
answers.KeyRules = ZabbixKeyRules.Parse(file.GetSection($"{row}:KeyRules").GetChildren().Select(rule => rule.Value!));

await using var zabbix = new ZabbixClient(Environment.GetEnvironmentVariable("ZABBIX_URL")!, Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);
ZabbixHost host = await zabbix.Hosts.GetByNameAsync(hostName);
IReadOnlyList<ZabbixItem> items = await zabbix.Items
    .Where(i => i.HostId == host.HostId!.Value && i.Type.In(ZabbixItemType.Zabbix, ZabbixItemType.ZabbixActive))
    .ToListAsync();
foreach (ZabbixItem item in items)
{
    ZabbixAgentAnswer answer = await answers.AnswerAsync(item.Key!.Value, TimeSpan.FromSeconds(3));
    if (!answer.IsSupported) Console.WriteLine($"{item.Key}: {answer.Error}");
}
```

It prints the keys you must answer yourself, give up, or leave to Zabbix's agent. The API returns a key with its user macros as they
are, so check a key that holds `{$…}` by hand.

### Start from the same file

```bash
dotnet add package Community.Zabbix.Proxy --prerelease        # the passive agent
dotnet add package Microsoft.Extensions.Hosting
```

```csharp
using Community.Zabbix;
using Microsoft.Extensions.Hosting;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Configuration.AddZabbixAgentFile("/etc/zabbix/zabbix_agent2.conf", "web");
builder.AddZabbixPassiveAgents();                                          // when the file sets Server
builder.AddZabbixActiveAgent("web")                                        // the file must set ServerActive
    .AddItem(new ZabbixItemKey<string>("app.version"), () => "2.4.1")      // was a UserParameter
    .UseFileStore("/var/lib/web-agent");                                   // was EnablePersistentBuffer
await builder.Build().RunAsync();
```

[Chapter 7's table](../sdk/07-agents.md#start-from-zabbixs-agent-configuration-file) says what happens to every parameter. Check these:

| In the file | What happens |
| --- | --- |
| `AllowKey`, `DenyKey` | Read in the file's order. The first rule that matches decides |
| `AllowKeyRegexp`, `DenyKeyRegexp` | Refused, and the program doesn't start. Rewrite them as wildcard rules |
| `EnableRemoteCommands=1`, `AllowKey=system.run[*]` | The key is allowed and still does nothing: you must answer `system.run` with an `AddItem` of your own |
| `UserParameter`, `Alias`, `Plugins.*` | Not read, and nothing warns you. Each needs an `AddItem` or a [plugin](ship-agent-plugins.md) |
| `Hostname` with several names | Refused. Run one agent per name |
| `TLSPSKFile`, `TLSCertFile` and the other TLS files | Read, so your program's account needs access to them |

### Cut over

1. Stop Zabbix's agent: `systemctl disable --now zabbix-agent2`. Both agents need the same port and speak for the same host.
2. Start your program.
3. Read *Monitoring > Latest data* for the host after the longest item interval. Filter by *Not supported* under
   *Data collection > Items*.
4. To go back, stop your program and run `systemctl enable --now zabbix-agent2`. The file didn't change.

## See it work

The first program prints the server's count, as `zabbix_sender` does:

```text
2 processed, 0 failed
0.42
```

The key check prints one line for each key without an answer, and nothing when every key has one. After the cut-over, the host's
items show fresh values, and its history continues under the same items.

## Before production

- **Move one machine of each kind first,** and leave it for a day.
- **Keep the key rules in the file** as long as two agents may read it. A rule added with `DenyKey` in code comes after the file's, so
  an earlier `AllowKey` in the file wins.
- **Run as an account of your own,** not as root, and give it the files its keys read.
- **Deploy it as a service**: [Run a service in production](run-in-production.md) has the shutdown, health and alerts.

## Clean up

Remove the old agent's package when you no longer need the way back. Copy its configuration file and its key file first, because
your program reads them.

Next: [Ship agent plugins](ship-agent-plugins.md), for what `UserParameter` did.

Related: [From Python](from-python-to-csharp-and-powershell.md) · [Bundled items](../reference/bundled-items.md) ·
[The wire client](../sdk/05-wire-client.md)
