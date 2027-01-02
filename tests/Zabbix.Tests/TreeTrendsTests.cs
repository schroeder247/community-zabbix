// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary><c>EnumerateTrendsAsync</c>: numeric items only, in clock order, whatever the size of the answer.</summary>
public sealed class TreeTrendsTests
{
    private const long First = 1_800_000_000 / 3600 * 3600;

    private const string Items = """
        [{"itemid":"1","hostid":"10","key_":"cpu","value_type":"0","hosts":[{"hostid":"10","host":"web-01"}]},
         {"itemid":"2","hostid":"10","key_":"mem","value_type":"3","hosts":[{"hostid":"10","host":"web-01"}]},
         {"itemid":"3","hostid":"10","key_":"log","value_type":"2","hosts":[{"hostid":"10","host":"web-01"}]}]
        """;

    // As Zabbix answers: within the bounds and the limit, in no promised order (the newest first here).
    private static Func<JsonElement, string> Trends(int hours) => parameters =>
    {
        string[] items = [.. parameters.GetProperty("itemids").EnumerateArray().Select(id => id.GetString()!)];
        long from = parameters.GetProperty("time_from").GetInt64();
        long till = parameters.GetProperty("time_till").GetInt64();
        int limit = parameters.TryGetProperty("limit", out JsonElement l) ? l.GetInt32() : int.MaxValue;
        return "[" + string.Join(',', Enumerable.Range(0, hours).Reverse()
            .Select(hour => First + (hour * 3600L))
            .Where(clock => clock >= from && clock <= till)
            .SelectMany(clock => items.Select(id => string.Create(CultureInfo.InvariantCulture, $$"""{"itemid":"{{id}}","clock":"{{clock}}","num":"60","value_min":"1","value_avg":"2.5","value_max":"4"}""")))
            .Take(limit)) + "]";
    };

    [Fact]
    public async Task Trends_come_in_clock_order_with_their_host_and_key_for_the_numeric_items_only()
    {
        var api = new FakeZabbixApi().On("host.get", """[{"hostid":"10","host":"web-01"}]""").On("item.get", Items).On("trend.get", Trends(3));
        using ZabbixClient zabbix = Client(api);

        List<ZabbixTrend> read = await zabbix.Hosts.ByName("web-01").EnumerateTrendsAsync(DateTimeOffset.FromUnixTimeSeconds(First + 1), DateTimeOffset.FromUnixTimeSeconds(First + 7200), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
        [
            Trend("cpu", First + 3600),
            Trend("mem", First + 3600),
            Trend("cpu", First + 7200),
            Trend("mem", First + 7200),
        ], read);
        Assert.DoesNotContain("3", Assert.Single(api.ParamsOf("trend.get")).GetProperty("itemids").EnumerateArray().Select(id => id.GetString()));
    }

    [Fact]
    public async Task A_long_read_from_long_before_the_first_trend_gives_every_hour_once()
    {
        const int Hours = 12_000;
        var api = new FakeZabbixApi().On("host.get", """[{"hostid":"10","host":"web-01"}]""").On("item.get", Items).On("trend.get", Trends(Hours));
        using ZabbixClient zabbix = Client(api);

        List<ZabbixTrend> read = await zabbix.Hosts.ByName("web-01").EnumerateTrendsAsync(DateTimeOffset.MinValue, DateTimeOffset.FromUnixTimeSeconds(First + (Hours * 3600L)), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Hours * 2, read.Count);
        Assert.Equal(Hours, read.Select(trend => trend.Hour).Distinct().Count());
        Assert.True(read.Zip(read.Skip(1)).All(pair => pair.First.Hour <= pair.Second.Hour));
        Assert.InRange(api.ParamsOf("trend.get").Count(), 5, 60);
    }

    [Fact]
    public async Task A_row_nobody_asked_for_is_the_servers_fault()
    {
        var api = new FakeZabbixApi().On("host.get", """[{"hostid":"10","host":"web-01"}]""").On("item.get", Items)
            .On("trend.get", """[{"itemid":"9","clock":"1800000000","num":"1","value_min":"1","value_avg":"1","value_max":"1"}]""");
        using ZabbixClient zabbix = Client(api);

        await Assert.ThrowsAsync<InvalidDataException>(async () => await zabbix.Hosts.ByName("web-01").EnumerateTrendsAsync(DateTimeOffset.FromUnixTimeSeconds(First), DateTimeOffset.FromUnixTimeSeconds(First + 1), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken));
    }

    private static ZabbixTrend Trend(string key, long hour)
        => new() { HostName = "web-01", Key = ZabbixItemKey.Parse(key), Hour = DateTimeOffset.FromUnixTimeSeconds(hour), Count = 60, Minimum = 1, Average = 2.5, Maximum = 4 };

    private static ZabbixClient Client(FakeZabbixApi api)
    {
        var services = new ServiceCollection();
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(api);
        return services.BuildValidated().GetRequiredService<ZabbixClient>();
    }
}
