// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The active proxy's start doesn't wait on the Zabbix server (docs/adr/0020-start-without-the-server.md): the host starts and
/// signals it while the server holds its answer, the first <c>proxy config</c> is the configuration loop's first turn, the
/// trapper accepts from the start and answers "failed" until a configuration is admitted, and
/// <see cref="ZabbixProxyOptions.WaitForServerAtStart"/> brings the old order back, failing the start with the turn. The
/// server here holds every <c>proxy config</c> reply until the test lets it go, and the clock is never advanced.
/// </summary>
public sealed class ActiveProxyStartTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(15);
    private const string Configuration = """
        {"full_sync":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},
        "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[[100,2,10,"cpu",0,"",0]]}},"config_revision":1}
        """;
    private const string Refused = """{"response":"failed","info":"proxy \"proxy-01\" not found"}""";
    private const string Success = """{"response":"success"}""";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>
    /// A server that answers <c>proxy config</c> only once <see cref="Release"/> is called, with its first reply and then,
    /// when it has one, its second, and everything else at once.
    /// </summary>
    private sealed class HoldingServer : IAsyncDisposable
    {
        private readonly ZabbixListener _listener;
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _askedAgain = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string _configuration;
        private readonly string? _then;
        private int _answered;

        private HoldingServer(string configuration, string? then)
        {
            _configuration = configuration;
            _then = then;
            _listener = new ZabbixListener(new ZabbixListenerOptions { Address = "127.0.0.1", Port = 0, AllowedPeers = { "127.0.0.1" } }, HandleAsync,
                new SocketTransportFactory(Options.Create(new SocketTransportOptions()), NullLoggerFactory.Instance));
        }

        public static async Task<HoldingServer> StartAsync(string configuration, string? then = null)
        {
            var server = new HoldingServer(configuration, then);
            await server._listener.OnStartingAsync(default);
            await server._listener.StartAsync(default);
            return server;
        }

        public ZabbixServerNode Node => new(((IPEndPoint)_listener.LocalEndPoints[0]).Address.ToString(), ((IPEndPoint)_listener.LocalEndPoints[0]).Port);

        /// <summary>Completes when the first <c>proxy config</c> arrives.</summary>
        public Task Asked => _asked.Task;

        /// <summary>Completes when a second <c>proxy config</c> has been answered.</summary>
        public Task AnsweredAgain => _askedAgain.Task;

        /// <summary>How many <c>proxy config</c> requests have been answered.</summary>
        public int Answered => Volatile.Read(ref _answered);

        public void Release() => _released.TrySetResult();

        private async ValueTask<ReadOnlyMemory<byte>> HandleAsync(ZabbixRequest request, CancellationToken cancellationToken)
        {
            using JsonDocument frame = JsonDocument.Parse(request.Payload);
            if (frame.RootElement.GetProperty("request").GetString() != "proxy config")
                return Encoding.UTF8.GetBytes(Success);
            _asked.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);
            int answered = Interlocked.Increment(ref _answered);
            if (answered == 2) _askedAgain.TrySetResult();
            return Encoding.UTF8.GetBytes(answered > 1 && _then is not null ? _then : _configuration);
        }

        public async ValueTask DisposeAsync()
        {
            Release();
            await _listener.OnStoppingAsync(default);
            await _listener.OnStopAsync(default);
            await _listener.OnStoppedAsync(default);
            await _listener.DisposeAsync();
        }
    }

    private static IHost Host(ZabbixServerNode node, FakeTimeProvider time, Action<ZabbixProxyOptions> configure)
    {
        HostApplicationBuilder builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddZabbixActiveProxy("proxy-01")
            .WithServer(node.ToDnsEndPoint())
            .Listen(IPAddress.Loopback, 0)
            .AllowPeer(IPAddress.Loopback)
            .Configure(o =>
            {
                o.Connection.Timeout = TimeSpan.FromDays(1);                                 // the clock never moves: nothing times out
                o.ConfigurationInterval = TimeSpan.FromDays(1);
                o.DataInterval = TimeSpan.FromDays(1);
                configure(o);
            });
        return builder.Build();
    }

    private static ZabbixActiveProxy Proxy(IHost host) => host.Services.GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01");

    // The admission rule follows the pull on the loop's own task, with nothing between them to wait on: the test yields
    // until the proxy holds the revision, within the guard.
    private static async Task AdmittedAsync(ZabbixActiveProxy proxy)
    {
        using var waited = new CancellationTokenSource(Guard);
        while (proxy.Configuration.ConfigurationRevision != 1)
        {
            waited.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    // The status learns of the configuration after the admission rule is published, on the same task: a test that reads the
    // status waits for the status, since the revision is visible a moment before it.
    private static async Task ConfiguredAsync(ZabbixActiveProxy proxy)
    {
        using var waited = new CancellationTokenSource(Guard);
        while (proxy.Status.LastConfigured is null)
        {
            waited.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private static ZabbixSender Sender(ZabbixActiveProxy proxy)
    {
        var trapper = (IPEndPoint)proxy.Listener!.LocalEndPoints[0]!;
        return new ZabbixSender(trapper.Address.ToString(), trapper.Port);
    }

    [Fact]
    public async Task A_host_starts_and_signals_started_while_the_server_has_not_answered_the_first_proxy_config()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Configuration);
        using IHost host = Host(server.Node, new FakeTimeProvider(), _ => { });

        await host.StartAsync(Cancel).WaitAsync(Guard, Cancel);
        bool started = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.IsCancellationRequested;
        await server.Asked.WaitAsync(Guard, Cancel);                                        // the loop's first turn, after the start
        long before = Proxy(host).Configuration.ConfigurationRevision;
        server.Release();
        await AdmittedAsync(Proxy(host)).WaitAsync(Guard, Cancel);
        await host.StopAsync(Cancel);

        Assert.True(started);
        Assert.Equal(0, before);
    }

    [Fact]
    public async Task A_proxy_constructed_without_a_host_returns_from_its_start_before_the_server_answers()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Configuration);
        var options = new ZabbixProxyOptions
        {
            Name = "proxy-01",
            Server = server.Node.ToString(),
            UseTrapper = false,
            ConfigurationInterval = TimeSpan.FromDays(1),
            DataInterval = TimeSpan.FromDays(1),
            Connection = { Timeout = TimeSpan.FromDays(1) },
        };
        await using var proxy = new ZabbixActiveProxy(options, NullLoggerFactory.Instance, new FakeTimeProvider(), null);

        await proxy.StartAsync(Cancel).WaitAsync(Guard, Cancel);
        await server.Asked.WaitAsync(Guard, Cancel);

        Assert.Equal(0, server.Answered);
        Assert.Null(proxy.Status.LastConfigured);
    }

    [Fact]
    public async Task With_WaitForServerAtStart_the_start_returns_only_after_the_first_configuration()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Configuration);
        using IHost host = Host(server.Node, new FakeTimeProvider(), o => o.WaitForServerAtStart = true);

        Task starting = host.StartAsync(Cancel);
        await server.Asked.WaitAsync(Guard, Cancel);
        bool waiting = !starting.IsCompleted;
        server.Release();
        await starting.WaitAsync(Guard, Cancel);
        long revision = Proxy(host).Configuration.ConfigurationRevision;
        await host.StopAsync(Cancel);

        Assert.True(waiting);
        Assert.Equal(1, revision);
    }

    [Fact]
    public async Task With_WaitForServerAtStart_a_refusal_ends_the_wait_and_the_loop_asks_again_after_its_backoff()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Refused);
        server.Release();
        var time = new WatchedClock();
        using IHost host = Host(server.Node, time, o =>
        {
            o.WaitForServerAtStart = true;
            o.Resilience.Config.Retry.UseJitter = false;
        });

        await host.StartAsync(Cancel).WaitAsync(Guard, Cancel);                             // the server answered: no wait for more
        ZabbixActiveProxy proxy = Proxy(host);
        int answeredAtStart = server.Answered;
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(2), Cancel).WaitAsync(Guard, Cancel);   // the loop backs off from that refusal
        time.Advance(TimeSpan.FromSeconds(2));
        await server.AnsweredAgain.WaitAsync(Guard, Cancel);
        await host.StopAsync(Cancel);

        Assert.Equal(1, answeredAtStart);
        Assert.Equal(0, proxy.Configuration.ConfigurationRevision);
        Assert.Null(proxy.Status.LastConfigured);
    }

    [Fact]
    public async Task A_refusal_is_the_status_s_LastRefusal_in_the_server_s_words_until_a_configuration_is_admitted()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Refused, then: Configuration);
        server.Release();
        var time = new WatchedClock();
        using IHost host = Host(server.Node, time, o =>
        {
            o.WaitForServerAtStart = true;
            o.Resilience.Config.Retry.UseJitter = false;
        });

        await host.StartAsync(Cancel).WaitAsync(Guard, Cancel);                             // the refusal ended the wait
        ZabbixActiveProxy proxy = Proxy(host);
        (string? refusal, DateTimeOffset? configured) = (proxy.Status.LastRefusal, proxy.Status.LastConfigured);
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(2), Cancel).WaitAsync(Guard, Cancel);   // the loop backs off from it
        time.Advance(TimeSpan.FromSeconds(2));
        // The second answer is the configuration: the status clears the refusal on the loop's task once it is admitted.
        using (var waited = new CancellationTokenSource(Guard))
        {
            while (proxy.Status.LastRefusal is not null)
            {
                waited.Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
        }
        await host.StopAsync(Cancel);

        Assert.Equal("proxy \"proxy-01\" not found", refusal);
        Assert.Null(configured);
        Assert.NotNull(proxy.Status.LastConfigured);
        Assert.Equal(1, proxy.Configuration.ConfigurationRevision);
    }

    [Fact]
    public async Task With_WaitForServerAtStart_a_server_that_never_answers_holds_the_start_until_its_token_ends_it()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Configuration);   // never released
        using IHost host = Host(server.Node, new FakeTimeProvider(), o => o.WaitForServerAtStart = true);
        using var starting = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        Task start = host.StartAsync(starting.Token);
        await server.Asked.WaitAsync(Guard, Cancel);
        bool waiting = !start.IsCompleted;
        await starting.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start.WaitAsync(Guard, Cancel));
        Assert.True(waiting);
        Assert.Equal(0, server.Answered);
    }

    [Fact]
    public void WaitForServerAtStart_binds_from_a_proxy_row_and_is_unset_by_default()
    {
        var services = new ServiceCollection();
        services.AddZabbixProxies(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Zabbix:Proxies:p1:Server"] = "zbx1",
            ["Zabbix:Proxies:p1:WaitForServerAtStart"] = "true",
            ["Zabbix:Proxies:p1:Trapper:Port"] = "0",
            ["Zabbix:Proxies:p1:Trapper:AllowedPeers:0"] = "127.0.0.1",
        }).Build().GetSection(ZabbixConfigurationSections.Section));
        using ServiceProvider provider = services.BuildValidated();

        Assert.True(provider.GetRequiredKeyedService<ZabbixActiveProxy>("p1").Options.WaitForServerAtStart);
        Assert.False(new ZabbixProxyOptions().WaitForServerAtStart);
    }

    [Fact]
    public async Task The_trapper_accepts_at_start_and_refuses_the_whole_frame_until_the_first_configuration_then_admits()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Configuration);
        using IHost host = Host(server.Node, new FakeTimeProvider(), _ => { });

        await host.StartAsync(Cancel).WaitAsync(Guard, Cancel);
        ZabbixActiveProxy proxy = Proxy(host);
        using ZabbixSender sender = Sender(proxy);
        // Refused, not taken with the value failed: an agent keeps a refused batch and sends it again, and drops a failed value.
        ZabbixTrapperRefusedException early = await Assert.ThrowsAsync<ZabbixTrapperRefusedException>(
            () => sender.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch)], Cancel).WaitAsync(Guard, Cancel));
        server.Release();
        await AdmittedAsync(proxy).WaitAsync(Guard, Cancel);
        ZabbixSenderResponse admitted = await sender.SendAsync([new ZabbixValue("web-01", "cpu", "2", DateTimeOffset.UnixEpoch)], Cancel).WaitAsync(Guard, Cancel);
        await host.StopAsync(Cancel);

        Assert.Contains("no configuration from the server yet", early.Message, StringComparison.Ordinal);
        Assert.Equal((1, 0), (admitted.Processed, admitted.Failed));
    }

    [Fact]
    public async Task The_health_check_is_degraded_until_the_first_configuration_and_then_is_not()
    {
        await using HoldingServer server = await HoldingServer.StartAsync(Configuration);
        var time = new FakeTimeProvider();
        using IHost host = Host(server.Node, time, _ => { });

        await host.StartAsync(Cancel).WaitAsync(Guard, Cancel);
        ZabbixActiveProxy proxy = Proxy(host);
        await server.Asked.WaitAsync(Guard, Cancel);
        HealthCheckResult waiting = await new ZabbixComponentHealthCheck(proxy.Status, time).CheckHealthAsync(new HealthCheckContext(), Cancel);
        server.Release();
        await ConfiguredAsync(proxy).WaitAsync(Guard, Cancel);
        HealthCheckResult configured = await new ZabbixComponentHealthCheck(proxy.Status, time).CheckHealthAsync(new HealthCheckContext(), Cancel);
        await host.StopAsync(Cancel);

        Assert.Equal(HealthStatus.Degraded, waiting.Status);
        Assert.Contains("no item list or configuration", waiting.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("no item list or configuration", configured.Description ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(time.GetUtcNow(), configured.Data["lastConfigured"]);
    }
}
