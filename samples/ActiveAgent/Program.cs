// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Microsoft.Extensions.Configuration;

// Asks the server which active checks a host has, and answers them. Your keys sit beside Zabbix's own. With
// ZABBIX_AGENT_CONF naming a zabbix_agentd.conf or zabbix_agent2.conf, the agent takes its server, host name, timeouts, key
// rules and TLS settings from that file, as Zabbix's agent on the same host does.
string server = Environment.GetEnvironmentVariable("ZABBIX_SERVER") ?? "zbx-server-01";
string? agentFile = Environment.GetEnvironmentVariable("ZABBIX_AGENT_CONF");

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

ZabbixItemKey<string> version = new("app.version");
ZabbixItemKey<long> diskFree = new("app.disk.free");

ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder("web-01");
if (agentFile is not null)
{
    IConfigurationRoot configuration = new ConfigurationBuilder().AddZabbixAgentFile(agentFile, "web-01").Build();
    builder.Bind(configuration.GetSection("Zabbix:ActiveAgents:web-01"));
}
else
{
    builder.AddServerActive(server);
}

await using ZabbixActiveAgent agent = builder
    .AddItem(version, () => "2.4.1")
    .AddItem(diskFree, key => new DriveInfo(key[0]).AvailableFreeSpace)
    .Build();

await agent.RunAsync(stop.Token);
