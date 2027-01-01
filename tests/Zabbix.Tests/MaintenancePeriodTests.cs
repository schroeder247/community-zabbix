// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary><see cref="ZabbixMaintenancePeriod"/>: each method sends exactly the fields <c>CMaintenance.php</c> takes for its kind.</summary>
public sealed class MaintenancePeriodTests
{
    private static readonly TimeOnly s_ten = new(22, 0);
    private static readonly TimeSpan s_hour = TimeSpan.FromHours(1);

    public static TheoryData<string, string> Periods => new()
    {
        { nameof(ZabbixMaintenancePeriod.OneTime), """{"timeperiod_type":0,"start_date":1800000000,"period":"1h"}""" },
        { nameof(ZabbixMaintenancePeriod.Daily), """{"timeperiod_type":2,"start_time":79200,"period":"1h","every":2}""" },
        { nameof(ZabbixMaintenancePeriod.Weekly), """{"timeperiod_type":3,"start_time":79200,"period":"1h","every":1,"dayofweek":96}""" },
        { nameof(ZabbixMaintenancePeriod.Monthly), """{"timeperiod_type":4,"start_time":79200,"period":"1h","day":15,"month":4095}""" },
        { "MonthlyByWeek", """{"timeperiod_type":4,"start_time":79200,"period":"1h","every":5,"dayofweek":2,"month":33}""" },
    };

    [Theory]
    [MemberData(nameof(Periods))]
    public async Task A_period_sends_only_the_fields_of_its_kind(string kind, string expected)
    {
        ZabbixMaintenanceTimePeriodRequest period = kind switch
        {
            nameof(ZabbixMaintenancePeriod.OneTime) => ZabbixMaintenancePeriod.OneTime(DateTimeOffset.FromUnixTimeSeconds(1800000000), s_hour),
            nameof(ZabbixMaintenancePeriod.Daily) => ZabbixMaintenancePeriod.Daily(s_ten, s_hour, 2),
            nameof(ZabbixMaintenancePeriod.Weekly) => ZabbixMaintenancePeriod.Weekly(s_ten, s_hour, ZabbixWeekdays.Saturday | ZabbixWeekdays.Sunday),
            nameof(ZabbixMaintenancePeriod.Monthly) => ZabbixMaintenancePeriod.Monthly(s_ten, s_hour, 15),
            _ => ZabbixMaintenancePeriod.Monthly(s_ten, s_hour, ZabbixWeekOfMonth.Last, ZabbixWeekdays.Tuesday, ZabbixMonths.January | ZabbixMonths.June),
        };
        var api = new FakeZabbixApi().On("maintenance.create", """{"maintenanceids":["1"]}""");
        using ZabbixClient zabbix = Client(api);

        await zabbix.Maintenances.CreateAsync(new ZabbixMaintenanceCreateRequest("m", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddYears(80), [period]), TestContext.Current.CancellationToken);

        JsonElement sent = Assert.Single(api.ParamsOf("maintenance.create")).GetProperty("timeperiods")[0];
        using JsonDocument wanted = JsonDocument.Parse(expected);
        Assert.Equal(Fields(wanted.RootElement), Fields(sent));
    }

    [Fact]
    public void What_Zabbix_refuses_a_method_refuses_first()
    {
        Assert.Throws<ArgumentOutOfRangeException>("duration", () => ZabbixMaintenancePeriod.OneTime(DateTimeOffset.UnixEpoch, TimeSpan.FromMinutes(4)));
        Assert.Throws<ArgumentOutOfRangeException>("duration", () => ZabbixMaintenancePeriod.Daily(s_ten, TimeSpan.FromDays(1000)));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => ZabbixMaintenancePeriod.Daily(new TimeOnly(1, 0, 1), s_hour));
        Assert.Throws<ArgumentOutOfRangeException>("everyDays", () => ZabbixMaintenancePeriod.Daily(s_ten, s_hour, 1000));
        Assert.Throws<ArgumentOutOfRangeException>("everyWeeks", () => ZabbixMaintenancePeriod.Weekly(s_ten, s_hour, ZabbixWeekdays.Monday, 0));
        Assert.Throws<ArgumentOutOfRangeException>("days", () => ZabbixMaintenancePeriod.Weekly(s_ten, s_hour, ZabbixWeekdays.None));
        Assert.Throws<ArgumentOutOfRangeException>("day", () => ZabbixMaintenancePeriod.Monthly(s_ten, s_hour, 32));
        Assert.Throws<ArgumentOutOfRangeException>("months", () => ZabbixMaintenancePeriod.Monthly(s_ten, s_hour, 1, ZabbixMonths.None));
        Assert.Throws<ArgumentOutOfRangeException>("week", () => ZabbixMaintenancePeriod.Monthly(s_ten, s_hour, (ZabbixWeekOfMonth)5, ZabbixWeekdays.Monday));
    }

    // Numbers and texts alike: a field's name and what it says, in name order.
    private static string[] Fields(JsonElement period) => [.. period.EnumerateObject().Select(field => field.Name + "=" + field.Value).Order(StringComparer.Ordinal)];

    private static ZabbixClient Client(FakeZabbixApi api)
    {
        var services = new ServiceCollection();
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(api);
        return services.BuildValidated().GetRequiredService<ZabbixClient>();
    }
}
