// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net.Sockets;
using System.Text.Json;
using Community.Zabbix.DotNet;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The applications' lifecycle on the agent's clock (docs/adr/0016-dotnet-application-monitoring.md, "Collection"), with a
/// fake scan, probe and sessions: no session until a key names an application; discovery waits for its probes and answers no
/// value at its budget; names stick, the oldest keeping the bare one; the cap; a session that fails reconnects after 1, 2, 4 s;
/// one whose process exits leaves a tombstone that answers "exited" for an hour; an hour unasked stops a session; another
/// tool's session is shared, retried hourly, or holds the meters; and disposal stops every session.
/// </summary>
public sealed class DotNetRegistryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task No_session_starts_until_a_key_names_an_application_and_the_first_one_starts_it_without_waiting()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, serviceName: "orders-api");

        ZabbixAgentAnswer discovered = await harness.AskAsync("dotnet.app.discovery");
        bool startedByDiscovery = harness.Sessions.Started.Reader.TryRead(out _);
        ZabbixAgentAnswer first = await harness.AskAsync("dotnet.app.metrics[orders-api]");
        FakeSession session = await harness.Sessions.NextAsync();

        Assert.False(startedByDiscovery);
        Assert.Contains("orders-api", discovered.Value, StringComparison.Ordinal);
        Assert.True(first.IsSupported);
        Assert.Null(first.Value);                                                       // a poll never waits for the session
        Assert.Equal(100, session.Endpoint.ProcessId);
        Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8100));
    }

    [Fact]
    public async Task Discovery_lists_the_applications_and_the_agent_s_own_by_name_with_their_process_ids_and_runtimes()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(4120, "8.0.11", entry: "Billing");
        harness.Process(1234, "10.0.14", serviceName: "orders-api");

        ZabbixAgentAnswer answer = await harness.AskAsync("dotnet.app.discovery");

        ZabbixDiscovery rows = ZabbixDiscovery.Parse(answer.Value!);
        Assert.Equal(["Billing", "agent-self", "orders-api"], rows.Select(row => row["{#DOTNET.APP}"]));
        Assert.Equal(("4120", "8.0.11"), (rows[0]["{#DOTNET.PID}"], rows[0]["{#DOTNET.RUNTIME}"]));
        Assert.Equal(("1234", "10.0.14"), (rows[2]["{#DOTNET.PID}"], rows[2]["{#DOTNET.RUNTIME}"]));
    }

    [Fact]
    public async Task Discovery_waits_for_its_probes_and_answers_no_value_when_they_outlast_its_budget()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint slow = harness.Process(100);
        var answer = new TaskCompletionSource<ZabbixDotNetProbeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Probe.Answer(slow, () => answer.Task);

        Task<ZabbixAgentAnswer> waiting = harness.AskAsync("dotnet.app.discovery");
        await harness.Time.WaitForTimerAsync(ZabbixDotNetApplicationRegistry.DiscoveryBudget, Ct).WaitAsync(DotNetTesting.Guard, Ct);
        harness.Time.Advance(ZabbixDotNetApplicationRegistry.DiscoveryBudget);
        ZabbixAgentAnswer early = await waiting.WaitAsync(DotNetTesting.Guard, Ct);
        answer.SetResult(new ZabbixDotNetProbeResult(DotNetTesting.Info(100), new ZabbixDotNetServiceName(true, "late"), null));
        ZabbixAgentAnswer later = await harness.AskAsync("dotnet.app.discovery");

        Assert.True(early.IsSupported);
        Assert.Null(early.Value);
        Assert.Contains("late", later.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_directory_that_can_t_be_listed_makes_discovery_not_supported_with_the_reason()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Endpoints.Failure = new UnauthorizedAccessException("Access to the path is denied.");

        ZabbixAgentAnswer answer = await harness.AskAsync("dotnet.app.discovery");

        Assert.False(answer.IsSupported);
        Assert.Contains("can't list the diagnostics ports in /tmp", answer.Error, StringComparison.Ordinal);
        Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8001));
    }

    [Fact]
    public async Task Names_stick_the_oldest_of_two_keeps_the_bare_name_and_a_newcomer_is_told_apart_by_its_process_id()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(300, serviceName: "orders-api", age: TimeSpan.FromHours(1));
        harness.Process(200, serviceName: "orders-api", age: TimeSpan.FromHours(3));
        await harness.AskAsync("dotnet.app.discovery");
        harness.Process(100, serviceName: "orders-api", age: TimeSpan.FromHours(9));

        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.app.discovery")).Value!);

        Assert.Equal([("orders-api", "200"), ("orders-api@100", "100"), ("orders-api@300", "300")],
            rows.Where(row => row["{#DOTNET.APP}"].StartsWith("orders", StringComparison.Ordinal)).Select(row => (row["{#DOTNET.APP}"], row["{#DOTNET.PID}"])));
        Assert.Equal(2, harness.Logs.Events(logged => logged.Id.Id == 8005).Length);
    }

    [Fact]
    public async Task An_unusable_service_name_falls_back_to_the_entry_assembly_with_a_warning()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, entry: "Orders.Api", serviceName: new string('x', 300));

        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.app.discovery")).Value!);

        Assert.Contains(rows, row => row["{#DOTNET.APP}"] == "Orders.Api");
        Assert.DoesNotContain(new string('x', 300), Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8004)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_filter_by_name_ignores_case_and_leaves_the_others_out_the_agent_s_own_process_included()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.Applications.Add("ORDERS-*"), own: "worker");
        harness.Process(100, serviceName: "orders-api");
        harness.Process(200, serviceName: "billing");

        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.app.discovery")).Value!);
        ZabbixAgentAnswer filtered = await harness.AskAsync("dotnet.app.info[billing]");
        ZabbixAgentAnswer own = await harness.AskAsync("dotnet.app.info");
        ZabbixAgentAnswer ownByName = await harness.AskAsync("dotnet.app.info[worker]");

        Assert.Equal(["orders-api"], rows.Select(row => row["{#DOTNET.APP}"]));
        Assert.Equal("billing is left out by the agent's filter by name (Applications), so the agent doesn't read it.", filtered.Error);
        Assert.Contains("isn't among the applications it answers for", own.Error, StringComparison.Ordinal);
        Assert.Equal("worker is left out by the agent's filter by name (Applications), so the agent doesn't read it.", ownByName.Error);
    }

    [Fact]
    public async Task Past_the_limit_an_application_is_left_out_of_discovery_and_not_read_with_one_warning()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MaxApplications = 1);
        harness.Process(100, serviceName: "oldest", age: TimeSpan.FromHours(5));
        harness.Process(200, serviceName: "newest", age: TimeSpan.FromHours(1));

        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.app.discovery")).Value!);
        ZabbixAgentAnswer past = await harness.AskAsync("dotnet.app.metrics[newest]");
        await harness.AskAsync("dotnet.app.discovery");

        Assert.Equal(["agent-self", "oldest"], rows.Select(row => row["{#DOTNET.APP}"]));
        Assert.Contains("past the 1 applications the agent reads at once (MaxApplications)", past.Error, StringComparison.Ordinal);
        Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8006));
    }

    [Fact]
    public async Task A_name_no_application_holds_scans_again_at_most_once_an_interval()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        await harness.AskAsync("dotnet.app.discovery");
        int scans = harness.Endpoints.Scans;

        ZabbixAgentAnswer unknown = await harness.AskAsync("dotnet.app.metrics[later]");
        harness.Process(100, serviceName: "later");
        ZabbixAgentAnswer stillUnknown = await harness.AskAsync("dotnet.app.metrics[later]");
        harness.Time.Advance(TimeSpan.FromSeconds(10));
        ZabbixAgentAnswer found = await harness.AskAsync("dotnet.app.metrics[later]");

        Assert.Equal("No .NET application later on this host; the agent sees: agent-self.", unknown.Error);
        Assert.False(stillUnknown.IsSupported);
        Assert.True(found.IsSupported);
        Assert.Equal(scans + 1, harness.Endpoints.Scans);
    }

    [Fact]
    public async Task A_port_that_doesn_t_answer_is_warned_of_once_and_asked_again_later_and_one_for_another_process_is_left_out()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint silent = harness.Process(100, serviceName: "silent");
        harness.Probe.Fail(silent, new TimeoutException("The diagnostics port didn't answer within the probe's deadline."));
        ZabbixDotNetEndpoint stranger = harness.Process(200, serviceName: "stranger");
        harness.Probe.Answer(stranger, DotNetTesting.Info(999), "stranger");

        await harness.AskAsync("dotnet.app.discovery");
        await harness.AskAsync("dotnet.app.discovery");
        int probed = harness.Probe.Probes;
        harness.Probe.Answer(silent, DotNetTesting.Info(100), "silent");
        harness.Time.Advance(TimeSpan.FromSeconds(10));
        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.app.discovery")).Value!);

        Assert.Equal(2, probed);                                                        // the second scan waited for neither
        Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8003));
        Assert.Contains(rows, row => row["{#DOTNET.APP}"] == "silent");
        Assert.DoesNotContain(rows, row => row["{#DOTNET.APP}"] == "stranger");
        Assert.Contains(harness.Logs.Events(logged => logged.Id.Id == 8002), record => record.Message.Contains("answers for another process", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_session_that_fails_reconnects_after_one_then_two_then_four_seconds_while_its_process_answers()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, serviceName: "orders-api");
        FakeSession first = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        harness.Sessions.FailNext(new IOException("refused"));
        harness.Sessions.FailNext(new IOException("refused"));

        first.End(new IOException("the stream broke"));
        await harness.Time.WaitForTimerAsync(TimeSpan.FromSeconds(1), Ct).WaitAsync(DotNetTesting.Guard, Ct);
        ZabbixAgentAnswer reconnecting = await harness.AskAsync("dotnet.app.info[orders-api]");
        harness.Time.Advance(TimeSpan.FromSeconds(1));                                  // the first retry fails
        await harness.Time.WaitForTimerAsync(TimeSpan.FromSeconds(2), Ct).WaitAsync(DotNetTesting.Guard, Ct);
        harness.Time.Advance(TimeSpan.FromSeconds(2));                                  // the second fails too
        await harness.Time.WaitForTimerAsync(TimeSpan.FromSeconds(4), Ct).WaitAsync(DotNetTesting.Guard, Ct);
        harness.Time.Advance(TimeSpan.FromSeconds(4));                                  // the third starts
        FakeSession third = await harness.Sessions.NextAsync();

        Assert.Equal("reconnecting", DotNetTesting.Json(reconnecting.Value!).GetProperty("metrics").GetProperty("state").GetString());
        Assert.Equal(100, third.Endpoint.ProcessId);
        Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8100));                                       // one attach, however many reconnects
        Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8102));                                       // sampled: the 1st, 10th, 100th
    }

    [Fact]
    public async Task An_exited_process_leaves_discovery_and_answers_exited_for_an_hour_and_then_is_unknown()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint endpoint = harness.Process(1234, serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        harness.Probe.Live(endpoint, ZabbixDotNetLiveness.Exited);
        harness.Endpoints.Remove(endpoint);
        session.End();
        await harness.Logs.EventAsync(logged => logged.Id.Id == 8101);
        ZabbixAgentAnswer exited = await harness.AskAsync("dotnet.app.metrics[orders-api]");
        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.app.discovery")).Value!);
        harness.Time.Advance(ZabbixDotNetApplicationRegistry.Unasked);
        ZabbixAgentAnswer forgotten = await harness.AskAsync("dotnet.app.metrics[orders-api]");

        Assert.Equal($"orders-api (process 1234) exited at {harness.Time.GetUtcNow() - ZabbixDotNetApplicationRegistry.Unasked:yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'}.", exited.Error);
        Assert.DoesNotContain(rows, row => row["{#DOTNET.APP}"] == "orders-api");
        Assert.StartsWith("No .NET application orders-api on this host", forgotten.Error, StringComparison.Ordinal);
        Assert.Contains("its process exited", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8101)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_application_that_starts_again_as_a_new_process_is_found_by_the_next_scan_in_place_of_its_tombstone()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint first = harness.Process(1234, serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        harness.Probe.Live(first, ZabbixDotNetLiveness.Exited);
        harness.Endpoints.Remove(first);
        session.End();
        await harness.Logs.EventAsync(logged => logged.Id.Id == 8101);
        harness.Process(5678, serviceName: "orders-api");                             // its service manager starts it again

        ZabbixAgentAnswer exited = await harness.AskAsync("dotnet.app.info[orders-api]");
        harness.Time.Advance(TimeSpan.FromSeconds(10));
        ZabbixAgentAnswer restarted = await harness.AskAsync("dotnet.app.info[orders-api]");

        // The tombstone answers until the next scan, at most once an interval, and no longer once that scan finds the name.
        Assert.StartsWith("orders-api (process 1234) exited at ", exited.Error, StringComparison.Ordinal);
        Assert.Equal(5678, DotNetTesting.Json(restarted.Value!).GetProperty("pid").GetInt32());
    }

    [Fact]
    public async Task A_reused_process_id_is_a_new_application_with_a_session_of_its_own()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint first = harness.Process(77, serviceName: "worker");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[worker]");
        harness.Probe.Live(first, ZabbixDotNetLiveness.Exited);
        harness.Endpoints.Remove(first);
        session.End();
        await harness.Logs.EventAsync(logged => logged.Id.Id == 8101);

        ZabbixDotNetEndpoint reused = DotNetTesting.Endpoint(77, harness.Time.GetUtcNow(), key: 999);
        harness.Probe.Answer(reused, DotNetTesting.Info(77), "worker");
        harness.Endpoints.Add(reused);
        await harness.AskAsync("dotnet.app.discovery");
        await harness.AskAsync("dotnet.app.metrics[worker]");
        FakeSession second = await harness.Sessions.NextAsync();

        Assert.Equal(reused.Identity, second.Endpoint.Identity);
    }

    [Fact]
    public async Task An_hour_without_a_key_naming_an_application_stops_its_session_and_the_next_key_starts_another()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        Task loop = await harness.LoopAsync("orders-api");

        harness.Time.Advance(TimeSpan.FromMinutes(30));
        await harness.AskAsync("dotnet.app.info[orders-api]");
        harness.Time.Advance(TimeSpan.FromMinutes(59));
        bool stoppedEarly = session.Disposed.IsCompleted;
        harness.Time.Advance(TimeSpan.FromMinutes(2));
        await loop.WaitAsync(DotNetTesting.Guard, Ct);                                   // the loop's end releases the application
        ZabbixAgentAnswer idle = await harness.AskAsync("dotnet.app.metrics[orders-api]");
        FakeSession again = await harness.Sessions.NextAsync();

        Assert.False(stoppedEarly);
        Assert.Contains("no key named it for an hour", harness.Logs.Events(logged => logged.Id.Id == 8101)[0].Message, StringComparison.Ordinal);
        Assert.True(idle.IsSupported);
        Assert.Null(idle.Value);
        Assert.NotSame(session, again);
    }

    [Fact]
    public async Task A_key_while_an_idle_session_stops_starts_none_until_the_stop_is_answered_and_the_next_session_stays_collecting()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, serviceName: "orders-api");
        FakeSession first = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        Task firstLoop = await harness.LoopAsync("orders-api");
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.StopAnswered = answered.Task;                                              // the runtime answers StopTracing late

        harness.Time.Advance(TimeSpan.FromMinutes(61));                                   // the sweep stops the idle session
        await harness.AskAsync("dotnet.app.metrics[orders-api]");                        // a key names it while its stop runs
        int startedWhileStopping = harness.Sessions.All.Count;
        answered.SetResult();
        await firstLoop.WaitAsync(DotNetTesting.Guard, Ct);
        await harness.AskAsync("dotnet.app.metrics[orders-api]");
        FakeSession second = await harness.Sessions.NextAsync();
        JsonElement info = DotNetTesting.Json((await harness.AskAsync("dotnet.app.info[orders-api]")).Value!);

        Assert.Equal(1, startedWhileStopping);                                            // on .NET 6 and 7 a second session meets the first
        Assert.NotSame(first, second);
        Assert.Equal("collecting", info.GetProperty("metrics").GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_port_the_agent_s_account_can_t_open_says_so_and_a_failed_port_that_goes_and_comes_back_is_warned_of_again()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint guarded = harness.Process(100, serviceName: "guarded");
        harness.Probe.Fail(guarded, new SocketException((int)SocketError.AccessDenied));
        ZabbixDotNetEndpoint silent = harness.Process(200, serviceName: "silent");
        harness.Probe.Fail(silent, new TimeoutException("The diagnostics port didn't answer within the probe's deadline."));

        await harness.AskAsync("dotnet.app.discovery");
        harness.Endpoints.Remove(silent);
        await harness.AskAsync("dotnet.app.discovery");                                  // its port is gone, and what was said of it
        harness.Endpoints.Add(silent);
        await harness.AskAsync("dotnet.app.discovery");

        Assert.Contains("the agent's account has no access to its port", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8002)).Message, StringComparison.Ordinal);
        Assert.Equal(2, harness.Logs.Events(logged => logged.Id.Id == 8003).Length);
    }

    [Fact]
    public async Task A_callback_that_throws_when_the_sweep_stops_an_idle_session_leaves_the_sweep_whole()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Sessions.StopCallbacksThrow = true;
        harness.Process(100, serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        harness.Time.Advance(TimeSpan.FromMinutes(61));                                   // a throw here would be the timer's thread's
        await session.Disposed.WaitAsync(DotNetTesting.Guard, Ct);
        FakeLogRecord detached = await harness.Logs.EventAsync(logged => logged.Id.Id == 8101);

        Assert.Contains("no key named it for an hour", detached.Message, StringComparison.Ordinal);
        Assert.Empty(harness.Logs.Events(logged => logged.Id.Id == 8108));
    }

    [Fact]
    public async Task A_sweep_that_fails_is_logged_and_never_reaches_the_timer_s_thread()
    {
        using var failing = new FailingOn(8101);
        await using DotNetHarness harness = DotNetHarness.Create(alsoLogTo: failing);
        await harness.AskAsync("dotnet.app.metrics");                                     // the agent's own process: its listener starts

        harness.Time.Advance(TimeSpan.FromMinutes(61));                                   // the sweep stops it, and its detach can't be logged

        FakeLogRecord failed = Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8108));
        Assert.IsType<AggregateException>(failed.Exception);
        Assert.Null(harness.Registry.Own.InProcess);
    }

    [Fact]
    public async Task Another_tool_s_shared_session_with_other_settings_is_read_and_the_agent_tries_its_own_settings_hourly()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        session.Push(new ZabbixDotNetSessionRefused(true, "1", "10", "1000"), new ZabbixDotNetSessionRefused(true, "1", "10", "1000"));
        JsonElement metrics = DotNetTesting.Json((await harness.AskAsync("dotnet.app.info[orders-api]")).Value!).GetProperty("metrics");
        harness.Time.Advance(TimeSpan.FromMinutes(30));
        await harness.AskAsync("dotnet.app.info[orders-api]");
        harness.Time.Advance(TimeSpan.FromMinutes(31));
        FakeSession retried = await harness.Sessions.NextAsync();

        Assert.Equal(("shared", 1), (metrics.GetProperty("state").GetString(), metrics.GetProperty("otherInterval").GetInt32()));
        Assert.Contains("every 1 s with limits 10 and 1000", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8103)).Message, StringComparison.Ordinal);
        Assert.True(retried.Plan.Metrics);
        Assert.True(session.Disposed.IsCompleted);
    }

    [Fact]
    public async Task From_NET_9_a_shared_session_with_other_settings_reads_the_runtime_s_counters_too()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, "10.0.14", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        session.Push(new ZabbixDotNetSessionRefused(true, "5", "20", "1000"));
        FakeSession counting = await harness.Sessions.NextAsync();
        counting.Push(new ZabbixDotNetSessionRefused(true, "5", "20", "1000"));

        Assert.False(session.Plan.Counters);
        Assert.True(counting.Plan.Counters);
        Assert.Equal("10", counting.Plan.Providers[0].Arguments["EventCounterIntervalSec"]);
        Assert.Contains("every 5 s with limits 20 and 1000", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8103)).Message, StringComparison.Ordinal);   // the session that reads on
    }

    [Fact]
    public async Task From_NET_9_a_runtime_whose_meters_another_tool_holds_is_read_from_its_counters_and_asked_again_hourly()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, "10.0.14", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        session.Push(new ZabbixDotNetSessionRefused(false, null, null, null));
        FakeSession counting = await harness.Sessions.NextAsync();
        counting.Push(new ZabbixDotNetSessionRefused(false, null, null, null));
        harness.Time.Advance(TimeSpan.FromMinutes(30));
        await harness.AskAsync("dotnet.app.info[orders-api]");
        harness.Time.Advance(TimeSpan.FromMinutes(31));
        FakeSession retried = await harness.Sessions.NextAsync();

        Assert.Equal((false, true), (session.Plan.Counters, counting.Plan.Counters));
        Assert.Contains("only the runtime's counters are read", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8104)).Message, StringComparison.Ordinal);
        Assert.Equal((true, false), (retried.Plan.Metrics, retried.Plan.Counters));   // the hourly retry asks for the meter again
        Assert.True(counting.Disposed.IsCompleted);
    }

    [Fact]
    public async Task A_runtime_whose_meters_another_tool_holds_answers_from_its_counters_with_a_warning()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add("Orders"));
        harness.Process(100, "7.0.20", serviceName: "legacy");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[legacy]");

        session.Push(new ZabbixDotNetSessionRefused(false, null, null, null), new ZabbixDotNetCounterSample("working-set", false, 10, "MB"));
        ZabbixAgentAnswer answer = await harness.AskAsync("dotnet.app.metrics[legacy]");

        Assert.Contains("dotnet.process.memory.working_set", answer.Value, StringComparison.Ordinal);
        Assert.Contains(".NET 7.0.20 lets one reader read", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8104)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_runtime_s_limits_are_warned_of_once_a_session_and_its_errors_are_sampled_as_its_own_words()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, "9.0.4", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        session.Push(new ZabbixDotNetLimitReached(false), new ZabbixDotNetLimitReached(false), new ZabbixDotNetLimitReached(true));
        for (int i = 0; i < 12; i++) session.Push(new ZabbixDotNetTargetError("System.Exception: callback " + i));
        JsonElement limits = DotNetTesting.Json((await harness.AskAsync("dotnet.app.info[orders-api]")).Value!).GetProperty("metrics").GetProperty("limits");

        Assert.Equal(["timeSeries", "histograms"], limits.EnumerateArray().Select(limit => limit.GetString()));
        Assert.Equal(2, harness.Logs.Events(logged => logged.Id.Id == 8105).Length);
        Assert.Equal(2, harness.Logs.Events(logged => logged.Id.Id == 8106).Length);                              // the 1st and the 10th
    }

    [Fact]
    public async Task A_series_no_key_can_hold_a_series_past_the_limit_and_a_name_another_meter_holds_are_warned_of_once_each()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options =>
        {
            options.MeterNames.Add("Orders");
            options.MeterNames.Add("Other");
            options.Meters.Instruments["orders.placed"] = new ZabbixInstrumentOptions { MaxSeries = 1 };
        });
        harness.Process(100, "9.0.4", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        session.Push(
            new ZabbixDotNetCounterValue("Orders", "orders.placed", "", "region=eu", 1, 1),
            new ZabbixDotNetCounterValue("Orders", "orders.placed", "", "region=us", 1, 1),
            new ZabbixDotNetCounterValue("Orders", "orders.placed", "", "region=asia", 1, 1),
            new ZabbixDotNetCounterValue("Orders", "orders.shipped", "", "path=a,b\\", 1, 1),
            new ZabbixDotNetCounterValue("Orders", "orders.shipped", "", "path=c,d\\", 1, 1),
            new ZabbixDotNetCounterValue("Other", "orders.placed", "", "region=eu", 1, 1),
            new ZabbixDotNetCounterValue("Other", "orders.placed", "", "region=eu", 2, 2));

        Assert.Contains("has made 1 series, its limit", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8201)).Message, StringComparison.Ordinal);
        Assert.Contains("instrument orders.shipped of orders-api", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8200)).Message, StringComparison.Ordinal);
        Assert.Contains("instrument orders.placed of meter Other in orders-api makes keys instrument orders.placed of meter Orders makes",
            Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8202)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Instruments_past_the_session_s_limit_are_dropped_with_one_warning_a_session()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options =>
        {
            options.MeterNames.Add("Orders");
            (options.MaxTimeSeries, options.MaxHistograms) = (2, 1);
        });
        harness.Process(100, "9.0.4", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        for (int i = 0; i < 10; i++) session.Push(new ZabbixDotNetCounterValue("Orders", "orders.kind" + i, "", "", 1, 1));

        Assert.Contains("orders-api's session reported more than 2 instruments", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8205)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_port_another_process_holds_is_warned_of_once_and_asked_again_later()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint planted = harness.Process(100, serviceName: "orders-api");
        harness.Probe.Fail(planted, ZabbixDotNetIpcException.HeldByAnother(planted.Address, 100, 666));

        await harness.AskAsync("dotnet.app.discovery");
        harness.Time.Advance(TimeSpan.FromSeconds(10));
        await harness.AskAsync("dotnet.app.discovery");
        harness.Probe.Answer(planted, DotNetTesting.Info(100), "orders-api");
        harness.Time.Advance(TimeSpan.FromSeconds(20));
        ZabbixDiscovery later = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.app.discovery")).Value!);

        Assert.Contains("named for process 100 is held by process 666", Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8007)).Message, StringComparison.Ordinal);
        Assert.Contains(later, row => row["{#DOTNET.APP}"] == "orders-api");
    }

    [Fact]
    public async Task A_meter_prefix_isn_t_asked_of_a_runtime_before_NET_9_with_a_warning()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add("Orders.*"));
        harness.Process(100, "8.0.11", serviceName: "orders-api");

        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        Assert.Equal(["Orders.*"], session.Plan.Unread);
        Assert.DoesNotContain("Orders", session.Plan.Providers[1].Arguments["Metrics"], StringComparison.Ordinal);
        Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8204));
    }

    [Fact]
    public async Task Disposal_stops_every_session_and_logs_why()
    {
        DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, serviceName: "a");
        harness.Process(200, serviceName: "b");
        await harness.AskAsync("dotnet.app.discovery");
        await harness.AskAsync("dotnet.app.metrics[a]");
        await harness.AskAsync("dotnet.app.metrics[b]");
        FakeSession first = await harness.Sessions.NextAsync();
        FakeSession second = await harness.Sessions.NextAsync();

        await harness.DisposeAsync();

        Assert.True(first.Disposed.IsCompleted && second.Disposed.IsCompleted);
        Assert.All(harness.Logs.Events(logged => logged.Id.Id == 8101), record => Assert.Contains("the agent stopped", record.Message, StringComparison.Ordinal));
        Assert.Equal(2, harness.Logs.Events(logged => logged.Id.Id == 8101).Length);
    }

    // A logging provider that fails on one event, as a broken sink does: the logger calls every provider, then throws their
    // failures together.
    private sealed class FailingOn(int eventId) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId logged, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logged.Id == eventId) throw new IOException("the log sink is down");
        }

        public void Dispose()
        {
        }
    }
}
