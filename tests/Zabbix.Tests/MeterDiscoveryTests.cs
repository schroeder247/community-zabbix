// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// <c>dotnet.meter.discovery[&lt;meter&gt;,&lt;instrument&gt;,&lt;rows&gt;]</c> answers a row per series of the instruments its
/// parameters name, or per series and bucket: the row's own macros (<c>{#METER}</c>, <c>{#INSTRUMENT}</c>, <c>{#KIND}</c>,
/// <c>{#UNIT}</c>, and <c>{#LE}</c> for a bucket), then a macro per tag, so a prototype's key takes the tags as its parameters.
/// </summary>
public sealed class MeterDiscoveryTests
{
    private static KeyValuePair<string, object?> Tag(string name, object? value) => new(name, value);

    private static ZabbixAgentAnswer Discover(ServiceProvider provider, string key) => provider.ActiveListener().Discover(ZabbixItemKey.Parse(key));

    private static ZabbixDiscovery Rows(ZabbixAgentAnswer answer)
    {
        Assert.True(answer.IsSupported, answer.Error);
        return ZabbixDiscovery.Parse(answer.Value ?? "[]");
    }

    [Fact]
    public void An_instrument_s_rows_carry_its_own_macros_then_a_macro_per_tag_ordered_by_its_parameters()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Active(name, time, meters => meters.Instruments["orders.placed"] = new ZabbixInstrumentOptions { Tags = { "region", "http.status_code" } });
        using Meter meter = new(name);
        Counter<long> placed = meter.CreateCounter<long>("orders.placed", "{order}");

        placed.Add(1, Tag("region", "us"), Tag("http.status_code", 200));
        placed.Add(1, Tag("region", "eu"));

        Assert.Equal(
            $$"""[{"{#METER}":"{{name}}","{#INSTRUMENT}":"orders.placed","{#KIND}":"counter","{#UNIT}":"{order}","{#REGION}":"eu","{#HTTP.STATUS_CODE}":""},{"{#METER}":"{{name}}","{#INSTRUMENT}":"orders.placed","{#KIND}":"counter","{#UNIT}":"{order}","{#REGION}":"us","{#HTTP.STATUS_CODE}":"200"}]""",
            Discover(provider, $"dotnet.meter.discovery[{name},orders.placed]").Value);
    }

    [Fact]
    public void Every_parameter_is_optional_and_a_meter_lists_its_instruments_by_name()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Active(name, time);
        using Meter meter = new(name);

        meter.CreateUpDownCounter<int>("app.b").Add(1);
        meter.CreateObservableGauge("app.a", () => 1.5);
        meter.CreateHistogram<double>("app.c", "ms").Record(1);
        meter.CreateCounter<long>("app.quiet");                                        // no series: no row

        ZabbixDiscovery all = Rows(Discover(provider, "dotnet.meter.discovery"));
        ZabbixDiscovery mine = Rows(Discover(provider, $"dotnet.meter.discovery[{name}]"));
        ZabbixDiscovery named = Rows(Discover(provider, $"dotnet.meter.discovery[,app.b]"));

        // The observable gauge has a series once a close observed it.
        Assert.Equal([("app.b", "updowncounter", ""), ("app.c", "histogram", "ms")], mine.Select(row => (row["{#INSTRUMENT}"], row["{#KIND}"], row["{#UNIT}"])));
        Assert.Equal(mine, all);
        Assert.Equal("app.b", Assert.Single(named)["{#INSTRUMENT}"]);
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(["app.a", "app.b", "app.c"], Rows(Discover(provider, $"dotnet.meter.discovery[{name},,series]")).Select(row => row["{#INSTRUMENT}"]));
    }

    [Fact]
    public void Bucket_rows_add_each_bound_as_le_ending_with_plus_inf()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Active(name, time, meters => meters.HistogramStatistics = ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Buckets);
        using Meter meter = new(name);

        meter.CreateHistogram("app.size", null, null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.5, 1] }).Record(1, Tag("shape", "a"));
        meter.CreateCounter<long>("app.sold").Add(1);

        ZabbixDiscovery rows = Rows(Discover(provider, $"dotnet.meter.discovery[{name},,buckets]"));

        Assert.Equal([("0.5", "a"), ("1", "a"), ("+Inf", "a")], rows.Select(row => (row["{#LE}"], row["{#SHAPE}"])));
        Assert.All(rows, row => Assert.Equal(["{#METER}", "{#INSTRUMENT}", "{#KIND}", "{#UNIT}", "{#SHAPE}", "{#LE}"], row.Keys));
    }

    [Fact]
    public void Bucket_rows_of_instruments_that_give_no_buckets_are_not_supported()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Active(name, time);
        using Meter meter = new(name);

        meter.CreateHistogram<double>("app.size").Record(1);

        ZabbixAgentAnswer answer = Discover(provider, $"dotnet.meter.discovery[{name},app.size,buckets]");

        Assert.Contains("gives bucket keys", answer.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void An_instrument_whose_tags_make_one_macro_twice_or_a_row_s_own_is_left_out_with_a_warning()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Active(name, time);
        using Meter meter = new(name);

        meter.CreateCounter<long>("app.twice").Add(1, Tag("content-type", "a"), Tag("content_type", "b"));
        meter.CreateCounter<long>("app.reserved").Add(1, Tag("unit", "kg"));
        meter.CreateCounter<long>("app.fine").Add(1, Tag("colour", "red"));

        ZabbixDiscovery rows = Rows(Discover(provider, $"dotnet.meter.discovery[{name}]"));
        Rows(Discover(provider, $"dotnet.meter.discovery[{name}]"));

        Assert.Equal("app.fine", Assert.Single(rows)["{#INSTRUMENT}"]);
        Assert.Equal(["app.reserved", "app.twice"], provider.Events(record => record.Id.Id == 3015).Select(record => record.GetStructuredStateValue("Instrument")).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_meter_or_instrument_the_agent_doesn_t_listen_to_is_not_supported_and_one_without_series_has_no_value()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Active(name, time);
        using Meter meter = new(name);
        meter.CreateCounter<long>("app.quiet");

        ZabbixAgentAnswer quiet = Discover(provider, $"dotnet.meter.discovery[{name},app.quiet]");

        Assert.Equal((true, null), (quiet.IsSupported, quiet.Value));
        Assert.Equal("The agent listens to no meter Not.Listened.", Discover(provider, "dotnet.meter.discovery[Not.Listened]").Error);
        Assert.Equal($"The agent listens to no instrument app.none of meter {name}.", Discover(provider, $"dotnet.meter.discovery[{name},app.none]").Error);
        Assert.Equal("The third parameter is series or buckets.", Discover(provider, $"dotnet.meter.discovery[{name},app.quiet,rows]").Error);
        Assert.StartsWith("The key takes at most three parameters", Discover(provider, $"dotnet.meter.discovery[{name},app.quiet,series,x]").Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_meter_s_and_an_instrument_s_names_match_ignoring_case_as_the_rules_do()
    {
        string name = MeterTesting.UniqueMeter();
        FakeTimeProvider time = MeterTesting.Clock();
        using ServiceProvider provider = MeterTesting.Active(name, time);
        using Meter meter = new(name);

        meter.CreateCounter<long>("app.sold").Add(1);

        Assert.Single(Rows(Discover(provider, $"dotnet.meter.discovery[{name.ToUpperInvariant()},APP.SOLD]")));
    }
}
