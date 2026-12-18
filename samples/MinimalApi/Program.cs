// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Connector;

// An ASP.NET Core application: a keyed API client from configuration, an endpoint that reads hosts through it, a Zabbix
// connector's events handled by a service, and the client's health check.
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddZabbixClient("prod");                                                     // Zabbix:Clients:prod, then ConnectionStrings:prod
builder.AddZabbixConnector("events");                                                // Zabbix:Connectors:events: who may post
builder.Services.AddSingleton<ProblemLog>();
builder.Services.AddHealthChecks().AddZabbixClient("prod");

WebApplication app = builder.Build();

app.MapGet("/hosts", async ([FromKeyedServices("prod")] ZabbixClient zabbix, CancellationToken cancellationToken) =>
{
    IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.GetAsync(
        q => q.Output = [ZabbixHostFields.HostName, ZabbixHostFields.VisibleName], cancellationToken);
    return hosts.Select(host => host.VisibleName ?? host.HostName).ToArray();
});

// The connector posts here; each batch goes to the service, from the request's scope.
app.MapZabbixConnector<ProblemLog>("/zabbix/events", "events", (log, batch, cancellationToken) => log.WriteAsync(batch, cancellationToken));

app.MapHealthChecks("/healthz");

await app.RunAsync();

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
