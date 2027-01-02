// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The extension points behind the <c>Register-Zbx*ProxyDataProvider</c>/<c>TaskHandler</c> cmdlets: a builder's
/// <c>AddProvider</c> merges a provider's page into the upload loop's own, and its
/// <c>OnTask</c> runs a task the server hands back in its acknowledgement and uploads the result.
/// </summary>
public sealed class ProxyProviderTests
{
    private const string Hosts = "[10,\"web-01\",0]";
    private const string Items = "[100,2,10,\"cpu\",0,\"\",0]";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(15);

    private sealed record Running(ServiceProvider Provider, ZabbixActiveProxy Proxy, FakeLogCollector Logs) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            var hosted = (IHostedLifecycleService)Provider.GetServices<IHostedService>().Single();
            await hosted.StoppingAsync(default);
            await hosted.StopAsync(default);
            await hosted.StoppedAsync(default);
            await Provider.DisposeAsync();
        }
    }

    private static async Task<Running> StartAsync(ZabbixServerNode server, Action<IZabbixActiveProxyBuilder>? compose = null, bool waitForServerAtStart = false)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug));
        services.AddMetrics();
        IZabbixActiveProxyBuilder proxy = services.AddZabbixActiveProxy("proxy-01")
            .WithServer(server.ToDnsEndPoint())
            .Listen(System.Net.IPAddress.Loopback, 0)
            .AllowPeer(System.Net.IPAddress.Loopback)
            .Configure(o =>
            {
                o.DataInterval = TimeSpan.FromMilliseconds(20);
                o.ConfigurationInterval = TimeSpan.FromMinutes(1);
                o.WaitForServerAtStart = waitForServerAtStart;
            });
        compose?.Invoke(proxy);
        ServiceProvider provider = services.BuildValidated();
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        startup.CancelAfter(Guard);
        await hosted.StartingAsync(startup.Token);
        await hosted.StartAsync(startup.Token);
        return new Running(provider, provider.GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01"), provider.GetFakeLogCollector());
    }

    private static async Task<FakeProxyServer> ServerAsync()
    {
        var server = new FakeProxyServer();
        server.Configure(Hosts, Items);
        await server.StartAsync();
        return server;
    }

    [Fact]
    public async Task A_registered_provider_s_page_reaches_the_server()
    {
        await using FakeProxyServer server = await ServerAsync();
        await using Running proxy = await StartAsync(server.Node, builder => builder.AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
            new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "provided")] })));

        JsonElement page = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);

        JsonElement item = Assert.Single(page.GetProperty("history data").EnumerateArray());
        Assert.Equal("provided", item.GetProperty("value").GetString());
    }

    [Fact]
    public async Task A_task_in_the_ack_reaches_the_handler_and_its_result_is_uploaded()
    {
        await using FakeProxyServer server = await ServerAsync();
        server.PendingTasksJson = """[{"type":2,"clock":42,"ttl":0,"command_type":0,"command":"echo hi","execute_on":1,"parent_taskid":7}]""";
        var seen = new TaskCompletionSource<ZabbixProxyTask>();
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .OnTask((task, _) =>
            {
                seen.TrySetResult(task);
                return ValueTask.FromResult<ZabbixProxyTaskResult?>(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, status: 0, "ok", task.ParentTaskId ?? 0UL));
            })
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "kick")] })));

        ZabbixProxyTask task = await seen.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);

        Assert.Equal("echo hi", task.Command);
        Assert.Equal(7UL, task.ParentTaskId);
        JsonElement resultFrame = await WaitForAsync(server, static frame => frame.TryGetProperty("tasks", out _));
        JsonElement result = resultFrame.GetProperty("tasks")[0];
        Assert.Equal("ok", result.GetProperty("info").GetString());
        Assert.Equal(7, result.GetProperty("parent_taskid").GetInt64());
    }

    [Fact]
    public async Task A_task_that_runs_long_holds_no_upload_and_its_result_follows_when_it_returns()
    {
        // Upstream's task manager runs remote commands apart from the data sender: a command that runs for minutes must
        // not stop the proxy's uploads for as long, so pages keep going up while the handler is still running.
        await using FakeProxyServer server = await ServerAsync();
        server.PendingTasksJson = """[{"type":2,"clock":42,"ttl":0,"command_type":0,"command":"sleep 600","execute_on":1,"parent_taskid":8}]""";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .OnTask(async ValueTask<ZabbixProxyTaskResult?> (task, cancellationToken) =>
            {
                started.TrySetResult();
                await release.Task.WaitAsync(cancellationToken);
                return new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, status: 0, "slept", task.ParentTaskId ?? 0UL);
            })
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "kick")] })));

        await started.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
        server.Drain();
        JsonElement during = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);
        JsonElement later = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);
        release.TrySetResult();
        JsonElement resultFrame = await WaitForAsync(server, static frame => frame.TryGetProperty("tasks", out _));

        Assert.False(during.TryGetProperty("tasks", out _));                                  // still running: no result yet
        Assert.False(later.TryGetProperty("tasks", out _));
        JsonElement result = Assert.Single(resultFrame.GetProperty("tasks").EnumerateArray());
        Assert.Equal("slept", result.GetProperty("info").GetString());
        Assert.Equal(8, result.GetProperty("parent_taskid").GetInt64());
    }

    [Fact]
    public async Task Task_results_go_up_while_the_server_holds_the_history()
    {
        // A full history cache disables history uploads only: a remote command's result goes up with the held proxy's
        // probe, rather than waiting for the cache to drain.
        await using FakeProxyServer server = await ServerAsync();
        server.UploadDisabled = true;
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "kick")] })));
        await WaitForAsync(server, static frame => !frame.TryGetProperty("history data", out _));   // held: the probe asks without history

        proxy.Proxy.TasksStore!.TryWrite(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, DateTimeOffset.FromUnixTimeSeconds(9), TimeSpan.Zero, status: 0, "done", 3));
        JsonElement probe = await WaitForAsync(server, static frame => frame.TryGetProperty("tasks", out _));
        await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);   // the probe after: the results settled

        Assert.False(probe.TryGetProperty("history data", out _));
        Assert.Equal(3, Assert.Single(probe.GetProperty("tasks").EnumerateArray()).GetProperty("parent_taskid").GetInt64());
        Assert.Equal("done", Assert.Single(server.StoredTasks).Info);
        Assert.Equal(0, proxy.Proxy.TasksStore.Count);
        Assert.True(proxy.Proxy.IsHeld);
    }

    [Fact]
    public async Task An_idle_proxy_whose_providers_give_nothing_still_asks_and_gets_the_server_s_tasks()
    {
        // The server hands tasks only in its reply to proxy data: an idle proxy sends an empty page every data interval,
        // and a registered provider that gives nothing must not stop that (every PowerShell active proxy session has one).
        await using FakeProxyServer server = await ServerAsync();
        server.PendingTasksJson = """[{"type":2,"clock":42,"ttl":0,"command_type":0,"command":"echo idle","execute_on":1,"parent_taskid":11}]""";
        var seen = new TaskCompletionSource<ZabbixProxyTask>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .OnTask((task, _) =>
            {
                seen.TrySetResult(task);
                return ValueTask.FromResult<ZabbixProxyTaskResult?>(ZabbixProxyTaskResult.Completed(task, "ran"));
            })
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(null)));

        ZabbixProxyTask task = await seen.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
        JsonElement result = await WaitForAsync(server, static frame => frame.TryGetProperty("tasks", out _));

        Assert.Equal("echo idle", task.Command);
        Assert.Equal("ran", result.GetProperty("tasks")[0].GetProperty("info").GetString());
    }

    [Fact]
    public async Task A_remote_command_past_its_time_to_live_is_reported_expired_without_running()
    {
        // Queued behind a long command, one the server has stopped waiting for is not run, as upstream's task manager
        // answers it.
        await using FakeProxyServer server = await ServerAsync();
        server.PendingTasksJson = """[{"type":2,"clock":1700000000,"ttl":60,"command_type":0,"command":"echo late","execute_on":1,"parent_taskid":12}]""";
        int ran = 0;
        await using Running proxy = await StartAsync(server.Node, builder => builder.OnTask((task, _) =>
        {
            Interlocked.Increment(ref ran);
            return ValueTask.FromResult<ZabbixProxyTaskResult?>(ZabbixProxyTaskResult.Completed(task, "ran"));
        }));

        JsonElement frame = await WaitForAsync(server, static frame => frame.TryGetProperty("tasks", out _));

        JsonElement result = frame.GetProperty("tasks")[0];
        Assert.Equal(1, result.GetProperty("status").GetInt32());
        Assert.Equal("The remote command has been expired.", result.GetProperty("info").GetString());
        Assert.Equal(0, Volatile.Read(ref ran));
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7021);
    }

    [Fact]
    public async Task Dispose_cancels_a_task_that_is_running()
    {
        // The synchronous Dispose stops the task runner as DisposeAsync does: the handler's token is the proxy's stopping.
        await using FakeProxyServer server = await ServerAsync();
        server.PendingTasksJson = """[{"type":2,"clock":42,"ttl":0,"command_type":0,"command":"sleep 600","execute_on":1,"parent_taskid":13}]""";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01").WithServer(server.Node.ToDnsEndPoint())
            .Configure(options => options.DataInterval = TimeSpan.FromMilliseconds(200))
            .OnTask(async ValueTask<ZabbixProxyTaskResult?> (task, cancellationToken) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                finally
                {
                    cancelled.TrySetResult();                                   // nothing but the token ends the delay
                }

                return null;
            })
            .Build();
        await proxy.StartAsync(TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);

#pragma warning disable CA1849 // the synchronous Dispose is the one under test
        proxy.Dispose();
#pragma warning restore CA1849

        await cancelled.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_provider_that_throws_is_logged_and_does_not_stop_the_turn()
    {
        await using FakeProxyServer server = await ServerAsync();
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .AddProvider((_, _) => throw new InvalidOperationException("boom"))
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "still-sent")] })));

        JsonElement page = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);

        Assert.Equal("still-sent", page.GetProperty("history data")[0].GetProperty("value").GetString());
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7017 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A_task_handler_that_throws_is_logged_and_reports_the_failure_back()
    {
        await using FakeProxyServer server = await ServerAsync();
        server.PendingTasksJson = """[{"type":2,"clock":42,"ttl":0,"command_type":0,"command":"echo hi","execute_on":1,"parent_taskid":9}]""";
        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .OnTask((_, _) =>
            {
                handled.TrySetResult();
                throw new InvalidOperationException("handler boom");
            })
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "kick")] })));

        await handled.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
        JsonElement frame = await WaitForAsync(server, static frame => frame.TryGetProperty("tasks", out _));

        JsonElement result = frame.GetProperty("tasks")[0];
        Assert.Equal(1, result.GetProperty("status").GetInt32());
        Assert.Equal("handler boom", result.GetProperty("info").GetString());
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7018 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Providers_are_asked_in_the_order_they_were_added_and_their_pages_go_in_one_upload()
    {
        await using FakeProxyServer server = await ServerAsync();
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "first")] }))
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(null))
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(2, 100, new ZabbixClock(1_700_000_000, 0), "second")] })));

        JsonElement page = await WaitForAsync(server, static frame => frame.TryGetProperty("history data", out _));

        Assert.Equal(["first", "second"], page.GetProperty("history data").EnumerateArray().Select(row => row.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task Availability_and_task_results_written_to_their_stores_reach_the_server()
    {
        await using FakeProxyServer server = await ServerAsync();
        await using Running proxy = await StartAsync(server.Node);

        await proxy.Proxy.AvailabilityStore!.WriteAsync(new ZabbixProxyAvailabilityItem(interfaceId: 7, available: ZabbixAvailability.True, error: null), TestContext.Current.CancellationToken);
        await proxy.Proxy.TasksStore!.WriteAsync(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, clock: DateTimeOffset.FromUnixTimeSeconds(42), ttl: TimeSpan.Zero, status: 0, "done", parentTaskId: 11), TestContext.Current.CancellationToken);
        await WaitForAsync(server, frame => server.StoredAvailability.Count > 0 && server.StoredTasks.Count > 0);

        ZabbixProxyAvailabilityItem availability = Assert.Single(server.StoredAvailability);
        Assert.Equal((7UL, ZabbixAvailability.True), (availability.InterfaceId, availability.Available));
        ZabbixProxyTaskResult result = Assert.Single(server.StoredTasks);
        Assert.Equal(("done", 11UL), (result.Info, result.ParentTaskId));
    }

    // A provider numbering its rows from the clock: the first upload carries its row, every later one only the store's.
    private static Action<IZabbixActiveProxyBuilder> ClockNumberedProvider(string value)
    {
        int asked = 0;
        return builder => builder.AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(Interlocked.Increment(ref asked) == 1
            ? new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1_700_000_000_000, 100, new ZabbixClock(1_700_000_000, 0), value)] }
            : null));
    }

    private static bool Carries(JsonElement frame, string value)
        => frame.TryGetProperty("history data", out JsonElement rows) && rows.EnumerateArray().Any(row => row.GetProperty("value").GetString() == value);

    private static long[] Ids(JsonElement frame) => [.. frame.GetProperty("history data").EnumerateArray().Select(row => row.GetProperty("id").GetInt64())];

    // A provider already knows the numeric item id. The store needs the server's mapping from host and key.
    // The upload loop can run before the configuration loop has admitted it, even after StartAsync returns.
    [Fact]
    public async Task A_provider_upload_does_not_mean_the_store_can_admit_a_host_and_key()
    {
        await using FakeProxyServer server = await ServerAsync();
        server.RefuseConfigs = int.MaxValue;
        await using Running proxy = await StartAsync(server.Node, ClockNumberedProvider("provided"));
        await WaitForAsync(server, static frame => Carries(frame, "provided"));
        Assert.Empty(proxy.Proxy.Configuration.Items);

        await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "cpu", "early", DateTimeOffset.FromUnixTimeSeconds(1_700_000_001)), TestContext.Current.CancellationToken);

        Assert.Equal(1, proxy.Proxy.Store.DroppedCount);
        Assert.Equal(0, proxy.Proxy.Store.Count);
        Assert.Equal("provided", Assert.Single(server.Stored).Value);
    }

    [Fact]
    public async Task A_provider_s_ids_above_the_store_s_never_make_the_server_drop_the_values_the_store_sends_after_them()
    {
        // The server drops a row whose id is not above the last one it took in the session, and answers success all the
        // same (FakeProxyServer, as process_history_data_by_itemids does): the store's own small sequences, sent after a
        // provider's row numbered from the clock, would otherwise be lost without a word.
        await using FakeProxyServer server = await ServerAsync();
        await using Running proxy = await StartAsync(server.Node, ClockNumberedProvider("provided"), waitForServerAtStart: true);
        Assert.Equal(100UL, Assert.Single(proxy.Proxy.Configuration.Items).Key);
        JsonElement provided = await WaitForAsync(server, static frame => Carries(frame, "provided"));

        await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "cpu", "stored", DateTimeOffset.FromUnixTimeSeconds(1_700_000_001)), TestContext.Current.CancellationToken);
        Assert.Equal(0, proxy.Proxy.Store.DroppedCount);
        JsonElement stored = await WaitForAsync(server, static frame => Carries(frame, "stored"));

        Assert.Equal(["provided", "stored"], server.Stored.Select(value => value.Value));
        Assert.Equal([1_700_000_000_000L], Ids(provided));                                   // a provider's id that rises goes as it is
        Assert.Equal([1_700_000_000_001L], Ids(stored));                                     // the store's sequence 1 does not: the next id
    }

    [Fact]
    public async Task A_page_the_server_stored_before_the_connection_was_cut_goes_again_with_the_ids_it_went_with_and_is_stored_once()
    {
        await using FakeProxyServer server = await ServerAsync();
        await using Running proxy = await StartAsync(server.Node, ClockNumberedProvider("provided"), waitForServerAtStart: true);
        Assert.Equal(100UL, Assert.Single(proxy.Proxy.Configuration.Items).Key);
        await WaitForAsync(server, static frame => Carries(frame, "provided"));
        server.CutAfterStoring = 1;                                                          // the next page is stored and its reply lost

        await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "cpu", "once", DateTimeOffset.FromUnixTimeSeconds(1_700_000_001)), TestContext.Current.CancellationToken);
        Assert.Equal(0, proxy.Proxy.Store.DroppedCount);
        JsonElement cut = await WaitForAsync(server, static frame => Carries(frame, "once"));
        JsonElement again = await WaitForAsync(server, static frame => Carries(frame, "once"));

        Assert.Equal(Ids(cut), Ids(again));                                                  // renumbered once, then kept: the server drops the copy
        Assert.Equal(["provided", "once"], server.Stored.Select(value => value.Value));
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7016 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A_check_now_task_the_handler_answers_with_no_result_uploads_none()
    {
        // A check-now task has no result in Zabbix's protocol (tm_process_check_now): the handler runs, and nothing goes up.
        await using FakeProxyServer server = await ServerAsync();
        server.PendingTasksJson = """[{"type":6,"clock":42,"ttl":3600,"itemid":100}]""";
        var seen = new TaskCompletionSource<ZabbixProxyTask>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .OnTask((task, _) =>
            {
                seen.TrySetResult(task);
                return ValueTask.FromResult<ZabbixProxyTaskResult?>(null);
            })
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "kick")] })));

        ZabbixProxyTask task = await seen.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
        // The provider uploads every turn: the next pages are the ones a result would have joined.
        JsonElement next = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);
        JsonElement after = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);

        Assert.Equal((ZabbixProxyTaskType.CheckNow, 100UL), (task.Type, task.ItemId));
        Assert.False(next.TryGetProperty("tasks", out _));
        Assert.False(after.TryGetProperty("tasks", out _));
        Assert.Equal(0, proxy.Proxy.TasksStore!.Count);
    }

    [Fact]
    public async Task A_check_now_task_whose_handler_throws_is_logged_and_reported_to_nobody()
    {
        await using FakeProxyServer server = await ServerAsync();
        server.PendingTasksJson = """[{"type":6,"clock":42,"ttl":3600,"itemid":100}]""";
        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Running proxy = await StartAsync(server.Node, builder => builder
            .OnTask((_, _) =>
            {
                handled.TrySetResult();
                throw new InvalidOperationException("no checks here");
            })
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "kick")] })));

        await handled.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
        await proxy.Proxy.TasksIdleAsync();                                                  // the handler's failure is logged by now
        JsonElement next = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);
        JsonElement after = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);

        Assert.False(next.TryGetProperty("tasks", out _));
        Assert.False(after.TryGetProperty("tasks", out _));
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7018 && record.Level == LogLevel.Warning);
    }

    private static async Task<JsonElement> WaitForAsync(FakeProxyServer server, Func<JsonElement, bool> matches)
    {
        DateTime deadline = DateTime.UtcNow + Guard;
        while (DateTime.UtcNow < deadline)
        {
            JsonElement frame = await server.NextAsync("proxy data").WaitAsync(Guard, TestContext.Current.CancellationToken);
            if (matches(frame)) return frame;
        }
        throw new TimeoutException("no matching 'proxy data' frame arrived");
    }
}
