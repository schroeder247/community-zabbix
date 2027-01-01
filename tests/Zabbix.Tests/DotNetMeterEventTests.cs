// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.DotNet;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The metrics event source's payloads as an attached application's session reads them (dotnet/runtime's
/// <c>MetricsEventSource.cs</c> per version; parsing after dotnet/diagnostics' <c>TraceEventExtensions.cs</c>): each event
/// at each version, the agent's own session and meters only, the errors that refuse a session, and what the values become: a
/// counter's running total of its rates before .NET 8 and its value from then, an up-down counter's and a gauge's last value,
/// a histogram's quantiles and its running count and sum, tags in the instrument's order.
/// </summary>
public sealed class DotNetMeterEventTests
{
    private const string Meter = "Orders";
    private static readonly ZabbixDotNetSessionFilter Shared = new("SHARED", "client-1", ["System.Runtime", Meter, "Microsoft.AspNetCore.*"]);

    private static ZabbixDotNetRawEvent Raw(string name, int version, params object?[] payload)
        => new(ZabbixDotNetMeterEvents.MetricsProvider, name, name == "Collection/Stop" ? ZabbixDotNetMeterEvents.CollectionStopId : 0, version, payload);

    private static ZabbixDotNetEvent? Read(string name, int version, params object?[] payload) => ZabbixDotNetMeterEvents.Read(Raw(name, version, payload), Shared);

    public static TheoryData<string, int, object?[], object?> Payloads => new()
    {
        { "BeginInstrumentReporting", 0, ["SHARED", Meter, "1.0", "orders.placed", "Counter`1", "{order}", "Orders placed"], new ZabbixDotNetInstrumentBegun(Meter, "orders.placed", "Counter`1", "{order}") },
        { "BeginInstrumentReporting", 3, ["SHARED", Meter, "", "orders.open", "ObservableGauge`1", "", "", "", "", "0", 7, ""], new ZabbixDotNetInstrumentBegun(Meter, "orders.open", "ObservableGauge`1", "") },
        { "CounterRateValuePublished", 0, ["SHARED", Meter, "", "orders.placed", "{order}", "region=eu", "3"], new ZabbixDotNetCounterValue(Meter, "orders.placed", "{order}", "region=eu", 3, null) },
        { "CounterRateValuePublished", 0, ["SHARED", Meter, "", "orders.placed", "{order}", "", ""], new ZabbixDotNetCounterValue(Meter, "orders.placed", "{order}", "", null, null) },
        { "CounterRateValuePublished", 1, ["SHARED", Meter, "", "orders.placed", "{order}", "", "3", "41"], new ZabbixDotNetCounterValue(Meter, "orders.placed", "{order}", "", 3, 41) },
        { "CounterRateValuePublished", 2, ["SHARED", Meter, "", "orders.placed", "{order}", "", "3", "41", 12], new ZabbixDotNetCounterValue(Meter, "orders.placed", "{order}", "", 3, 41) },
        { "UpDownCounterRateValuePublished", 0, ["SHARED", Meter, "", "orders.open", "", "", "1"], null },
        { "UpDownCounterRateValuePublished", 1, ["SHARED", Meter, "", "orders.open", "", "", "-1", "6"], new ZabbixDotNetUpDownValue(Meter, "orders.open", "", "", 6) },
        { "GaugeValuePublished", 0, ["SHARED", Meter, "", "orders.depth", "", "queue=a", "2.5"], new ZabbixDotNetGaugeValue(Meter, "orders.depth", "", "queue=a", 2.5) },
        { "GaugeValuePublished", 2, ["SHARED", Meter, "", "orders.depth", "", "queue=a", "", 4], new ZabbixDotNetGaugeValue(Meter, "orders.depth", "", "queue=a", null) },
        { "HistogramValuePublished", 0, ["SHARED", Meter, "", "orders.latency", "s", "", "0.5=0.1;0.95=0.4;0.99=0.9"], new ZabbixDotNetHistogramValue(Meter, "orders.latency", "s", "", 0.1, 0.4, 0.9, null, null) },
        { "HistogramValuePublished", 1, ["SHARED", Meter, "", "orders.latency", "s", "", "0.5=0.1;0.95=0.4;0.99=0.9", 12, 3.5], new ZabbixDotNetHistogramValue(Meter, "orders.latency", "s", "", 0.1, 0.4, 0.9, 12, 3.5) },
        { "HistogramValuePublished", 2, ["SHARED", Meter, "", "orders.latency", "s", "", "", 0, 0.0, 5], new ZabbixDotNetHistogramValue(Meter, "orders.latency", "s", "", null, null, null, 0, 0) },
        { "TimeSeriesLimitReached", 0, ["SHARED"], new ZabbixDotNetLimitReached(false) },
        { "HistogramLimitReached", 0, ["SHARED"], new ZabbixDotNetLimitReached(true) },
        { "Error", 0, ["SHARED", "System.Exception: boom"], new ZabbixDotNetTargetError("System.Exception: boom") },
        { "ObservableInstrumentCallbackError", 0, ["SHARED", "callback threw"], new ZabbixDotNetTargetError("callback threw") },
        { "MultipleSessionsConfiguredIncorrectlyError", 0, ["client-1", "10", "20", "1000", "1000", "1", "10"], new ZabbixDotNetSessionRefused(true, "1", "10", "1000") },
        { "MultipleSessionsConfiguredIncorrectlyError", 0, ["client-2", "10", "20", "1000", "1000", "1", "10"], null },
        { "MultipleSessionsNotSupportedError", 0, ["9f2c"], new ZabbixDotNetSessionRefused(false, null, null, null) },
        { "MultipleSessionsNotSupportedError", 0, ["SHARED"], null },
        { "Collection/Stop", 0, ["SHARED", DateTime.UnixEpoch, DateTime.UnixEpoch], new ZabbixDotNetIntervalClosed() },
        { "Collection/Stop", 0, ["other-session", DateTime.UnixEpoch, DateTime.UnixEpoch], null },
        { "Version", 0, [10, 0, 0], null },
    };

    [Theory]
    [MemberData(nameof(Payloads))]
    public void Each_event_is_read_by_its_name_and_version(string name, int version, object?[] payload, object? expected)
        => Assert.Equal(expected, (object?)Read(name, version, payload));

    [Fact]
    public void Events_of_another_session_and_of_a_meter_the_agent_didn_t_ask_for_are_dropped()
    {
        Assert.Null(Read("CounterRateValuePublished", 1, "other-session", Meter, "", "orders.placed", "", "", "1", "1"));
        Assert.Null(Read("CounterRateValuePublished", 1, "SHARED", "Shipping", "", "parcels.sent", "", "", "1", "1"));
        Assert.NotNull(Read("CounterRateValuePublished", 1, "SHARED", "Microsoft.AspNetCore.Routing", "", "aspnetcore.routing.match_attempts", "", "", "1", "1"));
        Assert.Null(ZabbixDotNetMeterEvents.Read(new ZabbixDotNetRawEvent("Other.Provider", "CounterRateValuePublished", 0, 1, ["SHARED"]), Shared));
    }

    [Fact]
    public void The_runtime_s_switches_keep_the_two_GC_ones_and_its_processor_count_is_read()
    {
        static ZabbixDotNetEvent? Runtime(int id, params object?[] payload) => ZabbixDotNetMeterEvents.Read(new ZabbixDotNetRawEvent("System.Runtime", "LogAppContextSwitch", id, 0, payload), Shared);

        Assert.Equal(new ZabbixDotNetAppContextSwitch("System.GC.Server", true), Runtime(1, "System.GC.Server", 1));
        Assert.Equal(new ZabbixDotNetAppContextSwitch("System.GC.Concurrent", false), Runtime(1, "System.GC.Concurrent", 0));
        Assert.Null(Runtime(1, "System.Globalization.Invariant", 1));
        Assert.Equal(new ZabbixDotNetProcessorCount(4), Runtime(2, 4));
    }

    [Fact]
    public void An_event_counter_is_read_as_its_polled_mean_or_its_increment()
    {
        static ZabbixDotNetEvent? Counter(Dictionary<string, object?> fields) => ZabbixDotNetMeterEvents.Read(new ZabbixDotNetRawEvent("System.Runtime", "EventCounters", 0, 0, [fields]), Shared);

        Assert.Equal(new ZabbixDotNetCounterSample("working-set", false, 85.1968, "MB"),
            Counter(new() { ["Name"] = "working-set", ["CounterType"] = "Mean", ["Mean"] = 85.1968, ["DisplayUnits"] = "MB", ["Series"] = "Interval=10000" }));
        Assert.Equal(new ZabbixDotNetCounterSample("gen-0-gc-count", true, 2, string.Empty),
            Counter(new() { ["Name"] = "gen-0-gc-count", ["CounterType"] = "Sum", ["Increment"] = 2.0, ["DisplayUnits"] = "", ["Series"] = "Interval=1000" }));
        Assert.Null(Counter(new() { ["CounterType"] = "Mean", ["Mean"] = 1.0 }));
    }

    [Fact]
    public void Before_NET_8_a_counter_is_the_running_total_of_its_rates_and_from_NET_8_the_runtime_s_value()
    {
        ZabbixDotNetMeasures before = Measures(7, Meter);
        ZabbixDotNetMeasures from8 = Measures(8, Meter);

        foreach (string rate in new[] { "", "3", "4" }) before.Apply(new ZabbixDotNetCounterValue(Meter, "orders.placed", "", "", ZabbixDotNetMeterEvents.Number(rate), null));
        from8.Apply(new ZabbixDotNetCounterValue(Meter, "orders.placed", "", "", 3, 41));
        from8.Apply(new ZabbixDotNetCounterValue(Meter, "orders.placed", "", "", 4, 45));
        Closed(before, from8);

        Assert.Equal(7, Value(before, "orders.placed"));
        Assert.Equal(45, Value(from8, "orders.placed"));
    }

    [Fact]
    public void An_up_down_counter_and_a_gauge_keep_their_last_value_and_an_empty_gauge_has_none()
    {
        ZabbixDotNetMeasures measures = Measures(9, Meter);

        measures.Apply(new ZabbixDotNetUpDownValue(Meter, "orders.open", "", "", 6));
        measures.Apply(new ZabbixDotNetGaugeValue(Meter, "orders.depth", "", "", 2.5));
        measures.Apply(new ZabbixDotNetGaugeValue(Meter, "orders.depth", "", "", null));
        Closed(measures);

        ZabbixDotNetSnapshot snapshot = measures.Snapshot();
        Assert.Equal(ZabbixInstrumentKind.UpDownCounter, snapshot.Find("orders.open")!.Kind);
        Assert.Equal(6, snapshot.Find("orders.open")!.Series[0].Value);
        Assert.Null(snapshot.Find("orders.depth")!.Series[0].Value);
    }

    [Fact]
    public void A_histogram_keeps_the_interval_s_quantiles_and_running_totals_of_its_counts_and_sums()
    {
        ZabbixDotNetMeasures measures = Measures(8, Meter);

        measures.Apply(new ZabbixDotNetHistogramValue(Meter, "orders.latency", "s", "", 0.1, 0.4, 0.9, 10, 2.5));
        measures.Apply(new ZabbixDotNetHistogramValue(Meter, "orders.latency", "s", "", null, null, null, 0, 0));
        measures.Apply(new ZabbixDotNetHistogramValue(Meter, "orders.latency", "s", "", 0.2, 0.3, 0.5, 5, 1));
        Closed(measures);

        ZabbixDotNetMeasures before8 = Measures(7, Meter);
        before8.Apply(new ZabbixDotNetHistogramValue(Meter, "orders.latency", "s", "", 0.1, 0.4, 0.9, null, null));
        Closed(before8);

        ZabbixDotNetInstrumentSnapshot latency = measures.Snapshot().Find("orders.latency")!;
        Assert.Equal(new ZabbixDotNetStatistics(15, 3.5, null, null, 0.2, 0.3, 0.5, null), latency.Series[0].Statistics);
        Assert.Equal(ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Sum | ZabbixHistogramStatistics.Percentiles, latency.Possible);
        Assert.Equal(ZabbixHistogramStatistics.Percentiles, before8.Snapshot().Find("orders.latency")!.Possible);
    }

    [Fact]
    public void Tags_sorted_by_the_runtime_take_the_documented_order_and_an_absent_tag_is_an_empty_parameter()
    {
        ZabbixDotNetMeasures measures = Measures(8, "Microsoft.AspNetCore.Hosting");

        measures.Apply(new ZabbixDotNetHistogramValue("Microsoft.AspNetCore.Hosting", "http.server.request.duration", "s",
            "http.request.method=GET,http.response.status_code=200,http.route=orders/{id},network.protocol.version=1.1,url.scheme=https", 0.01, 0.08, 0.2, 3, 0.1));
        Closed(measures);

        ZabbixDotNetSeriesSnapshot series = Assert.Single(measures.Snapshot().Find("http.server.request.duration")!.Series);
        Assert.Equal(["http.route", "error.type", "http.request.method", "http.response.status_code", "network.protocol.version", "url.scheme", "aspnetcore.request.is_unhandled"], series.Names);
        Assert.Equal(["orders/{id}", "", "GET", "200", "1.1", "https", ""], series.Parameters);
    }

    [Theory]
    [InlineData("route=a,b,status=200", new[] { "route", "status" }, new[] { "a,b", "200" })]
    [InlineData("a=x=y,b=", new[] { "a", "b" }, new[] { "x=y", "" })]
    [InlineData("z=1,a=2", new[] { "z" }, new[] { "1,a=2" })]
    [InlineData("", new string[0], new string[0])]
    public void A_value_holding_a_comma_or_an_equals_sign_is_read_by_the_names_that_sort_after_it(string text, string[] names, string[] values)
    {
        KeyValuePair<string, string>[] tags = ZabbixDotNetTagText.Parse(text, known: null)!;

        Assert.Equal(names, tags.Select(tag => tag.Key));
        Assert.Equal(values, tags.Select(tag => tag.Value));
    }

    [Fact]
    public void A_known_name_splits_before_an_unknown_one_which_splits_only_when_no_known_name_follows()
    {
        HashSet<string> known = ["error.type", "http.request.method"];

        KeyValuePair<string, string>[] absorbed = ZabbixDotNetTagText.Parse("error.type=x,foo=bar,http.request.method=GET", known)!;
        KeyValuePair<string, string>[] split = ZabbixDotNetTagText.Parse("error.type=x,zz.custom=1", known)!;

        Assert.Equal([new("error.type", "x,foo=bar"), new("http.request.method", "GET")], absorbed);
        Assert.Equal([new("error.type", "x"), new("zz.custom", "1")], split);
        Assert.Null(ZabbixDotNetTagText.Parse("=x", null));
    }

    [Fact]
    public void A_series_beyond_the_instrument_s_limit_is_dropped_with_one_warning()
    {
        ZabbixDotNetMeasures measures = Measures(8, Meter, options => options.Meters.Instruments["orders.placed"] = new ZabbixInstrumentOptions { MaxSeries = 2 });

        ZabbixDotNetWarning[][] warnings = [.. new[] { "region=a", "region=b", "region=c", "region=d" }
            .Select(tags => measures.Apply(new ZabbixDotNetCounterValue(Meter, "orders.placed", "", tags, 1, 1)))];
        Closed(measures);

        Assert.Equal(2, measures.Snapshot().Find("orders.placed")!.Series.Count);
        ZabbixDotNetWarning limited = Assert.Single(warnings.SelectMany(warning => warning));
        Assert.Equal((ZabbixDotNetWarningKind.SeriesLimit, 2), (limited.Kind, limited.Limit));
    }

    [Fact]
    public void A_series_whose_tags_can_t_make_a_key_and_an_instrument_another_meter_holds_are_left_out_with_a_warning_each()
    {
        ZabbixDotNetMeasures measures = Measures(8, "*");

        ZabbixDotNetWarning[] invalid = measures.Apply(new ZabbixDotNetCounterValue(Meter, "orders.placed", "", "path=a,b\\", 1, 1));
        ZabbixDotNetWarning[] valid = measures.Apply(new ZabbixDotNetCounterValue(Meter, "orders.placed", "", "path=ok", 1, 1));
        ZabbixDotNetWarning[] taken = measures.Apply(new ZabbixDotNetCounterValue("Other", "orders.placed", "", "path=ok", 1, 1));
        ZabbixDotNetWarning[] again = measures.Apply(new ZabbixDotNetCounterValue("Other", "orders.placed", "", "path=ok", 1, 1));
        Closed(measures);

        Assert.Equal(ZabbixDotNetWarningKind.KeyInvalid, Assert.Single(invalid).Kind);
        Assert.Empty(valid);
        Assert.Equal((ZabbixDotNetWarningKind.KeyTaken, "Other", "Orders"), (Assert.Single(taken).Kind, taken[0].Meter, taken[0].OtherMeter));
        Assert.Empty(again);
        Assert.Equal(["ok"], Assert.Single(measures.Snapshot().Find("orders.placed")!.Series).Parameters);
    }

    [Fact]
    public void Instruments_series_and_event_counters_with_ever_new_names_stop_at_the_session_s_limits_with_one_warning_each()
    {
        ZabbixDotNetMeasures named = Measures(9, Meter, options => (options.MaxTimeSeries, options.MaxHistograms) = (3, 1));
        ZabbixDotNetMeasures tagged = Measures(9, Meter, options => (options.MaxTimeSeries, options.MaxHistograms) = (3, 1));
        ZabbixDotNetMeasures counted = Measures(8, Meter);
        List<ZabbixDotNetWarning> warnings = [];

        for (int i = 0; i < 100; i++)
        {
            warnings.AddRange(named.Apply(new ZabbixDotNetInstrumentBegun(Meter, $"orders.kind{i}", "Counter`1", "")));
            warnings.AddRange(named.Apply(new ZabbixDotNetCounterValue(Meter, $"orders.kind{i}", "", "", 1, 1)));
            warnings.AddRange(tagged.Apply(new ZabbixDotNetCounterValue(Meter, "orders.placed", "", $"region=r{i}", 1, 1)));
            warnings.AddRange(counted.Apply(new ZabbixDotNetCounterSample($"planted-{i}", false, i, "")));
        }
        Closed(named, tagged, counted);

        Assert.Equal(3, named.Snapshot().Instruments.Count(instrument => instrument.Meter == Meter));
        Assert.Equal(3, tagged.Snapshot().Find("orders.placed")!.Series.Count);
        Assert.Equal(ZabbixDotNetMeasures.MaxCounters, counted.Snapshot().Instruments.Count(instrument => instrument.Name.StartsWith("planted-", StringComparison.Ordinal)));
        Assert.Equal([(ZabbixDotNetWarningKind.InstrumentLimit, 3), (ZabbixDotNetWarningKind.SessionSeriesLimit, 3), (ZabbixDotNetWarningKind.CounterLimit, ZabbixDotNetMeasures.MaxCounters)],
            warnings.Select(warning => (warning.Kind, warning.Limit)));
    }

    [Fact]
    public void Nothing_is_answered_before_the_first_interval_closes_and_the_first_counters_arrive()
    {
        var time = new FakeTimeProvider();
        ZabbixDotNetSessionPlan plan = ZabbixDotNetSessionPlan.For(8, DotNetTesting.Settings(), countersForced: false);
        var measures = new ZabbixDotNetMeasures("orders-api", DotNetTesting.Settings(), time, plan);

        measures.Apply(new ZabbixDotNetCounterValue("System.Net.Http", "http.client.requests", "", "", 1, 1));
        ZabbixDotNetSnapshot early = measures.Snapshot();
        measures.Apply(new ZabbixDotNetIntervalClosed());
        ZabbixDotNetSnapshot metersOnly = measures.Snapshot();
        measures.Apply(new ZabbixDotNetCounterSample("working-set", false, 10, "MB"));

        Assert.Null(early.Collected);
        Assert.Null(metersOnly.Collected);
        Assert.Equal(time.GetUtcNow(), measures.Snapshot().Collected);
    }

    [Fact]
    public void A_refused_metrics_session_leaves_the_counters_to_answer_alone()
    {
        ZabbixDotNetSessionPlan plan = ZabbixDotNetSessionPlan.For(7, DotNetTesting.Settings(options => options.MeterNames.Add(Meter)), countersForced: false);
        var measures = new ZabbixDotNetMeasures("legacy", DotNetTesting.Settings(), new FakeTimeProvider(), plan);

        measures.Apply(new ZabbixDotNetCounterSample("working-set", false, 10, "MB"));
        ZabbixDotNetSnapshot waiting = measures.Snapshot();
        measures.MetricsRefused();

        Assert.Null(waiting.Collected);
        Assert.NotNull(measures.Snapshot().Find("dotnet.process.memory.working_set"));
    }

    internal static ZabbixDotNetMeasures Measures(int major, string meter, Action<ZabbixDotNetApplicationOptions>? configure = null)
    {
        ZabbixDotNetSettings settings = DotNetTesting.Settings(options =>
        {
            options.MeterNames.Add(meter);
            configure?.Invoke(options);
        });
        return new ZabbixDotNetMeasures("orders-api", settings, new FakeTimeProvider(), ZabbixDotNetSessionPlan.For(major, settings, countersForced: false));
    }

    // The first values a snapshot waits for: the interval's close, and before .NET 9 the first counters.
    internal static void Closed(params ZabbixDotNetMeasures[] all)
    {
        foreach (ZabbixDotNetMeasures measures in all)
        {
            measures.Apply(new ZabbixDotNetIntervalClosed());
            measures.Apply(new ZabbixDotNetCounterSample("cpu-usage", false, 0, "%"));
        }
    }

    private static double? Value(ZabbixDotNetMeasures measures, string instrument) => measures.Snapshot().Find(instrument)!.Series[0].Value;
}
