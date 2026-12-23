// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// A push agent's meters: every interval it closes, a counter sends its running total, a gauge what it last recorded, an
/// observable instrument what its callback says, and a histogram its count, sum, least, greatest and percentiles (and, when
/// asked, its cumulative buckets), each series a key whose parameters are the measurement's tags in the instrument's order.
/// The tests close intervals on the listener itself, on a fake clock; the source that sends them is tested on its own.
/// </summary>
public sealed class PushMeterTests
{
    private static readonly double[] RequestBounds = [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10];

    private static KeyValuePair<string, object?> Tag(string name, object? value) => new(name, value);

    [Fact]
    public void A_counter_sends_its_running_total_every_interval_with_its_tags_in_the_declared_order()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters => meters.Instruments["orders.placed"] = new ZabbixInstrumentOptions { Tags = { "region", "status" } });
        using Meter meter = new(name);
        Counter<long> placed = meter.CreateCounter<long>("orders.placed", "{order}");

        placed.Add(2, Tag("region", "eu"), Tag("status", "ok"));
        placed.Add(3, Tag("status", "ok"), Tag("region", "eu"));
        placed.Add(1, Tag("region", "us"));
        Dictionary<string, string> first = provider.PushListener().Close(time);
        Dictionary<string, string> second = provider.PushListener().Close(time);

        Assert.Equal(new Dictionary<string, string> { ["orders.placed[eu,ok]"] = "5", ["orders.placed[us,]"] = "1" }, first);
        Assert.Equal(first, second);                                                  // a total stands when nothing was added
        Assert.Empty(provider.Events(record => record.Id.Id == 3013));
    }

    [Fact]
    public void An_up_down_counter_s_total_falls_and_a_decimal_keeps_its_digits()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        UpDownCounter<int> active = meter.CreateUpDownCounter<int>("app.active");
        Counter<decimal> paid = meter.CreateCounter<decimal>("app.paid");

        active.Add(5);
        active.Add(-7);
        paid.Add(0.1m);
        paid.Add(0.2m);

        Assert.Equal(new Dictionary<string, string> { ["app.active"] = "-2", ["app.paid"] = "0.3" }, provider.PushListener().Close(time));
    }

    [Fact]
    public void A_total_past_what_a_decimal_holds_stays_at_its_greatest_or_least_and_never_throws_into_the_application()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        Counter<double> grown = meter.CreateCounter<double>("app.grown");
        UpDownCounter<double> fallen = meter.CreateUpDownCounter<double>("app.fallen");

        for (int i = 0; i < 3; i++)
        {
            grown.Add(1e300);                                                          // the handler runs inside Add: it must not throw
            fallen.Add(-1e300);
        }

        Assert.Equal(new Dictionary<string, string> { ["app.grown"] = "79228162514264337593543950335", ["app.fallen"] = "-79228162514264337593543950335" },
            provider.PushListener().Close(time));
    }

    [Fact]
    public void A_gauge_sends_in_the_intervals_it_was_recorded_in()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        Gauge<double> level = meter.CreateGauge<double>("app.level");

        level.Record(1.5);
        level.Record(2.5);
        Dictionary<string, string> recorded = provider.PushListener().Close(time);
        Dictionary<string, string> quiet = provider.PushListener().Close(time);

        Assert.Equal(new Dictionary<string, string> { ["app.level"] = "2.5" }, recorded);
        Assert.Empty(quiet);
    }

    [Fact]
    public void An_observable_instrument_is_read_at_each_close_and_sends_what_its_callback_said()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        int reads = 0;
        meter.CreateObservableGauge("app.queue", () => ++reads);
        meter.CreateObservableCounter("app.bytes", () => new Measurement<long>(10, Tag("direction", "in")));

        Dictionary<string, string> first = provider.PushListener().Close(time);
        Dictionary<string, string> second = provider.PushListener().Close(time);

        Assert.Equal(new Dictionary<string, string> { ["app.queue"] = "1", ["app.bytes[in]"] = "10" }, first);
        Assert.Equal("2", second["app.queue"]);
    }

    [Fact]
    public void A_histogram_gives_its_count_sum_least_greatest_and_percentiles_within_what_was_measured()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        Histogram<double> duration = meter.CreateHistogram("app.request.duration", "s", null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = RequestBounds });

        // The worked example of the design: ten requests, p95 and p99 in the bucket (1, 2.5], clamped to the slowest.
        foreach (double seconds in (double[])[0.004, 0.007, 0.02, 0.02, 0.03, 0.06, 0.08, 0.2, 0.3, 1.2]) duration.Record(seconds);
        Dictionary<string, string> busy = provider.PushListener().Close(time);
        Dictionary<string, string> quiet = provider.PushListener().Close(time);

        Assert.Equal(new Dictionary<string, string>
        {
            ["app.request.duration.count"] = "10",
            ["app.request.duration.sum"] = "1.921",
            ["app.request.duration.min"] = "0.004",
            ["app.request.duration.max"] = "1.2",
            ["app.request.duration.p50"] = "0.05",
            ["app.request.duration.p95"] = "1.2",
            ["app.request.duration.p99"] = "1.2",
        }, busy);
        // An interval without a measurement has no statistics of its own; the running totals stand.
        Assert.Equal(new Dictionary<string, string> { ["app.request.duration.count"] = "10", ["app.request.duration.sum"] = "1.921" }, quiet);
    }

    [Fact]
    public void Buckets_send_running_totals_with_the_bound_first_and_plus_inf_last()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters => meters.HistogramStatistics = ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Buckets);
        using Meter meter = new(name);
        Histogram<int> size = meter.CreateHistogram("app.size", null, null, null, new InstrumentAdvice<int> { HistogramBucketBoundaries = [1, 2] });

        size.Record(1, Tag("kind", "a"));                                              // a bound is the bucket's upper bound, inclusive
        size.Record(2, Tag("kind", "a"));
        size.Record(5, Tag("kind", "a"));
        Dictionary<string, string> first = provider.PushListener().Close(time);
        size.Record(0, Tag("kind", "a"));
        Dictionary<string, string> second = provider.PushListener().Close(time);

        Assert.Equal(new Dictionary<string, string>
        {
            ["app.size.count[a]"] = "3",
            ["app.size.bucket[1,a]"] = "1",
            ["app.size.bucket[2,a]"] = "2",
            ["app.size.bucket[+Inf,a]"] = "3",
        }, first);
        Assert.Equal(["2", "3", "4"], [second["app.size.bucket[1,a]"], second["app.size.bucket[2,a]"], second["app.size.bucket[+Inf,a]"]]);
    }

    [Fact]
    public void The_keys_a_histogram_gives_are_chosen_for_all_and_for_one_instrument()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters =>
        {
            meters.HistogramStatistics = ZabbixHistogramStatistics.Count;
            meters.Instruments["app.b"] = new ZabbixInstrumentOptions { HistogramStatistics = ZabbixHistogramStatistics.Maximum | ZabbixHistogramStatistics.Percentile50 };
        });
        using Meter meter = new(name);

        meter.CreateHistogram<double>("app.a").Record(3);
        meter.CreateHistogram<double>("app.b").Record(3);

        Assert.Equal(new Dictionary<string, string> { ["app.a.count"] = "1", ["app.b.max"] = "3", ["app.b.p50"] = "3" }, provider.PushListener().Close(time));
    }

    [Fact]
    public void Declared_boundaries_win_over_advice_no_advice_takes_the_defaults_and_empty_advice_leaves_no_buckets()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters =>
        {
            meters.HistogramStatistics = ZabbixHistogramStatistics.Summary | ZabbixHistogramStatistics.Percentile50 | ZabbixHistogramStatistics.Buckets;
            meters.Instruments["app.declared"] = new ZabbixInstrumentOptions { BucketBoundaries = { 10, 20 } };
        });
        using Meter meter = new(name);

        meter.CreateHistogram("app.declared", null, null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [1] }).Record(15);
        meter.CreateHistogram<double>("app.defaulted").Record(15);
        meter.CreateHistogram("app.unbucketed", null, null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [] }).Record(15);
        Dictionary<string, string> sent = provider.PushListener().Close(time);

        Assert.Equal(["app.declared.bucket[10]", "app.declared.bucket[20]", "app.declared.bucket[+Inf]"], sent.Keys.Where(key => key.StartsWith("app.declared.bucket", StringComparison.Ordinal)));
        Assert.Equal([.. ZabbixMeterListener.DefaultBounds.Select(ZabbixMeterNaming.Bound), "+Inf"],
            sent.Keys.Where(key => key.StartsWith("app.defaulted.bucket", StringComparison.Ordinal)).Select(key => ZabbixItemKey.Parse(key)[0]));
        Assert.Equal(["app.unbucketed.count", "app.unbucketed.max", "app.unbucketed.min", "app.unbucketed.sum"], sent.Keys.Where(key => key.StartsWith("app.unbucketed", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal("15", sent["app.declared.p50"]);
    }

    [Fact]
    public void An_instrument_s_limit_drops_new_series_warns_once_and_counts_each_drop()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters => meters.MaxSeriesPerInstrument = 2);
        using var dropped = new MetricCollector<long>(provider.GetRequiredService<IMeterFactory>(), ZabbixAgentTelemetry.MeterName, ZabbixAgentTelemetry.MeterDroppedInstrument);
        using Meter meter = new(name);
        Counter<long> sold = meter.CreateCounter<long>("app.sold");

        foreach (string colour in (string[])["red", "green", "blue", "grey", "red"]) sold.Add(1, Tag("colour", colour));

        Assert.Equal(new Dictionary<string, string> { ["app.sold[red]"] = "2", ["app.sold[green]"] = "1" }, provider.PushListener().Close(time));
        FakeLogRecord warning = Assert.Single(provider.Events(record => record.Id.Id == 3012));
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("app.sold", warning.Message, StringComparison.Ordinal);
        Assert.Equal(2, dropped.GetMeasurementSnapshot().Count);
        Assert.All(dropped.GetMeasurementSnapshot(), measured => Assert.Equal(ZabbixAgentTelemetry.MeterSeriesLimit, measured.Tags[ZabbixAgentTelemetry.MeterReasonTag]));
    }

    [Fact]
    public void A_series_whose_key_can_t_be_an_item_key_counts_against_the_limit()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters => meters.MaxSeriesPerInstrument = 2);
        using Meter meter = new(name);
        Counter<long> sold = meter.CreateCounter<long>("app.sold");

        foreach (string path in (string[])["a,b\\", "c,d\\", "ok"]) sold.Add(1, Tag("path", path));

        Assert.Empty(provider.PushListener().Close(time));
        Assert.Equal(2, Assert.Single(provider.PushListener().Instruments).Series.Count);
        Assert.Single(provider.Events(record => record.Id.Id == 3012));
    }

    [Fact]
    public void An_instrument_s_own_limit_wins_over_the_agent_s()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters =>
        {
            meters.MaxSeriesPerInstrument = 1;
            meters.Instruments["app.wide"] = new ZabbixInstrumentOptions { MaxSeries = 3 };
        });
        using Meter meter = new(name);

        foreach (string colour in (string[])["red", "green", "blue"]) meter.CreateCounter<long>("app.wide").Add(1, Tag("colour", colour));

        Assert.Equal(3, provider.PushListener().Close(time).Count);
    }

    [Fact]
    public void Tags_the_order_doesn_t_name_come_after_it_sorted_by_name_and_warn_once()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters => meters.Instruments["orders.placed"] = new ZabbixInstrumentOptions { Tags = { "region" } });
        using Meter meter = new(name);
        Counter<long> placed = meter.CreateCounter<long>("orders.placed");

        placed.Add(1, Tag("zone", "b"), Tag("region", "eu"), Tag("app", "shop"));
        placed.Add(1, Tag("zone", "c"), Tag("region", "eu"), Tag("app", "shop"));

        Assert.Equal(["orders.placed[eu,shop,b]", "orders.placed[eu,shop,c]"], provider.PushListener().Close(time).Keys.Order(StringComparer.Ordinal));
        Assert.Single(provider.Events(record => record.Id.Id == 3013));
    }

    [Fact]
    public void Without_an_order_a_measurement_s_tags_sort_by_name_and_differing_sets_warn_once()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        Counter<long> sold = meter.CreateCounter<long>("app.sold");

        sold.Add(1, Tag("size", "L"), Tag("colour", "red"));
        sold.Add(1, Tag("colour", "red"), Tag("size", "L"));
        sold.Add(1, Tag("shop", "a"));
        sold.Add(1, Tag("shop", "b"));

        Assert.Equal(new Dictionary<string, string> { ["app.sold[red,L]"] = "2", ["app.sold[a]"] = "1", ["app.sold[b]"] = "1" }, provider.PushListener().Close(time));
        Assert.Single(provider.Events(record => record.Id.Id == 3013));
    }

    [Fact]
    public void A_documented_instrument_takes_microsoft_s_order_and_its_missing_tags_as_empty_parameters()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters => meters.HistogramStatistics = ZabbixHistogramStatistics.Count);
        using Meter meter = new(name);
        Histogram<double> duration = meter.CreateHistogram<double>("http.server.request.duration", "s");

        duration.Record(0.1, Tag("url.scheme", "https"), Tag("http.request.method", "GET"), Tag("http.response.status_code", 200), Tag("http.route", "/orders/{id}"));

        Assert.Equal(["http.server.request.duration.count[/orders/{id},,GET,200,,https,]"], provider.PushListener().Close(time).Keys);
        Assert.Empty(provider.Events(record => record.Id.Id == 3013));
    }

    [Fact]
    public void A_tag_s_value_is_its_dotnet_text_in_the_invariant_culture_and_a_key_quotes_what_it_must()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time, meters => meters.Instruments["app.sold"] = new ZabbixInstrumentOptions { Tags = { "flag", "ratio", "note", "none" } });
        using Meter meter = new(name);
        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            meter.CreateCounter<long>("app.sold").Add(1, Tag("flag", true), Tag("ratio", 1.5), Tag("note", "a,b]"), Tag("none", null));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }

        Assert.Equal(["app.sold[True,1.5,\"a,b]\",]"], provider.PushListener().Close(time).Keys);
    }

    [Fact]
    public void A_name_or_a_value_a_key_can_t_hold_is_left_out_with_a_warning_and_counted()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using var dropped = new MetricCollector<long>(provider.GetRequiredService<IMeterFactory>(), ZabbixAgentTelemetry.MeterName, ZabbixAgentTelemetry.MeterDroppedInstrument);
        using Meter meter = new(name);
        Counter<long> sold = meter.CreateCounter<long>("app.sold");

        meter.CreateCounter<long>("not a key").Add(1);
        sold.Add(1, Tag("path", "a,b\\"));                                            // needs quotes and ends with a backslash
        sold.Add(1, Tag("path", new string('x', 2100)));                              // longer than Zabbix stores a key
        sold.Add(1, Tag("path", "ok"));

        Assert.Equal(new Dictionary<string, string> { ["app.sold[ok]"] = "1" }, provider.PushListener().Close(time));
        Assert.Equal(["not a key", "app.sold"], provider.Events(record => record.Id.Id == 3011).Select(record => record.GetStructuredStateValue("Instrument")));
        Assert.Equal(2, dropped.GetMeasurementSnapshot().Count);
        Assert.All(dropped.GetMeasurementSnapshot(), measured => Assert.Equal(ZabbixAgentTelemetry.MeterInvalidKey, measured.Tags[ZabbixAgentTelemetry.MeterReasonTag]));
    }

    [Fact]
    public void An_instrument_whose_keys_another_meter_s_instrument_makes_is_left_out_with_a_warning()
    {
        string first = MeterTesting.UniqueMeter();
        string second = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(first, time, services: services => services.AddMetrics(metrics => metrics.EnableMetrics(second, instrumentName: null, listenerName: "web-01")));
        using Meter one = new(first);
        using Meter other = new(second);

        one.CreateCounter<long>("app.sold").Add(1);
        other.CreateCounter<long>("app.sold").Add(5);

        Assert.Equal(new Dictionary<string, string> { ["app.sold"] = "1" }, provider.PushListener().Close(time));
        FakeLogRecord taken = Assert.Single(provider.Events(record => record.Id.Id == 3014));
        Assert.Equal(second, taken.GetStructuredStateValue("Meter"));
    }

    [Fact]
    public void A_histogram_whose_statistic_key_a_counter_makes_is_left_out()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);

        meter.CreateCounter<long>("app.latency.count").Add(1);
        meter.CreateHistogram<double>("app.latency").Record(1);

        Assert.Equal(new Dictionary<string, string> { ["app.latency.count"] = "1" }, provider.PushListener().Close(time));
        Assert.Single(provider.Events(record => record.Id.Id == 3014));
    }

    [Fact]
    public void A_callback_that_throws_leaves_the_others_read_and_warns_once_not_every_interval()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        Func<long> broken = () => throw new InvalidOperationException("The queue is gone.");
        meter.CreateObservableGauge("app.broken", broken);
        meter.CreateObservableGauge("app.queue", () => 7L);

        Dictionary<string, string> first = provider.PushListener().Close(time);
        provider.PushListener().Close(time);

        Assert.Equal(new Dictionary<string, string> { ["app.queue"] = "7" }, first);
        FakeLogRecord faulted = Assert.Single(provider.Events(record => record.Id.Id == 3019));
        Assert.IsType<AggregateException>(faulted.Exception);
    }

    [Fact]
    public void A_disposed_meter_s_instruments_stop_sending()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        var meter = new Meter(name);
        meter.CreateCounter<long>("app.sold").Add(1);
        Assert.Single(provider.PushListener().Close(time));

        meter.Dispose();

        Assert.Empty(provider.PushListener().Close(time));
        Assert.Empty(provider.PushListener().Instruments);
        Assert.Single(provider.Events(record => record.Id.Id == 3018));
    }

    [Fact]
    public void A_measurement_that_isn_t_finite_is_left_out()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        Gauge<double> level = meter.CreateGauge<double>("app.level");

        level.Record(double.NaN);
        level.Record(double.PositiveInfinity);

        Assert.Empty(provider.PushListener().Close(time));
    }

    [Fact]
    public void The_meters_options_bind_from_the_agent_s_section()
    {
        string name = MeterTesting.UniqueMeter();
        IConfiguration section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["HostName"] = "web-01",
            ["Meters:Interval"] = "00:00:05",
            ["Meters:MaxSeriesPerInstrument"] = "7",
            ["Meters:HistogramStatistics"] = "Count, Buckets",
            ["Meters:Instruments:orders.placed:Tags:0"] = "region",
            ["Meters:Instruments:orders.placed:Tags:1"] = "status",
            ["Meters:Instruments:app.size:BucketBoundaries:0"] = "1",
            ["Meters:Instruments:app.size:BucketBoundaries:1"] = "2.5",
            ["Meters:Instruments:app.size:MaxSeries"] = "3",
        }).Build();
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("web-01").AddServerActive("zbx-1").Bind(section).AddMeter(name);
        using ServiceProvider provider = MeterTesting.Started(services);

        ZabbixMeterOptions meters = provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<ZabbixPushAgentOptions>>().Get("web-01").Meters;

        Assert.Equal((TimeSpan.FromSeconds(5), 7, ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Buckets), (meters.Interval, meters.MaxSeriesPerInstrument, meters.HistogramStatistics));
        Assert.Equal(["region", "status"], meters.Instruments["ORDERS.PLACED"].Tags);
        Assert.Equal([1, 2.5], meters.Instruments["app.size"].BucketBoundaries);
        Assert.Equal(3, meters.Instruments["app.size"].MaxSeries);
    }

    [Theory]
    [InlineData("Interval")]
    [InlineData("MaxSeriesPerInstrument")]
    [InlineData("BucketBoundaries")]
    [InlineData("Tags")]
    [InlineData("MaxSeries")]
    public void Meters_options_that_can_t_work_fail_the_build_and_name_what_s_wrong(string wrong)
    {
        ZabbixPushAgentBuilder builder = ZabbixPushAgent.CreateBuilder("web-01").AddServerActive("127.0.0.1").Configure(o => o.HostName = "web-01").AddMeter(MeterTesting.UniqueMeter())
            .ConfigureMeters(meters =>
            {
                switch (wrong)
                {
                    case "Interval": meters.Interval = TimeSpan.Zero; break;
                    case "MaxSeriesPerInstrument": meters.MaxSeriesPerInstrument = 0; break;
                    case "BucketBoundaries": meters.Instruments["app.size"] = new ZabbixInstrumentOptions { BucketBoundaries = { 2, 1 } }; break;
                    case "Tags": meters.Instruments["app.size"] = new ZabbixInstrumentOptions { Tags = { "a", "a" } }; break;
                    default: meters.Instruments["app.size"] = new ZabbixInstrumentOptions { MaxSeries = 0 }; break;
                }
            });

        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => builder.Build().Dispose());

        Assert.Contains(wrong, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_source_sends_for_the_agent_s_host_and_discovery_when_it_changes_and_hourly()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        TimeSpan interval = TimeSpan.FromMinutes(20);
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        Counter<long> sold = meter.CreateCounter<long>("app.sold");
        await using var ticks = new SourceTicks(new ZabbixMeterSource(provider.PushListener(), "web-01", "web-01", interval, time, NullLogger.Instance), time, interval);

        sold.Add(1, Tag("colour", "red"));
        List<ZabbixValue> first = await ticks.NextAsync();                            // at 20 minutes
        List<ZabbixValue> unchanged = await ticks.NextAsync();
        sold.Add(1, Tag("colour", "blue"));
        List<ZabbixValue> grown = await ticks.NextAsync();                            // at an hour: a new series, new rows
        List<ZabbixValue>[] later = [await ticks.NextAsync(), await ticks.NextAsync(), await ticks.NextAsync()];

        Assert.All(first, value => Assert.Equal(("web-01", time.Start + interval), (value.HostName, value.Clock)));
        Assert.Equal(["app.sold[red]", $"dotnet.meter.discovery[{name}]", $"dotnet.meter.discovery[{name},app.sold]"], first.Select(value => value.Key.ToString()));
        Assert.Equal(["app.sold[red]"], unchanged.Select(value => value.Key.ToString()));
        Assert.Equal(4, grown.Count);
        Assert.Equal($$"""[{"{#METER}":"{{name}}","{#INSTRUMENT}":"app.sold","{#KIND}":"counter","{#UNIT}":"","{#COLOUR}":"blue"},{"{#METER}":"{{name}}","{#INSTRUMENT}":"app.sold","{#KIND}":"counter","{#UNIT}":"","{#COLOUR}":"red"}]""",
            grown.Single(value => value.Key.ToString() == $"dotnet.meter.discovery[{name},app.sold]").Value);
        Assert.Equal([2, 2, 4], later.Select(values => values.Count));                // an hour after the rows last went, they go again
    }

    [Fact]
    public async Task A_stop_closes_the_interval_it_cuts_short_so_what_was_recorded_since_the_last_close_is_sent()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        TimeSpan interval = TimeSpan.FromMinutes(1);
        using ServiceProvider provider = MeterTesting.Push(name, time);
        using Meter meter = new(name);
        Counter<long> sold = meter.CreateCounter<long>("app.sold");
        await using var ticks = new SourceTicks(new ZabbixMeterSource(provider.PushListener(), "web-01", "web-01", interval, time, NullLogger.Instance), time, interval);

        sold.Add(1);
        List<ZabbixValue> first = await ticks.NextAsync();
        sold.Add(2);
        time.Advance(TimeSpan.FromSeconds(10));                                       // a job that ends before the next close
        List<ZabbixValue> last = await ticks.StopAsync();

        Assert.Equal("1", first.Single(value => value.Key.ToString() == "app.sold").Value);
        Assert.Equal([("app.sold", "3", time.Start + interval + TimeSpan.FromSeconds(10))], last.Select(value => (value.Key.ToString(), value.Value, value.Clock)));
    }

    [Fact]
    public async Task A_rule_for_an_agent_without_a_host_sends_nothing_and_warns_once()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(time);
        services.AddLogging(logging => logging.AddFakeLogging());
        services.AddZabbixPushAgent("web-01").AddServerActive("zbx-1").Configure(o => o.HostName = null);
        services.AddMetrics(metrics => metrics.EnableMetrics(name, instrumentName: null, listenerName: "web-01"));
        using ServiceProvider provider = MeterTesting.Started(services);
        using Meter meter = new(name);
        meter.CreateCounter<long>("app.sold").Add(1);
        TimeSpan interval = TimeSpan.FromSeconds(1);
        await using var ticks = new SourceTicks(new ZabbixMeterSource(provider.PushListener(), "web-01", hostName: null, interval, time,
            provider.GetRequiredService<ILoggerFactory>().CreateLogger<ZabbixMeterSource>()), time, interval);

        bool sent = await ticks.AdvanceAsync(3);
        for (int attempt = 0; attempt < 500 && provider.Events(record => record.Id.Id == 3016).Length == 0; attempt++)
            await Task.Delay(TimeSpan.FromMilliseconds(10), TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.False(sent);
        Assert.Single(provider.Events(record => record.Id.Id == 3016));
    }

    /// <summary>
    /// A source read one interval at a time: the clock moves an interval, and the values the interval sends come at once,
    /// until the source waits on the clock again. The wait for the next interval carries over to the next call.
    /// </summary>
    private sealed class SourceTicks(IAsyncEnumerable<ZabbixValue> source, FakeTimeProvider time, TimeSpan interval) : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        private IAsyncEnumerator<ZabbixValue>? _values;
        private Task<bool>? _pending;

        public async Task<List<ZabbixValue>> NextAsync()
        {
            Task<bool> next = Pending();
            time.Advance(interval);
            List<ZabbixValue> sent = [];
            while (await next.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))
            {
                sent.Add(Values.Current);
                next = Values.MoveNextAsync().AsTask();
                if (!next.IsCompleted) break;
            }
            _pending = next;
            return sent;
        }

        // Moves the clock without expecting values; says whether the source yielded one.
        public async Task<bool> AdvanceAsync(int intervals)
        {
            Task<bool> next = Pending();
            for (int i = 0; i < intervals; i++)
            {
                time.Advance(interval);
                await Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, TestContext.Current.CancellationToken);
            }
            _pending = next;
            return next.IsCompleted;
        }

        // Stops the source as the pump's stop does, through its token, and returns what it sends before it ends.
        public async Task<List<ZabbixValue>> StopAsync()
        {
            Task<bool> next = Pending();
            await _stop.CancelAsync();
            List<ZabbixValue> sent = [];
            while (await next.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))
            {
                sent.Add(Values.Current);
                next = Values.MoveNextAsync().AsTask();
            }
            _pending = null;
            return sent;
        }

        private IAsyncEnumerator<ZabbixValue> Values => _values ??= source.GetAsyncEnumerator(_stop.Token);

        // The first read creates the source's timer, before the clock moves.
        private Task<bool> Pending() => _pending ?? Values.MoveNextAsync().AsTask();

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            if (_pending is { } pending)
            {
                try
                {
                    await pending;
                }
                catch (OperationCanceledException)
                {
                    // the source stops on its token
                }
            }
            if (_values is not null) await _values.DisposeAsync();
            _stop.Dispose();
        }
    }
}
