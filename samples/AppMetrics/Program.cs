// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix;
using Microsoft.Extensions.Logging;

// Answers the server's active checks on the application's own metrics: a histogram of how long an
// order takes, its statistics as item keys (orders.duration.p95[eu]), discovery rows for its series
// (dotnet.meter.discovery[Orders]), and a discovery item of the application's own
// (orders.queue.discovery). On the server, the host's items are of type "Zabbix agent (active)",
// with an update interval of one minute, the agent's Meters.Interval. args: [host]. The LabSetup
// sample creates the default host with its four items.
string host = args is [{ } named, ..] ? named : "sample-orders-01";
if (Environment.GetEnvironmentVariable("ZABBIX_SERVER") is not { } server)
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/AppMetrics [-- <host>]

        Set ZABBIX_SERVER to the server's trapper address (localhost on the lab). The host, sample-orders-01 unless you
        name another, needs items of type "Zabbix agent (active)" with the keys orders.duration.p95[eu],
        orders.duration.count[eu], dotnet.meter.discovery[Orders] and orders.queue.discovery.
        """);
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

using Meter meter = new("Orders");
Histogram<double> duration = meter.CreateHistogram(
    "orders.duration",
    "s",
    "How long an order takes.",
    null,
    new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2.5] });
string[] queues = ["orders", "refunds"];
ZabbixItemKey<ZabbixDiscovery> queueDiscovery = new("orders.queue.discovery");

// The agent says what goes wrong through its logger: a server that refuses the host (event 3201),
// one it can't reach.
using ILoggerFactory loggers =
    LoggerFactory.Create(logging => logging.AddSimpleConsole(console => console.SingleLine = true));

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder(host)
    .AddServerActive(server)
    .UseLogging(loggers)
    .AddMeter("Orders")
    .ConfigureMeters(meters =>
    {
        meters.Interval = TimeSpan.FromMinutes(1);
        meters.Instruments["orders.duration"] = new ZabbixInstrumentOptions { Tags = { "region" } };
    })
    .AddItem(queueDiscovery, () => ZabbixDiscovery.Create(queues, queue => [("QUEUE", queue)]))
    .Build();

// The application records as it works; here a stand-in records an order every second.
double[] seconds = [0.04, 0.08, 0.2, 0.3, 0.7];
int recorded = 0;
using ITimer orders = TimeProvider.System.CreateTimer(
    _ => duration.Record(
        seconds[Interlocked.Increment(ref recorded) % seconds.Length],
        new KeyValuePair<string, object?>("region", "eu")),
    null,
    TimeSpan.Zero,
    TimeSpan.FromSeconds(1));

Console.WriteLine(
    $"Answering the meter Orders and {queueDiscovery} for {host} in the active checks of {server}. Press Ctrl+C to stop.");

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
