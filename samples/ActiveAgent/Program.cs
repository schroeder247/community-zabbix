// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

// Asks the server which active checks a host has, and answers them. Your keys sit beside Zabbix's
// own. With ZABBIX_AGENT_CONF naming a zabbix_agentd.conf or zabbix_agent2.conf, the agent takes
// its server, host name, timeouts, key rules and TLS settings from that file, as Zabbix's agent on
// the same host does. args: [host]. The host needs items of type "Zabbix agent (active)" with the
// keys app.version and app.disk.free[/]: the LabSetup sample creates them.
string host = args is [{ } named, ..] ? named : "sample-web-01";
string? server = Environment.GetEnvironmentVariable("ZABBIX_SERVER");
string? agentFile = Environment.GetEnvironmentVariable("ZABBIX_AGENT_CONF");
if (server is null && agentFile is null)
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/ActiveAgent [-- <host>]

        Set ZABBIX_SERVER to the server's trapper address (localhost on the lab), or ZABBIX_AGENT_CONF to the path of a
        zabbix_agentd.conf, whose ServerActive and Hostname the agent then uses. The host, sample-web-01 unless you name
        another, needs items of type "Zabbix agent (active)" with the keys app.version and app.disk.free[/].
        """);
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

ZabbixItemKey<string> version = new("app.version");
ZabbixItemKey<long> diskFree = new("app.disk.free");

// The agent says what goes wrong through its logger: a server that refuses the host (event 3201),
// one it can't reach.
using ILoggerFactory loggers =
    LoggerFactory.Create(logging => logging.AddSimpleConsole(console => console.SingleLine = true));

ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder(host).UseLogging(loggers);
if (agentFile is not null)
{
    IConfigurationRoot configuration = new ConfigurationBuilder()
        .AddZabbixAgentFile(agentFile, host)
        .Build();
    builder.Bind(configuration.GetSection($"Zabbix:ActiveAgents:{host}"));
}
else
{
    builder.AddServerActive(server!);
}

await using ZabbixActiveAgent agent = builder
    .AddItem(version, () => "2.4.1")
    .AddItem(diskFree, key => new DriveInfo(key[0]).AvailableFreeSpace)
    .Build();

Console.WriteLine(
    $"Answering {version} and {diskFree}[<path>] for {agent.Options.HostName} in the active checks of {agentFile ?? server}. Press Ctrl+C to stop.");

// What went well is in the agent's status: say so each time the server has taken more answers, and
// why it refused the host.
long sent = 0;
string? refusal = null;
using ITimer report = TimeProvider.System.CreateTimer(
    _ =>
    {
        ZabbixComponentStatus status = agent.Status;
        if (status.LastRefusal is { } reason && reason != refusal)
        {
            Console.WriteLine(
                $"{DateTimeOffset.Now:T} the server refused the host: {refusal = reason}");
        }
        long now = status.DeliveredCount;
        if (now > sent)
        {
            Console.WriteLine(
                $"{DateTimeOffset.Now:T} sent {now - sent} answer(s), {sent = now} in all");
        }
    },
    null,
    TimeSpan.FromSeconds(1),
    TimeSpan.FromSeconds(1));

await agent.RunAsync(stop.Token);
Console.WriteLine($"Stopped after {agent.Status.DeliveredCount} answer(s).");
return 0;
