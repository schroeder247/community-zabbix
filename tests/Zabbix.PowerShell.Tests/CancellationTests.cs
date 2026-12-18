// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>One bridge over the async API with the stop token.</summary>
public sealed class CancellationTests
{
    [Fact]
    public async Task Ctrl_c_reaches_the_socket()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]").Stall("host.get");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        TaskCompletionSource<string> arrived = server.ExpectArrival();

        await using Call call = shell.Start("Get-ZbxHost");
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        await call.StopAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The bound is a failure guard, not a wait: the observable is the server seeing the request aborted.
        await server.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<PipelineStoppedException>(() => call.Running.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.Equal(PSInvocationState.Stopped, call.InvocationStateInfo.State);
    }

    [Fact]
    public async Task A_downstream_command_that_has_enough_cancels_the_read()
    {
        using Shell shell = Shell.Open();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Run run = shell.Invoke("Invoke-ZbxTestStream -Cancelled $cancelled | Select-Object -First 3", new Dictionary<string, object?> { ["cancelled"] = cancelled });

        Assert.Equal([0, 1, 2], run.Output.Select(o => (int)o.BaseObject));
        Assert.Empty(run.Errors);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_command_a_downstream_command_stops_returns_once_its_read_has_returned_the_lease()
    {
        // The stop can reach a command while its read is still running, between two of its writes or ending its request:
        // the order a loaded runner gives a get. Here the read ends only when the test lets it. The command waits for it,
        // so the Disconnect-ZbxServer after it finds no call in flight and logs the session out before it returns.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("user.login", """{"userid":"1","username":"Admin","mfaid":0,"sessionid":"0123456789abcdef0123456789abcdef"}""").On("user.logout", "true");
        using Shell shell = Shell.Open();
        var credential = new PSCredential("Admin", new System.Net.NetworkCredential(string.Empty, "zabbix").SecurePassword);
        Assert.Empty(shell.Invoke($"Connect-ZbxServer -Uri '{server.Endpoint}' -Credential $credential", new Dictionary<string, object?> { ["credential"] = credential }).Errors);
        ZabbixConnection connection = shell.Context.Current!;
        // The runspace's clock bounds the wait; set after the connect, so the connection's own requests keep the system clock.
        var clock = new WatchedClock();
        shell.Context.Time = clock;
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using Call call = shell.Start("Invoke-ZbxTestLeasedStream -Cancelled $cancelled -Hold $hold | Select-Object -First 1; Disconnect-ZbxServer",
            new Dictionary<string, object?> { ["cancelled"] = cancelled, ["hold"] = hold.Task });
        await cancelled.Task.WaitAsync(Failsafe, TestContext.Current.CancellationToken);
        Task waiting = clock.WaitForTimerAsync(ZabbixCmdlet.AbandonDeadline, TestContext.Current.CancellationToken);
        Assert.True(await Task.WhenAny(waiting, call.Running).WaitAsync(Failsafe, TestContext.Current.CancellationToken) == waiting,
            "the stopped command returned to the script while its read still held the connection's lease");
        Assert.False(connection.IsClosed);
        hold.SetResult();
        PSDataCollection<PSObject> output = await call.Running.WaitAsync(Failsafe, TestContext.Current.CancellationToken);

        Assert.Equal(0, Assert.Single(output).BaseObject);
        Assert.Empty(call.Streams.Error);
        Assert.True(connection.IsReleased);
        Assert.Single(server.ParamsOf("user.logout"));
    }

    [Fact]
    public async Task A_read_that_does_not_end_when_cancelled_holds_the_stopped_command_no_longer_than_the_bound()
    {
        // Ctrl+C no longer reaches a command a downstream command has stopped (PowerShell stops a pipeline once), so the
        // wait for its read is bounded: past it the command returns, and the read returns its lease when it ends.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        ZabbixConnection connection = shell.Context.Current!;
        var clock = new WatchedClock();
        shell.Context.Time = clock;
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await using Call call = shell.Start("Invoke-ZbxTestLeasedStream -Cancelled $cancelled -Hold $hold | Select-Object -First 1",
                new Dictionary<string, object?> { ["cancelled"] = new TaskCompletionSource(), ["hold"] = hold.Task });
            await clock.WaitForTimerAsync(ZabbixCmdlet.AbandonDeadline, TestContext.Current.CancellationToken).WaitAsync(Failsafe, TestContext.Current.CancellationToken);

            clock.Advance(ZabbixCmdlet.AbandonDeadline);
            PSDataCollection<PSObject> output = await call.Running.WaitAsync(Failsafe, TestContext.Current.CancellationToken);

            Assert.Equal(0, Assert.Single(output).BaseObject);
            Assert.Empty(call.Streams.Error);
            Assert.Empty(shell.Invoke("Disconnect-ZbxServer").Errors);
            Assert.False(connection.IsReleased);
        }
        finally
        {
            hold.SetResult();
        }
    }

    private static readonly TimeSpan Failsafe = TimeSpan.FromSeconds(30);

    /// <summary>A fake clock that says when a timer is created on it: the sign that a command waits on its bound.</summary>
    private sealed class WatchedClock : FakeTimeProvider
    {
        private readonly Channel<TimeSpan> _created = Channel.CreateUnbounded<TimeSpan>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _created.Writer.TryWrite(dueTime);
            return timer;
        }

        /// <summary>Waits until a timer due in exactly <paramref name="dueTime"/> is created.</summary>
        public async Task WaitForTimerAsync(TimeSpan dueTime, CancellationToken cancellationToken)
        {
            await foreach (TimeSpan created in _created.Reader.ReadAllAsync(cancellationToken))
                if (created == dueTime) return;
        }
    }
}
