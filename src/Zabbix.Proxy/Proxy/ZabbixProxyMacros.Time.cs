// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;

namespace Community.Zabbix.Proxy;

/// <content>The macro function <c>fmttime(format[,shift])</c> (<c>macrofunc_fmttime</c>).</content>
internal sealed partial class ZabbixProxyMacros
{
    /// <summary>
    /// Writes a time as <c>strftime</c> does in the C locale. The value is a time of day (today's), an ISO 8601 date and time,
    /// or seconds since 1970, and is shown in <paramref name="now"/>'s zone: a Zabbix proxy writes it in its own time zone, as a
    /// server does in its. The shift rounds down (<c>/d</c>) and moves (<c>-1d</c>), one after another.
    /// </summary>
    /// <returns>The text, or <see langword="null"/> when the value is no time or an argument can't be read.</returns>
    internal static string? FormatTime(string value, IReadOnlyList<string> arguments, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (TimeOf(value, now, zone) is not { } time) return null;
        try
        {
            if (arguments.Count == 2 && !TryShift(arguments[1], ref time)) return null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;                                                                      // shifted out of the calendar
        }
        string written = Strftime(arguments[0], time, zone);
        return written.Length == 0 ? null : written;                                          // strftime's 0 is its failure
    }

    // strptime reads a prefix and ignores what follows it, an ISO time's zone included.
    private static DateTime? TimeOf(string value, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (TimePrefix(value, 0) is { } clock) return TimeZoneInfo.ConvertTime(now, zone).Date + clock;
        if (value.Length >= 11 && value[10] == 'T' && DateTime.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
            && TimePrefix(value, 11) is { } at)
            return date + at;
        int digits = 0;
        while (digits < value.Length && char.IsAsciiDigit(value[digits])) digits++;           // atoi
        return int.TryParse(value.AsSpan(0, digits), NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) && seconds != 0
            ? TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(seconds), zone).DateTime
            : null;
    }

    // %H:%M:%S, each of one or two digits.
    private static TimeSpan? TimePrefix(string value, int at)
    {
        Span<int> parts = stackalloc int[3];
        for (int i = 0; i < 3; i++)
        {
            if (i > 0 && (at >= value.Length || value[at++] != ':')) return null;
            int start = at;
            while (at < value.Length && at - start < 2 && char.IsAsciiDigit(value[at])) at++;
            if (at == start) return null;
            parts[i] = int.Parse(value.AsSpan(start, at - start), NumberStyles.None, CultureInfo.InvariantCulture);
            if (parts[i] > (i == 0 ? 23 : 59)) return null;
        }
        return new TimeSpan(parts[0], parts[1], parts[2]);
    }

    private static bool TryShift(string shift, ref DateTime time)
    {
        int at = 0;
        while (at < shift.Length)
        {
            char operation = shift[at++];
            if (operation == '/')
            {
                if (at >= shift.Length) return false;
                DateTime? down = shift[at++] switch
                {
                    's' => time,
                    'm' => time.Date.AddMinutes((int)time.TimeOfDay.TotalMinutes),
                    'h' => time.Date.AddHours(time.Hour),
                    'd' => time.Date,
                    'w' => time.Date.AddDays(-(((int)time.DayOfWeek + 6) % 7)),               // Monday
                    'M' => new DateTime(time.Year, time.Month, 1),
                    'y' => new DateTime(time.Year, 1, 1),
                    _ => null,
                };
                if (down is not { } rounded) return false;
                time = rounded;
                continue;
            }
            if (operation is not ('+' or '-')) return false;
            int start = at;
            while (at < shift.Length && char.IsAsciiDigit(shift[at])) at++;
            if (at == shift.Length || !int.TryParse(shift.AsSpan(start, at - start), NumberStyles.None, CultureInfo.InvariantCulture, out int count)) return false;
            if (operation == '-') count = -count;
            DateTime? moved = shift[at++] switch
            {
                's' => time.AddSeconds(count),
                'm' => time.AddMinutes(count),
                'h' => time.AddHours(count),
                'd' => time.AddDays(count),
                'w' => time.AddDays(7d * count),
                'M' => time.AddMonths(count),
                'y' => time.AddYears(count),
                _ => null,
            };
            if (moved is not { } shifted) return false;
            time = shifted;
        }
        return true;
    }

    private static string Strftime(string format, DateTime time, TimeZoneInfo zone)
    {
        var written = new StringBuilder(format.Length * 2);
        for (int i = 0; i < format.Length; i++)
        {
            if (format[i] != '%' || i + 1 == format.Length)
            {
                _ = written.Append(format[i]);
                continue;
            }
            char field = format[++i];
            if (field is 'E' or 'O' && i + 1 < format.Length) field = format[++i];            // the locale's alternative form: the C locale has none
            _ = Field(written, field, time, zone);
        }
        return written.ToString();
    }

    private static StringBuilder Field(StringBuilder to, char field, DateTime time, TimeZoneInfo zone)
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        int hour12 = time.Hour % 12 == 0 ? 12 : time.Hour % 12;
        return field switch
        {
            '%' => to.Append('%'),
            'n' => to.Append('\n'),
            't' => to.Append('\t'),
            'a' => to.Append(time.ToString("ddd", c)),
            'A' => to.Append(time.ToString("dddd", c)),
            'b' or 'h' => to.Append(time.ToString("MMM", c)),
            'B' => to.Append(time.ToString("MMMM", c)),
            'c' => to.Append(time.ToString("ddd MMM ", c)).Append(c, $"{time.Day,2} ").Append(time.ToString("HH:mm:ss yyyy", c)),
            'C' => to.Append(c, $"{time.Year / 100:00}"),
            'd' => to.Append(c, $"{time.Day:00}"),
            'D' or 'x' => to.Append(time.ToString("MM'/'dd'/'yy", c)),
            'e' => to.Append(c, $"{time.Day,2}"),
            'F' => to.Append(time.ToString("yyyy-MM-dd", c)),
            'g' => to.Append(c, $"{ISOWeek.GetYear(time) % 100:00}"),
            'G' => to.Append(c, $"{ISOWeek.GetYear(time)}"),
            'H' => to.Append(c, $"{time.Hour:00}"),
            'I' => to.Append(c, $"{hour12:00}"),
            'j' => to.Append(c, $"{time.DayOfYear:000}"),
            'k' => to.Append(c, $"{time.Hour,2}"),
            'l' => to.Append(c, $"{hour12,2}"),
            'm' => to.Append(c, $"{time.Month:00}"),
            'M' => to.Append(c, $"{time.Minute:00}"),
            'p' => to.Append(time.Hour < 12 ? "AM" : "PM"),
            'P' => to.Append(time.Hour < 12 ? "am" : "pm"),
            'r' => to.Append(c, $"{hour12:00}:{time.Minute:00}:{time.Second:00} {(time.Hour < 12 ? "AM" : "PM")}"),
            'R' => to.Append(time.ToString("HH:mm", c)),
            's' => to.Append(c, $"{new DateTimeOffset(time, zone.GetUtcOffset(time)).ToUnixTimeSeconds()}"),
            'S' => to.Append(c, $"{time.Second:00}"),
            'T' or 'X' => to.Append(time.ToString("HH:mm:ss", c)),
            'u' => to.Append(time.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)time.DayOfWeek),
            'U' => to.Append(c, $"{(time.DayOfYear + 6 - (int)time.DayOfWeek) / 7:00}"),
            'V' => to.Append(c, $"{ISOWeek.GetWeekOfYear(time):00}"),
            'w' => to.Append((int)time.DayOfWeek),
            'W' => to.Append(c, $"{(time.DayOfYear + 6 - (((int)time.DayOfWeek + 6) % 7)) / 7:00}"),
            'y' => to.Append(c, $"{time.Year % 100:00}"),
            'Y' => to.Append(c, $"{time.Year}"),
            'z' => Offset(to, zone.GetUtcOffset(time)),
            'Z' => to.Append(zone.IsDaylightSavingTime(time) ? zone.DaylightName : zone.StandardName),
            _ => to.Append('%').Append(field),
        };
    }

    private static StringBuilder Offset(StringBuilder to, TimeSpan offset)
        => to.Append(offset < TimeSpan.Zero ? '-' : '+').Append(CultureInfo.InvariantCulture, $"{Math.Abs(offset.Hours):00}{Math.Abs(offset.Minutes):00}");
}
