// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
#:project ../../src/Zabbix.Agent/Zabbix.Agent.csproj
using Community.Zabbix;

// dotnet run ActiveAgent.cs -- [host]: answers app.version in the server's active checks for the host, until Enter.
// The agent only answers. The item that asks for the key is configuration on the server: an item of type
// "Zabbix agent (active)" with the key app.version, on a host of this name.
string host = args.Length > 0 ? args[0] : "lab-agent";
string server = Environment.GetEnvironmentVariable("ZABBIX_SERVER") ?? "localhost";

ZabbixItemKey<string> version = new("app.version");

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder(host)
    .AddServerActive(server)
    .AddItem(version, () => "2.4.1")
    .Build();
await agent.StartAsync();

Console.WriteLine($"Answering {version} for {host} at {server}. Press Enter to stop.");
Console.ReadLine();
