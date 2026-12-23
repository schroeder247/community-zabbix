// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Represents an instant to the nanosecond, as Zabbix's APM data stores one: a span's, a trace's, a log record's or a
/// metric point's time. The API answers it as a number, the nanoseconds since the Unix epoch; as text it is
/// <c>YYYY-MM-DD hh:mm:ss.nnnnnnnnn</c> (UTC), as the database behind it writes one.
/// </summary>
/// <remarks>
/// A <see cref="DateTimeOffset"/> keeps time to 100 nanoseconds, so the instant keeps the server's nanoseconds in
/// <see cref="UnixTimeNanoseconds"/> and converts to a <see cref="DateTimeOffset"/> with <see cref="ToDateTimeOffset"/>,
/// which drops what is finer than a tick. A <see cref="DateTimeOffset"/> converts to an instant implicitly. The default
/// value is the Unix epoch.
/// </remarks>
[JsonConverter(typeof(ZabbixTimestampConverter))]
public readonly struct ZabbixTimestamp :
    IEquatable<ZabbixTimestamp>, IComparable<ZabbixTimestamp>, IComparable, IParsable<ZabbixTimestamp>, ISpanParsable<ZabbixTimestamp>, ISpanFormattable, IUtf8SpanParsable<ZabbixTimestamp>, IUtf8SpanFormattable
{
    private const long NanosecondsPerTick = 100;
    private const long NanosecondsPerSecond = 1_000_000_000;

    private readonly long _nanoseconds;

    private ZabbixTimestamp(long nanoseconds) => _nanoseconds = nanoseconds;

    /// <summary>Gets the instant as nanoseconds since the Unix epoch, 1970-01-01 00:00:00 UTC, as OpenTelemetry counts it.</summary>
    public long UnixTimeNanoseconds => _nanoseconds;

    /// <summary>Gets the nanoseconds past the instant's second, 0 to 999,999,999.</summary>
    public int Nanosecond => (int)(((_nanoseconds % NanosecondsPerSecond) + NanosecondsPerSecond) % NanosecondsPerSecond);

    /// <summary>Creates the instant from nanoseconds since the Unix epoch.</summary>
    /// <param name="nanoseconds">The nanoseconds since 1970-01-01 00:00:00 UTC.</param>
    /// <returns>The instant.</returns>
    public static ZabbixTimestamp FromUnixTimeNanoseconds(long nanoseconds) => new(nanoseconds);

    /// <summary>Creates the instant from a <see cref="DateTimeOffset"/>: the named form of the implicit conversion.</summary>
    /// <param name="time">The instant, to 100 nanoseconds.</param>
    /// <returns>The instant.</returns>
    public static ZabbixTimestamp FromDateTimeOffset(DateTimeOffset time) => new((time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * NanosecondsPerTick);

    /// <summary>Converts a <see cref="DateTimeOffset"/> to the instant.</summary>
    /// <param name="time">The instant, to 100 nanoseconds.</param>
    /// <returns>The instant.</returns>
    public static implicit operator ZabbixTimestamp(DateTimeOffset time) => FromDateTimeOffset(time);

    /// <summary>Creates the instant from a <see cref="DateTime"/>: the named form of the implicit conversion.</summary>
    /// <param name="time">The instant, to 100 nanoseconds. One whose kind isn't UTC is a local time, as a <see cref="DateTimeOffset"/> takes it.</param>
    /// <returns>The instant.</returns>
    public static ZabbixTimestamp FromDateTime(DateTime time) => FromDateTimeOffset(time);

    /// <summary>Converts a <see cref="DateTime"/> to the instant, so what PowerShell's <c>Get-Date</c> returns compares with one.</summary>
    /// <param name="time">The instant, to 100 nanoseconds. One whose kind isn't UTC is a local time, as a <see cref="DateTimeOffset"/> takes it.</param>
    /// <returns>The instant.</returns>
    public static implicit operator ZabbixTimestamp(DateTime time) => FromDateTime(time);

    /// <summary>Converts the instant to a <see cref="DateTimeOffset"/> in UTC, dropping what is finer than 100 nanoseconds.</summary>
    /// <param name="timestamp">The instant to convert.</param>
    /// <returns>The instant, to 100 nanoseconds.</returns>
    public static explicit operator DateTimeOffset(ZabbixTimestamp timestamp) => timestamp.ToDateTimeOffset();

    /// <summary>Returns the instant as a <see cref="DateTimeOffset"/> in UTC, dropping what is finer than 100 nanoseconds.</summary>
    /// <returns>The instant, to 100 nanoseconds.</returns>
    public DateTimeOffset ToDateTimeOffset() => DateTimeOffset.UnixEpoch.AddTicks(Math.DivRem(_nanoseconds, NanosecondsPerTick, out long rest) - (rest < 0 ? 1 : 0));

    /// <summary>Returns the length of time from <paramref name="right"/> to <paramref name="left"/>, to 100 nanoseconds.</summary>
    /// <param name="left">The later instant.</param>
    /// <param name="right">The earlier instant.</param>
    /// <returns>The length of time between them.</returns>
    public static TimeSpan operator -(ZabbixTimestamp left, ZabbixTimestamp right) => TimeSpan.FromTicks((left._nanoseconds - right._nanoseconds) / NanosecondsPerTick);

    /// <summary>Returns the length of time from <paramref name="other"/> to this instant, to 100 nanoseconds: the named form of the subtraction.</summary>
    /// <param name="other">The earlier instant.</param>
    /// <returns>The length of time between them.</returns>
    public TimeSpan Subtract(ZabbixTimestamp other) => this - other;

    /// <summary>Parses an instant as Zabbix writes one, <c>YYYY-MM-DD hh:mm:ss.nnnnnnnnn</c> in UTC, with up to nine digits after the point.</summary>
    /// <param name="s">The instant's text.</param>
    /// <returns>The instant.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> isn't an instant.</exception>
    public static ZabbixTimestamp Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan());
    }

    /// <summary>Parses an instant as Zabbix writes one, <c>YYYY-MM-DD hh:mm:ss.nnnnnnnnn</c> in UTC, with up to nine digits after the point.</summary>
    /// <param name="s">The instant's text.</param>
    /// <returns>The instant.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> isn't an instant.</exception>
    public static ZabbixTimestamp Parse(ReadOnlySpan<char> s)
        => TryParse(s, out ZabbixTimestamp result) ? result : throw new FormatException($"'{s}' isn't an instant as Zabbix writes one: YYYY-MM-DD hh:mm:ss.nnnnnnnnn.");

    /// <summary>Parses an instant as Zabbix writes one, and says whether it is one.</summary>
    /// <param name="s">The instant's text, such as <c>YYYY-MM-DD hh:mm:ss.nnnnnnnnn</c>.</param>
    /// <param name="result">The instant, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is an instant; otherwise <see langword="false"/>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, out ZabbixTimestamp result)
    {
        result = default;
        return s is not null && TryParse(s.AsSpan(), out result);
    }

    /// <summary>Parses an instant as Zabbix writes one, and says whether it is one.</summary>
    /// <param name="s">The instant's text, such as <c>YYYY-MM-DD hh:mm:ss.nnnnnnnnn</c>.</param>
    /// <param name="result">The instant, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is an instant; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<char> s, out ZabbixTimestamp result)
    {
        result = default;
        s = s.Trim();
        // a point the server never wrote (an absent metric start) reads as 0: the epoch
        if (s is "0")
            return true;
        int point = s.IndexOf('.');
        ReadOnlySpan<char> whole = point < 0 ? s : s[..point];
        ReadOnlySpan<char> fraction = point < 0 ? [] : s[(point + 1)..];
        if (fraction.Length > 9 || (point >= 0 && fraction.IsEmpty) || fraction.ContainsAnyExceptInRange('0', '9')) return false;
        if (!DateTime.TryParseExact(whole, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime time)) return false;
        long nanoseconds = 0;
        for (int i = 0; i < 9; i++) nanoseconds = (nanoseconds * 10) + (i < fraction.Length ? fraction[i] - '0' : 0);
        long seconds = (time.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond;
        result = new((seconds * NanosecondsPerSecond) + nanoseconds);
        return true;
    }

    /// <inheritdoc/>
    static ZabbixTimestamp IParsable<ZabbixTimestamp>.Parse(string s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool IParsable<ZabbixTimestamp>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ZabbixTimestamp result) => TryParse(s, out result);

    /// <inheritdoc/>
    static ZabbixTimestamp ISpanParsable<ZabbixTimestamp>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool ISpanParsable<ZabbixTimestamp>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ZabbixTimestamp result) => TryParse(s, out result);

    /// <summary>Parses the instant from UTF-8 text, as <see cref="Parse(ReadOnlySpan{char})"/> parses characters.</summary>
    /// <param name="utf8Text">The instant's text, as UTF-8.</param>
    /// <returns>The instant.</returns>
    /// <exception cref="FormatException"><paramref name="utf8Text"/> isn't UTF-8, or isn't an instant.</exception>
    public static ZabbixTimestamp Parse(ReadOnlySpan<byte> utf8Text)
    {
        _ = ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: true, out ZabbixTimestamp result);
        return result;
    }

    /// <summary>Parses the instant from UTF-8 text, and says whether it is one.</summary>
    /// <param name="utf8Text">The instant's text, as UTF-8.</param>
    /// <param name="result">The instant, when <paramref name="utf8Text"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="utf8Text"/> is UTF-8 that spells an instant; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ZabbixTimestamp result) => ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: false, out result);

    /// <inheritdoc/>
    static ZabbixTimestamp IUtf8SpanParsable<ZabbixTimestamp>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

    /// <inheritdoc/>
    static bool IUtf8SpanParsable<ZabbixTimestamp>.TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out ZabbixTimestamp result) => TryParse(utf8Text, out result);

    /// <summary>Writes the instant into a span of characters, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="destination">The span to write to.</param>
    /// <param name="charsWritten">The number of characters written; 0 when <paramref name="destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the instant fit in <paramref name="destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<char> destination, out int charsWritten) => ZabbixFormat.TryWrite(ToString(), destination, out charsWritten);

    /// <summary>Writes the instant into a span of bytes as UTF-8, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="utf8Destination">The span to write to.</param>
    /// <param name="bytesWritten">The number of bytes written; 0 when <paramref name="utf8Destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the instant fit in <paramref name="utf8Destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten) => ZabbixFormat.TryWriteUtf8(ToString(), utf8Destination, out bytesWritten);

    // The format and the provider are taken only because the interfaces take them: the instant has one spelling.
    /// <inheritdoc/>
    string IFormattable.ToString(string? format, IFormatProvider? formatProvider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixTimestamp));
        return ToString();
    }

    /// <inheritdoc/>
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixTimestamp));
        return TryFormat(destination, out charsWritten);
    }

    /// <inheritdoc/>
    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixTimestamp));
        return TryFormat(utf8Destination, out bytesWritten);
    }

    /// <summary>Returns the instant as Zabbix writes it, in UTC with nine digits after the point: <c>YYYY-MM-DD hh:mm:ss.nnnnnnnnn</c>.</summary>
    /// <returns>The instant's text.</returns>
    public override string ToString()
    {
        long seconds = Math.DivRem(_nanoseconds, NanosecondsPerSecond, out long rest);
        if (rest < 0) seconds--;
        DateTime second = DateTime.UnixEpoch.AddSeconds(seconds);
        return second.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "." + Nanosecond.ToString("D9", CultureInfo.InvariantCulture);
    }

    /// <summary>Indicates whether this is the same instant as <paramref name="other"/>.</summary>
    /// <param name="other">The instant to compare with this one.</param>
    /// <returns><see langword="true"/> when both are the same nanosecond; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixTimestamp other) => _nanoseconds == other._nanoseconds;

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixTimestamp other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _nanoseconds.GetHashCode();

    /// <summary>Compares this instant with <paramref name="other"/>.</summary>
    /// <param name="other">The instant to compare with this one.</param>
    /// <returns>Less than zero when this instant is earlier, zero when they are the same, more than zero when it is later.</returns>
    public int CompareTo(ZabbixTimestamp other) => _nanoseconds.CompareTo(other._nanoseconds);

    /// <inheritdoc/>
    int IComparable.CompareTo(object? obj) => obj switch
    {
        null => 1,
        ZabbixTimestamp other => CompareTo(other),
        _ => throw new ArgumentException($"A {nameof(ZabbixTimestamp)} compares only with another.", nameof(obj)),
    };

    /// <summary>Indicates whether two instants are the same.</summary>
    /// <param name="left">The first instant to compare.</param>
    /// <param name="right">The second instant to compare.</param>
    /// <returns><see langword="true"/> when both are the same nanosecond; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(ZabbixTimestamp left, ZabbixTimestamp right) => left.Equals(right);

    /// <summary>Indicates whether two instants differ.</summary>
    /// <param name="left">The first instant to compare.</param>
    /// <param name="right">The second instant to compare.</param>
    /// <returns><see langword="true"/> when they differ; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(ZabbixTimestamp left, ZabbixTimestamp right) => !left.Equals(right);

    /// <summary>Indicates whether <paramref name="left"/> is earlier than <paramref name="right"/>.</summary>
    /// <param name="left">The first instant to compare.</param>
    /// <param name="right">The second instant to compare.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> is earlier; otherwise <see langword="false"/>.</returns>
    public static bool operator <(ZabbixTimestamp left, ZabbixTimestamp right) => left._nanoseconds < right._nanoseconds;

    /// <summary>Indicates whether <paramref name="left"/> is later than <paramref name="right"/>.</summary>
    /// <param name="left">The first instant to compare.</param>
    /// <param name="right">The second instant to compare.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> is later; otherwise <see langword="false"/>.</returns>
    public static bool operator >(ZabbixTimestamp left, ZabbixTimestamp right) => left._nanoseconds > right._nanoseconds;

    /// <summary>Indicates whether <paramref name="left"/> is no later than <paramref name="right"/>.</summary>
    /// <param name="left">The first instant to compare.</param>
    /// <param name="right">The second instant to compare.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> is earlier or the same; otherwise <see langword="false"/>.</returns>
    public static bool operator <=(ZabbixTimestamp left, ZabbixTimestamp right) => left._nanoseconds <= right._nanoseconds;

    /// <summary>Indicates whether <paramref name="left"/> is no earlier than <paramref name="right"/>.</summary>
    /// <param name="left">The first instant to compare.</param>
    /// <param name="right">The second instant to compare.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> is later or the same; otherwise <see langword="false"/>.</returns>
    public static bool operator >=(ZabbixTimestamp left, ZabbixTimestamp right) => left._nanoseconds >= right._nanoseconds;
}

/// <summary>
/// Reads a <see cref="ZabbixTimestamp"/> as the APM API writes it, a number of nanoseconds since the Unix epoch (8.0.1's
/// <c>apmspan.get</c> answers <c>"timestamp":1798003091935045800</c>), and writes it the same way. Reads the text form too,
/// which <see cref="ZabbixTimestamp.ToString()"/> writes and the database behind the API keeps.
/// </summary>
internal sealed class ZabbixTimestampConverter : JsonConverter<ZabbixTimestamp>
{
    /// <inheritdoc/>
    public override ZabbixTimestamp Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Number when reader.TryGetInt64(out long nanoseconds) => ZabbixTimestamp.FromUnixTimeNanoseconds(nanoseconds),
        JsonTokenType.String when long.TryParse(reader.GetString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long nanoseconds) => ZabbixTimestamp.FromUnixTimeNanoseconds(nanoseconds),
        JsonTokenType.String when ZabbixTimestamp.TryParse(reader.GetString(), out ZabbixTimestamp time) => time,
        _ => throw new JsonException("An APM instant is a whole number of nanoseconds since the Unix epoch, or text: YYYY-MM-DD hh:mm:ss.nnnnnnnnn."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixTimestamp value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.UnixTimeNanoseconds);
    }
}
