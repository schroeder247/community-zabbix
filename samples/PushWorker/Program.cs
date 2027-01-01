// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix;
using Microsoft.Extensions.Diagnostics.HealthChecks;

// A worker service whose push agent sends the application's meter, an item of its own and the application's health. The host builder's door reads
// the agent's row and its connection string from appsettings.json: the row is "orders", and its HostName the host the
// values go to. `dotnet run` starts the application in the Development environment (Properties/launchSettings.json), where
// appsettings.Development.json names the lab server.
ZabbixItemKey<long> memory = new("app.memory");

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.AddZabbixPushAgent("orders")                                         // Zabbix:PushAgents:orders, then ConnectionStrings:orders
    .AddMeter(Orders.MeterName)                                              // each instrument is an item: orders.placed
    .AddPoll(memory, TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false))
    .AddHealthReports();                                                     // every health check below is items too
builder.Services.AddHealthChecks().AddCheck<OrderDeskCheck>("order-desk");   // dotnet.health.status[order-desk]
builder.Services.AddSingleton<Orders>();
builder.Services.AddHostedService<OrderDesk>();

await builder.Build().RunAsync();

/// <summary>The application's own metrics, on a meter from the host's meter factory.</summary>
internal sealed class Orders
{
    public const string MeterName = "Orders";

    private readonly Counter<long> _placed;
    private long _last = TimeProvider.System.GetTimestamp();

    public Orders(IMeterFactory meters) => _placed = meters.Create(MeterName).CreateCounter<long>("orders.placed", "{order}");

    /// <summary>How long ago the last order was placed, or the application started.</summary>
    public TimeSpan SinceLast => TimeProvider.System.GetElapsedTime(Interlocked.Read(ref _last));

    public void Place()
    {
        _placed.Add(1);
        Interlocked.Exchange(ref _last, TimeProvider.System.GetTimestamp());
    }
}

/// <summary>Unhealthy when no order was placed for half a minute.</summary>
internal sealed class OrderDeskCheck(Orders orders) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(orders.SinceLast < TimeSpan.FromSeconds(30)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("No order was placed for 30 seconds."));
}

/// <summary>Stands in for the application's work: it places an order every five seconds.</summary>
internal sealed class OrderDesk(Orders orders) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            orders.Place();
    }
}
