// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// ADR 0018, sections 4 and 7: <c>history.push</c> takes the SDK's own values, and the days and months a maintenance
/// period or a report runs on are flags enums.
/// </summary>
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed class HistoryPushAndFlagsTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static ZabbixClient Build(FakeZabbixApi api, TimeProvider? time = null)
    {
        var services = new ServiceCollection();
        if (time is not null) services.AddSingleton(time);
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(api);
        return services.BuildValidated().GetRequiredService<ZabbixClient>();
    }

    [Fact]
    public async Task A_value_is_pushed_as_its_host_key_text_clock_and_nanoseconds()
    {
        var api = new FakeZabbixApi().On("history.push", """{"response":"success","data":[{"itemid":7}]}""");
        ZabbixClient client = Build(api);
        DateTimeOffset time = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000).AddTicks(1_234_567);

        await client.History.PushAsync([new ZabbixValue("web-01", "orders.pending", 42.5, time)], Cancel);

        JsonElement sent = Assert.Single(api.ParamsOf("history.push"));
        Assert.Equal("""[{"host":"web-01","key":"orders.pending","value":"42.5","clock":1700000000,"ns":123456700}]""", sent.GetRawText());
    }

    [Fact]
    public async Task An_error_in_the_reply_belongs_to_the_value_at_its_index_and_does_not_throw()
    {
        var api = new FakeZabbixApi().On("history.push", """{"response":"success","data":[{"itemid":7},{"error":"No permissions to referred object or it does not exist."}]}""");
        ZabbixClient client = Build(api);
        ZabbixValue[] values = [new("web-01", "orders.pending", 1, DateTimeOffset.UnixEpoch), new("web-02", "orders.pending", 2, DateTimeOffset.UnixEpoch)];

        ZabbixHistoryPushResult result = await client.History.PushAsync(values, Cancel);

        Assert.Equal(2, result.Values!.Count);
        Assert.Null(result.Values[0].Error);
        Assert.Equal("No permissions to referred object or it does not exist.", result.Values[1].Error);
        Assert.Equal("web-02", Assert.Single(api.ParamsOf("history.push"))[1].GetProperty("host").GetString());
    }

    [Fact]
    public async Task A_typed_value_is_stamped_by_the_client_s_clock()
    {
        var time = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_700_000_123));
        var api = new FakeZabbixApi().On("history.push", """{"response":"success","data":[{"itemid":7}]}""");
        ZabbixClient client = Build(api, time);
        ZabbixItemKey<ulong> pending = new("orders.pending");

        await client.History.PushAsync("web-01", pending, 17UL, Cancel);

        Assert.Equal("""[{"host":"web-01","key":"orders.pending","value":"17","clock":1700000123,"ns":0}]""", Assert.Single(api.ParamsOf("history.push")).GetRawText());
    }

    [Fact]
    public async Task A_value_of_an_unsupported_item_is_refused_before_anything_is_sent()
    {
        FakeZabbixApi api = new();
        ZabbixClient client = Build(api);
        ZabbixValue failed = new("web-01", "orders.pending", "Cannot read the queue.", DateTimeOffset.UnixEpoch) { IsSupported = false };

        await Assert.ThrowsAsync<ArgumentException>(() => client.History.PushAsync([failed], Cancel));
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task A_collection_of_values_binds_the_values_overload_and_one_of_requests_the_generated_one()
    {
        var history = new RecordingHistory();

        await history.PushAsync([new ZabbixValue("web-01", "orders.pending", 1, DateTimeOffset.UnixEpoch)], Cancel);
        await history.PushAsync([new ZabbixHistoryPushRequest { ItemId = 7, Value = JsonSerializer.SerializeToElement(1, ZabbixJson.Options) }], Cancel);

        Assert.Equal(["values", "requests"], history.Calls);
    }

    [Fact]
    public void Monday_and_Wednesday_are_written_as_five_and_read_back()
    {
        var period = new ZabbixMaintenanceTimePeriodRequest { TimePeriodType = ZabbixTimePeriodType.Weekly, DayOfWeek = ZabbixWeekdays.Monday | ZabbixWeekdays.Wednesday };

        string written = JsonSerializer.Serialize(period, ZabbixApiJson.Default.ZabbixMaintenanceTimePeriodRequest);
        ZabbixMaintenanceTimePeriod read = JsonSerializer.Deserialize("""{"timeperiod_type":"3","dayofweek":"5","month":"4095"}""", ZabbixApiJson.Default.ZabbixMaintenanceTimePeriod)!;

        Assert.Contains("\"dayofweek\":5", written, StringComparison.Ordinal);
        Assert.Equal(ZabbixWeekdays.Monday | ZabbixWeekdays.Wednesday, read.DayOfWeek);
        Assert.Equal((ZabbixMonths)4095, read.Month);
        Assert.True(read.Month!.Value.HasFlag(ZabbixMonths.January | ZabbixMonths.December));
    }

    [Fact]
    public void The_weekday_and_month_sets_are_flags_with_one_bit_a_member_and_none_at_zero()
    {
        Assert.NotNull(typeof(ZabbixWeekdays).GetCustomAttribute<FlagsAttribute>());
        Assert.NotNull(typeof(ZabbixMonths).GetCustomAttribute<FlagsAttribute>());
        Assert.Equal(["None", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday", "All"], Enum.GetNames<ZabbixWeekdays>());
        Assert.Equal([0, 1, 2, 4, 8, 16, 32, 64, 127], Enum.GetValues<ZabbixWeekdays>().Select(day => (int)day));
        Assert.Equal(14, Enum.GetValues<ZabbixMonths>().Length);
        Assert.Equal(4095, (int)ZabbixMonths.All);
        Assert.Equal(1024, (int)ZabbixMonths.November);
        Assert.Equal(2048, (int)ZabbixMonths.December);
    }

    [Fact]
    public void The_generator_gives_the_sets_to_the_seven_members_and_no_other()
    {
        string[] members = [.. typeof(ZabbixHost).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(property => Nullable.GetUnderlyingType(property.PropertyType) is { } type ? type == typeof(ZabbixWeekdays) || type == typeof(ZabbixMonths) : property.PropertyType == typeof(ZabbixWeekdays) || property.PropertyType == typeof(ZabbixMonths))
            .Select(property => property.DeclaringType!.Name + "." + property.Name)
            .Order(StringComparer.Ordinal)];

        Assert.Equal(
        [
            "ZabbixMaintenanceTimePeriod.DayOfWeek", "ZabbixMaintenanceTimePeriod.Month",
            "ZabbixMaintenanceTimePeriodRequest.DayOfWeek", "ZabbixMaintenanceTimePeriodRequest.Month",
            "ZabbixReport.Weekdays", "ZabbixReportCreateRequest.Weekdays", "ZabbixReportUpdateRequest.Weekdays",
        ], members);
    }

    private sealed class RecordingHistory : ZabbixHistoryClient
    {
        public List<string> Calls { get; } = [];

        public override Task<ZabbixHistoryPushResult> PushAsync(IEnumerable<ZabbixValue> values, CancellationToken cancellationToken = default)
        {
            Calls.Add("values");
            return Task.FromResult(new ZabbixHistoryPushResult());
        }

        public override Task<ZabbixHistoryPushResult> PushAsync(IEnumerable<ZabbixHistoryPushRequest> requests, CancellationToken cancellationToken = default)
        {
            Calls.Add("requests");
            return Task.FromResult(new ZabbixHistoryPushResult());
        }
    }
}
