// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
#:project ../../src/Zabbix.Agent/Zabbix.Agent.csproj
#:project ../../src/Zabbix.Agent.Plugins/Zabbix.Agent.Plugins.csproj
using Community.Zabbix;

// dotnet run LoadPlugin.cs -- <plugins folder> <plugin> [key]: loads a plugin into an agent, as an
// agent loads it at its start, and asks the agent for one of the plugin's keys. The plugin is its
// project's `dotnet publish` output, in a folder named after it inside the plugins folder:
// <plugins folder>/<plugin>/<plugin>.dll.
if (args.Length is < 2 or > 3)
{
    await Console.Error.WriteLineAsync(
        "Usage: dotnet run LoadPlugin.cs -- <plugins folder> <plugin> [<key>]");
    return 2;
}

string folder = Path.GetFullPath(args[0]);
string plugin = args[1];
if (!File.Exists(Path.Combine(folder, plugin, plugin + ".dll")))
{
    await Console.Error.WriteLineAsync($"""
        {Path.Combine(folder, plugin, plugin + ".dll")} doesn't exist. Publish the plugin's project into a folder named after it:
          dotnet publish <the plugin's project> -o {Path.Combine(args[0], plugin)}
        """);
    return 1;
}

// The agent is built and never started: it connects to no server, and its items answer all the
// same.
await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("sample-web-01")
    .AddServerActive("localhost")
    .AddPlugins(new ZabbixPluginOptions { Path = folder, Assemblies = { plugin } })
    .Build();
Console.WriteLine($"Loaded {plugin} from {folder}");

if (args is [_, _, { } key])
{
    ZabbixAgentAnswer answer = await agent.Items.AnswerAsync(
        ZabbixItemKey.Parse(key),
        TimeSpan.FromSeconds(3));
    Console.WriteLine(
        answer.IsSupported ? $"{key}: {answer.Value}" : $"{key} is not supported: {answer.Error}");
    return answer.IsSupported ? 0 : 1;
}

return 0;
