// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Community.Zabbix;

/// <summary>
/// Represents a color as Zabbix takes it: six hex digits, red, green and blue, as a graph item's, a map's, a map
/// shape's or link's, and the severity and problem colors of the settings are written (<c>API_COLOR</c>,
/// <c>/^[0-9a-f]{6}$/i</c>). <see cref="FromRgb"/> makes one, <see cref="Parse(string)"/> reads <c>"FF8000"</c> or
/// <c>"#FF8000"</c>, and a <see cref="Color"/> converts to and from one.
/// </summary>
/// <remarks>
/// The color is written in capitals, as the frontend writes it. A value read from a reply is kept as the server wrote it
/// when it isn't six hex digits (the map API checks only the length). The default value is black, <c>000000</c>.
/// </remarks>
[JsonConverter(typeof(ZabbixColorConverter))]
public readonly struct ZabbixColor :
    IEquatable<ZabbixColor>, IParsable<ZabbixColor>, ISpanParsable<ZabbixColor>, ISpanFormattable, IUtf8SpanParsable<ZabbixColor>, IUtf8SpanFormattable
{
    private readonly int _rgb;

    // A reply's text that isn't six hex digits; null for a color.
    private readonly string? _text;

    private ZabbixColor(int rgb, string? text)
    {
        _rgb = rgb;
        _text = text;
    }

    /// <summary>Gets the red part, 0 to 255; 0 when a reply's text wasn't a color.</summary>
    public byte R => (byte)(_rgb >> 16);

    /// <summary>Gets the green part, 0 to 255; 0 when a reply's text wasn't a color.</summary>
    public byte G => (byte)(_rgb >> 8);

    /// <summary>Gets the blue part, 0 to 255; 0 when a reply's text wasn't a color.</summary>
    public byte B => (byte)_rgb;

    /// <summary>Creates the color from its red, green and blue parts.</summary>
    /// <param name="r">The red part, 0 to 255.</param>
    /// <param name="g">The green part, 0 to 255.</param>
    /// <param name="b">The blue part, 0 to 255.</param>
    /// <returns>The color.</returns>
    public static ZabbixColor FromRgb(byte r, byte g, byte b) => new((r << 16) | (g << 8) | b, null);

    /// <summary>Converts a <see cref="Color"/> to the color, without its alpha, which Zabbix has no place for.</summary>
    /// <param name="color">The color to convert.</param>
    /// <returns>The color's red, green and blue.</returns>
    public static explicit operator ZabbixColor(Color color) => FromColor(color);

    /// <summary>Converts the color to a <see cref="Color"/>, opaque.</summary>
    /// <param name="color">The color to convert.</param>
    /// <returns>The opaque color.</returns>
    public static explicit operator Color(ZabbixColor color) => color.ToColor();

    /// <summary>Creates the color from a <see cref="Color"/>, without its alpha: the named form of the explicit conversion.</summary>
    /// <param name="color">The color to convert.</param>
    /// <returns>The color's red, green and blue.</returns>
    public static ZabbixColor FromColor(Color color) => FromRgb(color.R, color.G, color.B);

    /// <summary>Returns the color as an opaque <see cref="Color"/>: the named form of the explicit conversion.</summary>
    /// <returns>The opaque color.</returns>
    public Color ToColor() => Color.FromArgb(R, G, B);

    /// <summary>Parses a color: six hex digits, with or without a leading <c>#</c>, in either case.</summary>
    /// <param name="s">The color as six hex digits, such as <c>FF8000</c>.</param>
    /// <returns>The color.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> isn't six hex digits.</exception>
    public static ZabbixColor Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan());
    }

    /// <summary>Parses a color: six hex digits, with or without a leading <c>#</c>, in either case.</summary>
    /// <param name="s">The color as six hex digits, such as <c>FF8000</c>.</param>
    /// <returns>The color.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> isn't six hex digits.</exception>
    public static ZabbixColor Parse(ReadOnlySpan<char> s) => TryParse(s, out ZabbixColor result) ? result : throw new FormatException($"'{s}' isn't a color Zabbix takes: write six hex digits, RRGGBB.");

    /// <summary>Parses a color, and says whether it is one.</summary>
    /// <param name="s">The color as six hex digits, such as <c>FF8000</c>.</param>
    /// <param name="result">The color, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is six hex digits; otherwise <see langword="false"/>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, out ZabbixColor result)
    {
        result = default;
        return s is not null && TryParse(s.AsSpan(), out result);
    }

    /// <summary>Parses a color, and says whether it is one.</summary>
    /// <param name="s">The color as six hex digits, such as <c>FF8000</c>.</param>
    /// <param name="result">The color, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is six hex digits; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<char> s, out ZabbixColor result)
    {
        result = default;
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)) return false;
        result = new(rgb, null);
        return true;
    }

    /// <inheritdoc/>
    static ZabbixColor IParsable<ZabbixColor>.Parse(string s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool IParsable<ZabbixColor>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ZabbixColor result) => TryParse(s, out result);

    /// <inheritdoc/>
    static ZabbixColor ISpanParsable<ZabbixColor>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool ISpanParsable<ZabbixColor>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ZabbixColor result) => TryParse(s, out result);

    /// <summary>Writes the color into a span of characters, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="destination">The span to write to.</param>
    /// <param name="charsWritten">The number of characters written; 0 when <paramref name="destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the color fit in <paramref name="destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<char> destination, out int charsWritten)
        => _text is null
            ? destination.TryWrite(CultureInfo.InvariantCulture, $"{_rgb:X6}", out charsWritten)
            : ZabbixFormat.TryWrite(_text, destination, out charsWritten);

    /// <summary>Writes the color into a span of bytes as UTF-8, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="utf8Destination">The span to write to.</param>
    /// <param name="bytesWritten">The number of bytes written; 0 when <paramref name="utf8Destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the color fit in <paramref name="utf8Destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten)
        => _text is null
            ? Utf8.TryWrite(utf8Destination, CultureInfo.InvariantCulture, $"{_rgb:X6}", out bytesWritten)
            : ZabbixFormat.TryWriteUtf8(_text, utf8Destination, out bytesWritten);

    // The format and the provider are taken only because the interfaces take them: the color has one spelling.
    /// <inheritdoc/>
    string IFormattable.ToString(string? format, IFormatProvider? formatProvider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixColor));
        return ToString();
    }

    /// <inheritdoc/>
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixColor));
        return TryFormat(destination, out charsWritten);
    }

    /// <inheritdoc/>
    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixColor));
        return TryFormat(utf8Destination, out bytesWritten);
    }

    /// <summary>Parses the color from UTF-8 text, as <see cref="Parse(ReadOnlySpan{char})"/> parses characters.</summary>
    /// <param name="utf8Text">The color's text, as UTF-8.</param>
    /// <returns>The color.</returns>
    /// <exception cref="FormatException"><paramref name="utf8Text"/> isn't UTF-8, or isn't a color.</exception>
    public static ZabbixColor Parse(ReadOnlySpan<byte> utf8Text)
    {
        _ = ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: true, out ZabbixColor result);
        return result;
    }

    /// <summary>Parses the color from UTF-8 text, and says whether it is one.</summary>
    /// <param name="utf8Text">The color's text, as UTF-8.</param>
    /// <param name="result">The color, when <paramref name="utf8Text"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="utf8Text"/> is UTF-8 that spells a color; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ZabbixColor result) => ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: false, out result);

    /// <inheritdoc/>
    static ZabbixColor IUtf8SpanParsable<ZabbixColor>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

    /// <inheritdoc/>
    static bool IUtf8SpanParsable<ZabbixColor>.TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out ZabbixColor result) => TryParse(utf8Text, out result);

    /// <summary>Returns the color as Zabbix writes it: six hex digits in capitals, such as <c>FF8000</c>.</summary>
    /// <returns>The color's text.</returns>
    public override string ToString() => _text ?? _rgb.ToString("X6", CultureInfo.InvariantCulture);

    /// <summary>Indicates whether this color is <paramref name="other"/>.</summary>
    /// <param name="other">The color to compare with this one.</param>
    /// <returns><see langword="true"/> when both are the same color; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixColor other) => _rgb == other._rgb && string.Equals(_text, other._text, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixColor other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_rgb, _text);

    /// <summary>Indicates whether two colors are the same.</summary>
    /// <param name="left">The first color to compare.</param>
    /// <param name="right">The second color to compare.</param>
    /// <returns><see langword="true"/> when both are the same color; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(ZabbixColor left, ZabbixColor right) => left.Equals(right);

    /// <summary>Indicates whether two colors differ.</summary>
    /// <param name="left">The first color to compare.</param>
    /// <param name="right">The second color to compare.</param>
    /// <returns><see langword="true"/> when they differ; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(ZabbixColor left, ZabbixColor right) => !left.Equals(right);

    /// <summary>The color a reply holds, kept as the server wrote it when it isn't six hex digits.</summary>
    /// <param name="text">The text the server wrote.</param>
    /// <returns>The color.</returns>
    internal static ZabbixColor FromReply(string text) => TryParse(text, out ZabbixColor color) && !text.StartsWith('#') ? color : new(0, text);
}

/// <summary>Writes a <see cref="ZabbixColor"/> as Zabbix spells it, and reads the text a reply holds.</summary>
internal sealed class ZabbixColorConverter : JsonConverter<ZabbixColor>
{
    /// <inheritdoc/>
    public override ZabbixColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => ZabbixColor.FromReply(reader.GetString() ?? string.Empty),
        _ => throw new JsonException($"A color is text, not a {reader.TokenType}."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixColor value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
