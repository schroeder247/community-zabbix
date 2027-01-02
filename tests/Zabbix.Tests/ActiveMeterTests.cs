// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// An active agent answers its instruments' keys from the last interval its listener closed, on the agent's clock, after
/// every key its table holds: a series' value, nothing for a series with no value this time, and why a key isn't supported
/// when the instrument has no such series or doesn't give the statistic. Its checks reach the listener as they reach any
/// item, so <c>Items.AnswerAsync</c> answers them too.
/// </summary>
public sealed class ActiveMeterTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    private static KeyValuePair<string, object?> Tag(string name, object? value) => new(name, value);

    private static ZabbixActiveAgent Build(string meter, FakeTimeProvider time, Action<ZabbixMeterOptions>? meters = null, Action<ZabbixActiveAgentBuilder>? more = null)
    {
        ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder("web-01").AddServerActive("127.0.0.1").UseTimeProvider(time)
            .AddMeter(meter).ConfigureMeters(options =>
            {
                options.Interval = Interval;
                meters?.Invoke(options);
            });
        more?.Invoke(builder);
        return builder.Build();
    }

    private static ValueTask<ZabbixAgentAnswer> AnswerAsync(ZabbixActiveAgent agent, string key)
        => agent.Items.AnswerAsync(ZabbixItemKey.Parse(key), TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_counter_answers_its_total_as_of_the_last_close_and_nothing_before_the_first()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time);
        using Meter meter = new(name);
        Counter<long> placed = meter.CreateCounter<long>("orders.placed");

        placed.Add(5, Tag("region", "eu"));
        ZabbixAgentAnswer early = await AnswerAsync(agent, "orders.placed[eu]");
        time.Advance(Interval);
        placed.Add(1, Tag("region", "eu"));                                            // after the close: in the next interval
        ZabbixAgentAnswer closed = await AnswerAsync(agent, "orders.placed[eu]");
        time.Advance(Interval);
        ZabbixAgentAnswer next = await AnswerAsync(agent, "orders.placed[eu]");

        Assert.True(early.IsSupported);
        Assert.Null(early.Value);
        Assert.Equal(("5", "6"), (closed.Value, next.Value));
    }

    [Fact]
    public async Task A_quoted_and_an_unquoted_parameter_find_the_same_series()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time);
        using Meter meter = new(name);

        meter.CreateCounter<long>("orders.placed").Add(5, Tag("region", "eu"), Tag("status", "a,b"));
        time.Advance(Interval);

        Assert.Equal("5", (await AnswerAsync(agent, "orders.placed[\"eu\",\"a,b\"]")).Value);
        Assert.Equal("5", (await AnswerAsync(agent, "orders.placed[eu,\"a,b\"]")).Value);
    }

    [Fact]
    public async Task A_histogram_answers_each_statistic_and_each_bucket_by_its_bound()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time, meters => meters.HistogramStatistics = ZabbixHistogramStatistics.Summary | ZabbixHistogramStatistics.Percentiles | ZabbixHistogramStatistics.Buckets);
        using Meter meter = new(name);
        Histogram<double> size = meter.CreateHistogram("app.size", null, null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [1, 2] });

        foreach (double value in (double[])[0.5, 1.5, 1.8, 5]) size.Record(value);
        time.Advance(Interval);

        string?[] answered = [.. await Task.WhenAll(new[] { "count", "sum", "min", "max", "p50", "bucket[1]", "bucket[2.0]", "bucket[+Inf]", "bucket[inf]", "bucket[INF]" }
            .Select(async statistic => (await AnswerAsync(agent, "app.size." + statistic)).Value))];
        Assert.Equal(["4", "8.8", "0.5", "5", "1.5", "1", "3", "4", "4", "4"], answered);
    }

    [Theory]
    [InlineData("app.size", "app.size is a histogram: ask for its statistics")]
    [InlineData("app.size.p95", "The agent doesn't give app.size.p95")]
    [InlineData("app.size.bucket", "takes a bucket's upper bound first")]
    [InlineData("app.size.bucket[x]", "takes a bucket's upper bound first")]
    [InlineData("app.size.bucket[3]", "has no bucket with that upper bound")]
    [InlineData("app.size.count[extra]", "its keys take no parameters")]
    public async Task A_histogram_key_it_can_t_answer_says_why(string key, string why)
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time, meters => meters.HistogramStatistics = ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Buckets);
        using Meter meter = new(name);

        meter.CreateHistogram("app.size", null, null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [1, 2] }).Record(1);
        time.Advance(Interval);
        ZabbixAgentAnswer answer = await AnswerAsync(agent, key);

        Assert.False(answer.IsSupported);
        Assert.Contains(why, answer.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Parameters_that_match_no_series_name_the_tags_the_key_takes_and_never_a_value()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time, meters => meters.Instruments["orders.placed"] = new ZabbixInstrumentOptions { Tags = { "region", "status" } });
        using Meter meter = new(name);

        meter.CreateCounter<long>("orders.placed").Add(5, Tag("region", "secret-region"), Tag("status", "ok"));
        time.Advance(Interval);
        ZabbixAgentAnswer answer = await AnswerAsync(agent, "orders.placed[us,ok]");

        Assert.Equal("The instrument orders.placed has no series with these parameters; its keys take 2 parameter(s): region, status.", answer.Error);
    }

    [Fact]
    public async Task A_series_that_appeared_after_the_last_close_has_no_value_yet()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time);
        using Meter meter = new(name);
        Counter<long> placed = meter.CreateCounter<long>("orders.placed");
        placed.Add(1, Tag("region", "eu"));
        time.Advance(Interval);

        placed.Add(1, Tag("region", "us"));
        ZabbixAgentAnswer answer = await AnswerAsync(agent, "orders.placed[us]");

        Assert.True(answer.IsSupported);
        Assert.Null(answer.Value);
    }

    [Fact]
    public async Task A_statistic_without_a_measurement_in_the_interval_has_no_value_and_a_total_stands()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time);
        using Meter meter = new(name);
        meter.CreateHistogram<double>("app.duration").Record(3);
        time.Advance(Interval);
        time.Advance(Interval);

        ZabbixAgentAnswer least = await AnswerAsync(agent, "app.duration.min");
        ZabbixAgentAnswer count = await AnswerAsync(agent, "app.duration.count");

        Assert.Equal((true, null), (least.IsSupported, least.Value));
        Assert.Equal("1", count.Value);
    }

    [Fact]
    public async Task An_observable_series_its_callback_stopped_reporting_has_no_value()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time);
        using Meter meter = new(name);
        bool reporting = true;
        meter.CreateObservableGauge("app.queue", () => reporting ? [new Measurement<long>(4, Tag("queue", "orders"))] : Array.Empty<Measurement<long>>());
        time.Advance(Interval);
        string? reported = (await AnswerAsync(agent, "app.queue[orders]")).Value;

        reporting = false;
        time.Advance(Interval);
        ZabbixAgentAnswer silent = await AnswerAsync(agent, "app.queue[orders]");

        Assert.Equal("4", reported);
        Assert.Equal((true, null), (silent.IsSupported, silent.Value));
    }

    [Fact]
    public async Task A_name_no_instrument_makes_is_the_table_s_own_answer_and_the_application_s_item_wins()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time, more: builder => builder.AddItem("orders.placed", _ => "from the application"));
        using Meter meter = new(name);
        meter.CreateCounter<long>("orders.placed").Add(5);
        time.Advance(Interval);

        ZabbixAgentAnswer unknown = await AnswerAsync(agent, "orders.unknown");
        ZabbixAgentAnswer own = await AnswerAsync(agent, "orders.placed");

        Assert.Equal("This agent does not answer the key.", unknown.Error);
        Assert.Equal("from the application", own.Value);
    }

    [Fact]
    public async Task A_deny_rule_covers_an_instrument_s_key()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ZabbixActiveAgent agent = Build(name, time);
        agent.Items.KeyRules = ZabbixKeyRules.Parse(["DenyKey=orders.*"]);              // as the agent's start sets it from its options
        using Meter meter = new(name);
        meter.CreateCounter<long>("orders.placed").Add(5);
        meter.CreateCounter<long>("app.sold").Add(2);
        time.Advance(Interval);

        ZabbixAgentAnswer denied = await AnswerAsync(agent, "orders.placed");

        Assert.Equal("This agent does not answer the key.", denied.Error);
        Assert.Equal("2", (await AnswerAsync(agent, "app.sold")).Value);
    }

    [Fact]
    public void The_interval_timer_runs_on_the_agent_s_clock_and_stops_with_the_agent()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        ZabbixActiveAgent agent = Build(name, time);
        Hosting.ZabbixMeterListener? listener = agent.Items.Meters;
        Assert.NotNull(listener);

        Assert.Null(listener.Latest);
        time.Advance(Interval);
        Assert.Equal(time.GetUtcNow(), listener.Latest?.At);
        agent.Dispose();
        DateTimeOffset? last = listener.Latest?.At;
        time.Advance(Interval);

        Assert.Equal(last, listener.Latest?.At);
    }

    [Fact]
    public async Task A_close_that_runs_past_the_next_tick_is_not_joined_by_another()
    {
        string name = MeterTesting.UniqueMeter();
        TimeSpan interval = TimeSpan.FromSeconds(7);
        var clock = new HandTickedClock();
        using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01").AddServerActive("127.0.0.1").UseTimeProvider(clock)
            .AddMeter(name).ConfigureMeters(options => options.Interval = interval).Build();
        using Meter meter = new(name);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int calls = 0;
        meter.CreateObservableGauge("app.slow", () =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.Set();
                release.Wait(TestContext.Current.CancellationToken);                     // a callback that blocks past the next tick
            }
            return 1;
        });
        Action tick = clock.Ticks(interval);

        Task first = Task.Run(tick, TestContext.Current.CancellationToken);
        entered.Wait(TestContext.Current.CancellationToken);
        tick();                                                                        // the next tick, while the first close runs
        int during = Volatile.Read(ref calls);
        release.Set();
        await first;
        tick();

        Assert.Equal((1, 2), (during, Volatile.Read(ref calls)));
    }

    [Fact]
    public async Task An_active_check_on_an_instrument_key_is_uploaded_and_one_without_a_value_sends_nothing()
    {
        string name = MeterTesting.UniqueMeter();
        string items = $$"""
            {"response":"success","data":[
              {"itemid":"200","key":"orders.placed[eu]","delay":"1s"},
              {"itemid":"201","key":"orders.placed[us]","delay":"1s"},
              {"itemid":"202","key":"app.duration.min","delay":"1s"},
              {"itemid":"203","key":"dotnet.meter.discovery[{{name}},orders.placed]","delay":"1s"}
            ],"config_revision":"1"}
            """;
        await using ActiveAgentTests.FakeServer server = await ActiveAgentTests.FakeServer.StartAsync((kind, _) => kind == "active checks" ? items : ActiveAgentTests.Success);
        var time = new WatchedClock();
        using var logs = new LogProbe();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(time);
        services.AddLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        services.AddMetrics();
        services.AddZabbixActiveAgent("meters").AddServerActive(new DnsEndPoint(server.Node.Host, server.Node.Port)).AddMeter(name)
            .ConfigureMeters(meters => meters.Interval = TimeSpan.FromSeconds(1))
            .Configure(o =>
            {
                o.HostName = "edge-01";
                o.Connection.Timeout = TimeSpan.FromDays(1);                             // stepping the fake clock never expires an exchange in flight
                o.CheckTimeout = TimeSpan.FromDays(1);                                   // nor a check
                o.RefreshInterval = TimeSpan.FromDays(1);
                o.HeartbeatInterval = TimeSpan.Zero;
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            });
        using ServiceProvider provider = MeterTesting.Started(services);
        using Meter meter = new(name);
        meter.CreateCounter<long>("orders.placed").Add(5, Tag("region", "eu"));
        meter.CreateHistogram<double>("app.duration");
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();

        await hosted.StartingAsync(TestContext.Current.CancellationToken);
        await hosted.StartAsync(TestContext.Current.CancellationToken);
        Dictionary<long, JsonElement> uploaded = [];
        // Each check reaches a frame when it's collected, on its own: the quick ones fill frame after frame while a slow one
        // still runs, so the wait is bounded by real time, not by a count of frames.
        long start = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(start) < TimeSpan.FromSeconds(30) && !(uploaded.ContainsKey(200) && uploaded.ContainsKey(201) && uploaded.ContainsKey(203)))
        {
            Task<JsonElement> next = server.NextAsync("agent data");
            await time.StepUntilAsync(next, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            foreach (JsonElement item in (await next).GetProperty("data").EnumerateArray()) uploaded[item.GetProperty("itemid").GetInt64()] = item;
        }
        await ActiveAgentTests.StopAsync(hosted);

        Assert.Equal("5", uploaded[200].GetProperty("value").GetString());
        Assert.Equal(1, uploaded[201].GetProperty("state").GetInt32());
        Assert.False(uploaded.ContainsKey(202));                                       // supported, no value: the item keeps its last one
        Assert.Equal($$"""[{"{#METER}":"{{name}}","{#INSTRUMENT}":"orders.placed","{#KIND}":"counter","{#UNIT}":"","{#REGION}":"eu"}]""", uploaded[203].GetProperty("value").GetString());
    }

    /// <summary>
    /// A clock whose timers never fire on their own: a test calls a timer's callback itself, from as many threads as it likes,
    /// which a fake clock can't do (it runs its callbacks one at a time).
    /// </summary>
    private sealed class HandTickedClock : TimeProvider
    {
        private readonly List<(TimerCallback Callback, object? State, TimeSpan Period)> _timers = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_timers) _timers.Add((callback, state, period));
            return new Idle();
        }

        // The callback of the one timer of this period.
        public Action Ticks(TimeSpan period)
        {
            lock (_timers)
            {
                (TimerCallback callback, object? state, _) = _timers.Single(timer => timer.Period == period);
                return () => callback(state);
            }
        }

        private sealed class Idle : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
