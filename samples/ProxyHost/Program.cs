// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Threading.Channels;
using Community.Zabbix;

// A site's worker, each part registered by its door on the host builder and set up from appsettings.json: an active proxy for
// the site's agents, and an intake listener whose values a wire client sends on to the server. The proxy's row is "sample_site",
// which is also the proxy's name on the server. `dotnet run` starts the application in the Development environment
// (Properties/launchSettings.json), where appsettings.Development.json names the lab server.
HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.AddZabbixActiveProxy("sample_site");                 // Zabbix:Proxies:sample_site, then ConnectionStrings:sample_site

Channel<ZabbixValue> intake = Channel.CreateBounded<ZabbixValue>(10_000);
builder.AddZabbixListener("intake")                          // Zabbix:Listeners:intake
    .OnRequest(new ZabbixTrapper(intake.Writer).Handler);
builder.AddZabbixWireClient("upstream");                     // Zabbix:WireClients:upstream, then ConnectionStrings:upstream
builder.Services.AddSingleton(intake.Reader);
builder.Services.AddHostedService<Forwarder>();

builder.Services.AddHealthChecks()
    .AddZabbixActiveProxy("sample_site")
    .AddZabbixListener("intake");

await builder.Build().RunAsync();

/// <summary>
/// Sends what the intake listener took on to the server through the SDK's send loop: up to 250 values a frame, a batch the
/// server didn't answer sent again until it does, a value the server refused counted and logged without losing the rest.
/// </summary>
internal sealed class Forwarder(ChannelReader<ZabbixValue> intake, [FromKeyedServices("upstream")] ZabbixWireClient upstream, ILogger<Forwarder> logger)
    : BackgroundService
{
    // The loop ends the reading itself when the host stops, after it takes what the channel already holds, so the stream
    // gets no token of its own.
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => upstream.DrainAsync(intake.ReadAllAsync(CancellationToken.None), new ZabbixSendLoopContext { Logger = logger }, stoppingToken);
}
