// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// The agent's own process as an application, read in-process by a plain <see cref="MeterListener"/> over the same meter list
/// an attached application gets: the test process is the agent's, so a meter of a unique name in <c>MeterNames</c> gives its
/// instruments, a histogram its least, greatest and buckets as 0015's listener closes them, the runtime's meter its
/// instruments, and an empty application parameter names it.
/// </summary>
public sealed class DotNetInProcessTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task The_agent_s_own_process_answers_its_meters_with_the_least_the_greatest_and_the_buckets()
    {
        string name = MeterTesting.UniqueMeter();
        await using DotNetHarness harness = DotNetHarness.Create(options =>
        {
            options.MeterNames.Add(name);
            options.Meters.HistogramStatistics |= ZabbixHistogramStatistics.Buckets;
        });
        using var meter = new Meter(name);
        Counter<long> placed = meter.CreateCounter<long>("orders.placed", "{order}");
        Histogram<double> latency = meter.CreateHistogram("orders.latency", "s", null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.1, 0.5] });

        ZabbixAgentAnswer first = await harness.AskAsync("dotnet.app.metrics");
        placed.Add(3, new KeyValuePair<string, object?>("region", "eu"));
        latency.Record(0.05);
        latency.Record(0.3);
        harness.Time.Advance(Interval);
        JsonElement instruments = DotNetTesting.Json((await harness.AskAsync("dotnet.app.metrics")).Value!).GetProperty("instruments");

        Assert.True(first.IsSupported);
        Assert.Null(first.Value);                                                       // no interval has closed yet
        JsonElement counter = instruments.GetProperty("orders.placed");
        Assert.Equal((name, "counter", "{order}"), (counter.GetProperty("meter").GetString(), counter.GetProperty("kind").GetString(), counter.GetProperty("unit").GetString()));
        Assert.Equal("""{"tags":{"region":"eu"},"value":3}""", counter.GetProperty("series")[0].GetRawText());
        JsonElement spread = instruments.GetProperty("orders.latency").GetProperty("series")[0];
        Assert.Equal((2, 0.35, 0.05, 0.3), (spread.GetProperty("count").GetInt32(), spread.GetProperty("sum").GetDouble(), spread.GetProperty("min").GetDouble(), spread.GetProperty("max").GetDouble()));
        Assert.Equal("""{"0.1":1,"0.5":2,"+Inf":2}""", spread.GetProperty("buckets").GetRawText());
    }

    [Fact]
    public async Task One_measure_of_the_own_process_takes_an_empty_application_and_its_statistics_include_the_least()
    {
        string name = MeterTesting.UniqueMeter();
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add(name));
        using var meter = new Meter(name);
        Histogram<double> latency = meter.CreateHistogram("orders.latency", "s", null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.1, 0.5] });

        await harness.AskAsync("dotnet.metric[,orders.latency.min]");
        latency.Record(0.2);
        latency.Record(0.4);
        harness.Time.Advance(Interval);

        Assert.Equal("0.2", (await harness.AskAsync("dotnet.metric[,orders.latency.min]")).Value);
        Assert.Equal("0.4", (await harness.AskAsync("dotnet.metric[agent-self,orders.latency.max]")).Value);
        Assert.Equal("The agent doesn't give buckets of orders.latency: the histogram's statistics (Meters.HistogramStatistics) leave it out.",
            (await harness.AskAsync("dotnet.metric[,orders.latency.bucket,0.5]")).Error);
    }

    [Fact]
    public async Task A_histogram_advised_no_buckets_says_it_has_none_when_asked_for_a_percentile()
    {
        string name = MeterTesting.UniqueMeter();
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add(name));
        using var meter = new Meter(name);
        Histogram<double> latency = meter.CreateHistogram("orders.latency", "s", null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [] });

        await harness.AskAsync("dotnet.metric[,orders.latency.p95]");
        latency.Record(0.2);
        harness.Time.Advance(Interval);

        Assert.Equal("The histogram orders.latency has no buckets, so it gives no 95th percentile.", (await harness.AskAsync("dotnet.metric[,orders.latency.p95]")).Error);
        Assert.Equal("0.2", (await harness.AskAsync("dotnet.metric[,orders.latency.max]")).Value);
    }

    [Fact]
    public async Task The_runtime_s_meter_is_read_in_process_and_a_meter_outside_the_list_isn_t()
    {
        string listed = MeterTesting.UniqueMeter();
        string other = MeterTesting.UniqueMeter();
        await using DotNetHarness harness = DotNetHarness.Create(options => options.MeterNames.Add(listed));
        using var inList = new Meter(listed);
        using var outside = new Meter(other);
        Counter<int> counted = inList.CreateCounter<int>("listed.count");
        Counter<int> ignored = outside.CreateCounter<int>("outside.count");

        await harness.AskAsync("dotnet.app.metrics");
        counted.Add(1);
        ignored.Add(1);
        harness.Time.Advance(Interval);
        JsonElement instruments = DotNetTesting.Json((await harness.AskAsync("dotnet.app.metrics")).Value!).GetProperty("instruments");

        Assert.True(instruments.TryGetProperty("listed.count", out _));
        Assert.False(instruments.TryGetProperty("outside.count", out _));
        Assert.Equal("System.Runtime", instruments.GetProperty("dotnet.gc.collections").GetProperty("meter").GetString());
        Assert.True(instruments.TryGetProperty("dotnet.process.memory.working_set", out _));
    }

    [Fact]
    public async Task The_own_process_s_info_says_it_is_read_in_process_with_the_runtime_s_effective_GC()
    {
        await using DotNetHarness harness = DotNetHarness.Create();

        JsonElement info = DotNetTesting.Json((await harness.AskAsync("dotnet.app.info")).Value!);

        Assert.Equal(("agent-self", "in-process", System.Environment.ProcessId), (info.GetProperty("name").GetString(), info.GetProperty("source").GetString(), info.GetProperty("pid").GetInt32()));
        Assert.Equal("runtime", info.GetProperty("gc").GetProperty("from").GetString());
        Assert.Equal(System.Runtime.GCSettings.IsServerGC, info.GetProperty("gc").GetProperty("server").GetBoolean());
        Assert.Equal(("collecting", "listener"), (info.GetProperty("metrics").GetProperty("state").GetString(), info.GetProperty("metrics").GetProperty("from").GetString()));
        Assert.Equal(System.Environment.ProcessorCount, info.GetProperty("processorCount").GetInt32());
    }

    [Fact]
    public async Task The_own_process_s_bucket_rows_carry_each_bound_and_an_hour_unasked_stops_its_listener()
    {
        string name = MeterTesting.UniqueMeter();
        await using DotNetHarness harness = DotNetHarness.Create(options =>
        {
            options.MeterNames.Add(name);
            options.Meters.HistogramStatistics |= ZabbixHistogramStatistics.Buckets;
        });
        using var meter = new Meter(name);
        Histogram<double> latency = meter.CreateHistogram("orders.latency", "s", null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.1, 0.5] });

        await harness.AskAsync("dotnet.app.metrics");
        latency.Record(0.3, new KeyValuePair<string, object?>("route", "a"));
        harness.Time.Advance(Interval);
        ZabbixDiscovery rows = ZabbixDiscovery.Parse((await harness.AskAsync("dotnet.metric.discovery[,orders.latency,buckets]")).Value!);
        harness.Time.Advance(TimeSpan.FromMinutes(61));
        await harness.Logs.EventAsync(logged => logged.Id.Id == 8101);

        Assert.Equal(["0.1", "0.5", "+Inf"], rows.Select(row => row["{#LE}"]));
        Assert.All(rows, row => Assert.Equal("a", row["{#ROUTE}"]));
        Assert.Null(harness.Registry.Own.InProcess);
    }
}
