// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>Native progress, including the pipeline thread's wait for an otherwise silent worker.</summary>
public sealed class ProgressTests
{
    [Fact]
    public void Every_export_runs_inside_the_same_progress_lifecycle()
    {
        Assert.NotEmpty(ModuleUnderTest.AllCmdlets);
        foreach (Type command in ModuleUnderTest.AllCmdlets)
        {
            foreach (string name in new[] { "ProcessRecord", "EndProcessing" })
            {
                MethodInfo? method = command.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(method);
                Assert.Equal(typeof(ZabbixCmdlet), method.DeclaringType);
                Assert.True(method.IsFinal);
            }
        }
    }

    [Fact]
    public void The_delay_and_cadence_use_elapsed_time_and_a_fresh_record_for_each_update()
    {
        var clock = new FakeTimeProvider();
        List<ProgressRecord> records = [];
        var activity = new ZabbixCommandProgress(clock, "Test-ZbxProgress", records.Add, () => false, () => 42);
        activity.Input();
        clock.Advance(TimeSpan.FromMilliseconds(499));
        activity.Input();
        Assert.Empty(records);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        activity.Tick();
        clock.Advance(TimeSpan.FromMilliseconds(199));
        activity.Input();
        Assert.Single(records);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        activity.Input();
        activity.Complete();

        Assert.Equal(["Input records: 2", "Input records: 4", "Input records: 4"], records.Select(row => row.StatusDescription));
        Assert.Equal([ProgressRecordType.Processing, ProgressRecordType.Processing, ProgressRecordType.Completed], records.Select(row => row.RecordType));
        Assert.All(records, row =>
        {
            Assert.Equal(records[0].ActivityId, row.ActivityId);
            Assert.Equal(-1, row.PercentComplete);
            Assert.Equal(-1, row.SecondsRemaining);
        });
    }

    [Fact]
    public void A_materialized_selection_has_a_total_and_the_same_selection_in_a_pipeline_does_not()
    {
        foreach (bool single in new[] { true, false })
        {
            var clock = new FakeTimeProvider();
            List<ProgressRecord> records = [];
            var activity = new ZabbixCommandProgress(clock, "Test-ZbxProgress", records.Add, () => false, () => 42);
            foreach (int _ in activity.Visit(new[] { 1, 2, 3, 4 }, single)) clock.Advance(TimeSpan.FromMilliseconds(250));
            activity.Complete();
            Assert.Equal(single ? [50, 75, 99, 100] : new[] { -1, -1, -1, -1 }, records.Select(row => row.PercentComplete));
            Assert.Equal(ProgressRecordType.Completed, records[^1].RecordType);
        }
    }

    [Fact]
    public void A_worker_can_only_publish_a_snapshot_and_never_calls_the_writer()
    {
        var clock = new FakeTimeProvider();
        List<ProgressRecord> records = [];
        var activity = new ZabbixCommandProgress(clock, "Export-ZbxConfiguration", records.Add, () => false, () => 42);
        Action<int, int> update = activity.ObserveBatches();
        clock.Advance(TimeSpan.FromSeconds(1));
        update(1, int.MaxValue);
        update(int.MaxValue - 1, int.MaxValue);
        Assert.Empty(records);
        activity.Tick();
        Assert.Equal(99, Assert.Single(records).PercentComplete);
        update(int.MaxValue, int.MaxValue);
        activity.Complete();
        Assert.Equal(100, records[^1].PercentComplete);
        update(0, 3);
        Assert.Equal(2, records.Count);
    }

    [Theory]
    [InlineData("", "", true)]
    [InlineData("", "-ProgressAction SilentlyContinue", false)]
    [InlineData("$ProgressPreference = 'SilentlyContinue'", "", false)]
    [InlineData("$ProgressPreference = 'SilentlyContinue'", "-ProgressAction Continue", true)]
    public async Task Progress_is_native_and_only_delivered_rows_count(string preference, string action, bool visible)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        server.On("host.get", parameters =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return parameters.TryGetProperty("countOutput", out _) ? "\"3\"" : FakeZabbix.Hosts(("1", "private-one"), ("2", "private-two"), ("3", "private-three"));
        });

        Run run = shell.Invoke($"{preference}\nGet-ZbxHost -IncludeTotalCount -First 2 {action}");

        Assert.Empty(run.Errors);
        Assert.Equal(3, run.Output.Count);
        Assert.Equal(2, server.ParamsOf("host.get").Count());
        if (!visible)
        {
            Assert.Empty(run.Progress);
            return;
        }
        Assert.Equal("Output objects: 2", Completed(run, "Get-ZbxHost").StatusDescription);
        Assert.All(run.Progress, row => Assert.Equal(-1, row.PercentComplete));
    }

    [Fact]
    public async Task Short_runs_single_items_and_previews_are_silent()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        server.On("host.get", _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return FakeZabbix.Hosts(("1", "private-one"));
        });
        Assert.Empty(shell.Invoke("Get-ZbxHost").Progress);
        server.On("host.get", FakeZabbix.Hosts(("1", "private-one"), ("2", "private-two")));
        Assert.Empty(shell.Invoke("Get-ZbxHost").Progress);
        Run preview = shell.Invoke("1..3 | ForEach-Object { $clock.Advance([timespan]::FromSeconds(1)); $_ } | Remove-ZbxHost -WhatIf",
            new Dictionary<string, object?> { ["clock"] = clock });
        Assert.Empty(preview.Errors);
        Assert.Empty(preview.Progress);
        Assert.Empty(server.ParamsOf("host.delete"));
    }

    [Fact]
    public async Task Two_stages_with_a_partial_last_round_each_finish_once()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        server.On("host.get", _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return FakeZabbix.Hosts(("1", "private-one"), ("2", "private-two"), ("3", "private-three"));
        });
        server.On("host.delete", parameters =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return "{\"hostids\":" + parameters.GetRawText() + "}";
        });

        Run run = shell.Invoke("Get-ZbxHost | Remove-ZbxHost -BatchSize 2 -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Empty(run.Output);
        Assert.Equal(["[\"1\",\"2\"]", "[\"3\"]"], server.ParamsOf("host.delete").Select(row => row.GetRawText()));
        Assert.NotEqual(Completed(run, "Get-ZbxHost").ActivityId, Completed(run, "Remove-ZbxHost").ActivityId);
        Assert.Equal("Input records: 3, Targets: 3, Succeeded: 3, Failed: 0, Not sent: 0", Completed(run, "Remove-ZbxHost").StatusDescription);
    }

    [Theory]
    [InlineData("Stop", "Succeeded: 1, Failed: 1, Not sent: 2")]
    [InlineData("Bisect", "Succeeded: 3, Failed: 1, Not sent: 0")]
    public async Task Refusals_unsent_records_and_retries_count_each_target_once(string policy, string totals)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        server.On("host.delete", parameters =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return parameters.EnumerateArray().Any(id => id.GetString() == "2")
                ? FakeZabbix.Error(-32500, "Application error.", "private-error")
                : "{\"hostids\":" + parameters.GetRawText() + "}";
        });
        string batch = policy == "Stop" ? "-BatchSize 1" : "-BatchSize 2 -ThrottleLimit 2";
        Run run = shell.Invoke($"Remove-ZbxHost -Id 1,1,2,3,4 {batch} -FailurePolicy {policy} -Confirm:$false");

        Assert.NotEmpty(run.Errors);
        Assert.Equal("Targets: 4, " + totals, Completed(run, "Remove-ZbxHost").StatusDescription);
    }

    [Fact]
    public async Task Failed_readback_does_not_undo_a_successful_create()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        server.On("hostgroup.create", _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return """{"groupids":["11","12"]}""";
        });
        server.On("hostgroup.get", FakeZabbix.Error(-32500, "Application error.", "private-failure"));
        Run run = shell.Invoke("New-ZbxHostGroup -Name private-one,private-two -Confirm:$false");

        Assert.NotEmpty(run.Errors);
        Assert.Equal("Targets: 2, Succeeded: 2, Failed: 0, Not sent: 0", Completed(run, "New-ZbxHostGroup").StatusDescription);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_blocked_request_reports_before_the_reply_and_a_stop_never_reports_completion(bool stop)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        server.On("host.delete", """{"hostids":["1","2"]}""").Stall("host.delete");
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        TaskCompletionSource<string> arrived = server.ExpectArrival();
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TimeSpan bound = TimeSpan.FromSeconds(15);
        CancellationToken token = TestContext.Current.CancellationToken;
        await using Call call = shell.Start("Remove-ZbxHost -Id 1,2 -Confirm:$false");
        Assert.Equal("host.delete", await arrived.Task.WaitAsync(bound, token));
        call.Streams.Progress.DataAdded += (_, _) => shown.TrySetResult();
        clock.Advance(TimeSpan.FromSeconds(1));
        await shown.Task.WaitAsync(bound, token);
        Assert.False(call.Running.IsCompleted);
        Assert.Equal(ProgressRecordType.Processing, Assert.Single(call.Streams.Progress).RecordType);
        if (stop)
        {
            await call.StopAsync().WaitAsync(bound, token);
            await Assert.ThrowsAnyAsync<PipelineStoppedException>(() => call.Running.WaitAsync(bound, token));
            Assert.Single(call.Streams.Progress);
        }
        else
        {
            server.Release("host.delete");
            await call.Running.WaitAsync(bound, token);
            Assert.Equal(ProgressRecordType.Completed, call.Streams.Progress[^1].RecordType);
        }
    }

    [Fact]
    public async Task ProgressAction_Stop_is_an_engine_error_and_stops_input()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        Assert.Throws<ActionPreferenceStopException>(() => shell.Invoke(
            "1..3 | ForEach-Object { $clock.Advance([timespan]::FromSeconds(1)); $_ } | Remove-ZbxHost -ProgressAction Stop -Confirm:$false",
            new Dictionary<string, object?> { ["clock"] = clock }));
        Assert.Empty(server.ParamsOf("host.delete"));
    }

    [Fact]
    public void A_connector_handler_that_writes_nothing_still_reports_the_records_it_saw()
    {
        using Shell shell = Shell.Open();
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        Run run = shell.Invoke("""
            $line = '{"itemid":100,"name":"private-item","clock":1000,"ns":0,"value":42}'
            Read-ZbxConnectorStream -InputObject $line,$line -ItemHandler { $clock.Advance([timespan]::FromSeconds(1)) }
            """, new Dictionary<string, object?> { ["clock"] = clock });
        Assert.Empty(run.Errors);
        Assert.Empty(run.Output);
        Assert.Contains("Visited: 2", Completed(run, "Read-ZbxConnectorStream").StatusDescription, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_settled_part_is_visible_while_another_request_is_blocked()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        var second = new TaskCompletionSource<Task<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.On("host.delete", rows =>
        {
            if (rows[0].GetString() == "1")
            {
                server.Stall("host.delete");
                second.TrySetResult(server.ExpectArrival().Task);
            }
            return "{\"hostids\":" + rows.GetRawText() + "}";
        });

        await using Call call = shell.Start("Remove-ZbxHost -Id 1,2 -BatchSize 1 -Confirm:$false");
        TimeSpan bound = TimeSpan.FromSeconds(15);
        CancellationToken token = TestContext.Current.CancellationToken;
        Assert.Equal("host.delete", await second.Task.Unwrap().WaitAsync(bound, token));
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        call.Streams.Progress.DataAdded += (_, _) => shown.TrySetResult();
        clock.Advance(TimeSpan.FromSeconds(1));
        await shown.Task.WaitAsync(bound, token);

        ProgressRecord first = Assert.Single(call.Streams.Progress);
        Assert.Equal(50, first.PercentComplete);
        Assert.Contains("Succeeded: 1", first.StatusDescription, StringComparison.Ordinal);
        server.Release("host.delete");
        await call.Running.WaitAsync(bound, token);
        Assert.Equal(100, call.Streams.Progress[^1].PercentComplete);
        Assert.Contains("Succeeded: 2", call.Streams.Progress[^1].StatusDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void A_timeout_is_neither_a_confirmed_failure_nor_an_unsent_target()
    {
        var clock = new FakeTimeProvider();
        List<ProgressRecord> records = [];
        var activity = new ZabbixCommandProgress(clock, "Set-ZbxHost", records.Add, () => false, () => 42);
        activity.BeginBatch(4);
        Assert.NotNull(activity.Pending);
        activity.Pending.Record(1, new TimeoutException());
        activity.Pending.Record(1, null);
        activity.Pending.Record(1, new ArgumentException());
        clock.Advance(TimeSpan.FromSeconds(1));
        activity.Tick();
        activity.Settle(1, 2, 1);
        activity.Complete();
        Assert.Equal(75, records[0].PercentComplete);
        Assert.Equal("Targets: 4, Succeeded: 1, Failed: 1, Not sent: 1, Unconfirmed: 1", records[^1].StatusDescription);
    }

    [Fact]
    public void The_agent_reports_a_known_total_without_getting_ahead_of_the_consumer()
    {
        using Shell shell = Shell.Open();
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        Run run = shell.Invoke("""
            Test-ZbxAgentItem -Key agent.ping,agent.ping,agent.ping -Raw |
                ForEach-Object { $clock.Advance([timespan]::FromMilliseconds(300)); $_ }
            """, new Dictionary<string, object?> { ["clock"] = clock });
        Assert.Empty(run.Errors);
        Assert.Equal(["1", "1", "1"], run.Output.Select(row => row.BaseObject));
        Assert.Equal(100, Completed(run, "Test-ZbxAgentItem").PercentComplete);
        Assert.Contains("Visited: 3 of 3", run.Progress[^1].StatusDescription, StringComparison.Ordinal);
    }

    [Fact]
    public void A_downstream_early_stop_does_not_claim_completion()
    {
        using Shell shell = Shell.Open();
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        Run run = shell.Invoke("""
            Test-ZbxAgentItem -Key agent.ping,agent.ping,agent.ping -Raw |
                ForEach-Object { $clock.Advance([timespan]::FromSeconds(1)); $_ } | Select-Object -First 2
            """, new Dictionary<string, object?> { ["clock"] = clock });
        Assert.Empty(run.Errors);
        Assert.Equal(2, run.Output.Count);
        Assert.NotEmpty(run.Progress);
        Assert.All(run.Progress, row => Assert.Equal(ProgressRecordType.Processing, row.RecordType));
    }

    [Fact]
    public async Task A_sender_reply_counts_values_instead_of_frames_or_output_objects()
    {
        await using FakeTrapper trapper = FakeTrapper.Start();
        using Shell shell = Shell.Open();
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        trapper.On("sender data", _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return FakeTrapper.Success(2, 1);
        });

        Run run = shell.Invoke($$"""
            1..3 | ForEach-Object { [pscustomobject]@{ Host = 'private-host'; Key = 'app.count'; Value = "$_" } } |
                Send-ZbxData -Server 127.0.0.1:{{trapper.Port}} -Confirm:$false
            """);
        Assert.Single(trapper.FramesOf("sender data"));
        Assert.Single(run.Output);
        Assert.Contains("Targets: 3, Succeeded: 2, Failed: 1, Not sent: 0", Completed(run, "Send-ZbxData").StatusDescription, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_send_of_several_frames_shows_what_the_server_has_taken_between_them()
    {
        await using FakeTrapper trapper = FakeTrapper.Start();
        using Shell shell = Shell.Open();
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        using var shown = new ManualResetEventSlim();
        int frames = 0;
        trapper.On("sender data", _ =>
        {
            if (Interlocked.Increment(ref frames) == 1) return FakeTrapper.Success(249, 1);
            // The second frame is answered only once the first one's count was written.
            clock.Advance(TimeSpan.FromSeconds(1));
            shown.Wait(TimeSpan.FromSeconds(15));
            return FakeTrapper.Success(50, 0);
        });

        await using Call call = shell.Start($$"""
            1..300 | ForEach-Object { [pscustomobject]@{ Host = 'private-host'; Key = 'app.count'; Value = "$_" } } |
                Send-ZbxData -Server 127.0.0.1:{{trapper.Port}} -Confirm:$false
            """);
        call.Streams.Progress.DataAdded += (_, _) => shown.Set();
        await call.Running.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        ProgressRecord first = call.Streams.Progress[0];
        Assert.Contains("Targets: 300, Succeeded: 249, Failed: 1,", first.StatusDescription, StringComparison.Ordinal);
        Assert.Equal(83, first.PercentComplete);
        Assert.Contains("Targets: 300, Succeeded: 299, Failed: 1,", call.Streams.Progress[^1].StatusDescription, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("closed", "Input records: 3, Targets: 3, Succeeded: 0, Failed: 0, Not sent: 3")]
    [InlineData("refused", "Input records: 3, Targets: 3, Succeeded: 0, Failed: 3, Not sent: 0")]
    [InlineData("reset", "Input records: 3, Targets: 3, Succeeded: 0, Failed: 0, Not sent: 0, Unconfirmed: 3")]
    [InlineData("overcounted", "Input records: 3, Targets: 3, Succeeded: 9, Failed: 0, Not sent: 0, Output objects: 1")]
    public async Task A_send_that_fails_says_whether_its_values_may_have_arrived(string peer, string totals)
    {
        await using FakeTrapper trapper = FakeTrapper.Start();
        using Shell shell = Shell.Open();
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        trapper.On("sender data", request => peer switch
        {
            "reset" => FakeTrapper.Reset(request),
            "refused" => """{"response":"failed","info":"no"}""",
            _ => """{"response":"success","info":"processed: 9; failed: 0; total: 9; seconds spent: 0.1"}""",
        });
        int port = peer == "closed" ? ClosedPorts.Next() : trapper.Port;

        Run run = shell.Invoke($$"""
            1..3 | ForEach-Object { $clock.Advance([timespan]::FromSeconds(1)); [pscustomobject]@{ Host = 'private-host'; Key = 'app.count'; Value = "$_" } } |
                Send-ZbxData -Server 127.0.0.1:{{port}} -Confirm:$false
            """, new Dictionary<string, object?> { ["clock"] = clock });
        ProgressRecord completed = Completed(run, "Send-ZbxData");
        Assert.Equal(totals, completed.StatusDescription);
        Assert.InRange(completed.PercentComplete, 0, 100);
    }

    [Fact]
    public void Uncertain_targets_that_outnumber_the_failures_are_still_shown()
    {
        var clock = new FakeTimeProvider();
        List<ProgressRecord> records = [];
        var activity = new ZabbixCommandProgress(clock, "Set-ZbxHost", records.Add, () => false, () => 42);
        activity.BeginBatch(4);
        activity.Pending!.Record(3, new TimeoutException());
        clock.Advance(TimeSpan.FromSeconds(1));
        activity.Tick();
        activity.Settle(succeeded: 2, failed: 2);
        activity.Complete();
        Assert.Equal("Targets: 4, Succeeded: 2, Failed: 0, Not sent: 0, Unconfirmed: 2", records[^1].StatusDescription);
    }

    [Fact]
    public void An_operation_that_ends_without_an_outcome_keeps_the_parts_that_settled()
    {
        var clock = new FakeTimeProvider();
        List<ProgressRecord> records = [];
        var activity = new ZabbixCommandProgress(clock, "Set-ZbxHost", records.Add, () => false, () => 42);
        activity.BeginBatch(5);
        activity.Pending!.Record(2, null);
        activity.Pending.Record(1, new TimeoutException());
        clock.Advance(TimeSpan.FromSeconds(1));
        activity.Tick();
        activity.SettleFailure(5);
        activity.Complete();
        Assert.Equal("Targets: 5, Succeeded: 2, Failed: 2, Not sent: 0, Unconfirmed: 1", records[^1].StatusDescription);
    }

    [Theory]
    [InlineData("Get-ZbxHost", "Targets: 2, Succeeded: 2")]
    [InlineData("@(Get-ZbxHost; Get-ZbxItem)", "Targets: 3, Succeeded: 3")]
    public async Task Tagging_ends_at_a_hundred_percent_of_every_kind(string source, string totals)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var clock = new FakeTimeProvider();
        shell.Context.Time = clock;
        server.On("host.get", FakeZabbix.Hosts(("1", "private-one"), ("2", "private-two")));
        server.On("item.get", """[{"itemid":"7","name":"private-item","tags":[]}]""").On("item.update", """{"itemids":["7"]}""");
        server.On("host.update", _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return """{"hostids":["1","2"]}""";
        });
        Run run = shell.Invoke($"{source} | Add-ZbxTag env prod -Confirm:$false");
        Assert.Empty(run.Errors);
        ProgressRecord completed = Completed(run, "Add-ZbxTag");
        Assert.Equal(100, completed.PercentComplete);
        Assert.Contains(totals, completed.StatusDescription, StringComparison.Ordinal);
    }

    private static ProgressRecord Completed(Run run, string command)
    {
        ProgressRecord[] rows = [.. run.Progress.Where(row => row.Activity == command)];
        Assert.True(rows.Length >= 2);
        Assert.Equal(ProgressRecordType.Processing, rows[0].RecordType);
        Assert.Equal(ProgressRecordType.Completed, rows[^1].RecordType);
        Assert.Single(rows, row => row.RecordType == ProgressRecordType.Completed);
        Assert.All(rows, row =>
        {
            Assert.Equal(rows[0].ActivityId, row.ActivityId);
            Assert.DoesNotContain("private", row.StatusDescription, StringComparison.Ordinal);
            Assert.Null(row.CurrentOperation);
        });
        return rows[^1];
    }
}
