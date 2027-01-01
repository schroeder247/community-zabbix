// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Represents a time period as Zabbix writes one (<c>API_TIME_PERIOD</c>): days of the week and a time of day, such as
/// <c>1-5,09:00-18:00</c> (Monday to Friday, nine to six), several joined by <c>;</c>, or a user macro that holds them.
/// The working time of the settings, a user's media's active period and an event processing rule's time condition are
/// one. <see cref="Create"/> makes one from <see cref="ZabbixTimePeriodRange"/> values, and <see cref="Parse(string)"/>
/// reads Zabbix's text.
/// </summary>
/// <remarks>
/// A parsed period is written back as it was written (<c>9:00</c> stays <c>9:00</c>); a created one writes two-digit
/// hours. A value read from a reply is kept as the server wrote it, even where it isn't this grammar. The default value
/// is the empty period, which <see cref="Parse(string)"/> refuses and which writes nothing.
/// </remarks>
[JsonConverter(typeof(ZabbixTimePeriodConverter))]
public readonly struct ZabbixTimePeriod :
    IEquatable<ZabbixTimePeriod>, IParsable<ZabbixTimePeriod>, ISpanParsable<ZabbixTimePeriod>, ISpanFormattable, IUtf8SpanParsable<ZabbixTimePeriod>, IUtf8SpanFormattable
{
    private readonly string? _text;
    private readonly ZabbixTimePeriodRange[]? _ranges;
    private readonly string[]? _macros;

    private ZabbixTimePeriod(string text, ZabbixTimePeriodRange[] ranges, string[] macros)
    {
        _text = text;
        _ranges = ranges;
        _macros = macros;
    }

    /// <summary>Gets the period's day-and-time ranges, in the order they were written; empty for a macro alone.</summary>
    public IReadOnlyList<ZabbixTimePeriodRange> Ranges => _ranges ?? [];

    /// <summary>Gets the user macros the period names in place of ranges, such as <c>{$WORKING_HOURS}</c>, in the order they were written.</summary>
    public IReadOnlyList<string> Macros => _macros ?? [];

    /// <summary>Creates the period from its ranges, joined by <c>;</c>.</summary>
    /// <param name="ranges">The ranges, at least one, such as <c>ZabbixTimePeriodRange.Create(DayOfWeek.Monday, DayOfWeek.Friday, new(9, 0, 0), new(18, 0, 0))</c>.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentException"><paramref name="ranges"/> is empty.</exception>
    public static ZabbixTimePeriod Create(params ReadOnlySpan<ZabbixTimePeriodRange> ranges)
    {
        if (ranges.IsEmpty) throw new ArgumentException("A time period has at least one range.", nameof(ranges));
        var text = new StringBuilder();
        foreach (ZabbixTimePeriodRange range in ranges)
        {
            if (text.Length > 0) text.Append(';');
            text.Append(range.ToString());
        }
        return new(text.ToString(), ranges.ToArray(), []);
    }

    /// <summary>Indicates whether a moment falls in one of the period's ranges; a macro, which the server resolves, matches nothing here.</summary>
    /// <param name="day">The day of the week.</param>
    /// <param name="time">The time of day.</param>
    /// <returns><see langword="true"/> when a range holds the day and the time, from its start up to but not including its end.</returns>
    public bool Contains(DayOfWeek day, TimeOnly time)
    {
        foreach (ZabbixTimePeriodRange range in Ranges)
        {
            if (range.Contains(day, time)) return true;
        }
        return false;
    }

    /// <summary>Parses Zabbix's spelling of a time period: ranges such as <c>1-5,09:00-18:00</c>, or user macros, joined by <c>;</c>.</summary>
    /// <param name="s">The period as Zabbix writes it.</param>
    /// <returns>The period.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> isn't a time period.</exception>
    public static ZabbixTimePeriod Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan());
    }

    /// <summary>Parses Zabbix's spelling of a time period: ranges such as <c>1-5,09:00-18:00</c>, or user macros, joined by <c>;</c>.</summary>
    /// <param name="s">The period as Zabbix writes it.</param>
    /// <returns>The period.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> isn't a time period.</exception>
    public static ZabbixTimePeriod Parse(ReadOnlySpan<char> s) => TryParse(s, out ZabbixTimePeriod result) ? result
        : throw new FormatException($"'{s}' isn't a time period Zabbix takes: write days and hours, such as 1-5,09:00-18:00, several joined by ';', or a user macro.");

    /// <summary>Parses Zabbix's spelling of a time period, and says whether it is one.</summary>
    /// <param name="s">The period as Zabbix writes it.</param>
    /// <param name="result">The period, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is a time period; otherwise <see langword="false"/>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, out ZabbixTimePeriod result)
    {
        result = default;
        return s is not null && TryParse(s.AsSpan(), out result);
    }

    /// <summary>Parses Zabbix's spelling of a time period, and says whether it is one.</summary>
    /// <param name="s">The period as Zabbix writes it.</param>
    /// <param name="result">The period, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is a time period; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<char> s, out ZabbixTimePeriod result)
    {
        result = default;
        if (s.IsEmpty) return false;
        var ranges = new List<ZabbixTimePeriodRange>();
        var macros = new List<string>();
        foreach (Range part in s.Split(';'))
        {
            ReadOnlySpan<char> entry = s[part];
            if (!entry.IsEmpty && entry[0] == '{')
            {
                if (ZabbixMacroGrammar.UserMacro(entry) != entry.Length) return false;
                macros.Add(entry.ToString());
            }
            else if (ZabbixTimePeriodRange.TryParse(entry, out ZabbixTimePeriodRange range))
            {
                ranges.Add(range);
            }
            else
            {
                return false;
            }
        }
        result = new(s.ToString(), [.. ranges], [.. macros]);
        return true;
    }

    /// <inheritdoc/>
    static ZabbixTimePeriod IParsable<ZabbixTimePeriod>.Parse(string s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool IParsable<ZabbixTimePeriod>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ZabbixTimePeriod result) => TryParse(s, out result);

    /// <inheritdoc/>
    static ZabbixTimePeriod ISpanParsable<ZabbixTimePeriod>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool ISpanParsable<ZabbixTimePeriod>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ZabbixTimePeriod result) => TryParse(s, out result);

    /// <summary>Writes the period into a span of characters, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="destination">The span to write to.</param>
    /// <param name="charsWritten">The number of characters written; 0 when <paramref name="destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the period fit in <paramref name="destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<char> destination, out int charsWritten) => ZabbixFormat.TryWrite(ToString(), destination, out charsWritten);

    /// <summary>Writes the period into a span of bytes as UTF-8, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="utf8Destination">The span to write to.</param>
    /// <param name="bytesWritten">The number of bytes written; 0 when <paramref name="utf8Destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the period fit in <paramref name="utf8Destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten) => ZabbixFormat.TryWriteUtf8(ToString(), utf8Destination, out bytesWritten);

    // The format and the provider are taken only because the interfaces take them: the period has one spelling.
    /// <inheritdoc/>
    string IFormattable.ToString(string? format, IFormatProvider? formatProvider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixTimePeriod));
        return ToString();
    }

    /// <inheritdoc/>
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixTimePeriod));
        return TryFormat(destination, out charsWritten);
    }

    /// <inheritdoc/>
    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixTimePeriod));
        return TryFormat(utf8Destination, out bytesWritten);
    }

    /// <summary>Parses the period from UTF-8 text, as <see cref="Parse(ReadOnlySpan{char})"/> parses characters.</summary>
    /// <param name="utf8Text">The period's text, as UTF-8.</param>
    /// <returns>The period.</returns>
    /// <exception cref="FormatException"><paramref name="utf8Text"/> isn't UTF-8, or isn't a time period.</exception>
    public static ZabbixTimePeriod Parse(ReadOnlySpan<byte> utf8Text)
    {
        _ = ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: true, out ZabbixTimePeriod result);
        return result;
    }

    /// <summary>Parses the period from UTF-8 text, and says whether it is one.</summary>
    /// <param name="utf8Text">The period's text, as UTF-8.</param>
    /// <param name="result">The period, when <paramref name="utf8Text"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="utf8Text"/> is UTF-8 that spells a time period; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ZabbixTimePeriod result) => ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: false, out result);

    /// <inheritdoc/>
    static ZabbixTimePeriod IUtf8SpanParsable<ZabbixTimePeriod>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

    /// <inheritdoc/>
    static bool IUtf8SpanParsable<ZabbixTimePeriod>.TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out ZabbixTimePeriod result) => TryParse(utf8Text, out result);

    /// <summary>Returns the period as Zabbix spells it, such as <c>1-5,09:00-18:00;6,10:00-14:00</c>.</summary>
    /// <returns>The period's text; empty for the default value.</returns>
    public override string ToString() => _text ?? string.Empty;

    /// <summary>Indicates whether this period is <paramref name="other"/>, written the same.</summary>
    /// <param name="other">The period to compare with this one.</param>
    /// <returns><see langword="true"/> when both are written the same; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixTimePeriod other) => string.Equals(ToString(), other.ToString(), StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixTimePeriod other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ToString());

    /// <summary>Indicates whether two periods are written the same.</summary>
    /// <param name="left">The first period to compare.</param>
    /// <param name="right">The second period to compare.</param>
    /// <returns><see langword="true"/> when both are written the same; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(ZabbixTimePeriod left, ZabbixTimePeriod right) => left.Equals(right);

    /// <summary>Indicates whether two periods are written differently.</summary>
    /// <param name="left">The first period to compare.</param>
    /// <param name="right">The second period to compare.</param>
    /// <returns><see langword="true"/> when they differ; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(ZabbixTimePeriod left, ZabbixTimePeriod right) => !left.Equals(right);

    /// <summary>The period a reply holds, kept as the server wrote it whether or not it fits the grammar.</summary>
    /// <param name="text">The text the server wrote.</param>
    /// <returns>The period.</returns>
    internal static ZabbixTimePeriod FromReply(string text) => TryParse(text, out ZabbixTimePeriod period) ? period : new(text, [], []);
}

/// <summary>Writes a <see cref="ZabbixTimePeriod"/> as Zabbix spells it, and reads the text a reply holds.</summary>
internal sealed class ZabbixTimePeriodConverter : JsonConverter<ZabbixTimePeriod>
{
    /// <inheritdoc/>
    public override ZabbixTimePeriod Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => ZabbixTimePeriod.FromReply(reader.GetString() ?? string.Empty),
        _ => throw new JsonException($"A time period is text, not a {reader.TokenType}."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixTimePeriod value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
