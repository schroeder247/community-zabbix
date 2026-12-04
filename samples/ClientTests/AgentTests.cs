// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using System.Threading.Channels;
using Community.Zabbix.Diagnostics;
using Community.Zabbix.Listening;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace ClientTests;

/// <summary>
/// An agent against a server of the test's: a <see cref="ZabbixListener"/> on a loopback port, answering as a trapper. The
/// agent runs on a clock the test moves, and the test reads what it logged and counted.
/// </summary>
public sealed class AgentTests
{
    private const string Refused = """{"response":"failed","info":"host [web-01] not found"}""";

    [Fact]
    public async Task The_agent_sends_the_busy_count_each_minute_and_counts_it_delivered()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Channel<ZabbixValue> received = Channel.CreateUnbounded<ZabbixValue>();
        var trapper = new ZabbixTrapper(received.Writer);
        await using ZabbixListener server = Loopback(trapper.Handler.Invoke);
        await server.StartAsync(cancellationToken);
        await using ServiceProvider services = Services();
        using var values = new MetricCollector<long>(services.GetRequiredService<IMeterFactory>(), ZabbixTelemetryNames.Agent, "zabbix.agent.values");
        var time = new FakeTimeProvider();
        long busy = 2;

        await using ZabbixPushAgent agent = Agent(server, () => busy, time, services);
        await agent.StartAsync(cancellationToken);

        // A poll collects when the agent starts, then every minute of its clock.
        ZabbixValue first = await received.Reader.ReadAsync(cancellationToken);
        await values.WaitForMeasurementsAsync(1, cancellationToken);
        busy = 3;
        time.Advance(TimeSpan.FromMinutes(1));
        ZabbixValue second = await received.Reader.ReadAsync(cancellationToken);
        await values.WaitForMeasurementsAsync(2, cancellationToken);

        Assert.Equal(("web-01", "app.busy.hosts", "2"), (first.HostName, first.Key.Name, first.Value));
        Assert.Equal("3", second.Value);
        Assert.All(values.GetMeasurementSnapshot(), measurement => Assert.Equal("delivered", measurement.Tags["zabbix.agent.delivery.outcome"]));
    }

    [Fact]
    public async Task A_value_the_server_refuses_is_dropped_and_logged()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using ZabbixListener server = Loopback((_, _) => ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(Refused)));
        await server.StartAsync(cancellationToken);
        await using ServiceProvider services = Services();
        using var values = new MetricCollector<long>(services.GetRequiredService<IMeterFactory>(), ZabbixTelemetryNames.Agent, "zabbix.agent.values");

        await using ZabbixPushAgent agent = Agent(server, () => 2, new FakeTimeProvider(), services);
        await agent.StartAsync(cancellationToken);
        await values.WaitForMeasurementsAsync(1, cancellationToken);

        Assert.Equal("rejected", values.LastMeasurement!.Tags["zabbix.agent.delivery.outcome"]);
        Assert.Contains(services.GetFakeLogCollector().GetSnapshot(),
            record => record.Level == LogLevel.Warning && record.Message.Contains("rejected", StringComparison.Ordinal));
    }

    /// <summary>The application's agent, given the test's clock, logging and meters.</summary>
    private static ZabbixPushAgent Agent(ZabbixListener server, Func<long> busyCount, TimeProvider time, IServiceProvider services)
    {
        var bound = (IPEndPoint)server.LocalEndPoints[0];
        return HostReport.Agent("web-01", new DnsEndPoint(bound.Address.ToString(), bound.Port), busyCount)
            // A batch of one goes as soon as it's collected, so only the polls wait on the clock.
            .Configure(options => options.Send.BatchSize = 1)
            .UseTimeProvider(time)
            .UseLogging(services.GetRequiredService<ILoggerFactory>())
            .UseMeterFactory(services.GetRequiredService<IMeterFactory>())
            .Build();
    }

    /// <summary>A server on a loopback port the system picks, answering each request with <paramref name="handler"/>.</summary>
    private static ZabbixListener Loopback(Func<ZabbixRequest, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> handler)
        => ZabbixListener.CreateBuilder()
            .Listen(IPAddress.Loopback, 0)
            .AllowPeer(IPAddress.Loopback)
            .OnRequest(handler)
            .Build();

    /// <summary>Logging that keeps every record for the test to read, and meters a collector can listen to.</summary>
    private static ServiceProvider Services()
        => new ServiceCollection()
            .AddLogging(logging => logging.AddFakeLogging())
            .AddMetrics()
            .BuildServiceProvider();
}
