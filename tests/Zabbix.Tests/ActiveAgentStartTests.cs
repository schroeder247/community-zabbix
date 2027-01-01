// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Polly;

namespace Community.Zabbix.Tests;

/// <summary>
/// The active agent's start doesn't wait on the Zabbix server (docs/adr/0020-start-without-the-server.md): the host starts and
/// signals it while the server holds its answer, the first <c>active checks</c> is the refresh loop's first turn, and
/// <see cref="ZabbixActiveAgentOptions.WaitForServerAtStart"/> brings the old order back, failing the start with the turn.
/// The server here holds every <c>active checks</c> reply until the test lets it go, and the clock is never advanced.
/// </summary>
public sealed class ActiveAgentStartTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(15);
    private const string EmptyList = """{"response":"success","config_revision":1,"data":[]}""";
    private const string Refused = """{"response":"failed","info":"host [edge-01] not found"}""";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>A server that answers <c>active checks</c> only once <see cref="Release"/> is called, and everything else at once.</summary>
    private sealed class HoldingServer : IAsyncDisposable
    {
        private readonly ZabbixListener _listener;
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SemaphoreSlim _asks = new(0);
        private readonly string _list;
        private int _answered;

        private HoldingServer(string list)
        {
            _list = list;
            _listener = new ZabbixListener(new ZabbixListenerOptions { Address = "127.0.0.1", Port = 0, AllowedPeers = { "127.0.0.1" } }, HandleAsync,
                new SocketTransportFactory(Options.Create(new SocketTransportOptions()), NullLoggerFactory.Instance));
        }

        public static async Task<HoldingServer> StartAsync(string list)
        {
            var server = new HoldingServer(list);
            await server._listener.OnStartingAsync(default);
            await server._listener.StartAsync(default);
            return server;
        }

        public ZabbixServerNode Node => new(((IPEndPoint)_listener.LocalEndPoints[0]).Address.ToString(), ((IPEndPoint)_listener.LocalEndPoints[0]).Port);

        /// <summary>Completes when the first <c>active checks</c> arrives.</summary>
        public Task Asked => _asked.Task;

        /// <summary>How many <c>active checks</c> requests have been answered.</summary>
        public int Answered => Volatile.Read(ref _answered);

        /// <summary>Completes when another <c>active checks</c> arrives (each one releases one wait).</summary>
        public Task NextAskAsync(CancellationToken cancellationToken) => _asks.WaitAsync(cancellationToken);

        public void Release() => _released.TrySetResult();

        private async ValueTask<ReadOnlyMemory<byte>> HandleAsync(ZabbixRequest request, CancellationToken cancellationToken)
        {
            using JsonDocument frame = JsonDocument.Parse(request.Payload);
            if (frame.RootElement.GetProperty("request").GetString() != "active checks")
                return Encoding.UTF8.GetBytes(ActiveAgentTests.Success);
            _asked.TrySetResult();
            _asks.Release();
            await _released.Task.WaitAsync(cancellationToken);
            Interlocked.Increment(ref _answered);
            return Encoding.UTF8.GetBytes(_list);
        }

        public async ValueTask DisposeAsync()
        {
            Release();
            await _listener.OnStoppingAsync(default);
            await _listener.OnStopAsync(default);
            await _listener.OnStoppedAsync(default);
            await _listener.DisposeAsync();
            _asks.Dispose();
        }
    }

    private static IHost Host(ZabbixServerNode node, FakeTimeProvider time, LogProbe logs, Action<ZabbixActiveAgentOptions> configure)
    {
        HostApplicationBuilder builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddLogging(logging => logging.AddProvider(logs));
        builder.Services.AddZabbixActiveAgent("edge-01").AddServerActive(new DnsEndPoint(node.Host, node.Port)).Configure(o =>
        {
            o.IncludeBundledItems = false;
            o.Connection.Timeout = TimeSpan.FromDays(1);                                     // the clock never moves: nothing times out
            o.RefreshInterval = TimeSpan.FromDays(1);
            o.HeartbeatInterval = TimeSpan.Zero;
            configure(o);
        });
        return builder.Build();
    }

    private static ZabbixActiveAgentDestination Destination(IHost host) => host.Services.GetRequiredKeyedService<ZabbixActiveAgent>("edge-01").Sessions[0];

    private static async Task<HealthCheckResult> HealthAsync(ZabbixActiveAgentDestination agent, TimeProvider time)
        => await new ZabbixComponentHealthCheck(agent.Status, time).CheckHealthAsync(new HealthCheckContext(), Cancel);

    [Fact]
    public async Task A_host_starts_and_signals_started_while_the_server_has_not_answered_the_first_active_checks()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(ActiveAgentTests.Items);
        var time = new FakeTimeProvider();
        using var logs = new LogProbe();
        using IHost host = Host(server.Node, time, logs, _ => { });

        await host.StartAsync(Cancel).WaitAsync(Guard, Cancel);
        bool started = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.IsCancellationRequested;
        await server.Asked.WaitAsync(Guard, Cancel);                                        // the loop's first turn, after the start
        ZabbixActiveAgentDestination agent = Destination(host);
        int before = agent.Assignments.Count;
        server.Release();
        await logs.WaitForAsync(3200).WaitAsync(Guard, Cancel);                             // the item list, applied
        await host.StopAsync(Cancel);

        Assert.True(started);
        Assert.Equal(0, before);
    }

    [Fact]
    public async Task An_agent_constructed_without_a_host_returns_from_its_start_before_the_server_answers()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(EmptyList);
        var options = new ZabbixActiveAgentOptions
        {
            HostName = "edge-01",
            ServerActive = server.Node.ToString(),
            RefreshInterval = TimeSpan.FromDays(1),
            HeartbeatInterval = TimeSpan.Zero,
            IncludeBundledItems = false,
            Connection = { Timeout = TimeSpan.FromDays(1) },
        };
        await using var agent = new ZabbixActiveAgent(options, NullLoggerFactory.Instance, new FakeTimeProvider(), null);

        await agent.StartAsync(Cancel).WaitAsync(Guard, Cancel);
        await server.Asked.WaitAsync(Guard, Cancel);

        Assert.Equal(0, server.Answered);
        Assert.Null(agent.Status.LastConfigured);
    }

    [Fact]
    public async Task With_WaitForServerAtStart_the_start_returns_only_after_the_first_item_list()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(ActiveAgentTests.Items);
        var time = new FakeTimeProvider();
        using var logs = new LogProbe();
        using IHost host = Host(server.Node, time, logs, o => o.WaitForServerAtStart = true);

        Task starting = host.StartAsync(Cancel);
        await server.Asked.WaitAsync(Guard, Cancel);
        bool waiting = !starting.IsCompleted;
        server.Release();
        await starting.WaitAsync(Guard, Cancel);
        int assigned = Destination(host).Assignments.Count;
        await host.StopAsync(Cancel);

        Assert.True(waiting);
        Assert.Equal(4, assigned);
    }

    [Fact]
    public async Task With_WaitForServerAtStart_a_refusal_is_the_server_s_first_answer_and_the_agent_keeps_asking()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Refused);
        server.Release();
        var time = new WatchedClock();
        using var logs = new LogProbe();
        using IHost host = Host(server.Node, time, logs, o =>
        {
            o.WaitForServerAtStart = true;
            o.Resilience.Config.Retry.UseJitter = false;                                       // the loop's first delay: 2 seconds
        });

        await host.StartAsync(Cancel).WaitAsync(Guard, Cancel);                               // a host the server doesn't know yet
        ZabbixActiveAgentDestination agent = Destination(host);
        await server.NextAskAsync(Cancel).WaitAsync(Guard, Cancel);
        (string? refusal, DateTimeOffset? configured) = (agent.Status.LastRefusal, agent.Status.LastConfigured);
        HealthCheckResult health = await HealthAsync(agent, time);
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(2), Cancel).WaitAsync(Guard, Cancel);
        time.Advance(TimeSpan.FromSeconds(2));
        await server.NextAskAsync(Cancel).WaitAsync(Guard, Cancel);                           // asked again on the loop's backoff
        await host.StopAsync(Cancel);

        Assert.Equal("host [edge-01] not found", refusal);
        Assert.Null(configured);
        Assert.Equal(HealthStatus.Degraded, health.Status);
        Assert.Contains("no item list", health.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_WaitForServerAtStart_no_answer_at_all_fails_the_start_when_the_pipeline_gives_up()
    {
        var time = new FakeTimeProvider();
        using var logs = new LogProbe();
        using IHost host = Host(new ZabbixServerNode("127.0.0.1", ClosedPorts.Next()), time, logs, o =>
        {
            o.WaitForServerAtStart = true;
            o.Resilience.Config.Retry.ShouldHandle = _ => PredicateResult.False();          // one attempt: nobody takes it
        });

        Exception failure = await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync(Cancel).WaitAsync(Guard, Cancel));

        Assert.True(ZabbixAgentLoop.IsExchangeFailure(failure, Cancel), failure.ToString());
    }

    [Fact]
    public void WaitForServerAtStart_binds_from_configuration_and_is_unset_by_default()
    {
        IConfigurationRoot section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["WaitForServerAtStart"] = "true" }).Build();
        var bound = new ZabbixActiveAgentOptions();

        section.Bind(bound);

        Assert.True(bound.WaitForServerAtStart);
        Assert.False(new ZabbixActiveAgentOptions().WaitForServerAtStart);
    }

    [Fact]
    public void An_agent_s_host_name_defaults_to_the_machine_s_whole_host_name_as_zabbix_s_own_agent_registers()
    {
        // Zabbix's agent defaults Hostname to system.hostname: gethostname on Linux and macOS (dots and all), the NetBIOS
        // name on Windows. Environment.MachineName stops at the first dot, so a dotted host would register as another.
        string expected = OperatingSystem.IsWindows() ? Environment.MachineName : Dns.GetHostName();

        Assert.Equal(expected, ZabbixLocalHost.Name);
        Assert.Equal(expected, new ZabbixActiveAgentOptions().HostName);
        Assert.Equal(expected, new ZabbixPassiveAgentOptions().HostName);
    }

    [Fact]
    public async Task The_health_check_is_degraded_until_the_first_item_list_and_then_is_not()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(ActiveAgentTests.Items);
        var time = new FakeTimeProvider();
        using var logs = new LogProbe();
        using IHost host = Host(server.Node, time, logs, _ => { });

        await host.StartAsync(Cancel).WaitAsync(Guard, Cancel);
        ZabbixActiveAgentDestination agent = Destination(host);
        await server.Asked.WaitAsync(Guard, Cancel);
        HealthCheckResult waiting = await HealthAsync(agent, time);
        server.Release();
        await logs.WaitForAsync(3200).WaitAsync(Guard, Cancel);
        HealthCheckResult listed = await HealthAsync(agent, time);
        await host.StopAsync(Cancel);

        Assert.Equal(HealthStatus.Degraded, waiting.Status);
        Assert.Contains("no item list", waiting.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("no item list", listed.Description, StringComparison.Ordinal);
        Assert.Equal(time.GetUtcNow(), listed.Data["lastConfigured"]);
    }

    [Fact]
    public void A_push_agent_s_status_never_waits_for_an_item_list()
    {
        var status = new ZabbixComponentStatus("push");

        Assert.False(status.IsAwaitingConfiguration);
        Assert.Null(status.LastConfigured);
    }
}
