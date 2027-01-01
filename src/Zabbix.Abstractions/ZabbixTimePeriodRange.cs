// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Community.Zabbix;

/// <summary>
/// Represents one range of a <see cref="ZabbixTimePeriod"/>: the days of the week from <see cref="FirstDay"/> to
/// <see cref="LastDay"/>, each from <see cref="Start"/> up to <see cref="End"/>, as Zabbix writes <c>1-5,09:00-18:00</c>.
/// </summary>
public readonly struct ZabbixTimePeriodRange : IEquatable<ZabbixTimePeriodRange>
{
    // Zabbix numbers the days from Monday, 1, to Sunday, 7; .NET from Sunday, 0.
    private readonly byte _first;
    private readonly byte _last;
    private readonly int _startMinutes;
    private readonly int _endMinutes;
    private readonly string? _text;

    private ZabbixTimePeriodRange(byte first, byte last, int startMinutes, int endMinutes, string? text)
    {
        _first = first;
        _last = last;
        _startMinutes = startMinutes;
        _endMinutes = endMinutes;
        _text = text;
    }

    /// <summary>Gets the first day of the week the range holds.</summary>
    public DayOfWeek FirstDay => ToDayOfWeek(_first);

    /// <summary>Gets the last day of the week the range holds; <see cref="FirstDay"/> for one day.</summary>
    public DayOfWeek LastDay => ToDayOfWeek(_last);

    /// <summary>Gets the time of day the range starts, from midnight.</summary>
    public TimeSpan Start => TimeSpan.FromMinutes(_startMinutes);

    /// <summary>Gets the time of day the range ends, from midnight, up to 24 hours; the range holds the times before it.</summary>
    public TimeSpan End => TimeSpan.FromMinutes(_endMinutes);

    /// <summary>Creates a range: the days from <paramref name="firstDay"/> to <paramref name="lastDay"/>, Monday first, each from <paramref name="start"/> up to <paramref name="end"/>.</summary>
    /// <param name="firstDay">The first day of the week.</param>
    /// <param name="lastDay">The last day of the week, Sunday the latest, as Zabbix counts from Monday.</param>
    /// <param name="start">The time of day the range starts, in whole minutes.</param>
    /// <param name="end">The time of day the range ends, in whole minutes, after <paramref name="start"/> and at most 24 hours.</param>
    /// <returns>The range.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A day isn't a day of the week, <paramref name="lastDay"/> comes before <paramref name="firstDay"/> counting from Monday, or the times aren't whole minutes from 0 to 24 hours with <paramref name="start"/> before <paramref name="end"/>.</exception>
    public static ZabbixTimePeriodRange Create(DayOfWeek firstDay, DayOfWeek lastDay, TimeSpan start, TimeSpan end)
    {
        byte first = FromDayOfWeek(firstDay, nameof(firstDay));
        byte last = FromDayOfWeek(lastDay, nameof(lastDay));
        if (last < first) throw new ArgumentOutOfRangeException(nameof(lastDay), lastDay, "The last day comes before the first, counting from Monday as Zabbix does.");
        int startMinutes = WholeMinutes(start, nameof(start));
        int endMinutes = WholeMinutes(end, nameof(end));
        if (startMinutes >= endMinutes) throw new ArgumentOutOfRangeException(nameof(end), end, "The range ends after it starts, on the same day.");
        return new(first, last, startMinutes, endMinutes, null);
    }

    /// <summary>Creates a range of one day of the week, from <paramref name="start"/> up to <paramref name="end"/>.</summary>
    /// <param name="day">The day of the week.</param>
    /// <param name="start">The time of day the range starts, in whole minutes.</param>
    /// <param name="end">The time of day the range ends, in whole minutes, after <paramref name="start"/> and at most 24 hours.</param>
    /// <returns>The range.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="day"/> isn't a day of the week, or the times aren't whole minutes from 0 to 24 hours with <paramref name="start"/> before <paramref name="end"/>.</exception>
    public static ZabbixTimePeriodRange Create(DayOfWeek day, TimeSpan start, TimeSpan end) => Create(day, day, start, end);

    /// <summary>Indicates whether a moment falls in the range: one of its days, from its start up to but not including its end.</summary>
    /// <param name="day">The day of the week.</param>
    /// <param name="time">The time of day.</param>
    /// <returns><see langword="true"/> when the range holds the moment; otherwise <see langword="false"/>.</returns>
    public bool Contains(DayOfWeek day, TimeOnly time)
    {
        int zabbixDay = day == DayOfWeek.Sunday ? 7 : (int)day;
        TimeSpan of = time.ToTimeSpan();
        return zabbixDay >= _first && zabbixDay <= _last && of >= Start && of < End;
    }

    /// <summary>Returns the range as Zabbix spells it, such as <c>1-5,09:00-18:00</c>.</summary>
    /// <returns>The range's text.</returns>
    public override string ToString()
        => _text ?? string.Create(CultureInfo.InvariantCulture,
            $"{_first}{(_last != _first ? "-" + _last.ToString(CultureInfo.InvariantCulture) : string.Empty)},{_startMinutes / 60:00}:{_startMinutes % 60:00}-{_endMinutes / 60:00}:{_endMinutes % 60:00}");

    /// <summary>Indicates whether this range holds the same days and times as <paramref name="other"/>.</summary>
    /// <param name="other">The range to compare with this one.</param>
    /// <returns><see langword="true"/> when both hold the same days and times; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixTimePeriodRange other)
        => _first == other._first && _last == other._last && _startMinutes == other._startMinutes && _endMinutes == other._endMinutes;

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixTimePeriodRange other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_first, _last, _startMinutes, _endMinutes);

    /// <summary>Indicates whether two ranges hold the same days and times.</summary>
    /// <param name="left">The first range to compare.</param>
    /// <param name="right">The second range to compare.</param>
    /// <returns><see langword="true"/> when both hold the same days and times; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(ZabbixTimePeriodRange left, ZabbixTimePeriodRange right) => left.Equals(right);

    /// <summary>Indicates whether two ranges differ.</summary>
    /// <param name="left">The first range to compare.</param>
    /// <param name="right">The second range to compare.</param>
    /// <returns><see langword="true"/> when they differ; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(ZabbixTimePeriodRange left, ZabbixTimePeriodRange right) => !left.Equals(right);

    // CTimePeriodParser 8.0: [1-7](-[1-7])?,H{1,2}:MM-H{1,2}:MM, first day not after the last, minutes to 59, start
    // before end, end at most 24:00.
    internal static bool TryParse(ReadOnlySpan<char> s, out ZabbixTimePeriodRange result)
    {
        result = default;
        int comma = s.IndexOf(',');
        if (comma is not (1 or 3)) return false;
        ReadOnlySpan<char> days = s[..comma];
        if (!IsDay(days[0]) || (comma == 3 && (days[1] != '-' || !IsDay(days[2])))) return false;
        byte first = (byte)(days[0] - '0');
        byte last = comma == 3 ? (byte)(days[2] - '0') : first;
        ReadOnlySpan<char> hours = s[(comma + 1)..];
        int dash = hours.IndexOf('-');
        if (dash < 0 || !TryTime(hours[..dash], out int start) || !TryTime(hours[(dash + 1)..], out int end)) return false;
        if (first > last || start >= end || end > 24 * 60) return false;
        result = new(first, last, start, end, s.ToString());
        return true;
    }

    private static bool IsDay(char c) => c is >= '1' and <= '7';

    private static bool TryTime(ReadOnlySpan<char> s, out int minutes)
    {
        minutes = 0;
        int colon = s.IndexOf(':');
        if (colon is not (1 or 2) || s.Length != colon + 3 || s[..colon].ContainsAnyExceptInRange('0', '9') || s[(colon + 1)..].ContainsAnyExceptInRange('0', '9')) return false;
        int h = int.Parse(s[..colon], CultureInfo.InvariantCulture);
        int m = int.Parse(s[(colon + 1)..], CultureInfo.InvariantCulture);
        if (m > 59) return false;
        minutes = (h * 60) + m;
        return true;
    }

    private static DayOfWeek ToDayOfWeek(byte zabbixDay) => zabbixDay is 7 or 0 ? DayOfWeek.Sunday : (DayOfWeek)zabbixDay;

    private static byte FromDayOfWeek(DayOfWeek day, string name)
    {
        if (day is < DayOfWeek.Sunday or > DayOfWeek.Saturday) throw new ArgumentOutOfRangeException(name, day, "Not a day of the week.");
        return day == DayOfWeek.Sunday ? (byte)7 : (byte)day;
    }

    private static int WholeMinutes(TimeSpan time, string name)
    {
        if (time < TimeSpan.Zero || time > TimeSpan.FromHours(24) || time.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentOutOfRangeException(name, time, "A time of day in whole minutes, from 00:00 to 24:00.");
        return (int)time.TotalMinutes;
    }
}
