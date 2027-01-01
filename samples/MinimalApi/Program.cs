// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Connector;

// An ASP.NET Core application: a keyed API client from configuration, an endpoint that reads hosts through it, a Zabbix
// connector's events handled by a service, and the client's health check. `dotnet run` starts the application in the
// Development environment (Properties/launchSettings.json), where appsettings.Development.json names the lab's frontend.
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
if (string.IsNullOrEmpty(builder.Configuration["Zabbix:Clients:prod:ApiToken"]) && builder.Configuration.GetConnectionString("prod") is null)
{
    // A secret stays out of appsettings.json: it comes from the environment, user secrets, or a vault.
    await Console.Error.WriteLineAsync("""
        The API client "prod" has no token. Set it in the environment and start again:

          export Zabbix__Clients__prod__ApiToken="$ZABBIX_API_TOKEN"        (bash, zsh)
          $env:Zabbix__Clients__prod__ApiToken = $env:ZABBIX_API_TOKEN      (PowerShell)
        """);
    return 2;
}

builder.AddZabbixClient("prod");                                                     // Zabbix:Clients:prod, then ConnectionStrings:prod
builder.AddZabbixConnector("events");                                                // Zabbix:Connectors:events: who may post
builder.Services.AddSingleton<ProblemLog>();
builder.Services.AddHealthChecks().AddZabbixClient("prod");

WebApplication app = builder.Build();

app.MapGet("/hosts", async ([FromKeyedServices("prod")] ZabbixClient zabbix, CancellationToken cancellationToken) =>
{
    IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.ListAsync(
        q => q.Output = [ZabbixHostFields.HostName, ZabbixHostFields.VisibleName], cancellationToken);
    return hosts.Select(host => host.VisibleName ?? host.HostName).ToArray();
});

// The connector posts here; each batch goes to the service, from the request's scope.
app.MapZabbixConnector<ProblemLog>("/zabbix/events", "events", (log, batch, cancellationToken) => log.WriteAsync(batch, cancellationToken));

app.MapHealthChecks("/healthz");

await app.RunAsync();
return 0;

/// <summary>Logs each problem a connector streams. An application would page someone, or open a ticket.</summary>
internal sealed partial class ProblemLog(ILogger<ProblemLog> logger)
{
    public ValueTask WriteAsync(IReadOnlyList<ZabbixConnectorRecord> batch, CancellationToken cancellationToken)
    {
        foreach (ZabbixConnectorEvent problem in batch.OfType<ZabbixConnectorEvent>())
            LogProblem(logger, problem.EventId, problem.Name);
        return ValueTask.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Problem {EventId}: {Name}")]
    private static partial void LogProblem(ILogger logger, ZabbixEventId eventId, string? name);
}
