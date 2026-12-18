// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Community.Zabbix.Listening;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The listener's connection instruments beside the three it always had, shaped as Kestrel's
/// (<c>kestrel.queued_connections</c>, <c>kestrel.tls_handshake.duration</c>, <c>kestrel.active_tls_handshakes</c>):
/// a connection waiting for a slot is queued, and each TLS handshake is counted while it runs and timed when it ends. A refused
/// connection carries its local endpoint's tags, as <c>kestrel.rejected_connections</c> does.
/// </summary>
public sealed class ListenerConnectionInstrumentsTests
{
    [Fact]
    public async Task A_second_psk_peer_waits_queued_and_both_handshakes_are_timed_and_counted_back_to_zero()
    {
        using ServiceProvider metrics = new ServiceCollection().AddMetrics().BuildServiceProvider();
        IMeterFactory meters = metrics.GetRequiredService<IMeterFactory>();
        using var queued = new MetricCollector<long>(meters, ZabbixListenerTelemetry.Name, ZabbixListenerTelemetry.QueuedConnections);
        using var durations = new MetricCollector<double>(meters, ZabbixListenerTelemetry.Name, ZabbixListenerTelemetry.TlsHandshakeDuration);
        using var handshakes = new MetricCollector<long>(meters, ZabbixListenerTelemetry.Name, ZabbixListenerTelemetry.ActiveTlsHandshakes);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var options = new ZabbixListenerOptions { Address = "127.0.0.1", Port = 0, Timeout = TimeSpan.FromSeconds(10), MaxConcurrentConnections = 1, TlsAccept = ZabbixTlsAcceptModes.Psk };
        options.AllowedPeers.Add("127.0.0.1");
        options.AllowedPsks["edge-01"] = ListenerTests.Psk;
        options.AllowedPsks["edge-02"] = ListenerTests.Psk;
        var listener = new ZabbixListener(options, async (request, token) =>
        {
            entered.TrySetResult();
            await gate.Task.WaitAsync(token);
            return request.Payload;
        }, ListenerTests.Transport(), loggers: null, time: null, meters);
        await listener.OnStartingAsync(TestContext.Current.CancellationToken);
        await listener.StartAsync(TestContext.Current.CancellationToken);
        var bound = (IPEndPoint)listener.LocalEndPoints[0]!;
        var node = new ZabbixServerNode(bound.Address.ToString(), bound.Port);
        ReadOnlyMemory<byte> first, second;
        try
        {
            Task<ReadOnlyMemory<byte>> one = Client(node, "edge-01")("one"u8.ToArray(), TestContext.Current.CancellationToken).AsTask();
            await entered.Task;                                                                   // the one slot is taken now
            Task<ReadOnlyMemory<byte>> two = Client(node, "edge-02")("two"u8.ToArray(), TestContext.Current.CancellationToken).AsTask();
            await queued.WaitForMeasurementsAsync(1, TimeSpan.FromSeconds(10));                   // the second waits for it
            Assert.Equal(1, queued.LastMeasurement!.Value);
            gate.SetResult();
            first = await one;
            second = await two;
        }
        finally
        {
            await listener.OnStoppingAsync(TestContext.Current.CancellationToken);
            await listener.OnStopAsync(TestContext.Current.CancellationToken);
            await listener.OnStoppedAsync(TestContext.Current.CancellationToken);
            await listener.DisposeAsync();
        }

        Assert.Equal("one", Encoding.UTF8.GetString(first.Span));
        Assert.Equal("two", Encoding.UTF8.GetString(second.Span));
        IReadOnlyList<CollectedMeasurement<long>> waits = queued.GetMeasurementSnapshot();
        Assert.Equal([1L, -1L], waits.Select(measurement => measurement.Value));
        Assert.All(waits, measurement => Assert.Equal("tcp", measurement.Tags["network.transport"]));
        Assert.All(waits, measurement => Assert.Equal("127.0.0.1", measurement.Tags["server.address"]));
        Assert.All(waits, measurement => Assert.Equal(bound.Port, measurement.Tags["server.port"]));

        IReadOnlyList<CollectedMeasurement<double>> timed = durations.GetMeasurementSnapshot();
        Assert.Equal(2, timed.Count);
        Assert.All(timed, measurement => Assert.Equal("psk", measurement.Tags[ZabbixListenerTelemetry.SecurityTag]));
        Assert.All(timed, measurement => Assert.Equal(bound.Port, measurement.Tags["server.port"]));
        Assert.All(timed, measurement => Assert.False(measurement.Tags.ContainsKey("error.type")));
        Assert.All(timed, measurement => Assert.True(measurement.Value >= 0));

        IReadOnlyList<CollectedMeasurement<long>> running = handshakes.GetMeasurementSnapshot();
        Assert.Equal(2, running.Count(measurement => measurement.Value == 1));
        Assert.Equal(0, running.Sum(measurement => measurement.Value));
        Assert.All(running, measurement => Assert.Equal("psk", measurement.Tags[ZabbixListenerTelemetry.SecurityTag]));
    }

    [Fact]
    public async Task A_failed_handshake_is_timed_with_its_error_type()
    {
        using ServiceProvider metrics = new ServiceCollection().AddMetrics().BuildServiceProvider();
        IMeterFactory meters = metrics.GetRequiredService<IMeterFactory>();
        using var durations = new MetricCollector<double>(meters, ZabbixListenerTelemetry.Name, ZabbixListenerTelemetry.TlsHandshakeDuration);
        using var handshakes = new MetricCollector<long>(meters, ZabbixListenerTelemetry.Name, ZabbixListenerTelemetry.ActiveTlsHandshakes);

        var options = new ZabbixListenerOptions { Address = "127.0.0.1", Port = 0, Timeout = TimeSpan.FromSeconds(10), TlsAccept = ZabbixTlsAcceptModes.Psk };
        options.AllowedPeers.Add("127.0.0.1");
        options.AllowedPsks["edge-01"] = ListenerTests.Psk;
        var listener = new ZabbixListener(options, (request, _) => ValueTask.FromResult(request.Payload), ListenerTests.Transport(), loggers: null, time: null, meters);
        await listener.OnStartingAsync(TestContext.Current.CancellationToken);
        await listener.StartAsync(TestContext.Current.CancellationToken);
        var bound = (IPEndPoint)listener.LocalEndPoints[0]!;
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(async () => await Client(new ZabbixServerNode(bound.Address.ToString(), bound.Port), "stranger")("one"u8.ToArray(), TestContext.Current.CancellationToken));
        }
        finally
        {
            await listener.OnStoppingAsync(TestContext.Current.CancellationToken);
            await listener.OnStopAsync(TestContext.Current.CancellationToken);
            await listener.OnStoppedAsync(TestContext.Current.CancellationToken);
            await listener.DisposeAsync();
        }

        CollectedMeasurement<double> timed = Assert.Single(durations.GetMeasurementSnapshot());
        Assert.Equal("tls_handshake_failed", timed.Tags["error.type"]);
        Assert.Equal("psk", timed.Tags[ZabbixListenerTelemetry.SecurityTag]);
        Assert.Equal(0, handshakes.GetMeasurementSnapshot().Sum(measurement => measurement.Value));
    }

    [Fact]
    public async Task An_ipv4_peer_on_a_dual_stack_listener_is_counted_as_ipv4()
    {
        if (!Socket.OSSupportsIPv6) Assert.Skip("This host has no IPv6, so no dual-stack socket.");
        using ServiceProvider metrics = new ServiceCollection().AddMetrics().BuildServiceProvider();
        IMeterFactory meters = metrics.GetRequiredService<IMeterFactory>();
        using var active = new MetricCollector<long>(meters, ZabbixTelemetryNames.Listener, ZabbixTelemetryNames.Instruments.ListenerActiveConnections);
        using var durations = new MetricCollector<double>(meters, ZabbixTelemetryNames.Listener, ZabbixTelemetryNames.Instruments.ListenerConnectionDuration);

        var options = new ZabbixListenerOptions { Timeout = TimeSpan.FromSeconds(10) };
        options.EndPoints.Add(new IPEndPoint(IPAddress.IPv6Any, 0));                             // ListenAnyIP's one socket for both families
        options.AllowedPeers.Add("127.0.0.1");
        var listener = new ZabbixListener(options, (request, _) => ValueTask.FromResult(request.Payload), ListenerTests.Transport(), loggers: null, time: null, meters);
        await listener.OnStartingAsync(TestContext.Current.CancellationToken);
        await listener.StartAsync(TestContext.Current.CancellationToken);
        var bound = (IPEndPoint)listener.LocalEndPoints[0]!;
        try
        {
            await ZabbixFrames.Connect(new ZabbixServerNode("127.0.0.1", bound.Port), new ZabbixConnectionOptions())("one"u8.ToArray(), TestContext.Current.CancellationToken);
            await durations.WaitForMeasurementsAsync(1, TimeSpan.FromSeconds(10));
        }
        finally
        {
            await listener.OnStoppingAsync(TestContext.Current.CancellationToken);
            await listener.OnStopAsync(TestContext.Current.CancellationToken);
            await listener.OnStoppedAsync(TestContext.Current.CancellationToken);
            await listener.DisposeAsync();
        }

        Assert.All(active.GetMeasurementSnapshot(), measurement => Assert.Equal("ipv4", measurement.Tags["network.type"]));
        CollectedMeasurement<double> served = Assert.Single(durations.GetMeasurementSnapshot());
        Assert.Equal("ipv4", served.Tags["network.type"]);
        Assert.False(served.Tags.ContainsKey("tls.protocol.version"));                          // unencrypted: no TLS version
    }

    [Fact]
    public async Task A_refused_connection_is_counted_with_its_local_endpoint_beside_the_reason_as_Kestrel_counts_one()
    {
        using ServiceProvider metrics = new ServiceCollection().AddMetrics().BuildServiceProvider();
        IMeterFactory meters = metrics.GetRequiredService<IMeterFactory>();
        using var rejected = new MetricCollector<long>(meters, ZabbixTelemetryNames.Listener, ZabbixTelemetryNames.Instruments.ListenerRejectedConnections);

        var options = new ZabbixListenerOptions { Address = "127.0.0.1", Port = 0, Timeout = TimeSpan.FromSeconds(10) };
        options.AllowedPeers.Add("10.0.0.0/8");                                                  // not this peer
        var listener = new ZabbixListener(options, (request, _) => ValueTask.FromResult(request.Payload), ListenerTests.Transport(), loggers: null, time: null, meters);
        await listener.OnStartingAsync(TestContext.Current.CancellationToken);
        await listener.StartAsync(TestContext.Current.CancellationToken);
        var bound = (IPEndPoint)listener.LocalEndPoints[0]!;
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(async () => await ZabbixFrames.Connect(new ZabbixServerNode("127.0.0.1", bound.Port), new ZabbixConnectionOptions())("one"u8.ToArray(), TestContext.Current.CancellationToken));
            await rejected.WaitForMeasurementsAsync(1, TimeSpan.FromSeconds(10));
        }
        finally
        {
            await listener.OnStoppingAsync(TestContext.Current.CancellationToken);
            await listener.OnStopAsync(TestContext.Current.CancellationToken);
            await listener.OnStoppedAsync(TestContext.Current.CancellationToken);
            await listener.DisposeAsync();
        }

        CollectedMeasurement<long> refused = Assert.Single(rejected.GetMeasurementSnapshot());
        Assert.Equal(ZabbixListenerRejection.PeerNotAllowed, refused.Tags[ZabbixTelemetryNames.Tags.ListenerRejection]);
        Assert.Equal("tcp", refused.Tags["network.transport"]);
        Assert.Equal("ipv4", refused.Tags["network.type"]);
        Assert.Equal("127.0.0.1", refused.Tags["server.address"]);
        Assert.Equal(bound.Port, refused.Tags["server.port"]);
    }

    private static ZabbixExchangeCallback Client(ZabbixServerNode node, string identity)
        => ZabbixFrames.Connect(node, new ZabbixConnectionOptions { Tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Psk, PskIdentity = identity, Psk = ListenerTests.Psk } });
}
