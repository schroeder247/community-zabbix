// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
#:project ../../src/Zabbix.Agent/Zabbix.Agent.csproj
using Community.Zabbix;

// dotnet run ActiveAgent.cs -- [host]: answers app.version in the server's active checks for the
// host, until Enter. The agent only answers. The item that asks for the key is configuration on the
// server: an item of type "Zabbix agent (active)" with the key app.version, on a host of this name.
// The LabSetup sample creates the default host.
string host = args.Length > 0 ? args[0] : "sample-web-01";
string server = Environment.GetEnvironmentVariable("ZABBIX_SERVER") ?? "localhost";

ZabbixItemKey<string> version = new("app.version");

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder(host)
    .AddServerActive(server)
    .AddItem(version, () => "2.4.1")
    .Build();
await agent.StartAsync();

// The agent asks the server for the host's checks at once: its status has the server's answer, or
// its refusal and why.
for (int tenths = 0; tenths < 50; tenths++)
{
    if (agent.Status is not { LastConfigured: null, LastRefusal: null })
        break;
    await Task.Delay(100);
}
Console.WriteLine(agent.Status.LastRefusal is { } refusal
    ? $"The server at {server} refused the host {host}: {refusal}"
    : $"Answering {version} for {host} at {server}.");
Console.WriteLine("Press Enter to stop.");
Console.ReadLine();
Console.WriteLine($"Stopped after {agent.Status.DeliveredCount} answer(s).");
