// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// <see cref="ZabbixTimePeriod"/>, Zabbix's time period (<c>CTimePeriodsParser</c> and <c>CTimePeriodParser</c> 8.0):
/// ranges of days from Monday, 1, to Sunday, 7, and times of day up to 24:00, joined by <c>;</c>, or user macros.
/// </summary>
public sealed class ZabbixTimePeriodTests
{
    [Fact]
    public void A_working_week_parses_to_its_days_and_hours()
    {
        ZabbixTimePeriod period = ZabbixTimePeriod.Parse("1-5,09:00-18:00;6,9:30-12:00");

        Assert.Equal(2, period.Ranges.Count);
        Assert.Equal((DayOfWeek.Monday, DayOfWeek.Friday, TimeSpan.FromHours(9), TimeSpan.FromHours(18)),
            (period.Ranges[0].FirstDay, period.Ranges[0].LastDay, period.Ranges[0].Start, period.Ranges[0].End));
        Assert.Equal((DayOfWeek.Saturday, DayOfWeek.Saturday, new TimeSpan(9, 30, 0)), (period.Ranges[1].FirstDay, period.Ranges[1].LastDay, period.Ranges[1].Start));
        Assert.Equal("1-5,09:00-18:00;6,9:30-12:00", period.ToString());   // as written
        Assert.Empty(period.Macros);
    }

    [Theory]
    [InlineData("1-7,00:00-24:00")]
    [InlineData("7,23:59-24:00")]
    [InlineData("{$WORKING_HOURS}")]
    [InlineData("1-5,09:00-18:00;{$WEEKEND}")]
    public void What_zabbix_takes_parses(string text) => Assert.Equal(text, ZabbixTimePeriod.Parse(text).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("0,09:00-18:00")]
    [InlineData("8,09:00-18:00")]
    [InlineData("5-1,09:00-18:00")]
    [InlineData("1-5,18:00-09:00")]
    [InlineData("1-5,09:00-09:00")]
    [InlineData("1-5,09:60-18:00")]
    [InlineData("1-5,00:00-24:01")]
    [InlineData("1-5,9-18")]
    [InlineData("1-5,09:00-18:00;")]
    [InlineData("{#LLD}")]
    public void What_zabbix_refuses_is_refused(string text)
    {
        Assert.False(ZabbixTimePeriod.TryParse(text, out _));
        Assert.Throws<FormatException>(() => ZabbixTimePeriod.Parse(text));
    }

    [Fact]
    public void A_created_period_writes_two_digit_hours_and_counts_sunday_last()
    {
        ZabbixTimePeriod period = ZabbixTimePeriod.Create(
            ZabbixTimePeriodRange.Create(DayOfWeek.Monday, DayOfWeek.Friday, TimeSpan.FromHours(9), TimeSpan.FromHours(18)),
            ZabbixTimePeriodRange.Create(DayOfWeek.Sunday, TimeSpan.Zero, TimeSpan.FromHours(24)));

        Assert.Equal("1-5,09:00-18:00;7,00:00-24:00", period.ToString());
        Assert.Equal(period.Ranges, ZabbixTimePeriod.Parse(period.ToString()).Ranges);
        Assert.Throws<ArgumentOutOfRangeException>(() => ZabbixTimePeriodRange.Create(DayOfWeek.Sunday, DayOfWeek.Monday, TimeSpan.Zero, TimeSpan.FromHours(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ZabbixTimePeriodRange.Create(DayOfWeek.Monday, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1)));
        Assert.Throws<ArgumentException>(() => ZabbixTimePeriod.Create());
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, 9, 0, true)]
    [InlineData(DayOfWeek.Friday, 17, 59, true)]
    [InlineData(DayOfWeek.Friday, 18, 0, false)]
    [InlineData(DayOfWeek.Saturday, 12, 0, false)]
    [InlineData(DayOfWeek.Sunday, 12, 0, true)]
    public void Contains_holds_a_range_s_days_from_its_start_up_to_its_end(DayOfWeek day, int hour, int minute, bool expected)
        => Assert.Equal(expected, ZabbixTimePeriod.Parse("1-5,09:00-18:00;7,10:00-14:00;{$EXTRA}").Contains(day, new TimeOnly(hour, minute)));

    [Fact]
    public void The_wire_carries_the_text_and_a_reply_that_isnt_a_period_is_kept()
    {
        Assert.Equal("\"1-5,09:00-18:00\"", JsonSerializer.Serialize(ZabbixTimePeriod.Parse("1-5,09:00-18:00")));
        Assert.Equal("1-7,00:00-24:00", JsonSerializer.Deserialize<ZabbixTimePeriod>("\"1-7,00:00-24:00\"").ToString());
        ZabbixTimePeriod odd = JsonSerializer.Deserialize<ZabbixTimePeriod>("\"weekdays\"");
        Assert.Equal("weekdays", odd.ToString());
        Assert.Empty(odd.Ranges);
        Assert.Equal(string.Empty, default(ZabbixTimePeriod).ToString());
    }
}
