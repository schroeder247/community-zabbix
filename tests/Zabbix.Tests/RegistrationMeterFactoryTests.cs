// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Text;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Tests;

/// <summary>
/// The wire client's and the listener's registrations register what they use, as <c>AddHttpClient</c> does: the logging,
/// the meter factory and the clock. A client a bare container builds counts on that container's meters, so two containers
/// never share one series through the wire's process-wide meter.
/// </summary>
public sealed class RegistrationMeterFactoryTests
{
    private static readonly ZabbixValue Value = new("web-01", "app.requests", 42L, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task A_wire_client_from_a_bare_container_counts_on_that_container_s_meters_and_no_other()
    {
        await using var server = new FramesTests.Peer((stream, _, stopping) => ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(MockTrapper.Success(1, 0)), stopping));
        var mine = new ServiceCollection();
        mine.AddZabbixWireClient().WithServer(server.Node.ToString());
        var other = new ServiceCollection();
        other.AddZabbixWireClient().WithServer(server.Node.ToString());
        await using ServiceProvider sending = mine.BuildServiceProvider();
        await using ServiceProvider idle = other.BuildServiceProvider();
        using var seen = new MetricCollector<double>(sending.GetRequiredService<IMeterFactory>(), ZabbixTelemetryNames.Wire, ZabbixWireTelemetry.DurationInstrument);
        using var unseen = new MetricCollector<double>(idle.GetRequiredService<IMeterFactory>(), ZabbixTelemetryNames.Wire, ZabbixWireTelemetry.DurationInstrument);
        _ = idle.GetRequiredService<ZabbixWireClient>();

        ZabbixSenderResponse sent = await sending.GetRequiredService<ZabbixWireClient>().SendAsync([Value], TestContext.Current.CancellationToken);

        Assert.Equal(1, sent.Processed);
        Assert.Single(seen.GetMeasurementSnapshot());
        Assert.Empty(unseen.GetMeasurementSnapshot());
    }

    [Fact]
    public void The_wire_client_s_registration_registers_logging_meters_and_a_clock()
    {
        var services = new ServiceCollection();
        services.AddZabbixWireClient();
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetService<ILoggerFactory>());
        Assert.NotNull(provider.GetService<IMeterFactory>());
        Assert.Same(TimeProvider.System, provider.GetService<TimeProvider>());
    }

    [Fact]
    public void The_listener_s_registration_registers_logging_meters_and_a_clock()
    {
        var services = new ServiceCollection();
        services.AddZabbixListener("intake");
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetService<ILoggerFactory>());
        Assert.NotNull(provider.GetService<IMeterFactory>());
        Assert.Same(TimeProvider.System, provider.GetService<TimeProvider>());
    }

    [Fact]
    public void A_clock_the_application_registered_first_is_kept()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(time);
        services.AddZabbixWireClient();
        services.AddZabbixListener("intake");
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Same(time, provider.GetService<TimeProvider>());
    }
}
