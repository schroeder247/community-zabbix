// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.DotNet;

namespace Community.Zabbix.Tests;

/// <summary>
/// The seven keys' answers for an attached application (docs/adr/0016-dotnet-application-monitoring.md, "The keys"): the
/// metrics' JSON as text and along the JSONPaths a template uses, the info's JSON, one measure by its instrument, its
/// statistic and its tags, the series as discovery rows, whether an application runs, every application's instruments of
/// some meters in one array, and every answer of a state: no value while values can't be read, not supported with the
/// reason for what can't be.
/// </summary>
public sealed class DotNetKeyTests
{
    private static readonly ZabbixDotNetEvent[] Net8 =
    [
        new ZabbixDotNetIntervalClosed(),
        new ZabbixDotNetCounterSample("gen-0-gc-count", true, 48, ""), new ZabbixDotNetCounterSample("gen-1-gc-count", true, 9, ""), new ZabbixDotNetCounterSample("gen-2-gc-count", true, 2, ""),
        new ZabbixDotNetCounterSample("working-set", false, 85.1968, "MB"),
        new ZabbixDotNetCounterSample("cpu-usage", false, 3.2, "%"),
        new ZabbixDotNetProcessorCount(4), new ZabbixDotNetAppContextSwitch("System.GC.Server", true), new ZabbixDotNetAppContextSwitch("System.GC.Concurrent", true),
        new ZabbixDotNetHistogramValue("Microsoft.AspNetCore.Hosting", "http.server.request.duration", "s",
            "http.request.method=GET,http.response.status_code=200,http.route=orders/{id},network.protocol.version=1.1,url.scheme=https", 0.012, 0.081, 0.2, 1532, 41.7),
    ];

    [Fact]
    public async Task The_metrics_are_one_object_of_instruments_each_with_its_series_by_tags_in_key_order()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        session.Push(Net8);
        ZabbixAgentAnswer answer = await harness.AskAsync("dotnet.app.metrics[orders-api]");

        Assert.Equal(
            """
            {"collected":"2026-11-01T08:00:00Z","instruments":{"cpu-usage":{"meter":"System.Runtime","kind":"gauge","unit":"%","series":[{"tags":{},"value":3.2}]},"dotnet.gc.collections":{"meter":"System.Runtime","kind":"counter","unit":"{collection}","series":[{"tags":{"gc.heap.generation":"gen0"},"value":39},{"tags":{"gc.heap.generation":"gen1"},"value":7},{"tags":{"gc.heap.generation":"gen2"},"value":2}]},"dotnet.process.cpu.count":{"meter":"System.Runtime","kind":"updowncounter","unit":"{cpu}","series":[{"tags":{},"value":4}]},"dotnet.process.memory.working_set":{"meter":"System.Runtime","kind":"updowncounter","unit":"By","series":[{"tags":{},"value":85196800}]},"http.server.request.duration":{"meter":"Microsoft.AspNetCore.Hosting","kind":"histogram","unit":"s","series":[{"tags":{"http.route":"orders/{id}","error.type":"","http.request.method":"GET","http.response.status_code":"200","network.protocol.version":"1.1","url.scheme":"https","aspnetcore.request.is_unhandled":""},"count":1532,"sum":41.7,"p50":0.012,"p95":0.081,"p99":0.2}]}}}
            """,
            answer.Value);
    }

    [Fact]
    public async Task A_template_s_JSONPaths_find_each_value_by_bracketed_names_and_tag_filters()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        session.Push(Net8);

        JsonElement instruments = DotNetTesting.Json((await harness.AskAsync("dotnet.app.metrics[orders-api]")).Value!).GetProperty("instruments");

        // $.instruments['dotnet.process.memory.working_set'].series[0].value
        Assert.Equal(85196800, instruments.GetProperty("dotnet.process.memory.working_set").GetProperty("series")[0].GetProperty("value").GetInt64());
        // $.instruments['dotnet.gc.collections'].series[?(@.tags['gc.heap.generation'] == "gen0")].value.first()
        Assert.Equal(39, instruments.GetProperty("dotnet.gc.collections").GetProperty("series").EnumerateArray()
            .First(series => series.GetProperty("tags").GetProperty("gc.heap.generation").GetString() == "gen0").GetProperty("value").GetInt64());
        // $.instruments['dotnet.gc.collections'].series[*].value.sum()
        Assert.Equal(48, instruments.GetProperty("dotnet.gc.collections").GetProperty("series").EnumerateArray().Sum(series => series.GetProperty("value").GetInt64()));
        // $.instruments['http.server.request.duration'].series[?(@.tags['http.route'] == "orders/{id}" && …)].p95.first()
        Assert.Equal(0.081, instruments.GetProperty("http.server.request.duration").GetProperty("series").EnumerateArray()
            .First(series => series.GetProperty("tags").GetProperty("http.route").GetString() == "orders/{id}").GetProperty("p95").GetDouble());
    }

    [Fact]
    public async Task A_value_the_interval_didn_t_measure_is_left_out_not_null()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add("Orders"));
        harness.Process(1234, "9.0.4", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        session.Push(new ZabbixDotNetIntervalClosed(), new ZabbixDotNetGaugeValue("Orders", "orders.depth", "", "queue=a", null),
            new ZabbixDotNetHistogramValue("Orders", "orders.latency", "s", "", null, null, null, 0, 0));
        string json = (await harness.AskAsync("dotnet.app.metrics[orders-api]")).Value!;

        Assert.Contains("""{"tags":{"queue":"a"}}""", json, StringComparison.Ordinal);
        Assert.Contains("""{"tags":{},"count":0,"sum":0}""", json, StringComparison.Ordinal);
        Assert.DoesNotContain("null", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_info_names_its_fields_in_plain_words_and_reports_the_command_line_only_when_allowed()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        await using DotNetHarness allowed = DotNetHarness.Create(options => options.IncludeCommandLine = true);
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        allowed.Process(1234, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.info[orders-api]");
        session.Push(Net8);

        ZabbixAgentAnswer info = await harness.AskAsync("dotnet.app.info[orders-api]");
        await allowed.AskAsync("dotnet.app.discovery");
        JsonElement withCommandLine = DotNetTesting.Json((await allowed.AskAsync("dotnet.app.info[orders-api]")).Value!);

        Assert.Equal(
            """
            {"name":"orders-api","pid":1234,"source":"attach","serviceName":"orders-api","entryAssembly":"Orders.Api","runtime":"8.0.11","os":"Linux","architecture":"x64","startTime":"2026-11-01T07:00:00Z","processorCount":4,"gc":{"server":true,"concurrent":true,"from":"configuration"},"metrics":{"state":"collecting","interval":10,"from":"meters+eventcounters"}}
            """,
            info.Value);
        Assert.Equal("/usr/bin/dotnet /app/Orders.Api.dll --secret=1", withCommandLine.GetProperty("commandLine").GetString());
        Assert.Equal(JsonValueKind.Null, DotNetTesting.Json((await DotNetHarnessEntry(allowed)).Value!).GetProperty("serviceName").ValueKind);
    }

    [Fact]
    public async Task Before_the_first_values_every_key_of_a_known_application_answers_no_value_but_its_info()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, serviceName: "orders-api");
        await harness.AttachAsync("dotnet.app.metrics[orders-api]");

        foreach (string key in new[] { "dotnet.app.metrics[orders-api]", "dotnet.metric[orders-api,dotnet.gc.collections,gen0]", "dotnet.metric.discovery[orders-api]" })
        {
            ZabbixAgentAnswer answer = await harness.AskAsync(key);
            Assert.True(answer.IsSupported, key);
            Assert.Null(answer.Value);
        }
        Assert.NotNull((await harness.AskAsync("dotnet.app.info[orders-api]")).Value);
    }

    [Fact]
    public async Task One_measure_is_answered_by_its_instrument_and_tags_and_a_histogram_s_by_its_statistic()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        session.Push(Net8);

        Assert.Equal("39", (await harness.AskAsync("dotnet.metric[orders-api,dotnet.gc.collections,gen0]")).Value);
        Assert.Equal("85196800", (await harness.AskAsync("dotnet.metric[orders-api,dotnet.process.memory.working_set]")).Value);
        Assert.Equal("3.2", (await harness.AskAsync("dotnet.metric[orders-api,cpu-usage]")).Value);
        Assert.Equal("0.081", (await harness.AskAsync("dotnet.metric[orders-api,http.server.request.duration.p95,orders/{id},,GET,200,1.1,https,]")).Value);
        Assert.Equal("1532", (await harness.AskAsync("dotnet.metric[orders-api,http.server.request.duration.count,orders/{id},,GET,200,1.1,https,]")).Value);
    }

    [Theory]
    [InlineData("dotnet.metric[orders-api,dotnet.gc.collections,gen9]", "The instrument dotnet.gc.collections has no series with these parameters; its keys take 1 parameter(s): gc.heap.generation.")]
    [InlineData("dotnet.metric[orders-api,orders.placed]", "orders-api publishes no instrument orders.placed (its meter may not be collected: MeterNames).")]
    [InlineData("dotnet.metric[orders-api,http.server.request.duration]", "http.server.request.duration is a histogram: ask for its statistics, http.server.request.duration.count, .sum, .p50, .p95 or .p99.")]
    [InlineData("dotnet.metric[orders-api,http.server.request.duration.min]", "An attached application's runtime gives no minimum: http.server.request.duration gives http.server.request.duration.count, .sum, .p50, .p95 or .p99.")]
    [InlineData("dotnet.metric[orders-api,http.server.request.duration.bucket,1]", "An attached application's runtime gives no buckets: http.server.request.duration gives http.server.request.duration.count, .sum, .p50, .p95 or .p99.")]
    [InlineData("dotnet.metric[orders-api]", "dotnet.metric takes the instrument second: dotnet.metric[<application>,<instrument>,<tag>…].")]
    [InlineData("dotnet.metric.discovery[orders-api,http.server.request.duration,buckets]", "An attached application's runtime gives no buckets: dotnet.metric.discovery takes series for it.")]
    [InlineData("dotnet.metric.discovery[orders-api,orders.placed]", "orders-api publishes no instrument orders.placed (its meter may not be collected: MeterNames).")]
    [InlineData("dotnet.metric.discovery[orders-api,,events]", "The third parameter is series or buckets.")]
    [InlineData("dotnet.app.discovery[x]", "dotnet.app.discovery takes no parameters.")]
    public async Task What_a_key_can_t_be_answered_with_is_not_supported_with_the_reason(string key, string error)
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        session.Push(Net8);

        ZabbixAgentAnswer answer = await harness.AskAsync(key);

        Assert.Equal(error, answer.Error);
    }

    [Fact]
    public async Task Before_NET_8_a_histogram_gives_no_count_or_sum()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add("Orders"));
        harness.Process(1234, "7.0.20", serviceName: "legacy");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[legacy]");
        session.Push(new ZabbixDotNetIntervalClosed(), new ZabbixDotNetCounterSample("cpu-usage", false, 1, "%"),
            new ZabbixDotNetHistogramValue("Orders", "orders.latency", "s", "", 0.1, 0.2, 0.3, null, null));

        ZabbixAgentAnswer count = await harness.AskAsync("dotnet.metric[legacy,orders.latency.count]");
        ZabbixAgentAnswer p99 = await harness.AskAsync("dotnet.metric[legacy,orders.latency.p99]");

        Assert.Equal("An attached application's runtime gives no count: orders.latency gives orders.latency.p50, .p95 or .p99.", count.Error);
        Assert.Equal("0.3", p99.Value);
    }

    [Fact]
    public async Task A_statistic_the_options_leave_out_isn_t_given()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.Meters.HistogramStatistics = ZabbixHistogramStatistics.Percentile95);
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        session.Push(Net8);

        ZabbixAgentAnswer count = await harness.AskAsync("dotnet.metric[orders-api,http.server.request.duration.count,orders/{id},,GET,200,1.1,https,]");
        string json = (await harness.AskAsync("dotnet.app.metrics[orders-api]")).Value!;

        Assert.Equal("The agent doesn't give count of http.server.request.duration: the histogram's statistics (Meters.HistogramStatistics) leave it out.", count.Error);
        Assert.Contains("""},"p95":0.081}""", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"count\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_series_discovery_gives_a_row_per_series_with_a_macro_per_tag_of_the_order()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        session.Push(Net8);

        ZabbixDiscovery collections = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.metric.discovery[orders-api,dotnet.gc.collections]")).Value!);
        ZabbixDiscovery every = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.metric.discovery[orders-api]")).Value!);

        Assert.Equal(["gen0", "gen1", "gen2"], collections.Select(row => row["{#GC.HEAP.GENERATION}"]));
        Assert.Equal(("System.Runtime", "dotnet.gc.collections", "counter", "{collection}"), (collections[0]["{#METER}"], collections[0]["{#INSTRUMENT}"], collections[0]["{#KIND}"], collections[0]["{#UNIT}"]));
        Assert.Equal(7, every.Count);
        Assert.Equal("orders/{id}", every.Single(row => row["{#INSTRUMENT}"] == "http.server.request.duration")["{#HTTP.ROUTE}"]);
    }

    [Fact]
    public async Task An_instrument_whose_tags_don_t_make_distinct_macros_is_left_out_of_discovery_with_one_warning()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add("Orders"));
        harness.Process(1234, "9.0.4", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        session.Push(new ZabbixDotNetIntervalClosed(), new ZabbixDotNetCounterValue("Orders", "orders.placed", "", "a-b=1,a_b=2", 1, 1),
            new ZabbixDotNetCounterValue("Orders", "orders.shipped", "", "region=eu", 1, 1));

        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.metric.discovery[orders-api]")).Value!);
        await harness.AskAsync("dotnet.metric.discovery[orders-api]");

        Assert.Equal(["orders.shipped"], rows.Select(row => row["{#INSTRUMENT}"]));
        Assert.Single(harness.Logs.Events(logged => logged.Id.Id == 8203));
    }

    [Fact]
    public async Task An_instrument_that_has_no_series_yet_is_discovered_as_no_value()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add("Orders"));
        harness.Process(1234, "9.0.4", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        session.Push(new ZabbixDotNetIntervalClosed(), new ZabbixDotNetInstrumentBegun("Orders", "orders.placed", "Counter`1", "{order}"));

        ZabbixAgentAnswer answer = await harness.AskAsync("dotnet.metric.discovery[orders-api,orders.placed]");

        Assert.True(answer.IsSupported);
        Assert.Null(answer.Value);
    }

    [Fact]
    public async Task An_application_that_runs_is_1_whether_the_agent_reads_it_or_not_and_starts_no_session()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MaxApplications = 1);
        harness.Process(100, serviceName: "oldest", age: TimeSpan.FromHours(5));
        harness.Process(200, serviceName: "newest", age: TimeSpan.FromHours(1));
        await harness.AskAsync("dotnet.app.discovery");

        ZabbixAgentAnswer read = await harness.AskAsync("dotnet.app.running[oldest]");
        ZabbixAgentAnswer past = await harness.AskAsync("dotnet.app.running[newest]");
        ZabbixAgentAnswer own = await harness.AskAsync("dotnet.app.running[]");
        ZabbixAgentAnswer ownByName = await harness.AskAsync("dotnet.app.running[agent-self]");

        Assert.Equal(("1", "1", "1", "1"), (read.Value, past.Value, own.Value, ownByName.Value));
        Assert.Empty(harness.Sessions.All);
    }

    [Fact]
    public async Task An_application_that_exited_is_0_from_its_tombstone_and_still_0_once_it_s_forgotten()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint endpoint = harness.Process(1234, serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        ZabbixAgentAnswer running = await harness.AskAsync("dotnet.app.running[orders-api]");

        harness.Probe.Live(endpoint, ZabbixDotNetLiveness.Exited);
        harness.Endpoints.Remove(endpoint);
        session.End();
        await harness.Logs.EventAsync(logged => logged.Id.Id == 8101);
        int scans = harness.Endpoints.Scans;
        ZabbixAgentAnswer exited = await harness.AskAsync("dotnet.app.running[orders-api]");
        int scansAfterExit = harness.Endpoints.Scans;
        harness.Time.Advance(ZabbixDotNetApplicationRegistry.Unasked);
        ZabbixAgentAnswer forgotten = await harness.AskAsync("dotnet.app.running[orders-api]");

        Assert.Equal(("1", "0", "0"), (running.Value, exited.Value, forgotten.Value));
        Assert.Equal(scans, scansAfterExit);                                      // a scan ran this interval: the tombstone answers
    }

    [Fact]
    public async Task An_application_that_exited_and_started_again_is_1_once_the_next_scan_finds_its_new_process()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint first = harness.Process(1234, serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        harness.Probe.Live(first, ZabbixDotNetLiveness.Exited);
        harness.Endpoints.Remove(first);
        session.End();
        await harness.Logs.EventAsync(logged => logged.Id.Id == 8101);
        harness.Process(5678, serviceName: "orders-api");                        // its service manager starts it again

        ZabbixAgentAnswer exited = await harness.AskAsync("dotnet.app.running[orders-api]");
        harness.Time.Advance(TimeSpan.FromSeconds(10));
        ZabbixAgentAnswer restarted = await harness.AskAsync("dotnet.app.running[orders-api]");

        // The tombstone answers until the next scan, at most once an interval: an hour of 0 would fire "is not running".
        Assert.Equal(("0", "1"), (exited.Value, restarted.Value));
    }

    [Fact]
    public async Task An_application_the_filter_by_name_leaves_out_is_1_while_it_runs_and_0_once_its_port_refuses()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.Applications.Add("orders-*"));
        ZabbixDotNetEndpoint billing = harness.Process(200, serviceName: "billing");
        await harness.AskAsync("dotnet.app.discovery");

        ZabbixAgentAnswer running = await harness.AskAsync("dotnet.app.running[billing]");
        ZabbixAgentAnswer metrics = await harness.AskAsync("dotnet.app.metrics[billing]");
        harness.Probe.Live(billing, ZabbixDotNetLiveness.Exited);               // a crashed process's socket stays listed
        ZabbixAgentAnswer crashed = await harness.AskAsync("dotnet.app.running[billing]");

        // The filter says what the agent reads, not what runs on the host: running answers for it, the other keys say why not.
        Assert.Equal(("1", "0"), (running.Value, crashed.Value));
        Assert.Equal("billing is left out by the agent's filter by name (Applications), so the agent doesn't read it.", metrics.Error);
        Assert.Empty(harness.Sessions.All);
    }

    [Fact]
    public async Task An_application_without_a_session_whose_port_refuses_is_0_and_leaves_a_tombstone()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        ZabbixDotNetEndpoint endpoint = harness.Process(1234, serviceName: "orders-api");
        await harness.AskAsync("dotnet.app.discovery");

        harness.Probe.Live(endpoint, ZabbixDotNetLiveness.Exited);               // a crashed process's socket stays listed
        ZabbixAgentAnswer crashed = await harness.AskAsync("dotnet.app.running[orders-api]");
        ZabbixAgentAnswer metrics = await harness.AskAsync("dotnet.app.metrics[orders-api]");

        Assert.Equal("0", crashed.Value);
        Assert.StartsWith("orders-api (process 1234) exited at ", metrics.Error, StringComparison.Ordinal);
        Assert.Empty(harness.Sessions.All);
    }

    [Fact]
    public async Task A_name_the_agent_knows_none_of_is_0_after_a_scan_and_no_value_while_the_scan_goes_on()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        await harness.AskAsync("dotnet.app.discovery");
        ZabbixAgentAnswer unknown = await harness.AskAsync("dotnet.app.running[later]");
        ZabbixDotNetEndpoint slow = harness.Process(100, serviceName: "later");
        var answer = new TaskCompletionSource<ZabbixDotNetProbeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Probe.Answer(slow, () => answer.Task);
        harness.Time.Advance(TimeSpan.FromSeconds(10));

        Task<ZabbixAgentAnswer> waiting = harness.AskAsync("dotnet.app.running[later]");
        await harness.Time.WaitForTimerAsync(ZabbixDotNetApplicationRegistry.DiscoveryBudget, DotNetTesting.Ct).WaitAsync(DotNetTesting.Guard, DotNetTesting.Ct);
        harness.Time.Advance(ZabbixDotNetApplicationRegistry.DiscoveryBudget);
        ZabbixAgentAnswer pending = await waiting.WaitAsync(DotNetTesting.Guard, DotNetTesting.Ct);
        answer.SetResult(new ZabbixDotNetProbeResult(DotNetTesting.Info(100), new ZabbixDotNetServiceName(true, "later"), null));
        await harness.AskAsync("dotnet.app.discovery");
        ZabbixAgentAnswer found = await harness.AskAsync("dotnet.app.running[later]");

        Assert.Equal("0", unknown.Value);
        Assert.True(pending.IsSupported);
        Assert.Null(pending.Value);
        Assert.Equal("1", found.Value);
    }

    [Theory]
    [InlineData("dotnet.app.running")]
    [InlineData("dotnet.app.running[orders-api,x]")]
    public async Task Whether_an_application_runs_takes_one_parameter(string key)
    {
        await using DotNetHarness harness = DotNetHarness.Create();

        ZabbixAgentAnswer answer = await harness.AskAsync(key);

        Assert.Equal("dotnet.app.running takes one parameter, the application: dotnet.app.running[<application>].", answer.Error);
    }

    [Fact]
    public async Task An_application_s_info_takes_one_parameter()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(100, serviceName: "orders-api");
        await harness.AskAsync("dotnet.app.discovery");

        ZabbixAgentAnswer answer = await harness.AskAsync("dotnet.app.info[orders-api,extra]");

        Assert.Equal("dotnet.app.info takes one parameter, the application.", answer.Error);
    }

    [Fact]
    public async Task The_applications_are_one_array_by_name_each_with_its_identity_and_the_named_meters_instruments_and_each_named_starts_its_session()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.Applications.Add("*-api"));
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        harness.Process(4321, "9.0.4", serviceName: "billing-api");
        FakeSession orders = await harness.AttachAsync("dotnet.app.metrics[orders-api]");
        orders.Push(Net8);

        ZabbixAgentAnswer answer = await harness.AskAsync("dotnet.app.get[,,microsoft.aspnetcore.*]");
        FakeSession billing = await harness.Sessions.NextAsync();

        Assert.Equal(
            """
            [{"name":"billing-api","pid":4321,"runtime":"9.0.4","instruments":{}},{"name":"orders-api","pid":1234,"runtime":"8.0.11","collected":"2026-11-01T08:00:00Z","instruments":{"http.server.request.duration":{"meter":"Microsoft.AspNetCore.Hosting","kind":"histogram","unit":"s","series":[{"tags":{"http.route":"orders/{id}","error.type":"","http.request.method":"GET","http.response.status_code":"200","network.protocol.version":"1.1","url.scheme":"https","aspnetcore.request.is_unhandled":""},"count":1532,"sum":41.7,"p50":0.012,"p95":0.081,"p99":0.2}]}}}]
            """,
            answer.Value);
        Assert.Equal(4321, billing.Endpoint.ProcessId);
    }

    [Theory]
    [InlineData("dotnet.app.get", "agent-self,billing-api,orders-api")]
    [InlineData("dotnet.app.get[^orders]", "orders-api")]
    [InlineData("dotnet.app.get[,^agent-self$]", "billing-api,orders-api")]
    [InlineData("dotnet.app.get[\"-API$\",CHANGE_IF_NEEDED]", "")]
    [InlineData("dotnet.app.get[-api$,^billing]", "orders-api")]
    [InlineData("dotnet.app.get[^nothing]", "")]
    public async Task The_first_pattern_chooses_the_applications_and_the_second_leaves_some_out(string key, string names)
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        harness.Process(4321, "9.0.4", serviceName: "billing-api");
        await harness.AskAsync("dotnet.app.discovery");

        ZabbixAgentAnswer answer = await harness.AskAsync(key);

        Assert.Equal(names, string.Join(',', DotNetTesting.Json(answer.Value!).EnumerateArray().Select(entry => entry.GetProperty("name").GetString())));
    }

    [Theory]
    [InlineData("dotnet.app.get[(]", "The first parameter is not a valid regular expression: ")]
    [InlineData("dotnet.app.get[,\"[a\"]", "The second parameter is not a valid regular expression: ")]
    [InlineData("dotnet.app.get[,,Micro*soft]", "The meter 'Micro*soft' holds a '*' before its end; a prefix ends with its one '*'.")]
    public async Task A_pattern_NET_can_t_read_and_a_meter_that_isn_t_a_name_or_a_prefix_are_not_supported_with_the_reason(string key, string error)
    {
        await using DotNetHarness harness = DotNetHarness.Create();

        ZabbixAgentAnswer answer = await harness.AskAsync(key);

        Assert.False(answer.IsSupported);
        Assert.StartsWith(error, answer.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pattern_that_takes_more_than_a_second_to_match_a_name_is_not_supported_with_the_reason()
    {
        await using DotNetHarness harness = DotNetHarness.Create();
        harness.Process(1234, "8.0.11", serviceName: new string('a', 40) + "!");
        await harness.AskAsync("dotnet.app.discovery");

        ZabbixAgentAnswer answer = await harness.AskAsync("""dotnet.app.get["^(\w+\s?)*$"]""");

        Assert.False(answer.IsSupported);
        Assert.StartsWith("""The pattern '^(\w+\s?)*$' took more than 1 s to match the application name '""", answer.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_meters_only_filter_what_the_options_collect_and_naming_one_enables_nothing()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.Applications.Add("orders-api"));
        harness.Process(1234, "9.0.4", serviceName: "orders-api");
        await harness.AskAsync("dotnet.app.discovery");

        await harness.AskAsync("dotnet.app.get[,,Orders]");
        FakeSession session = await harness.Sessions.NextAsync();
        session.Push(new ZabbixDotNetIntervalClosed(), new ZabbixDotNetUpDownValue("Microsoft.AspNetCore.Server.Kestrel", "kestrel.active_connections", "{connection}", "network.transport=tcp", 3));
        ZabbixAgentAnswer answer = await harness.AskAsync("dotnet.app.get[,,Orders]");

        Assert.DoesNotContain("Orders", session.Plan.Providers.Single(provider => provider.Name == ZabbixDotNetMeterEvents.MetricsProvider).Arguments["Metrics"], StringComparison.Ordinal);
        Assert.Equal("""[{"name":"orders-api","pid":1234,"runtime":"9.0.4","collected":"2026-11-01T08:00:00Z","instruments":{}}]""", answer.Value);
    }

    [Fact]
    public async Task An_application_whose_runtime_reached_a_limit_says_so()
    {
        await using DotNetHarness harness = DotNetHarness.Create(options => options.Applications.Add("orders-api"));
        harness.Process(1234, "8.0.11", serviceName: "orders-api");
        FakeSession session = await harness.AttachAsync("dotnet.app.get");

        session.Push([.. Net8, new ZabbixDotNetLimitReached(Histograms: true)]);
        JsonElement entry = DotNetTesting.Json((await harness.AskAsync("dotnet.app.get[,,Microsoft.AspNetCore.Hosting]")).Value!)[0];

        Assert.Equal(["histograms"], entry.GetProperty("limits").EnumerateArray().Select(limit => limit.GetString()));
    }

    private static Task<ZabbixAgentAnswer> DotNetHarnessEntry(DotNetHarness harness)
    {
        harness.Process(4321, "8.0.11", entry: "Billing");
        return Discovered(harness, "dotnet.app.info[Billing]");
    }

    private static async Task<ZabbixAgentAnswer> Discovered(DotNetHarness harness, string key)
    {
        await harness.AskAsync("dotnet.app.discovery");
        return await harness.AskAsync(key);
    }
}
