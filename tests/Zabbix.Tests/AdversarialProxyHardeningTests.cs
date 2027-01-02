// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Community.Zabbix.Listening;
using Community.Zabbix.Protocol;
using Community.Zabbix.Proxy;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// Adversarial tests of the listener's and the proxy's bounds: an accept that fails, a flood from one address
/// against a name-based peer list, an agent that sends a new session token per frame, a task result the tasks store
/// will not keep, and the words a refusal is reported in.
/// </summary>
[Collection("Adversarial wire stress")]
public sealed class AdversarialProxyHardeningTests
{
    private static readonly TimeSpan Failsafe = TimeSpan.FromSeconds(10);

    /// <summary>A transport whose listener fails its first accepts, then reports itself unbound.</summary>
    private sealed class FailingTransport(int failures) : IConnectionListenerFactory, IConnectionListener
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public EndPoint EndPoint { get; } = new IPEndPoint(IPAddress.Loopback, 10051);

        public ValueTask<IConnectionListener> BindAsync(EndPoint endpoint, CancellationToken cancellationToken = default) => ValueTask.FromResult<IConnectionListener>(this);

        public ValueTask<ConnectionContext?> AcceptAsync(CancellationToken cancellationToken = default)
            => Interlocked.Increment(ref _calls) <= failures
                ? ValueTask.FromException<ConnectionContext?>(new SocketException((int)SocketError.TooManyOpenSockets))
                : ValueTask.FromResult<ConnectionContext?>(null);

        public ValueTask UnbindAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task An_accept_that_fails_is_logged_and_the_listener_goes_on_accepting()
    {
        var logs = new FakeLogCollector();
        await using var transport = new FailingTransport(failures: 2);
        var options = new ZabbixListenerOptions { Address = "127.0.0.1", Port = 0 };
        options.AllowedPeers.Add("127.0.0.1");
        using var loggers = new SingleLoggerFactory(new FakeLogger<ZabbixListener>(logs));
        await using var listener = new ZabbixListener(options, (_, _) => ValueTask.FromResult(ReadOnlyMemory<byte>.Empty), transport, loggers: loggers, time: null, meters: null);
        await listener.OnStartingAsync(TestContext.Current.CancellationToken);

        await listener.StartAsync(TestContext.Current.CancellationToken);
        await listener.OnStoppingAsync(TestContext.Current.CancellationToken).WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(3, transport.Calls);                                                    // two failures, then the unbind that ends the loop
        Assert.Equal(2, logs.GetSnapshot().Count(record => record.Id.Id == 6008 && record.Level == LogLevel.Warning));   // the next turn accepts again: nothing is lost
    }

    [Fact]
    public async Task A_flood_from_one_address_past_its_limit_is_refused_before_the_peer_list_s_names_are_resolved()
    {
        int lookups = 0;
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new ZabbixListenerOptions { Address = "127.0.0.1", Port = 0, MaxConnectionsPerPeer = 1, Timeout = TimeSpan.FromSeconds(20) };
        options.AllowedPeers.Add("collector.example");
        var listener = new ZabbixListener(options, async (_, cancellationToken) =>
        {
            entered.TrySetResult();
            await holding.Task.WaitAsync(cancellationToken);
            return "{\"response\":\"success\"}"u8.ToArray();
        }, ListenerTests.Transport())
        {
            Resolver = (_, _) =>
            {
                Interlocked.Increment(ref lookups);
                return Task.FromResult(new[] { IPAddress.Loopback });
            },
        };
        await listener.OnStartingAsync(TestContext.Current.CancellationToken);
        await listener.StartAsync(TestContext.Current.CancellationToken);
        var endPoint = (IPEndPoint)listener.LocalEndPoints[0]!;
        var clients = new List<TcpClient>();
        try
        {
            var first = new TcpClient();
            clients.Add(first);
            await first.ConnectAsync(endPoint, TestContext.Current.CancellationToken);
            var frame = new ArrayBufferWriter<byte>();
            ZabbixHeader.Write(frame, "{\"request\":\"x\"}"u8);
            await first.GetStream().WriteAsync(frame.WrittenMemory, TestContext.Current.CancellationToken);
            await entered.Task.WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);   // the one slot is held

            for (int i = 0; i < 20; i++)
            {
                var flood = new TcpClient();
                clients.Add(flood);
                await flood.ConnectAsync(endPoint, TestContext.Current.CancellationToken);
                var sink = new byte[1];
                try { _ = await flood.GetStream().ReadAsync(sink, TestContext.Current.CancellationToken).AsTask().WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken); }
                catch (IOException) { /* reset: refused as well */ }
            }

            Assert.Equal(1, Volatile.Read(ref lookups));
        }
        finally
        {
            holding.TrySetResult();
            foreach (TcpClient client in clients) client.Dispose();
            await listener.OnStoppingAsync(TestContext.Current.CancellationToken);
            await listener.OnStopAsync(TestContext.Current.CancellationToken);
            await listener.OnStoppedAsync(TestContext.Current.CancellationToken);
            await listener.DisposeAsync();
        }
    }

    [Fact]
    public void A_session_table_full_of_one_frame_tokens_keeps_the_sessions_it_holds_and_opens_no_more()
    {
        var sessions = new ZabbixAgentSessions(TimeProvider.System);
        ZabbixAgentSession? kept = sessions.Get(10, "kept-session-token-0000000000000");
        for (int i = 1; i < ZabbixAgentSessions.MaxSessions; i++) sessions.Get(10, i.ToString("D32", System.Globalization.CultureInfo.InvariantCulture));

        ZabbixAgentSession? overflow = sessions.Get(10, "one-more-token-00000000000000000");

        Assert.Null(overflow);
        Assert.Same(kept, sessions.Get(10, "kept-session-token-0000000000000"));
        Assert.Equal(ZabbixAgentSessions.MaxSessions, sessions.Count);
    }

    [Fact]
    public async Task A_task_result_the_tasks_store_will_not_keep_is_logged_not_lost_silently()
    {
        var logs = new FakeLogCollector();
        await using var tasks = new ZabbixMemoryStore<ZabbixProxyTaskResult>();
        tasks.Complete();
        ZabbixProxyResponse response = JsonSerializer.Deserialize("""{"response":"success","tasks":[{"type":2,"clock":1,"ttl":0,"command":"echo"}]}""", ZabbixProxyJson.Default.ZabbixProxyResponse)!;

        await ZabbixProxyPaging.HandleTasksAsync(response, (task, _) => ValueTask.FromResult<ZabbixProxyTaskResult?>(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, status: 0, "ok", 0UL)),
            tasks, new FakeLogger(logs), "proxy-01", TestContext.Current.CancellationToken);

        Assert.Contains(logs.GetSnapshot(), record => record.Id.Id == 7019 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A_blocked_task_handler_keeps_only_the_bounded_number_of_server_tasks()
    {
        var logs = new FakeLogCollector();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int handled = 0;
        await using var results = new ZabbixMemoryStore<ZabbixProxyTaskResult>();
        await using var runner = new ZabbixProxyTaskRunner("proxy-01", () => async ValueTask<ZabbixProxyTaskResult?> (_, cancellationToken) =>
        {
            Interlocked.Increment(ref handled);
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return null;
        }, results, new FakeLogger(logs), TimeProvider.System);
        runner.Enqueue(Response(RemoteCommand(1, "first")));
        await started.Task.WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);
        for (ulong id = 2; id <= ZabbixProxyTaskRunner.MaxPendingTasks; id++) runner.Enqueue(Response(RemoteCommand(id, "queued")));

        runner.Enqueue(Response(RemoteCommand(ZabbixProxyTaskRunner.MaxPendingTasks + 1UL, "overflow")));

        Assert.True(results.TryLease(out ZabbixStoreEntry<ZabbixProxyTaskResult> overflow));
        Assert.Equal((ZabbixProxyTaskResultStatus.Failed, ZabbixProxyTaskRunner.QueueFull, ZabbixProxyTaskRunner.MaxPendingTasks + 1UL),
            (overflow.Record.Status, overflow.Record.Info, overflow.Record.ParentTaskId.Value));
        FakeLogRecord warning = Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 7024);
        Assert.Contains($"limits of {ZabbixProxyTaskRunner.MaxPendingTasks} tasks", warning.Message, StringComparison.Ordinal);
        release.TrySetResult();
        await runner.IdleAsync().WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);
        Assert.Equal(ZabbixProxyTaskRunner.MaxPendingTasks, Volatile.Read(ref handled));
    }

    [Fact]
    public async Task Every_task_of_one_large_reply_runs()
    {
        // "Execute now" on a page of items: the server sends every task in one reply, and never again.
        const int Tasks = 1000;
        int handled = 0;
        var logs = new FakeLogCollector();
        await using var results = new ZabbixMemoryStore<ZabbixProxyTaskResult>();
        await using var runner = new ZabbixProxyTaskRunner("proxy-01", () => (_, _) =>
        {
            handled++;
            return ValueTask.FromResult<ZabbixProxyTaskResult?>(null);
        }, results, new FakeLogger(logs), TimeProvider.System);

        runner.Enqueue(Response([.. Enumerable.Range(1, Tasks).Select(_ => new ZabbixProxyTask(ZabbixProxyTaskType.CheckNow, DateTimeOffset.UnixEpoch, TimeSpan.Zero))]));
        await runner.IdleAsync().WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(Tasks, handled);
        Assert.DoesNotContain(logs.GetSnapshot(), record => record.Id.Id == 7024);
    }

    [Fact]
    public async Task An_oversized_task_is_refused_without_displacing_an_ordinary_task()
    {
        var logs = new FakeLogCollector();
        var handled = new List<ZabbixTaskId>();
        await using var results = new ZabbixMemoryStore<ZabbixProxyTaskResult>();
        await using var runner = new ZabbixProxyTaskRunner("proxy-01", () => (task, _) =>
        {
            handled.Add(task.ParentTaskId.GetValueOrDefault());
            return ValueTask.FromResult<ZabbixProxyTaskResult?>(null);
        }, results, new FakeLogger(logs), TimeProvider.System);
        string tooLarge = new('x', checked((int)(ZabbixProxyTaskRunner.MaxPendingTaskBytes / 2)));

        runner.Enqueue(Response(RemoteCommand(40, tooLarge), RemoteCommand(41, "echo ok")));
        await runner.IdleAsync().WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { new ZabbixTaskId(41) }, handled);
        Assert.True(results.TryLease(out ZabbixStoreEntry<ZabbixProxyTaskResult> overflow));
        Assert.Equal((ZabbixProxyTaskResultStatus.Failed, ZabbixProxyTaskRunner.QueueFull, 40UL),
            (overflow.Record.Status, overflow.Record.Info, overflow.Record.ParentTaskId.Value));
        Assert.Contains(logs.GetSnapshot(), record => record.Id.Id == 7024 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Expired_and_duplicate_task_ids_never_enter_the_task_queue()
    {
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var time = new FakeTimeProvider(now);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handled = new List<ZabbixTaskId>();
        await using var results = new ZabbixMemoryStore<ZabbixProxyTaskResult>();
        await using var runner = new ZabbixProxyTaskRunner("proxy-01", () => async ValueTask<ZabbixProxyTaskResult?> (task, cancellationToken) =>
        {
            handled.Add(task.ParentTaskId.GetValueOrDefault());
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return null;
        }, results, new FakeLogger(new FakeLogCollector()), time);
        var expired = new ZabbixProxyTask(ZabbixProxyTaskType.RemoteCommand, now - TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1)) { ParentTaskId = 50, Command = "late" };
        ZabbixProxyTask repeated = RemoteCommand(51, "once");
        runner.Enqueue(Response(repeated));
        await started.Task.WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);

        runner.Enqueue(Response(expired, repeated));

        Assert.True(results.TryLease(out ZabbixStoreEntry<ZabbixProxyTaskResult> expiry));
        Assert.Equal((ZabbixProxyTaskResultStatus.Failed, ZabbixProxyPaging.ExpiredCommand, 50UL),
            (expiry.Record.Status, expiry.Record.Info, expiry.Record.ParentTaskId.Value));
        release.TrySetResult();
        await runner.IdleAsync().WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { new ZabbixTaskId(51) }, handled);
    }

    [Fact]
    public async Task Tasks_the_server_sends_once_the_task_runner_stopped_are_logged_not_lost_silently()
    {
        // The server marked them in progress: they wait until their time to live with nothing in the proxy's log otherwise.
        var logs = new FakeLogCollector();
        await using var tasks = new ZabbixMemoryStore<ZabbixProxyTaskResult>();
        var runner = new ZabbixProxyTaskRunner("proxy-01", () => (task, _) => ValueTask.FromResult<ZabbixProxyTaskResult?>(null), tasks, new FakeLogger(logs), TimeProvider.System);
        await runner.DisposeAsync();
        ZabbixProxyResponse response = JsonSerializer.Deserialize("""{"response":"success","tasks":[{"type":2,"clock":1,"ttl":0,"command":"echo"},{"type":6,"clock":1,"ttl":0,"itemid":5}]}""", ZabbixProxyJson.Default.ZabbixProxyResponse)!;

        runner.Enqueue(response);

        FakeLogRecord dropped = Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 7022);
        Assert.Equal(LogLevel.Warning, dropped.Level);
        Assert.Contains("2 task(s)", dropped.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cannot process proxy data", "The server refused proxy data: cannot process proxy data.")]
    [InlineData("proxy \"p\" not found.", "The server refused proxy data: proxy \"p\" not found.")]
    [InlineData(null, "The server refused proxy data: no reason given.")]
    public void A_refusal_is_reported_as_one_sentence(string? info, string message)
        => Assert.Equal(message, ZabbixProxyRefusedException.ForRequest("proxy data", info, null).Message);

    private static ZabbixProxyTask RemoteCommand(ulong id, string command)
        => new(ZabbixProxyTaskType.RemoteCommand, DateTimeOffset.FromUnixTimeSeconds(1_800_000_000), TimeSpan.Zero) { ParentTaskId = id, Command = command };

    private static ZabbixProxyResponse Response(params ZabbixProxyTask[] tasks)
        => new("success", null, uploadDisabled: false, version: null, tasks);
}
