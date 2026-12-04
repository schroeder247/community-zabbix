// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;
using Community.Zabbix.PowerShell.Commands;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>The tree watch as a job: <c>Start-ZbxWatch</c> writes it, and the engine's job commands find, read and stop it.</summary>
public sealed class WatchCommandsTests
{
    private static readonly TimeSpan Failsafe = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Start_ZbxWatch_writes_a_running_job_that_Get_Job_lists_by_name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]").On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run started = shell.Invoke("Start-ZbxWatch probe web-01");
        Assert.Empty(started.Errors);
        var watch = Assert.IsType<ZabbixWatchJob>(Assert.Single(started.Output).BaseObject);
        Assert.Equal("probe", watch.Name);
        Assert.Equal(JobState.Running, watch.JobStateInfo.State);
        Assert.Equal(shell.Context.Current!.Name, watch.Location);

        Run found = shell.Invoke("Get-Job -Name probe");
        Assert.Empty(found.Errors);
        Assert.Same(watch, Assert.Single(found.Output).BaseObject);
        shell.Invoke("Get-Job | Stop-Job");
    }

    [Fact]
    public async Task Start_ZbxWatch_WhatIf_starts_no_job()
    {
        // It starts something that keeps running, as Start-Zbx* does, so -WhatIf describes it and keeps nothing.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]").On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Start-ZbxWatch probe web-01 -WhatIf; @(Get-Job).Count");

        Assert.Empty(run.Errors);
        Assert.Equal(0, Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public async Task A_key_Zabbix_cannot_read_is_refused_at_binding_naming_the_parameter()
    {
        // The key went unchecked to the SDK, whose FormatException left ProcessRecord raw.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]").On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Start-ZbxWatch probe web-01 'a[b' -Confirm:$false; @(Get-Job).Count");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ParameterArgumentTransformationError,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("Key", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public async Task A_second_running_watch_of_the_same_name_is_refused_the_first_keeps_running()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]").On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02")));
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxWatch probe web-01");

        Run again = shell.Invoke("Start-ZbxWatch probe web-02");

        Assert.Empty(again.Output);
        Assert.Contains("ZabbixWatchNameInUse", Assert.Single(again.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Single(shell.Invoke("Get-Job").Output);
        shell.Invoke("Get-Job | Stop-Job");
    }

    [Fact]
    public async Task Receive_Job_returns_at_once_with_what_arrived_and_Wait_follows_until_Select_Object_ends_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        Stub(server);
        using Shell shell = Shell.Open();
        var time = new FakeTimeProvider();
        shell.Context.Time = time;
        shell.Connect(server);
        Run started = shell.Invoke("$w = Start-ZbxWatch probe web-01 -Interval 1m; $w");
        Assert.Empty(started.Errors);
        var watch = (ZabbixWatchJob)Assert.Single(started.Output).BaseObject;

        // Without -Wait it writes what the job holds and returns, where Receive-ZbxWatch waited for the next value.
        await using (Call now = shell.Start("Receive-Job $w"))
        {
            PSDataCollection<PSObject> read = await now.Running.WaitAsync(Failsafe, TestContext.Current.CancellationToken);
            Assert.All(read, value => Assert.IsType<ZabbixValue>(value.BaseObject));
        }

        await using Call call = shell.Start("Receive-Job $w -Wait | Select-Object -First 1");
        PSDataCollection<PSObject> first = await UntilDoneAsync(call, time, watch);

        Assert.IsType<ZabbixValue>(Assert.Single(first).BaseObject);
        Assert.Empty(call.Streams.Error);
        shell.Invoke("Stop-Job $w");
    }

    [Fact]
    public async Task After_Stop_Job_the_server_sees_no_further_read_and_the_job_is_Stopped()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        Stub(server);
        using Shell shell = Shell.Open();
        var time = new FakeTimeProvider();
        shell.Context.Time = time;
        shell.Connect(server);
        var watch = (ZabbixWatchJob)Assert.Single(shell.Invoke("Start-ZbxWatch probe web-01 -Interval 1m").Output).BaseObject;
        await WaitForAsync(() => server.ParamsOf("item.get").Any());

        Run stopped = shell.Invoke("Stop-Job -Name probe");
        Assert.Empty(stopped.Errors);
        int reads = server.Calls.Count;
        for (int tick = 0; tick < 5; tick++) time.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);

        Assert.Equal(reads, server.Calls.Count);
        Assert.Equal(JobState.Stopped, watch.JobStateInfo.State);
        // A stopped watch frees its name: the next Start-ZbxWatch may take it.
        Assert.Empty(shell.Invoke("Start-ZbxWatch probe web-01; Get-Job | Stop-Job").Errors);
    }

    [Fact]
    public async Task A_watch_whose_connection_closes_ends_Stopped()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]").On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var watch = (ZabbixWatchJob)Assert.Single(shell.Invoke("Start-ZbxWatch probe web-01").Output).BaseObject;

        shell.Invoke("Disconnect-ZbxServer");
        await WaitForAsync(() => watch.JobStateInfo.State is JobState.Stopped or JobState.Completed or JobState.Failed);

        Assert.Equal(JobState.Stopped, watch.JobStateInfo.State);
    }

    [Fact]
    public async Task Remove_Module_stops_and_removes_every_watch_job()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]").On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02")));
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var running = (ZabbixWatchJob)Assert.Single(shell.Invoke("Start-ZbxWatch probe web-01").Output).BaseObject;
        Assert.Empty(shell.Invoke("Start-ZbxWatch done web-02 | Stop-Job").Errors);

        Run run = shell.Invoke("Remove-Module Community.Zabbix, Community.Zabbix.Agent, Community.Zabbix.Proxy; @(Get-Job).Count");

        Assert.Empty(run.Errors);
        Assert.Equal(0, Assert.Single(run.Output).BaseObject);
        Assert.Equal(JobState.Stopped, running.JobStateInfo.State);
    }

    [Fact]
    public async Task Closing_the_runspace_stops_every_running_watch()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]").On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02")));
        Shell shell = Shell.Open();
        shell.Connect(server);
        var watch = (ZabbixWatchJob)Assert.Single(shell.Invoke("Start-ZbxWatch probe web-01").Output).BaseObject;
        ZabbixSessions sessions = shell.Context.Sessions;
        Assert.Single(sessions.All);

        shell.Dispose();                                              // closing the runspace closes the context, which closes every session
        await WaitForAsync(() => watch.JobStateInfo.State is JobState.Stopped or JobState.Completed or JobState.Failed);

        Assert.Empty(sessions.All);
        Assert.Equal(JobState.Stopped, watch.JobStateInfo.State);
    }

    [Fact]
    public async Task Start_ZbxWatch_Key_without_a_host_is_refused_not_ignored()
    {
        // -Key is never dropped to watch every host's items: it is in the host's parameter set, so binding
        // refuses it without -HostName (terminating, as every binding error is).
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Start-ZbxWatch probe -Key agent.ping");

        Assert.StartsWith("MissingMandatoryParameter,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(shell.Invoke("Get-Job").Output);
    }

    [Fact]
    public void The_watch_commands_the_job_commands_replace_are_gone()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("@(Get-Command Get-ZbxWatch, Receive-ZbxWatch, Stop-ZbxWatch -ErrorAction SilentlyContinue).Count");

        Assert.Equal(0, Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public async Task A_refused_read_is_an_error_record_that_carries_the_API_exception_and_its_category()
    {
        // An expired token, a refused permission and a dead network were one ReadError with a count in its message.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", OneItem).On("host.get", FakeZabbix.Hosts(("10084", "web-01")))
            .On("history.get", FakeZabbix.Error(-32500, "Application error.", "API token expired."));
        using Shell shell = Shell.Open();
        var time = new FakeTimeProvider();
        shell.Context.Time = time;
        shell.Connect(server);
        var watch = (ZabbixWatchJob)Assert.Single(shell.Invoke("Start-ZbxWatch probe web-01 -Interval 1m").Output).BaseObject;
        await WaitForAsync(() => watch.SucceededPollCount == 1);                  // the seed reads the item set, not history

        time.Advance(TimeSpan.FromMinutes(1));
        await WaitForAsync(() => watch.FailedPollCount == 1);                     // the refused read has ended: none is in flight
        time.Advance(TimeSpan.FromMinutes(1));                                    // the job's check
        await WaitForAsync(() => watch.Error.Count > 0);

        Run received = shell.Invoke("Receive-Job probe");
        ErrorRecord error = received.Errors[0];
        ZabbixApiException refused = Assert.IsType<ZabbixApiException>(error.Exception);
        Assert.Equal(ZabbixApiErrorKind.TokenExpired, refused.Kind);
        Assert.Equal(ErrorCategory.AuthenticationError, error.CategoryInfo.Category);
        Assert.StartsWith("ZabbixWatchReadFailed", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.IsType<ZabbixApiException>(watch.LastPollFailure);
        Assert.Equal(JobState.Running, watch.JobStateInfo.State);                 // a failed read never ends the watch
        shell.Invoke("Stop-Job probe");
        Assert.Equal(JobState.Stopped, watch.JobStateInfo.State);
    }

    [Fact]
    public async Task A_watch_whose_reader_fails_ends_Failed_with_the_reason_and_an_error_record()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var failure = new InvalidDataException("the reader broke");

        await using var watcher = new FailingWatcher(failure);                     // the job disposes it too; a second dispose does nothing
        using var watch = new ZabbixWatchJob("broken", "a reader that fails", watcher, shell.Context.Current!, shell.Context.Sessions);
        await WaitForAsync(() => watch.JobStateInfo.State is JobState.Stopped or JobState.Completed or JobState.Failed);

        Assert.Equal(JobState.Failed, watch.JobStateInfo.State);
        Assert.Same(failure, watch.JobStateInfo.Reason);
        Assert.Same(failure, Assert.Single(watch.Error).Exception);
    }

    [Fact]
    public async Task MaxItems_RefreshInterval_and_AllowedLateness_set_the_plan_and_MaxItems_bounds_what_the_job_holds()
    {
        // Fifteen values in one read after the seed's one: a bound of ten keeps the newest ten and counts six dropped. A
        // reader gets the values read once it attached, and the job attaches in its constructor, after Watch has begun the
        // seed's item.get: answered before that, the seed's value reached no reader and five were dropped. The item.get is
        // held until Start-ZbxWatch has written the job.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string rows = string.Join(",", Enumerable.Range(1, 15).Select(n => $$"""{"itemid":"1","clock":"{{1000 + n}}","ns":"0","value":"{{n}}"}"""));
        server.On("item.get", OneItem).On("host.get", FakeZabbix.Hosts(("10084", "web-01"))).On("history.get", $"[{rows}]").Stall("item.get");
        using Shell shell = Shell.Open();
        var time = new FakeTimeProvider();
        shell.Context.Time = time;
        shell.Connect(server);

        Run started = shell.Invoke("Start-ZbxWatch probe web-01 -Interval 1m -MaxItems 10 -RefreshInterval 5m -AllowedLateness 2m");
        server.Release("item.get");
        Assert.Empty(started.Errors);
        var watch = (ZabbixWatchJob)Assert.Single(started.Output).BaseObject;
        Assert.Equal(new ZabbixWatchPlan(TimeSpan.FromMinutes(1)) { MaxItems = 10, RefreshInterval = TimeSpan.FromMinutes(5), AllowedLateness = TimeSpan.FromMinutes(2) }, watch.Plan);
        await WaitForAsync(() => watch.SucceededPollCount == 1);
        time.Advance(TimeSpan.FromMinutes(1));
        // The values move from the watcher's buffer to the job's output on their own thread: six dropped and ten held
        // (read in that order) is all sixteen accounted for, none still on its way to what Receive-Job reads.
        await WaitForAsync(() => watch.DroppedCount == 6 && watch.Output.Count == 10);

        Run received = shell.Invoke("Receive-Job probe");
        Assert.Equal([.. Enumerable.Range(6, 10).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture))], received.Output.Select(value => ((ZabbixValue)value.BaseObject).Value));
        shell.Invoke("Stop-Job probe");
    }

    private const string OneItem = """[{"itemid":"1","hostid":"10084","key_":"agent.ping","value_type":"3","lastclock":"1000","lastns":"0","lastvalue":"0","hosts":[{"hostid":"10084","host":"web-01"}]}]""";

    // A watcher whose reader fails on its first read, as a broken transport under a derived watcher would.
    private sealed class FailingWatcher(Exception failure) : ZabbixWatcher
    {
        public override ZabbixWatchPlan Plan { get; } = new(TimeSpan.FromMinutes(1));

        public override IReadOnlyDictionary<(string HostName, ZabbixItemKey Key), ZabbixValue> Current { get; } = new Dictionary<(string HostName, ZabbixItemKey Key), ZabbixValue>();

        public override long SucceededPollCount => 0;

        public override long FailedPollCount => 0;

        public override long DroppedCount => 0;

        public override Exception? LastPollFailure => null;

        public override IAsyncEnumerator<ZabbixValue> GetAsyncEnumerator(CancellationToken cancellationToken = default) => Fail(cancellationToken);

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private async IAsyncEnumerator<ZabbixValue> Fail(CancellationToken cancellationToken)
        {
            await Task.Yield();
            if (!cancellationToken.IsCancellationRequested) throw failure;
            yield break;
        }
    }

    // One item of web-01 whose latest value the watch seeds with, and a history that has a newer value at every read.
    private static void Stub(FakeZabbix server)
    {
        int read = 0;
        server.On("item.get", """[{"itemid":"1","hostid":"10084","key_":"agent.ping","value_type":"3","lastclock":"1000","lastns":"0","lastvalue":"1","hosts":[{"hostid":"10084","host":"web-01"}]}]""")
            .On("host.get", FakeZabbix.Hosts(("10084", "web-01")))
            .On("history.get", (JsonElement _) => $$"""[{"itemid":"1","clock":"{{1000 + Interlocked.Increment(ref read)}}","ns":"0","value":"1"}]""");
    }

    // Moves the watch's clock on until the call ends: each minute is a read that brings a value. The connection's request
    // deadlines run on the same clock (the standard resilience handler takes the container's TimeProvider), so a minute
    // moved while a read is in flight times that read out, and the job reports it as a failed read. The clock moves only
    // once the read before has ended, the seed read at the start included: a read is over when it is counted.
    private static async Task<PSDataCollection<PSObject>> UntilDoneAsync(Call call, FakeTimeProvider time, ZabbixWatchJob watch)
    {
        long ended = 0;
        DateTime deadline = DateTime.UtcNow + Failsafe;
        while (!call.Running.IsCompleted && DateTime.UtcNow < deadline)
        {
            long polls = watch.SucceededPollCount + watch.FailedPollCount;
            if (polls > ended)
            {
                ended = polls;
                time.Advance(TimeSpan.FromMinutes(1));
            }
            await Task.WhenAny(call.Running, Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken));
        }
        return await call.Running.WaitAsync(Failsafe, TestContext.Current.CancellationToken);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow + Failsafe;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the condition did not hold in time");
            await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
        }
    }
}
