// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.Tests;

/// <summary>
/// ADR 0018, sections 4 and 7, against each lab server: <c>history.push</c> stores a <see cref="ZabbixValue"/> sent as
/// its text in a numeric item, at its own clock to the nanosecond, and a weekly maintenance period's days go and come
/// back as a <see cref="ZabbixWeekdays"/> set.
/// </summary>
public sealed class LiveHistoryPushTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_value_pushed_as_text_is_stored_in_a_numeric_item_at_its_clock(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "push-typed");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "push-typed", [("zbxtest.push", ZabbixItemValueType.Float)]);
        ulong itemId = host["zbxtest.push"].ItemId;
        DateTimeOffset time = DateTimeOffset.UtcNow.AddMinutes(-5).AddTicks(1_234_567);
        var value = new ZabbixValue(host.Host, "zbxtest.push", 8.25, time);

        // until the server's configuration cache knows the item, its row carries an error
        ZabbixHistoryPushResult pushed = await LiveApi.EventuallyAsync(async () =>
        {
            ZabbixHistoryPushResult result = await scope.Server.History.PushAsync([value], Cancel);
            return result.Values is [{ Error: null }] ? result : null;
        }, "history.push to take the value");

        Assert.Equal(itemId, pushed.Values![0].ItemId);
        ZabbixHistoryRecord stored = (await LiveApi.EventuallyAsync<IReadOnlyList<ZabbixHistoryRecord>>(async () =>
        {
            IReadOnlyList<ZabbixHistoryRecord> rows = await scope.Server.History.GetAsync(q => { q.ValueType = ZabbixItemValueType.Float; q.ItemIds = [itemId]; }, Cancel);
            return rows.Count > 0 ? rows : null;
        }, "the value in history"))[0];
        Assert.Equal(8.25, double.Parse(stored.Value!, CultureInfo.InvariantCulture));
        Assert.Equal(time, stored.Clock);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_refused_value_has_its_error_at_its_index_and_the_others_are_stored(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "push-error");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "push-error", [("zbxtest.push", ZabbixItemValueType.Unsigned)]);
        ZabbixItemKey<ulong> key = new("zbxtest.push");

        ZabbixHistoryPushResult pushed = await LiveApi.EventuallyAsync(async () =>
        {
            ZabbixHistoryPushResult result = await scope.Server.History.PushAsync(
                [ZabbixValue.From(host.Host + "-missing", key, 1UL, DateTimeOffset.UtcNow), ZabbixValue.From(host.Host, key, 2UL, DateTimeOffset.UtcNow)], Cancel);
            return result.Values is [_, { Error: null }] ? result : null;
        }, "history.push to take the second value");

        Assert.NotNull(pushed.Values![0].Error);
        Assert.Equal(host["zbxtest.push"].ItemId, pushed.Values[1].ItemId);
        Assert.Null((await scope.Server.History.PushAsync(host.Host, key, 3UL, Cancel)).Values![0].Error);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_weekly_period_s_days_are_stored_and_read_back_as_a_set(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "push-days");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "push-days", []);
        DateTimeOffset since = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        ulong maintenance = await scope.Server.Maintenances.CreateAsync(new ZabbixMaintenanceCreateRequest
        {
            Name = scope.Name("days"),
            ActiveSince = since,
            ActiveTill = since.AddDays(30),
            Hosts = [new ZabbixMaintenanceHostRequest { HostId = host.HostId }],
            TimePeriods =
            [
                new ZabbixMaintenanceTimePeriodRequest { TimePeriodType = ZabbixTimePeriodType.Weekly, Every = 1, DayOfWeek = ZabbixWeekdays.Monday | ZabbixWeekdays.Wednesday, StartTime = new TimeOnly(2, 0), Period = ZabbixDuration.Parse("3600") },
                new ZabbixMaintenanceTimePeriodRequest { TimePeriodType = ZabbixTimePeriodType.Monthly, Every = 5, DayOfWeek = ZabbixWeekdays.Friday, Month = ZabbixMonths.March | ZabbixMonths.December, StartTime = new TimeOnly(22, 0), Period = ZabbixDuration.Parse("3600") },
            ],
        }, Cancel);
        scope.Delete("maintenance", [maintenance]);

        ZabbixMaintenanceRecord read = Assert.Single(await scope.Server.Maintenances.GetAsync(q => { q.MaintenanceIds = [maintenance]; q.SelectTimePeriods = ZabbixOutput.Extend; }, Cancel));

        Assert.Contains(read.TimePeriods!, p => p.DayOfWeek == (ZabbixWeekdays.Monday | ZabbixWeekdays.Wednesday));
        Assert.Contains(read.TimePeriods!, p => p.DayOfWeek == ZabbixWeekdays.Friday && p.Month == (ZabbixMonths.March | ZabbixMonths.December));
    }
}
