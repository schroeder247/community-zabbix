// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Tests;

/// <summary>The agent is one phase per lifecycle event.</summary>
public sealed class AgentLifecycleTests
{
    [Fact]
    public async Task A_push_agent_whose_start_fails_partway_releases_the_stores_it_built()
    {
        // The second destination's store is the first one's, so the start fails once the first destination is built: its
        // store and its sender are released, not left to the collector.
        var built = new List<ZabbixStore<ZabbixValue>>();
        var options = new ZabbixPushAgentOptions { HostName = "web-01", ServerActive = "127.0.0.1:10051,127.0.0.2:10051" };
        options.Storage = context =>
        {
            if (built.Count == 1) return built[0];
            var store = new ZabbixMemoryStore<ZabbixValue>(context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory);
            built.Add(store);
            return store;
        };
        await using var agent = new ZabbixPushAgent(options);

        await Assert.ThrowsAsync<InvalidOperationException>(() => agent.StartAsync(TestContext.Current.CancellationToken));

        Assert.True(Assert.Single(built).IsCompleted);
    }

    [Fact]
    public async Task A_push_agent_whose_sender_cannot_be_built_releases_the_store_built_for_it()
    {
        string absent = Path.Combine(Path.GetTempPath(), $"zbx-absent-{Guid.NewGuid():N}.pem");
        ZabbixStore<ZabbixValue>? built = null;
        var options = new ZabbixPushAgentOptions
        {
            HostName = "web-01",
            ServerActive = "127.0.0.1:10051",
            Connection = { Tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Certificate, CaFile = absent, CertificateFile = absent, KeyFile = absent } },
        };
        options.Storage = context => built = new ZabbixMemoryStore<ZabbixValue>(context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory);
        await using var agent = new ZabbixPushAgent(options);

        await Assert.ThrowsAnyAsync<Exception>(() => agent.StartAsync(TestContext.Current.CancellationToken));   // the certificate's files can't be read

        Assert.NotNull(built);
        Assert.True(built.IsCompleted);
    }

    /// <summary>
    /// <c>RunAsync</c> runs a component from where it is, as a host's wait for shutdown follows its start: one a caller
    /// started (to read where it listens, here without a check for <see langword="null"/>) is waited on and stopped, not
    /// refused as started twice. A component runs once: after the stop, both say so.
    /// </summary>
    [Fact]
    public async Task RunAsync_after_StartAsync_waits_for_the_stop_and_stops_the_component()
    {
        var options = new ZabbixPassiveAgentOptions { HostName = "web-01", Address = "127.0.0.1", Port = 0 };
        options.AllowedPeers.Add("127.0.0.1");
        await using var agent = new ZabbixPassiveAgent(options);
        using var stop = new CancellationTokenSource();
        Assert.Empty(agent.LocalEndPoints);

        await agent.StartAsync(TestContext.Current.CancellationToken);
        int port = ((IPEndPoint)agent.LocalEndPoints[0]).Port;
        Task running = agent.RunAsync(stop.Token);
        await Task.Yield();
        bool waiting = !running.IsCompleted;
        await stop.CancelAsync();
        await running.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.NotEqual(0, port);
        Assert.True(waiting);
        Assert.Contains("has stopped", (await Assert.ThrowsAsync<InvalidOperationException>(() => agent.RunAsync(TestContext.Current.CancellationToken))).Message, StringComparison.Ordinal);
        Assert.Contains("already started", (await Assert.ThrowsAsync<InvalidOperationException>(() => agent.StartAsync(TestContext.Current.CancellationToken))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_alone_starts_the_component_and_two_calls_run_the_one_start()
    {
        var options = new ZabbixPassiveAgentOptions { HostName = "web-01", Address = "127.0.0.1", Port = 0 };
        options.AllowedPeers.Add("127.0.0.1");
        await using var agent = new ZabbixPassiveAgent(options);
        using var stop = new CancellationTokenSource();

        Task first = agent.RunAsync(stop.Token);
        Task second = agent.RunAsync(stop.Token);
        while (agent.LocalEndPoints.Count == 0) await Task.Yield();
        await stop.CancelAsync();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.True(first.IsCompletedSuccessfully && second.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task The_agent_runs_its_phases_in_the_host_s_order_and_drains_before_it_disposes()
    {
        var (port, received) = MockTrapper.Collect(2);
        var services = new ServiceCollection();
        using var gate = new SemaphoreSlim(0);
        async IAsyncEnumerable<ZabbixValue> Source([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            yield return new ZabbixValue("web01", "a", "1", DateTimeOffset.UnixEpoch);
            yield return new ZabbixValue("web01", "b", "2", DateTimeOffset.UnixEpoch);
            await gate.WaitAsync(token);                                              // runs until the host stops the sources
        }
        services.AddZabbixPushAgent("edge").AddSource(_ => Source()).AddServerActive(new DnsEndPoint("127.0.0.1", port)).Configure(o => o.Send.BatchSize = 2);
        using ServiceProvider provider = services.BuildValidated();
        IHostedLifecycleService hosted = Assert.IsAssignableFrom<IHostedLifecycleService>(provider.GetServices<IHostedService>().Single());

        await hosted.StartingAsync(TestContext.Current.CancellationToken);
        await hosted.StartAsync(TestContext.Current.CancellationToken);
        await hosted.StartedAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, await received.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));         // delivered while running
        await hosted.StoppingAsync(TestContext.Current.CancellationToken);                                          // the source's wait is cancelled
        await hosted.StopAsync(TestContext.Current.CancellationToken);                                              // the drain empties the completed store
        await hosted.StoppedAsync(TestContext.Current.CancellationToken);

        ZabbixComponentStatus status = provider.GetRequiredKeyedService<ZabbixPushAgent>("edge").Status;
        Assert.Equal(2, status.DeliveredCount);
        Assert.NotNull(status.LastDelivered);
        Assert.Equal(0, status.Stored);
    }

    [Fact]
    public async Task An_agent_from_the_container_keeps_running_when_a_caller_disposes_it_until_the_container_stops_it()
    {
        var (port, received) = MockTrapper.Collect(2);
        using var next = new SemaphoreSlim(0);
        async IAsyncEnumerable<ZabbixValue> Source([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            yield return new ZabbixValue("web01", "a", "1", DateTimeOffset.UnixEpoch);
            await next.WaitAsync(token);                                              // the second value comes after the caller's dispose
            yield return new ZabbixValue("web01", "b", "2", DateTimeOffset.UnixEpoch);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        }
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("edge").AddSource(_ => Source()).AddServerActive(new DnsEndPoint("127.0.0.1", port)).Configure(o => o.Send.BatchSize = 1);
        await using ServiceProvider provider = services.BuildValidated();
        ZabbixPushAgent agent = provider.GetRequiredKeyedService<ZabbixPushAgent>("edge");
        await agent.StartAsync(TestContext.Current.CancellationToken);

        await agent.DisposeAsync();                                                   // a caller's: the agent is the container's
        DisposeAsACallerWould(agent);
        next.Release();

        Assert.Equal(2, await received.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        await provider.DisposeAsync();                                                // the container stops it and releases it
        Assert.Equal(2, agent.Status.DeliveredCount);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => agent.StartAsync(TestContext.Current.CancellationToken));
    }

    // A caller's using block, written by code that doesn't know the agent is the container's.
    private static void DisposeAsACallerWould(IDisposable disposable) => disposable.Dispose();

    [Fact]
    public async Task A_source_that_ends_on_its_own_timeout_turns_the_agent_unhealthy()
    {
        using var serving = new CancellationTokenSource();
        var (port, _) = MockTrapper.Serve(1, serving.Token);
        static async IAsyncEnumerable<ZabbixValue> TimesOut([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            await Task.Yield();
            yield return new ZabbixValue("web01", "a", "1", DateTimeOffset.UnixEpoch);
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");
        }
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("edge").AddSource(_ => TimesOut()).AddServerActive(new DnsEndPoint("127.0.0.1", port));
        services.AddHealthChecks().AddZabbixPushAgent("edge");
        using ServiceProvider provider = services.BuildValidated();
        IHostedLifecycleService hosted = new Hosting.ZabbixHostedComponent(provider.GetRequiredKeyedService<ZabbixPushAgent>("edge"));

        await hosted.StartingAsync(TestContext.Current.CancellationToken);
        await hosted.StartAsync(TestContext.Current.CancellationToken);
        ZabbixComponentStatus status = provider.GetRequiredKeyedService<ZabbixPushAgent>("edge").Status;
        // The status has no change signal to await, and the fault is set after the source's 3002 record is written.
#pragma warning disable RS0030
        for (int i = 0; i < 500 && status.Fault is null; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
#pragma warning restore RS0030
        HealthReport report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        Assert.IsType<TaskCanceledException>(status.Fault);
        Assert.Equal(HealthStatus.Unhealthy, report.Entries["zabbix-push-agent-edge"].Status);
        await hosted.StopAsync(TestContext.Current.CancellationToken);
        await hosted.StoppedAsync(TestContext.Current.CancellationToken);
        await serving.CancelAsync();
    }

    [Fact]
    public async Task A_stop_the_host_gave_up_on_ends_the_drain_before_its_sender_goes_and_reports_nothing_rejected()
    {
        await using var silent = new FramesTests.Peer(FramesTests.Peer.Stall);              // takes the batch, never answers
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug));
        async IAsyncEnumerable<ZabbixValue> Source([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            yield return new ZabbixValue("web01", "a", "1", DateTimeOffset.UnixEpoch);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        }
        ZabbixMemoryStore<ZabbixValue>? store = null;
        services.AddZabbixPushAgent("edge").AddSource(_ => Source()).AddServerActive(new DnsEndPoint("127.0.0.1", silent.Node.Port))
            .UseStore(context => store = new ZabbixMemoryStore<ZabbixValue>(context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory))
            .Configure(o => { o.Send.BatchSize = 1; o.Connection.Timeout = TimeSpan.FromMinutes(5); });
        using ServiceProvider provider = services.BuildValidated();
        IHostedLifecycleService hosted = Assert.IsAssignableFrom<IHostedLifecycleService>(provider.GetServices<IHostedService>().Single());
        await hosted.StartingAsync(TestContext.Current.CancellationToken);
        await hosted.StartAsync(TestContext.Current.CancellationToken);
        await silent.Frames.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);   // the batch is in flight

        using var gaveUp = new CancellationTokenSource();
        await gaveUp.CancelAsync();
        await hosted.StoppingAsync(TestContext.Current.CancellationToken);
        // The source ends and the pump completes the store. The in-flight batch is leased, so the store answers "nothing
        // more to lease" exactly when it is complete: the drain the host gives up on then holds a completed store's batch,
        // which nobody reads again, whatever the scheduler does between the two.
        Assert.False(await store!.WaitToLeaseAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        await hosted.StopAsync(gaveUp.Token);                                                // the host's patience is already spent
        await hosted.StoppedAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        ZabbixComponentStatus status = provider.GetRequiredKeyedService<ZabbixPushAgent>("edge").Status;
        Assert.Equal(0, status.RejectedCount);                                                    // never sent, so never refused
        Assert.Equal(1, status.AbandonedCount);
        Assert.DoesNotContain(provider.GetFakeLogCollector().GetSnapshot(), record => record.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task A_drain_that_is_given_up_on_counts_every_value_the_store_still_held()
    {
        await using var silent = new FramesTests.Peer(FramesTests.Peer.Stall);              // takes the first batch, never answers
        ZabbixMemoryStore<ZabbixValue>? store = null;
        ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("edge").AddSource(_ => Three()).AddServerActive(new DnsEndPoint("127.0.0.1", silent.Node.Port))
            .UseStore(context => store = new ZabbixMemoryStore<ZabbixValue>(context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory))
            .Configure(o => { o.Send.BatchSize = 1; o.Connection.Timeout = TimeSpan.FromMinutes(5); }).Build();
        await agent.StartAsync(TestContext.Current.CancellationToken);
        await silent.Frames.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        using var filling = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (store!.Count < 2)                                                                 // behind the one in flight
        {
            filling.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }

        using var gaveUp = new CancellationTokenSource();
        await gaveUp.CancelAsync();
        _ = await Record.ExceptionAsync(() => agent.StopAsync(gaveUp.Token));
        await agent.DisposeAsync();

        Assert.Equal((0, 3), (agent.Status.DeliveredCount, agent.Status.AbandonedCount));      // the batch in flight and the two behind it

        static async IAsyncEnumerable<ZabbixValue> Three()
        {
            foreach (string key in new[] { "a", "b", "c" }) yield return new ZabbixValue("web01", key, "1", DateTimeOffset.UnixEpoch);
            await Task.CompletedTask;
        }
    }
}
