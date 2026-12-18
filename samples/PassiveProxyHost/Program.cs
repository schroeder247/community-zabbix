// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Microsoft.EntityFrameworkCore;

// A passive proxy in a worker service, registered by its door on the host builder and set up from appsettings.json. The server
// connects to it: it pushes the configuration and pulls the values the site's agents and senders gave the proxy's trapper. A
// database keeps the values the server hasn't taken yet across a restart, and a service from the container answers the tasks
// the server hands the proxy.
HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

string buffer = builder.Configuration.GetConnectionString("buffer")
    ?? $"Data Source={Path.Combine(AppContext.BaseDirectory, "dmz-proxy.db")}";
builder.Services.AddScoped<RemoteCommands>();
builder.AddZabbixPassiveProxy("dmz-proxy")                                           // Zabbix:Proxies:dmz-proxy
    .UseEntityFrameworkStore(db => db.UseSqlite(buffer))
    .OnTask((RemoteCommands commands, ZabbixProxyTask task, CancellationToken cancellationToken) => commands.RunAsync(task, cancellationToken));

builder.Services.AddHealthChecks().AddZabbixPassiveProxy("dmz-proxy");

await builder.Build().RunAsync();

/// <summary>
/// Answers the server's tasks, in a scope of its own for each. This proxy runs no remote command: it tells the server so, and the
/// action's log shows why. An application would run the few commands it knows here.
/// </summary>
internal sealed partial class RemoteCommands(ILogger<RemoteCommands> logger)
{
    public ValueTask<ZabbixProxyTaskResult?> RunAsync(ZabbixProxyTask task, CancellationToken cancellationToken)
    {
        if (task.Type != ZabbixProxyTaskType.RemoteCommand) return ValueTask.FromResult<ZabbixProxyTaskResult?>(null);   // check-now has no result
        LogRefused(logger, task.HostId);
        return ValueTask.FromResult<ZabbixProxyTaskResult?>(ZabbixProxyTaskResult.Failed(task, "This proxy runs no remote commands."));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refused a remote command for host {HostId}")]
    private static partial void LogRefused(ILogger logger, ZabbixHostId? hostId);
}
