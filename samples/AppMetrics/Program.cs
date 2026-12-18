// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix;

// Answers the server's active checks on the application's own metrics: a histogram of how long an order takes, its
// statistics as item keys (orders.duration.p95[eu]), discovery rows for its series (dotnet.meter.discovery[Orders]), and a
// discovery item of the application's own (orders.queue.discovery). On the server, web-01's items are of type
// "Zabbix agent (active)", with an update interval of one minute, the agent's Meters.Interval.
string server = Environment.GetEnvironmentVariable("ZABBIX_SERVER") ?? "zbx-server-01";

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

using Meter meter = new("Orders");
Histogram<double> duration = meter.CreateHistogram("orders.duration", "s", "How long an order takes.", null,
    new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2.5] });
string[] queues = ["orders", "refunds"];
ZabbixItemKey<ZabbixDiscovery> queueDiscovery = new("orders.queue.discovery");

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
    .AddServerActive(server)
    .AddMeter("Orders")
    .ConfigureMeters(meters =>
    {
        meters.Interval = TimeSpan.FromMinutes(1);
        meters.Instruments["orders.duration"] = new ZabbixInstrumentOptions { Tags = { "region" } };
    })
    .AddItem(queueDiscovery, () => ZabbixDiscovery.Create(queues, queue => [("{#QUEUE}", queue)]))
    .Build();

// The application records as it works; here a stand-in records an order every second.
double[] seconds = [0.04, 0.08, 0.2, 0.3, 0.7];
int recorded = 0;
using ITimer orders = TimeProvider.System.CreateTimer(
    _ => duration.Record(seconds[Interlocked.Increment(ref recorded) % seconds.Length], new KeyValuePair<string, object?>("region", "eu")),
    null, TimeSpan.Zero, TimeSpan.FromSeconds(1));

await agent.RunAsync(stop.Token);
