// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Requests;

namespace Community.Zabbix;

/// <summary>
/// Makes the time periods a maintenance's create and update hold, one method for each way a period recurs, so a period
/// holds only the fields its kind has: <c>ZabbixMaintenancePeriod.Weekly(new TimeOnly(22, 0), TimeSpan.FromHours(4), ZabbixWeekdays.Saturday)</c>.
/// </summary>
/// <remarks>
/// A maintenance is active only inside a period, and only from its <c>ActiveSince</c> to its <c>ActiveTill</c>: a
/// recurring period needs an <c>ActiveTill</c> far enough away to recur in. What Zabbix would refuse, a method here
/// refuses with an <see cref="ArgumentOutOfRangeException"/> before anything is sent. A <see cref="TimeOnly"/> has no
/// 24:00: a period that starts at midnight starts at 00:00 of the day it begins.
/// </remarks>
/// <example>
/// <code language="csharp">
/// // The second Tuesday of each month, from 20:00 for three hours, for a year.
/// DateTimeOffset now = DateTimeOffset.UtcNow;
/// await zabbix.Maintenances.CreateAsync(new ZabbixMaintenanceCreateRequest(
///     "Patch Tuesday",
///     now,
///     now.AddYears(1),
///     [
///         ZabbixMaintenancePeriod.Monthly(
///             new TimeOnly(20, 0),
///             TimeSpan.FromHours(3),
///             ZabbixWeekOfMonth.Second,
///             ZabbixWeekdays.Tuesday)
///     ])
/// {
///     Groups = [new(group)],
/// });
/// </code>
/// </example>
public static class ZabbixMaintenancePeriod
{
    /// <summary>Makes a period that happens once, at an instant.</summary>
    /// <param name="start">When it starts. The server keeps the minute.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days.</exception>
    public static ZabbixMaintenanceTimePeriodRequest OneTime(DateTimeOffset start, TimeSpan duration)
        => new() { TimePeriodType = ZabbixTimePeriodType.OneTime, StartDate = start, Period = Duration(duration) };

    /// <summary>Makes a period that happens every day.</summary>
    /// <param name="start">The time of day it starts, to the minute, in the time zone of the Zabbix server.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days, or <paramref name="start"/> has seconds.</exception>
    public static ZabbixMaintenanceTimePeriodRequest Daily(TimeOnly start, TimeSpan duration)
        => Daily(start, duration, 1);

    /// <summary>Makes a period that happens every so many days.</summary>
    /// <param name="start">The time of day it starts, to the minute, in the time zone of the Zabbix server.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <param name="everyDays">The days from one to the next, from 1 to 999: 2 is every other day.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days, <paramref name="start"/> has seconds, or <paramref name="everyDays"/> isn't from 1 to 999.</exception>
    public static ZabbixMaintenanceTimePeriodRequest Daily(TimeOnly start, TimeSpan duration, int everyDays)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(everyDays, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(everyDays, 999);
        return new() { TimePeriodType = ZabbixTimePeriodType.Daily, StartTime = TimeOfDay(start), Period = Duration(duration), Every = everyDays };
    }

    /// <summary>Makes a period that happens on days of every week.</summary>
    /// <param name="start">The time of day it starts, to the minute, in the time zone of the Zabbix server.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <param name="days">The days, joined with <c>|</c>: <c>ZabbixWeekdays.Saturday | ZabbixWeekdays.Sunday</c>.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days, <paramref name="start"/> has seconds, or <paramref name="days"/> names no day.</exception>
    public static ZabbixMaintenanceTimePeriodRequest Weekly(TimeOnly start, TimeSpan duration, ZabbixWeekdays days)
        => Weekly(start, duration, days, 1);

    /// <summary>Makes a period that happens on days of every so many weeks.</summary>
    /// <param name="start">The time of day it starts, to the minute, in the time zone of the Zabbix server.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <param name="days">The days, joined with <c>|</c>.</param>
    /// <param name="everyWeeks">The weeks from one to the next, from 1 to 99: 2 is every other week.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days, <paramref name="start"/> has seconds, <paramref name="days"/> names no day, or <paramref name="everyWeeks"/> isn't from 1 to 99.</exception>
    public static ZabbixMaintenanceTimePeriodRequest Weekly(TimeOnly start, TimeSpan duration, ZabbixWeekdays days, int everyWeeks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(everyWeeks, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(everyWeeks, 99);
        return new() { TimePeriodType = ZabbixTimePeriodType.Weekly, StartTime = TimeOfDay(start), Period = Duration(duration), DayOfWeek = Days(days), Every = everyWeeks };
    }

    /// <summary>Makes a period that happens on one day of every month.</summary>
    /// <param name="start">The time of day it starts, to the minute, in the time zone of the Zabbix server.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <param name="day">The day of the month, from 1 to 31. A month without that day has no period.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days, <paramref name="start"/> has seconds, or <paramref name="day"/> isn't from 1 to 31.</exception>
    public static ZabbixMaintenanceTimePeriodRequest Monthly(TimeOnly start, TimeSpan duration, int day)
        => Monthly(start, duration, day, ZabbixMonths.All);

    /// <summary>Makes a period that happens on one day of some months.</summary>
    /// <param name="start">The time of day it starts, to the minute, in the time zone of the Zabbix server.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <param name="day">The day of the month, from 1 to 31. A month without that day has no period.</param>
    /// <param name="months">The months, joined with <c>|</c>.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days, <paramref name="start"/> has seconds, <paramref name="day"/> isn't from 1 to 31, or <paramref name="months"/> names no month.</exception>
    public static ZabbixMaintenanceTimePeriodRequest Monthly(TimeOnly start, TimeSpan duration, int day, ZabbixMonths months)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(day, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(day, 31);
        return new() { TimePeriodType = ZabbixTimePeriodType.Monthly, StartTime = TimeOfDay(start), Period = Duration(duration), Day = day, Month = Months(months) };
    }

    /// <summary>Makes a period that happens on weekdays of one week of every month, such as the second Tuesday.</summary>
    /// <param name="start">The time of day it starts, to the minute, in the time zone of the Zabbix server.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <param name="week">The week of the month.</param>
    /// <param name="days">The days, joined with <c>|</c>.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days, <paramref name="start"/> has seconds, <paramref name="week"/> isn't a week of the enum, or <paramref name="days"/> names no day.</exception>
    public static ZabbixMaintenanceTimePeriodRequest Monthly(TimeOnly start, TimeSpan duration, ZabbixWeekOfMonth week, ZabbixWeekdays days)
        => Monthly(start, duration, week, days, ZabbixMonths.All);

    /// <summary>Makes a period that happens on weekdays of one week of some months.</summary>
    /// <param name="start">The time of day it starts, to the minute, in the time zone of the Zabbix server.</param>
    /// <param name="duration">How long it lasts, from 5 minutes to under 1000 days.</param>
    /// <param name="week">The week of the month.</param>
    /// <param name="days">The days, joined with <c>|</c>.</param>
    /// <param name="months">The months, joined with <c>|</c>.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> isn't from 5 minutes to under 1000 days, <paramref name="start"/> has seconds, <paramref name="week"/> isn't a week of the enum, or <paramref name="days"/> or <paramref name="months"/> names none.</exception>
    public static ZabbixMaintenanceTimePeriodRequest Monthly(TimeOnly start, TimeSpan duration, ZabbixWeekOfMonth week, ZabbixWeekdays days, ZabbixMonths months)
    {
        if (week is < ZabbixWeekOfMonth.First or > ZabbixWeekOfMonth.Last) throw new ArgumentOutOfRangeException(nameof(week), week, "The week is the first, second, third, fourth or last.");
        return new() { TimePeriodType = ZabbixTimePeriodType.Monthly, StartTime = TimeOfDay(start), Period = Duration(duration), Every = (int)week + 1, DayOfWeek = Days(days), Month = Months(months) };
    }

    // The server takes 300 seconds to 86399940, whole seconds (CMaintenance.php).
    private static ZabbixDuration Duration(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.FromMinutes(5));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(duration, TimeSpan.FromDays(1000) - TimeSpan.FromMinutes(1));
        return duration;
    }

    private static TimeOnly TimeOfDay(TimeOnly start)
        => start.Ticks % TimeSpan.TicksPerMinute == 0 ? start : throw new ArgumentOutOfRangeException(nameof(start), start, "A maintenance period starts on a whole minute.");

    private static ZabbixWeekdays Days(ZabbixWeekdays days)
        => days is > ZabbixWeekdays.None and <= ZabbixWeekdays.All ? days : throw new ArgumentOutOfRangeException(nameof(days), days, "Name at least one day of the week.");

    private static ZabbixMonths Months(ZabbixMonths months)
        => months is > ZabbixMonths.None and <= ZabbixMonths.All ? months : throw new ArgumentOutOfRangeException(nameof(months), months, "Name at least one month.");
}
