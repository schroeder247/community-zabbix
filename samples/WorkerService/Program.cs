// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using OpenTelemetry;

// The same pieces in an application with a host: named API clients and a hosted agent, bound from
// configuration. The Metrics section of appsettings.json enables the runtime's meter for the agent,
// which answers its instruments' keys. The agent's row is "worker", and its HostName the host it
// answers for. `dotnet run` starts the application in the Development environment
// (Properties/launchSettings.json), where appsettings.Development.json names the lab server.
ZabbixItemKey<string> version = new("app.version");

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
if (string.IsNullOrEmpty(builder.Configuration["Zabbix:Clients:prod:ApiToken"]))
{
    // A secret stays out of appsettings.json: it comes from the environment, user secrets, or a
    // vault.
    await Console.Error.WriteLineAsync("""
        The API client "prod" has no token. Set it in the environment and start again:

          export Zabbix__Clients__prod__ApiToken="$ZABBIX_API_TOKEN"        (bash, zsh)
          $env:Zabbix__Clients__prod__ApiToken = $env:ZABBIX_API_TOKEN      (PowerShell)
        """);
    return 2;
}

builder.Services.AddZabbixClients(builder.Configuration);
builder.Services.AddZabbixAgents(builder.Configuration);
builder.Services.AddZabbixActiveAgent("worker") // the agent the configuration declares: its items
    .AddItem(version, () => "2.4.1");
builder.Services.AddHealthChecks().AddZabbixActiveAgent("worker"); // and its health check
builder.Services.AddHostedService<Inventory>();

// The SDK's traces and metrics go to an OpenTelemetry collector when the environment names one. The
// exporter reads this variable and the other OTEL_* ones itself; without it, it would try a
// collector on this machine for as long as it runs.
if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    builder.Services.AddOpenTelemetry()
        .WithTracing(tracing => tracing.AddSource(ZabbixTelemetryNames.Subscription))
        .WithMetrics(metrics => metrics.AddMeter(ZabbixTelemetryNames.Subscription))
        .UseOtlpExporter();
}

await builder.Build().RunAsync();
return 0;

internal sealed partial class Inventory(
    IZabbixClientFactory clients,
    IConfiguration configuration,
    ILogger<Inventory> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ZabbixClient zabbix = clients.CreateClient("prod");
        string? endpoint = configuration["Zabbix:Clients:prod:Endpoint"];
        try
        {
            IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.ListAsync(stoppingToken);
            LogHosts(logger, hosts.Count, endpoint);
        }
        catch (Exception failed) when (failed is ZabbixApiException or HttpRequestException)
        {
            // The agent keeps running: the inventory is one read at the start, and a host isn't
            // stopped for it.
            LogFailed(logger, endpoint, failed);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} hosts at {Endpoint}")]
    private static partial void LogHosts(ILogger logger, int count, string? endpoint);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The inventory could not be read from {Endpoint}")]
    private static partial void LogFailed(ILogger logger, string? endpoint, Exception failed);
}
