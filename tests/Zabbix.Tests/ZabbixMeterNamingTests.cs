// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Community.Zabbix.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// The rules that make an instrument's measurements item keys, which templates depend on: the order of a key's parameters
/// (declared, else Microsoft's documented order, else the tags sorted by name), a tag value's text, a bucket bound's text, and
/// a tag name as a discovery macro. The documented orders are a snapshot of Microsoft's pages, changed only in a reviewed edit.
/// </summary>
public sealed class ZabbixMeterNamingTests
{
    private static KeyValuePair<string, object?> Tag(string name, object? value) => new(name, value);

    private static (string Name, string Value, bool Outside)[] Parameters(KeyValuePair<string, object?>[] tags, string[]? order)
    {
        var read = new List<(string, string, bool)>();
        foreach (ZabbixTagParameters.Parameter parameter in new ZabbixTagParameters(tags, order)) read.Add((parameter.Name, ZabbixMeterNaming.Text(parameter.Value), parameter.Outside));
        return [.. read];
    }

    [Fact]
    public void The_documented_orders_are_the_snapshot_of_microsoft_s_pages()
    {
        Assert.Equal(46, ZabbixMeterNaming.DocumentedOrders.Count);
        Assert.Equal(["http.route", "error.type", "http.request.method", "http.response.status_code", "network.protocol.version", "url.scheme", "aspnetcore.request.is_unhandled"], ZabbixMeterNaming.DocumentedOrders["http.server.request.duration"]);
        Assert.Equal(["error.type", "http.request.method", "http.response.status_code", "network.protocol.version", "server.address", "server.port", "url.scheme"], ZabbixMeterNaming.DocumentedOrders["http.client.request.duration"]);
        Assert.Equal(["gc.heap.generation"], ZabbixMeterNaming.DocumentedOrders["dotnet.gc.collections"]);
        Assert.Equal(["dotnet.health_check.name", "dotnet.health_check.status"], ZabbixMeterNaming.DocumentedOrders["dotnet.health_check.unhealthy_checks"]);
        Assert.Equal(["error.type", "network.protocol.name", "network.protocol.version", "network.transport", "network.type", "server.address", "server.port", "tls.protocol.version"], ZabbixMeterNaming.DocumentedOrders["kestrel.connection.duration"]);
    }

    [Fact]
    public void Each_documented_order_names_a_tag_once_and_each_name_can_be_an_item_key()
    {
        Assert.All(ZabbixMeterNaming.DocumentedOrders, row =>
        {
            Assert.True(ZabbixItemKey.TryCreate(row.Key, [], out _), row.Key);
            Assert.NotEmpty(row.Value);
            Assert.Equal(row.Value.Length, row.Value.Distinct(StringComparer.Ordinal).Count());
            Assert.All(row.Value, tag => Assert.False(string.IsNullOrWhiteSpace(tag)));
        });
    }

    [Fact]
    public void A_declared_order_wins_over_the_documented_one_which_wins_over_sorting()
    {
        var declared = new ZabbixInstrumentOptions { Tags = { "url.scheme", "http.route" } };

        Assert.Equal(["url.scheme", "http.route"], ZabbixMeterNaming.OrderOf("http.server.request.duration", declared) ?? []);
        Assert.Equal(ZabbixMeterNaming.DocumentedOrders["http.server.request.duration"], ZabbixMeterNaming.OrderOf("http.server.request.duration", new ZabbixInstrumentOptions()) ?? []);
        Assert.Equal(ZabbixMeterNaming.DocumentedOrders["http.server.request.duration"], ZabbixMeterNaming.OrderOf("http.server.request.duration", null) ?? []);
        Assert.Null(ZabbixMeterNaming.OrderOf("orders.placed", null));
    }

    [Fact]
    public void An_order_takes_each_tag_it_names_missing_as_empty_then_the_others_sorted_by_name()
    {
        KeyValuePair<string, object?>[] tags = [Tag("zone", "b"), Tag("region", "eu"), Tag("app", "shop")];

        Assert.Equal([("status", "", false), ("region", "eu", false), ("app", "shop", true), ("zone", "b", true)], Parameters(tags, ["status", "region"]));
        Assert.Equal([("region", "eu", false), ("status", "", false)], Parameters([Tag("region", "eu")], ["region", "status"]));
    }

    [Fact]
    public void Without_an_order_every_tag_sorts_by_name_and_a_repeated_or_unnamed_tag_counts_once_or_not_at_all()
    {
        KeyValuePair<string, object?>[] tags = [Tag("b", 2), Tag("a", 1), Tag("b", 3), Tag(null!, "x"), Tag("B", 4)];

        Assert.Equal([("B", "4", false), ("a", "1", false), ("b", "2", false)], Parameters(tags, null));
    }

    [Fact]
    public void A_tag_s_text_is_dotnet_s_own_in_the_invariant_culture_and_both_forms_agree()
    {
        object?[] values = [null, "text", true, false, 42, -7L, 1.5, 1e21, 0.1f, 2.50m, (byte)7, 'c', DayOfWeek.Monday, new DateTime(2026, 11, 1, 13, 5, 0, DateTimeKind.Utc), Guid.Empty, new Uri("https://zabbix.example/")];
        string[] expected = ["", "text", "True", "False", "42", "-7", "1.5", "1E+21", "0.1", "2.50", "7", "c", "Monday", "11/01/2026 13:05:00", "00000000-0000-0000-0000-000000000000", "https://zabbix.example/"];
        CultureInfo culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal(expected, values.Select(ZabbixMeterNaming.Text));
            Assert.Equal(expected, values.Select(value => ZabbixMeterNaming.Text(value, new char[64], out string? allocated).ToString()));
            Assert.Equal("1.5", ZabbixMeterNaming.Text(1.5, new char[1], out string? fallback).ToString());   // too small to format into: allocated
            Assert.Equal("1.5", fallback);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void A_bound_is_its_shortest_invariant_text_and_reads_back_as_zabbix_reads_it()
    {
        Assert.Equal(["0", "0.005", "2.5", "10000", "1E-07", "+Inf"], new[] { 0, 0.005, 2.5, 10000, 1e-7, double.PositiveInfinity }.Select(ZabbixMeterNaming.Bound));
        foreach (string infinite in (string[])["+Inf", "+inf", "Inf", "INF"])
        {
            Assert.True(ZabbixMeterNaming.TryReadBound(infinite, out double bound), infinite);
            Assert.Equal(double.PositiveInfinity, bound);
        }
        Assert.True(ZabbixMeterNaming.TryReadBound("2.50", out double number));
        Assert.Equal(2.5, number);
        Assert.True(ZabbixMeterNaming.TryReadBound("1e-7", out double exponent));
        Assert.Equal(1e-7, exponent);
        Assert.All((string[])["", "x", "NaN", "-Inf", "Infinity", "1,5"], text => Assert.False(ZabbixMeterNaming.TryReadBound(text, out _), text));
    }

    [Theory]
    [InlineData("server.address", "{#SERVER.ADDRESS}")]
    [InlineData("http.response.status_code", "{#HTTP.RESPONSE.STATUS_CODE}")]
    [InlineData("content-type", "{#CONTENT_TYPE}")]
    [InlineData("Größe", "{#GR__E}")]
    [InlineData("a b", "{#A_B}")]
    [InlineData("le", "{#LE}")]
    public void A_tag_s_name_makes_a_macro_of_upper_case_letters_digits_dots_and_underscores(string tag, string macro)
    {
        Assert.Equal(macro, ZabbixMeterNaming.Macro(tag));
        Assert.Single(ZabbixDiscovery.Create([1], _ => [(macro, "x")]));
    }

    [Fact]
    public void An_empty_tag_name_makes_no_macro_and_the_row_s_own_macros_are_reserved()
    {
        Assert.Null(ZabbixMeterNaming.Macro(""));
        Assert.Equal(["{#INSTRUMENT}", "{#KIND}", "{#LE}", "{#METER}", "{#UNIT}"], ZabbixMeterNaming.RowMacros.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_key_quotes_a_parameter_that_needs_it_and_refuses_one_it_can_t_quote_or_too_long_a_key()
    {
        var instrument = new ZabbixMeterInstrument("Orders", "orders.placed", null, ZabbixInstrumentKind.Counter, observable: false, order: null, bounds: null, ZabbixHistogramStatistics.None, maxSeries: 10);

        Assert.Equal("orders.placed[\"a,b\",\"x]\",\" lead\",plain]", instrument.KeysFor(["a,b", "x]", " lead", "plain"])?.Value.ToString());
        Assert.Null(instrument.KeysFor(["a,b\\"]));
        Assert.Null(instrument.KeysFor([new string('x', ZabbixMeterNaming.MaxKeyLength)]));
        Assert.NotNull(instrument.KeysFor([new string('x', ZabbixMeterNaming.MaxKeyLength - "orders.placed[]".Length)]));
    }

    [Fact]
    public void A_histogram_s_keys_are_its_name_with_each_statistic_s_suffix_and_its_buckets_take_the_bound_first()
    {
        var histogram = new ZabbixMeterInstrument("Orders", "app.size", "By", ZabbixInstrumentKind.Histogram, observable: false, order: null, bounds: [1, 2.5], ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Percentile99 | ZabbixHistogramStatistics.Buckets, maxSeries: 10);
        var bare = new ZabbixMeterInstrument("Orders", "app.bare", null, ZabbixInstrumentKind.Histogram, observable: false, order: null, bounds: null, ZabbixHistogramStatistics.Summary | ZabbixHistogramStatistics.Percentiles | ZabbixHistogramStatistics.Buckets, maxSeries: 10);

        ZabbixMeterKeys? keys = histogram.KeysFor(["eu"]);

        Assert.Equal(["app.size.count", "app.size.sum", "app.size.min", "app.size.max", "app.size.p50", "app.size.p95", "app.size.p99", "app.size.bucket"], histogram.KeyNames.Select(name => name.KeyName));
        Assert.Equal(["app.size.count[eu]", null, null, null, null, null, "app.size.p99[eu]"], keys?.Statistics.Select(key => key?.ToString()));
        Assert.Equal(["app.size.bucket[1,eu]", "app.size.bucket[2.5,eu]", "app.size.bucket[+Inf,eu]"], keys?.Buckets.Select(key => key.ToString()));
        Assert.Equal(ZabbixHistogramStatistics.Summary, bare.Statistics);              // no buckets: no percentiles and no bucket keys
    }
}
