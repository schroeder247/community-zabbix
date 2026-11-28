// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// A client counts on the application's meters when it's given them, as the metrics guidance asks of code that uses DI: the
/// wire client from its <c>(options, loggers, time, meters)</c> constructor, its builder's <c>UseMeterFactory</c> and its
/// registration's container, and the API client from its builder's <c>UseMeterFactory</c>. A collector on a factory sees
/// only the instruments that factory created, so each test proves the factory reached them.
/// </summary>
public sealed class MeterFactoryTests : IDisposable
{
    private static readonly ZabbixItemKey<long> Requests = new("app.requests");
    private readonly ServiceProvider _metrics = new ServiceCollection().AddMetrics().BuildServiceProvider();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private IMeterFactory Meters => _metrics.GetRequiredService<IMeterFactory>();

    public void Dispose() => _metrics.Dispose();

    private static MetricCollector<double> WireDurations(IMeterFactory meters)
        => new(meters, ZabbixTelemetryNames.Wire, ZabbixWireTelemetry.DurationInstrument);

    [Fact]
    public async Task A_built_wire_client_counts_its_exchanges_on_the_meter_factory_it_was_given()
    {
        using MetricCollector<double> durations = WireDurations(Meters);
        (int port, Task<int> received) = MockTrapper.Collect(2);
        using ZabbixWireClient counted = ZabbixWireClient.CreateBuilder().WithServer($"127.0.0.1:{port}").UseMeterFactory(Meters).Build();
        using ZabbixWireClient uncounted = ZabbixWireClient.CreateBuilder().WithServer($"127.0.0.1:{port}").Build();

        await counted.SendAsync("web-01", Requests, 42, Cancel);
        await uncounted.SendAsync("web-01", Requests, 43, Cancel);                             // the wire's own meter, not the factory's

        Assert.Equal(2, await received.WaitAsync(TimeSpan.FromSeconds(10), Cancel));
        CollectedMeasurement<double> measured = Assert.Single(durations.GetMeasurementSnapshot());
        Assert.Equal("sender data", measured.Tags["rpc.method"]);
    }

    [Fact]
    public async Task A_constructed_wire_client_counts_on_the_meters_its_constructor_takes()
    {
        using MetricCollector<double> durations = WireDurations(Meters);
        (int port, Task<int> received) = MockTrapper.Collect(1);
        using var wire = new ZabbixWireClient(new ZabbixWireClientOptions { Server = $"127.0.0.1:{port}" }, loggers: null, time: null, Meters);

        await wire.SendAsync("web-01", Requests, 42, Cancel);

        Assert.Equal(1, await received.WaitAsync(TimeSpan.FromSeconds(10), Cancel));
        Assert.Single(durations.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task A_registered_wire_client_counts_on_the_container_s_meters()
    {
        (int port, Task<int> received) = MockTrapper.Collect(1);
        var services = new ServiceCollection();
        services.AddMetrics();
        services.AddZabbixWireClient("prod").WithServer($"127.0.0.1:{port}");
        using ServiceProvider provider = services.BuildValidated();
        using MetricCollector<double> durations = WireDurations(provider.GetRequiredService<IMeterFactory>());

        await provider.GetRequiredKeyedService<ZabbixWireClient>("prod").SendAsync("web-01", Requests, 42, Cancel);

        Assert.Equal(1, await received.WaitAsync(TimeSpan.FromSeconds(10), Cancel));
        Assert.Single(durations.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task An_api_client_s_builder_counts_its_calls_on_the_meter_factory_it_was_given()
    {
        using var durations = new MetricCollector<double>(Meters, ZabbixApiTelemetry.MeterName, ZabbixApiTelemetry.CallDuration);
        using var api = new ScriptedApi().On("host.get", "[]");
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
            .WithEndpoint("https://zabbix.example/")
            .WithToken("token")
            .UseMeterFactory(Meters)
            .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => api))
            .Build();

        await zabbix.Hosts.GetAsync(Cancel);

        Assert.NotEmpty(durations.GetMeasurementSnapshot());
    }
}
