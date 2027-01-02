// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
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
    public async Task A_watch_accepts_the_same_quoted_item_key_as_the_SDK()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")))
            .On("item.get", parameters => parameters.TryGetProperty("search", out _)
                ? """[{"itemid":"1","hostid":"10084","key_":"net.if.in[\"eth0\"]","value_type":"3","hosts":[{"hostid":"10084","host":"web-01"}]}]"""
                : "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Start-ZbxWatch probe -Host 10084 -Key 'net.if.in[eth0]' -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.IsType<ZabbixWatchJob>(Assert.Single(run.Output).BaseObject);
        shell.Invoke("Get-Job | Stop-Job");
        Assert.Contains(server.ParamsOf("item.get"), sent => sent.TryGetProperty("search", out var search)
            && search.GetProperty("key_").GetString() == "net.if.in[" && sent.GetProperty("filter").GetProperty("hostid").GetString() == "10084");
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

    [Theory]
    [InlineData("Start-ZbxWatch probe no-such-host", "ZabbixReferenceNotFound", "no-such-host")]
    [InlineData("Start-ZbxWatch probe -HostGroup no-such-group", "ZabbixReferenceNotFound", "no-such-group")]
    [InlineData("Start-ZbxWatch probe web-01 no.such.key", "ZabbixWatchItemNotFound", "no.such.key")]
    [InlineData("Start-ZbxWatch probe -Host 10084 -Key no.such.key", "ZabbixWatchItemNotFound", "no.such.key")]
    public async Task A_scope_that_names_nothing_is_an_error_and_starts_no_job(string command, string errorId, string named)
    {
        // The job ran, wrote no error and never a value: the name was only read by the watch's own polls.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]").On("hostgroup.get", "[]").On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command + "; @(Get-Job).Count");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith(errorId + ",", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains(named, error.ToString(), StringComparison.Ordinal);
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
        ZabbixWatchJob watch;
        ZabbixSessions sessions;
        using (Shell shell = Shell.Open())
        {
            shell.Connect(server);
            watch = (ZabbixWatchJob)Assert.Single(shell.Invoke("Start-ZbxWatch probe web-01").Output).BaseObject;
            sessions = shell.Context.Sessions;
            Assert.Single(sessions.All);
        }                                                             // closing the runspace closes the context, which closes every session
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
        // Fifteen values in one read after the seed's one: a bound of ten keeps the newest ten and counts six dropped.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string rows = string.Join(",", Enumerable.Range(1, 15).Select(n => $$"""{"itemid":"1","clock":"{{1000 + n}}","ns":"0","value":"{{n}}"}"""));
        server.On("item.get", OneItem).On("host.get", FakeZabbix.Hosts(("10084", "web-01"))).On("history.get", $"[{rows}]");
        using Shell shell = Shell.Open();
        var time = new FakeTimeProvider();
        shell.Context.Time = time;
        shell.Connect(server);

        Run started = shell.Invoke("Start-ZbxWatch probe web-01 -Interval 1m -MaxItems 10 -RefreshInterval 5m -AllowedLateness 2m");
        Assert.Empty(started.Errors);
        var watch = (ZabbixWatchJob)Assert.Single(started.Output).BaseObject;
        // The watch's first read waits for the job's reader, so the job holds the seed's value whenever the server answers.
        Assert.Equal(new ZabbixWatchPlan(TimeSpan.FromMinutes(1)) { MaxItems = 10, RefreshInterval = TimeSpan.FromMinutes(5), AllowedLateness = TimeSpan.FromMinutes(2), StartsOnFirstReader = true }, watch.Plan);
        await WaitForAsync(() => watch.SucceededPollCount == 1);
        time.Advance(TimeSpan.FromMinutes(1));
        // The values move from the watcher's buffer to the job's output on their own thread: six dropped and ten held
        // (read in that order) is all sixteen accounted for, none still on its way to what Receive-Job reads.
        await WaitForAsync(() => watch.DroppedCount == 6 && watch.Output.Count == 10);

        Run received = shell.Invoke("Receive-Job probe");
        Assert.Equal([.. Enumerable.Range(6, 10).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture))], received.Output.Select(value => ((ZabbixValue)value.BaseObject).Value));
        shell.Invoke("Stop-Job probe");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_job_starts_with_the_values_of_the_watchs_first_read_whether_the_server_or_the_job_is_first(bool serverFirst)
    {
        // The job's reader attached after Watch had sent the first read's item.get: answered first, the seed's value
        // reached no reader. The watch Start-ZbxWatch starts waits for its first reader, so either order gives the same.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string rows = string.Join(",", Enumerable.Range(1, 15).Select(n => $$"""{"itemid":"1","clock":"{{1000 + n}}","ns":"0","value":"{{n}}"}"""));
        server.On("item.get", OneItem).On("host.get", FakeZabbix.Hosts(("10084", "web-01"))).On("history.get", $"[{rows}]");
        if (!serverFirst) server.Stall("item.get");
        using Shell shell = Shell.Open();
        var time = new FakeTimeProvider();
        shell.Context.Time = time;
        shell.Connect(server);
        ZabbixWatchPlan plan = new ZabbixWatchPlan(TimeSpan.FromMinutes(1)) { MaxItems = 20, StartsOnFirstReader = true };

        // The job built as Start-ZbxWatch builds it, with room between Watch and the job's reader for the server.
        ZabbixWatcher watcher = shell.Context.Current!.Client.Hosts.ByName("web-01").Watch(plan);
        if (serverFirst)
        {
            Assert.Empty(shell.Invoke("Get-ZbxHost -Name web-01").Errors);                  // a request sent after Watch is answered…
            Assert.Empty(server.ParamsOf("item.get"));                                       // …and the first read waits for the reader
        }
        using var watch = new ZabbixWatchJob("probe", "a watch", watcher, shell.Context.Current!, shell.Context.Sessions);
        if (!serverFirst) server.Release("item.get");                                       // the reader was first: the read is answered now
        await WaitForAsync(() => watch.SucceededPollCount == 1 && watch.Output.Count == 1);
        time.Advance(TimeSpan.FromMinutes(1));
        await WaitForAsync(() => watch.Output.Count == 16 && watch.SucceededPollCount == 2);   // a read counts once its values are written

        Assert.Equal([.. Enumerable.Range(0, 16).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture))], watch.Output.ReadAll().Select(value => ((ZabbixValue)value.BaseObject).Value));
        Assert.Equal(0, watch.DroppedCount);
        Assert.Equal(2, watch.SucceededPollCount);                                           // the seed and one read: sixteen values, each once
        watch.StopJob();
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
