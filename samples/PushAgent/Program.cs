// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Microsoft.Extensions.Logging;

// Samples a value every 30 seconds and sends it to a trapper item, keeping it until the server has
// it. With --keep, the values that wait also survive a restart of this program.
// args: [--keep] [host]. The host needs a trapper item with the key app.memory: the LabSetup sample
// creates both.
bool keep = args.Contains("--keep");
string host = args.FirstOrDefault(arg => arg != "--keep") ?? "sample-web-01";
if (Environment.GetEnvironmentVariable("ZABBIX_SERVER") is not { } server)
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/PushAgent [-- [--keep] [<host>]]

        Set ZABBIX_SERVER to the server's trapper address (localhost on the lab). The host, sample-web-01 unless you
        name another, needs a trapper item with the key app.memory. With --keep, values that wait for the server survive a
        restart of this program.
        """);
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

ZabbixItemKey<long> memory = new("app.memory");

// The agent says what goes wrong through its logger: a value the server refused (event 1002), a
// server it can't reach.
using ILoggerFactory loggers =
    LoggerFactory.Create(logging => logging.AddSimpleConsole(console => console.SingleLine = true));

ZabbixPushAgentBuilder builder = ZabbixPushAgent.CreateBuilder(host)
    .AddServerActive(server)
    .UseLogging(loggers)
    .AddPoll(memory, TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false));

if (keep)
{
    // The hybrid store holds values in memory and saves them here when they pile up and at a clean
    // stop. What only memory held is lost when the process is killed: UseFileStore, which writes
    // every value to disk, loses nothing then. A service names a directory of its own; this one is
    // beside the program, and a clean build deletes it.
    string directory = Path.Combine(AppContext.BaseDirectory, "buffer");
    builder.UseHybridStore(directory);
    Console.WriteLine($"Keeping unsent values in {directory}.");
}

await using ZabbixPushAgent agent = builder.Build();

Console.WriteLine(
    $"Sending {memory} for {host} to {server} every 30 seconds. Press Ctrl+C to stop.");

// What went well is in the agent's status: say so each time the server has answered for more
// values.
long sent = 0;
using ITimer report = TimeProvider.System.CreateTimer(
    _ =>
    {
        long now = agent.Status.DeliveredCount;
        if (now > sent)
        {
            Console.WriteLine(
                $"{DateTimeOffset.Now:T} sent {now - sent} value(s), {sent = now} in all");
        }
    },
    null,
    TimeSpan.FromSeconds(1),
    TimeSpan.FromSeconds(1));

await agent.RunAsync(stop.Token);
Console.WriteLine($"Stopped after {agent.Status.DeliveredCount} value(s).");
return 0;
