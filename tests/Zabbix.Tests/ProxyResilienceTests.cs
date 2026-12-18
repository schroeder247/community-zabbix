// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Polly;

namespace Community.Zabbix.Tests;

/// <summary>
/// The active proxy's connection policies (docs/adr/0014-connection-resilience.md): a configuration the server refused is
/// asked for again on the Config pipeline, from 2 seconds and doubling, instead of at the next tick; a pull may take
/// upstream's 600 seconds once connected; and a turn of <c>proxy data</c> that failed goes again on the Upload pipeline,
/// with the same ids, after the delay the proxy's options give. The proxy runs on a watched fake clock, which the test moves
/// only once the proxy waits on it.
/// </summary>
public sealed class ProxyResilienceTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(15);
    private const string Hosts = "[10,\"web-01\",0]";
    private const string Items = "[100,2,10,\"cpu\",0,\"\",0]";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Running(ServiceProvider Provider, IHostedLifecycleService Hosted, ZabbixActiveProxy Proxy, FakeLogCollector Logs, WatchedClock Time) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Hosted.StoppingAsync(default);
            // A loop between turns waits on the day-long cadence, and sees the stop at its next turn: the clock moves until then.
            await Time.StepUntilAsync(Hosted.StopAsync(default), TimeSpan.FromDays(1));
            await Hosted.StoppedAsync(default);
            await Provider.DisposeAsync();
        }
    }

    // An active proxy of `server` on `time`, which nothing but the policy under test moves: no cadence ticks while it runs.
    private static ServiceProvider Proxy(ZabbixServerNode server, WatchedClock time, Action<ZabbixResilienceOptions> resilience, Action<ZabbixProxyOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(time);
        services.AddLogging(logging => logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug));
        services.AddZabbixActiveProxy("proxy-01")
            .WithServer(server.ToDnsEndPoint())
            .Listen(IPAddress.Loopback, 0)
            .AllowPeer(IPAddress.Loopback)
            .Configure(o =>
            {
                o.ConfigurationInterval = TimeSpan.FromDays(1);
                o.DataInterval = TimeSpan.FromDays(1);
                o.Connection.Timeout = TimeSpan.FromDays(1);
                configure?.Invoke(o);
            })
            .ConfigureResilience(resilience);
        return services.BuildValidated();
    }

    private static async Task<Running> StartAsync(ServiceProvider provider, WatchedClock time)
    {
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();
        await StartAsync(hosted);
        return new Running(provider, hosted, provider.GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01"), provider.GetFakeLogCollector(), time);
    }

    private static async Task StartAsync(IHostedLifecycleService hosted)
    {
        await hosted.StartingAsync(Cancel);
        await hosted.StartAsync(Cancel);
    }

    // The frames of one kind the server received since it was last asked.
    private static int Take(FakeProxyServer server, string request)
    {
        int frames = 0;
        while (server.Frames.Reader.TryRead(out JsonElement frame))
            if (frame.GetProperty("request").GetString() == request) frames++;
        return frames;
    }

    private static async Task<FakeLogRecord> LoggedAsync(FakeLogCollector logs, int id)
    {
        using var waited = new CancellationTokenSource(Guard);
        await foreach (FakeLogRecord record in logs.GetLogsAsync(waited.Token))
            if (record.Id.Id == id) return record;
        throw new InvalidOperationException($"event {id} was not logged");
    }

    // The admission rule a pulled configuration becomes follows the pull's event (7000) on the loop's own task, with nothing
    // between them to wait on: the test yields until the proxy holds the revision, within the guard.
    private static async Task AdmittedAsync(ZabbixActiveProxy proxy, long revision)
    {
        using var waited = new CancellationTokenSource(Guard);
        while (proxy.Configuration.ConfigurationRevision != revision)
        {
            waited.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    [Fact]
    public async Task A_refused_configuration_is_asked_for_again_with_backoff_not_at_the_next_tick()
    {
        await using var server = new FakeProxyServer();
        server.Configure(Hosts, Items);
        server.RefuseConfigs = 3;
        await server.StartAsync();
        var time = new WatchedClock();

        await using Running proxy = await StartAsync(Proxy(server.Node, time, resilience => resilience.Config.Retry.UseJitter = false), time);
        var pulled = new List<int>();
        foreach (int seconds in new[] { 2, 4, 8 })
        {
            await time.WaitForTimerAsync(TimeSpan.FromSeconds(seconds), Cancel).WaitAsync(Guard, Cancel);
            pulled.Add(Take(server, "proxy config"));
            time.Advance(TimeSpan.FromSeconds(seconds));
        }
        await LoggedAsync(proxy.Logs, 7000);                                                 // the fourth pull: the configuration
        await AdmittedAsync(proxy.Proxy, revision: 1);                                       // and the rule it becomes

        Assert.Equal([1, 1, 1], pulled);                                                     // one pull each time, none at a tick
        Assert.Equal(1, proxy.Proxy.Configuration.ConfigurationRevision);
        Assert.Equal(3, proxy.Logs.GetSnapshot().Count(record => record.Id.Id == 7002));
    }

    [Fact]
    public async Task A_configuration_may_take_upstream_s_600_seconds_once_the_proxy_is_connected()
    {
        Channel<TaskCompletionSource> asked = Channel.CreateUnbounded<TaskCompletionSource>();
        const string Configuration = """
            {"full_sync":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},
            "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[[100,2,10,"cpu",0,"",0]]}},"config_revision":1}
            """;
        await using var slow = new FramesTests.Peer(async (stream, _, stopping) =>
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await asked.Writer.WriteAsync(release, stopping);
            await release.Task.WaitAsync(stopping);
            await ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(Configuration), stopping);
        });
        var time = new WatchedClock();
        // A pull would be cut at the connection's 10 seconds without the 600.
        await using ServiceProvider provider = Proxy(slow.Node, time, _ => { }, o => o.Connection.Timeout = TimeSpan.FromSeconds(10));
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();
        await StartAsync(hosted).WaitAsync(Guard, Cancel);                                   // the first pull is the loop's first turn
        await using var running = new Running(provider, hosted, provider.GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01"), provider.GetFakeLogCollector(), time);
        TaskCompletionSource pull = await asked.Reader.ReadAsync(Cancel).AsTask().WaitAsync(Guard, Cancel);
        time.Advance(TimeSpan.FromSeconds(30));
        pull.SetResult();
        await AdmittedAsync(running.Proxy, revision: 1);

        Assert.Equal(1, running.Proxy.Configuration.ConfigurationRevision);
    }

    [Fact]
    public async Task A_turn_that_failed_goes_again_on_the_upload_pipeline_after_the_proxy_s_delay_with_the_same_ids()
    {
        await using var server = new FakeProxyServer();
        server.Configure(Hosts, Items);
        server.DropPages = 1;                                                                // the first page's connection closes with no reply
        await server.StartAsync();
        var time = new WatchedClock();
        await using Running proxy = await StartAsync(Proxy(server.Node, time, resilience =>
        {
            resilience.Upload.Retry.Delay = TimeSpan.FromSeconds(5);
            resilience.Upload.Retry.BackoffType = DelayBackoffType.Constant;
            resilience.Upload.Retry.UseJitter = false;
        }, o => o.WaitForServerAtStart = true), time);                                       // web-01 is admitted when the start returns
        var trapped = (IPEndPoint)proxy.Proxy.Listener!.LocalEndPoints[0]!;
        using var sender = new ZabbixSender(trapped.Address.ToString(), trapped.Port);

        await sender.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch)], Cancel);
        JsonElement cut = await server.NextAsync("proxy data").WaitAsync(Guard, Cancel);
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(5), Cancel).WaitAsync(Guard, Cancel);   // not the day-long tick: the Upload's delay
        time.Advance(TimeSpan.FromSeconds(5));
        JsonElement resent = await server.NextAsync("proxy data").WaitAsync(Guard, Cancel);

        Assert.Equal(cut.GetProperty("history data")[0].GetProperty("id").GetInt64(), resent.GetProperty("history data")[0].GetProperty("id").GetInt64());
        Assert.Equal(["1"], server.Stored.Select(value => value.Value));
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7016);
    }
}
