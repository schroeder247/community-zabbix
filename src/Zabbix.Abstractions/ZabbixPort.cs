// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Represents a port as Zabbix takes it: a number from 0 to 65535, or a macro that holds one, where the field takes a
/// macro. A host interface's, a proxy's, a script's, a user directory's and a media type's SMTP port are one. An
/// <see cref="int"/> converts to one, <c>h.Port = 161</c>, and <see cref="Parse(string)"/> takes a macro:
/// <c>ZabbixPort.Parse("{$SNMP_PORT}")</c>.
/// </summary>
/// <remarks>
/// A macro is a user macro, or an LLD macro, which Zabbix takes in a host prototype's interface (<c>CHostInterface.php</c>
/// and <c>CHostPrototype.php</c> 7.0 check a port so); which fields take a macro is the server's to say. The default value
/// is port 0. A value read from a reply, text or a number, is kept as the server wrote it, even where a newer Zabbix
/// writes more than this grammar.
/// </remarks>
[JsonConverter(typeof(ZabbixPortConverter))]
public readonly struct ZabbixPort :
    IEquatable<ZabbixPort>, IParsable<ZabbixPort>, ISpanParsable<ZabbixPort>, ISpanFormattable, IUtf8SpanParsable<ZabbixPort>, IUtf8SpanFormattable
{
    private readonly int _number;

    // A macro, or a reply's text that isn't a number; null for a number.
    private readonly string? _text;

    private ZabbixPort(int number, string? text)
    {
        _number = number;
        _text = text;
    }

    /// <summary>Gets the port's number; <see langword="null"/> when the port is a macro.</summary>
    public int? Number => _text is null ? _number : null;

    /// <summary>Converts a number to the port.</summary>
    /// <param name="number">The port: 0 to 65535.</param>
    /// <returns>The port.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="number"/> isn't from 0 to 65535.</exception>
    public static implicit operator ZabbixPort(int number) => FromInt32(number);

    /// <summary>Creates the port with a number: the named form of the implicit conversion.</summary>
    /// <param name="number">The port: 0 to 65535.</param>
    /// <returns>The port.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="number"/> isn't from 0 to 65535.</exception>
    public static ZabbixPort FromInt32(int number)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(number);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, IPEndPoint.MaxPort);
        return new(number, null);
    }

    /// <summary>Parses Zabbix's spelling of a port: a number from 0 to 65535, or a macro, such as <c>{$AGENT_PORT}</c>.</summary>
    /// <param name="s">The port as Zabbix writes it.</param>
    /// <returns>The port.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> is neither a port number nor a macro.</exception>
    public static ZabbixPort Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan());
    }

    /// <summary>Parses Zabbix's spelling of a port: a number from 0 to 65535, or a macro, such as <c>{$AGENT_PORT}</c>.</summary>
    /// <param name="s">The port as Zabbix writes it.</param>
    /// <returns>The port.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> is neither a port number nor a macro.</exception>
    public static ZabbixPort Parse(ReadOnlySpan<char> s) => TryParse(s, out ZabbixPort result) ? result : throw new FormatException($"'{s}' isn't a port Zabbix takes: write a number from 0 to 65535, or a macro.");

    /// <summary>Parses Zabbix's spelling of a port, and says whether it is one.</summary>
    /// <param name="s">The port as Zabbix writes it.</param>
    /// <param name="result">The port, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is a port number or a macro; otherwise <see langword="false"/>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, out ZabbixPort result)
    {
        result = default;
        return s is not null && TryParse(s.AsSpan(), out result);
    }

    /// <summary>Parses Zabbix's spelling of a port, and says whether it is one.</summary>
    /// <param name="s">The port as Zabbix writes it.</param>
    /// <param name="result">The port, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is a port number or a macro; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<char> s, out ZabbixPort result)
    {
        result = default;
        if (!s.IsEmpty && !s.ContainsAnyExceptInRange('0', '9'))
        {
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number > IPEndPoint.MaxPort) return false;
            result = new(number, null);
            return true;
        }
        if (s.IsEmpty || ZabbixMacroGrammar.UserOrLldMacro(s) != s.Length) return false;
        result = new(0, s.ToString());
        return true;
    }

    /// <inheritdoc/>
    static ZabbixPort IParsable<ZabbixPort>.Parse(string s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool IParsable<ZabbixPort>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ZabbixPort result) => TryParse(s, out result);

    /// <inheritdoc/>
    static ZabbixPort ISpanParsable<ZabbixPort>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool ISpanParsable<ZabbixPort>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ZabbixPort result) => TryParse(s, out result);

    /// <summary>Writes the port into a span of characters, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="destination">The span to write to.</param>
    /// <param name="charsWritten">The number of characters written; 0 when <paramref name="destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the port fit in <paramref name="destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<char> destination, out int charsWritten)
        => _text is null ? _number.TryFormat(destination, out charsWritten, provider: CultureInfo.InvariantCulture)
            : ZabbixFormat.TryWrite(_text, destination, out charsWritten);

    /// <summary>Writes the port into a span of bytes as UTF-8, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="utf8Destination">The span to write to.</param>
    /// <param name="bytesWritten">The number of bytes written; 0 when <paramref name="utf8Destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the port fit in <paramref name="utf8Destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten)
        => _text is null ? _number.TryFormat(utf8Destination, out bytesWritten, provider: CultureInfo.InvariantCulture)
            : ZabbixFormat.TryWriteUtf8(_text, utf8Destination, out bytesWritten);

    // The format and the provider are taken only because the interfaces take them: the port has one spelling, the empty
    // format, and Zabbix's spelling doesn't depend on culture.
    /// <inheritdoc/>
    string IFormattable.ToString(string? format, IFormatProvider? formatProvider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixPort));
        return ToString();
    }

    /// <inheritdoc/>
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixPort));
        return TryFormat(destination, out charsWritten);
    }

    /// <inheritdoc/>
    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixPort));
        return TryFormat(utf8Destination, out bytesWritten);
    }

    /// <summary>Parses the port from UTF-8 text, as <see cref="Parse(ReadOnlySpan{char})"/> parses characters.</summary>
    /// <param name="utf8Text">The port's text, as UTF-8.</param>
    /// <returns>The port.</returns>
    /// <exception cref="FormatException"><paramref name="utf8Text"/> isn't UTF-8, or isn't a port.</exception>
    public static ZabbixPort Parse(ReadOnlySpan<byte> utf8Text)
    {
        _ = ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: true, out ZabbixPort result);
        return result;
    }

    /// <summary>Parses the port from UTF-8 text, and says whether it is one.</summary>
    /// <param name="utf8Text">The port's text, as UTF-8.</param>
    /// <param name="result">The port, when <paramref name="utf8Text"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="utf8Text"/> is UTF-8 that spells a port; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ZabbixPort result) => ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: false, out result);

    /// <inheritdoc/>
    static ZabbixPort IUtf8SpanParsable<ZabbixPort>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

    /// <inheritdoc/>
    static bool IUtf8SpanParsable<ZabbixPort>.TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out ZabbixPort result) => TryParse(utf8Text, out result);

    /// <summary>Returns the port as Zabbix spells it: its number, or its macro.</summary>
    /// <returns>The port's text.</returns>
    public override string ToString() => _text ?? _number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Indicates whether this port is <paramref name="other"/>: both are the same number, or the same macro written the same.</summary>
    /// <param name="other">The port to compare with this one.</param>
    /// <returns><see langword="true"/> when both are the same port; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixPort other) => _number == other._number && string.Equals(_text, other._text, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixPort other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_number, _text);

    /// <summary>Indicates whether two ports are the same.</summary>
    /// <param name="left">The first port.</param>
    /// <param name="right">The second port.</param>
    /// <returns><see langword="true"/> when both are the same port; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(ZabbixPort left, ZabbixPort right) => left.Equals(right);

    /// <summary>Indicates whether two ports differ.</summary>
    /// <param name="left">The first port.</param>
    /// <param name="right">The second port.</param>
    /// <returns><see langword="true"/> when they differ; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(ZabbixPort left, ZabbixPort right) => !left.Equals(right);

    /// <summary>The port a reply holds, kept as the server wrote it whether or not it fits the grammar.</summary>
    /// <param name="text">The server's text.</param>
    /// <returns>The port.</returns>
    internal static ZabbixPort FromReply(string text) => TryParse(text, out ZabbixPort port) ? port : new(0, text);
}

/// <summary>Writes a <see cref="ZabbixPort"/> as Zabbix spells it, and reads the text or the number a reply holds.</summary>
internal sealed class ZabbixPortConverter : JsonConverter<ZabbixPort>
{
    /// <inheritdoc/>
    public override ZabbixPort Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => ZabbixPort.FromReply(reader.GetString() ?? string.Empty),
        JsonTokenType.Number when reader.TryGetInt64(out long number) => ZabbixPort.FromReply(number.ToString(CultureInfo.InvariantCulture)),
        _ => throw new JsonException($"A port is a number or text, not a {reader.TokenType}."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixPort value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
