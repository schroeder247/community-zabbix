// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Net;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace ClientTests;

/// <summary>
/// An agent against a server of the test's on a loopback port: <see cref="FakeZabbixServer"/>, from
/// Community.Zabbix.Testing.Server, which answers as a trapper and records what it took, or a
/// <see cref="ZabbixListener"/> that answers as the test says. The agent runs on a clock the test
/// moves, and the test reads what it logged and counted.
/// </summary>
public sealed class AgentTests
{
    [Fact]
    public async Task The_agent_sends_the_busy_count_each_minute_and_counts_it_delivered()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new FakeZabbixServer();
        await server.StartAsync(cancellationToken);
        await using ServiceProvider services = Services();
        using var values = new MetricCollector<long>(
            services.GetRequiredService<IMeterFactory>(),
            ZabbixTelemetryNames.Agent,
            ZabbixTelemetryNames.Instruments.AgentValues);
        var time = new FakeTimeProvider();
        long busy = 2;

        await using ZabbixPushAgent agent = Agent(server.EndPoint, () => busy, time, services);
        await agent.StartAsync(cancellationToken);

        // A poll collects when the agent starts, then every minute of its clock. A value counted
        // delivered is one the server answered, so it has it.
        await values.WaitForMeasurementsAsync(1, cancellationToken);
        busy = 3;
        time.Advance(TimeSpan.FromMinutes(1));
        await values.WaitForMeasurementsAsync(2, cancellationToken);

        Assert.Equal(
            [("web-01", "app.busy.hosts", "2"), ("web-01", "app.busy.hosts", "3")],
            server.Received.Select(value => (value.HostName, value.Key.Name, value.Value)));
        Assert.All(
            values.GetMeasurementSnapshot(),
            measurement => Assert.Equal(
                "delivered",
                measurement.Tags[ZabbixTelemetryNames.Tags.AgentDeliveryOutcome]));
    }

    [Fact]
    public async Task A_value_of_a_host_the_server_does_not_know_is_counted_failed_and_logged()
    {
        // As a Zabbix server answers a host it doesn't know: the batch is taken, its values counted
        // failed.
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new FakeZabbixServer();
        server.Refuse("web-01");
        await server.StartAsync(cancellationToken);
        await using ServiceProvider services = Services();
        using var values = new MetricCollector<long>(
            services.GetRequiredService<IMeterFactory>(),
            ZabbixTelemetryNames.Agent,
            ZabbixTelemetryNames.Instruments.AgentValues);

        await using ZabbixPushAgent agent = Agent(
            server.EndPoint,
            () => 2,
            new FakeTimeProvider(),
            services);
        await agent.StartAsync(cancellationToken);
        await values.WaitForMeasurementsAsync(1, cancellationToken);

        Assert.Equal(
            "delivered",
            values.LastMeasurement!.Tags[ZabbixTelemetryNames.Tags.AgentDeliveryOutcome]);
        Assert.Contains(
            services.GetFakeLogCollector().GetSnapshot(),
            record => record.Level == LogLevel.Warning
                && record.Message.Contains("failed", StringComparison.Ordinal));
    }

    /// <summary>The application's agent, given the test's clock, logging and meters.</summary>
    private static ZabbixPushAgent Agent(
        EndPoint server,
        Func<long> busyCount,
        TimeProvider time,
        IServiceProvider services)
    {
        return HostReport.Agent("web-01", server, busyCount)
            // A batch of one goes as soon as it's collected, so only the polls wait on the clock.
            .Configure(options => options.Send.BatchSize = 1)
            .UseTimeProvider(time)
            .UseLogging(services.GetRequiredService<ILoggerFactory>())
            .UseMeterFactory(services.GetRequiredService<IMeterFactory>())
            .Build();
    }

    /// <summary>
    /// Logging that keeps every record for the test to read, and meters a collector can listen to.
    /// </summary>
    private static ServiceProvider Services()
        => new ServiceCollection()
            .AddLogging(logging => logging.AddFakeLogging())
            .AddMetrics()
            .BuildServiceProvider();
}
