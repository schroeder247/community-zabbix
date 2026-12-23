// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using Community.Zabbix;
using Microsoft.Extensions.Diagnostics.HealthChecks;

// A push agent with a poll and the host's health reports, registered through the host builder's door in a host that
// validates its container as it is built (the Development environment), started, asked for its health and stopped, then
// what the process ran on. Its server is a loopback port nothing listens on, so nothing leaves the machine. The first
// argument is the version tools/Test-ZbxPackages.ps1 packed.
string packed = args.Length == 1 ? args[0] : throw new ArgumentException("usage: Zabbix.PackageSmoke.Worker <packed version>");

HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
builder.AddZabbixPushAgent("web-01")
    .AddServerActive(new DnsEndPoint("127.0.0.1", ClosedPort()))
    .AddPoll(new ZabbixItemKey<long>("app.busy"), TimeSpan.FromSeconds(1), () => 1)
    .AddHealthReports();
builder.Services.AddHealthChecks().AddZabbixPushAgent("web-01");

using (IHost host = builder.Build())
{
    await host.StartAsync();
    Graph.Check(host.Services.GetRequiredKeyedService<ZabbixPushAgent>("web-01").Status.StartedAt is not null, "the push agent started with the host");
    HealthReport health = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
    Graph.Check(health.Entries.Count > 0, $"the host's health checks ran ({health.Status})");
    await host.StopAsync();
}

return Graph.Report(packed);

// A port the system gave a listener that is closed again: a send to it is refused.
static int ClosedPort()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    return ((IPEndPoint)listener.LocalEndpoint).Port;
}
