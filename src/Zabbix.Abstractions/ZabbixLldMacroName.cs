// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Represents a low-level discovery macro's name, as a discovery rule's filter and its macro paths name one:
/// <c>FSNAME</c>. Write the bare name, <c>"FSNAME"</c>: the SDK adds the <c>{#…}</c> Zabbix needs on the wire. The full
/// form, <c>"{#FSNAME}"</c>, is read too.
/// </summary>
/// <remarks>
/// A name is upper-case letters, digits, dots and underscores; one written in lower case is taken in upper case, as
/// Zabbix takes no other. A string converts to a name implicitly. <see cref="ToString()"/> writes the macro as Zabbix
/// does, braces and all. A name read from a reply is kept as the server wrote it.
/// </remarks>
[JsonConverter(typeof(ZabbixLldMacroNameConverter))]
public readonly struct ZabbixLldMacroName :
    IEquatable<ZabbixLldMacroName>, IParsable<ZabbixLldMacroName>, ISpanParsable<ZabbixLldMacroName>, ISpanFormattable, IUtf8SpanParsable<ZabbixLldMacroName>, IUtf8SpanFormattable
{
    private readonly string? _name;

    // A reply's text that isn't an LLD macro; null for one.
    private readonly string? _text;

    private ZabbixLldMacroName(string? name, string? text)
    {
        _name = name;
        _text = text;
    }

    /// <summary>Gets the macro's name without its braces, such as <c>FSNAME</c>.</summary>
    /// <remarks>Empty for the default value, and for a reply's text that wasn't an LLD macro.</remarks>
    public string Name => _name ?? string.Empty;

    /// <summary>Creates the name of a low-level discovery macro: the named form of the implicit conversion.</summary>
    /// <param name="name">The macro's name, such as <c>FSNAME</c>; the full form, <c>{#FSNAME}</c>, is read too.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="name"/> isn't an LLD macro's name.</exception>
    public static ZabbixLldMacroName FromString(string name) => Parse(name);

    /// <summary>Converts an LLD macro's name as written, bare or in braces, to the name.</summary>
    /// <param name="name">The macro's name, such as <c>FSNAME</c> or <c>{#FSNAME}</c>.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="name"/> isn't an LLD macro's name.</exception>
    public static implicit operator ZabbixLldMacroName(string name) => Parse(name);

    /// <summary>Parses an LLD macro's name: bare (<c>FSNAME</c>, <c>#FSNAME</c>) or in braces (<c>{#FSNAME}</c>).</summary>
    /// <param name="s">The macro's name as written, such as <c>FSNAME</c> or <c>{#FSNAME}</c>.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> isn't an LLD macro's name.</exception>
    public static ZabbixLldMacroName Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan());
    }

    /// <summary>Parses an LLD macro's name: bare (<c>FSNAME</c>, <c>#FSNAME</c>) or in braces (<c>{#FSNAME}</c>).</summary>
    /// <param name="s">The macro's name as written, such as <c>FSNAME</c> or <c>{#FSNAME}</c>.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> isn't an LLD macro's name.</exception>
    public static ZabbixLldMacroName Parse(ReadOnlySpan<char> s)
        => TryParse(s, out ZabbixLldMacroName result) ? result
            : throw new FormatException($"'{s}' isn't a low-level discovery macro's name: write upper-case letters, digits, dots and underscores, such as FSNAME.");

    /// <summary>Parses an LLD macro's name, and says whether it is one.</summary>
    /// <param name="s">The macro's name as written, such as <c>FSNAME</c> or <c>{#FSNAME}</c>.</param>
    /// <param name="result">The macro's name, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is an LLD macro's name; otherwise <see langword="false"/>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, out ZabbixLldMacroName result)
    {
        result = default;
        return s is not null && TryParse(s.AsSpan(), out result);
    }

    /// <summary>Parses an LLD macro's name, and says whether it is one.</summary>
    /// <param name="s">The macro's name as written, such as <c>FSNAME</c> or <c>{#FSNAME}</c>.</param>
    /// <param name="result">The macro's name, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is an LLD macro's name; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<char> s, out ZabbixLldMacroName result)
    {
        result = default;
        s = s.Trim();
        if (s.StartsWith("{#", StringComparison.Ordinal))
        {
            if (!s.EndsWith('}')) return false;
            s = s[2..^1];
        }
        else if (s.StartsWith('#'))
        {
            s = s[1..];
        }
        if (s.IsEmpty) return false;
        foreach (char c in s)
            if (!(char.IsAsciiLetter(c) || char.IsAsciiDigit(c) || c is '.' or '_')) return false;
        result = new(s.ToString().ToUpperInvariant(), null);
        return true;
    }

    /// <inheritdoc/>
    static ZabbixLldMacroName IParsable<ZabbixLldMacroName>.Parse(string s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool IParsable<ZabbixLldMacroName>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ZabbixLldMacroName result) => TryParse(s, out result);

    /// <inheritdoc/>
    static ZabbixLldMacroName ISpanParsable<ZabbixLldMacroName>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool ISpanParsable<ZabbixLldMacroName>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ZabbixLldMacroName result) => TryParse(s, out result);

    /// <summary>Writes the macro into a span of characters, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="destination">The span to write to.</param>
    /// <param name="charsWritten">The number of characters written; 0 when <paramref name="destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the macro fit in <paramref name="destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<char> destination, out int charsWritten) => ZabbixFormat.TryWrite(ToString(), destination, out charsWritten);

    /// <summary>Writes the macro into a span of bytes as UTF-8, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="utf8Destination">The span to write to.</param>
    /// <param name="bytesWritten">The number of bytes written; 0 when <paramref name="utf8Destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the macro fit in <paramref name="utf8Destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten) => ZabbixFormat.TryWriteUtf8(ToString(), utf8Destination, out bytesWritten);

    // The format and the provider are taken only because the interfaces take them: the macro has one spelling.
    /// <inheritdoc/>
    string IFormattable.ToString(string? format, IFormatProvider? formatProvider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixLldMacroName));
        return ToString();
    }

    /// <inheritdoc/>
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixLldMacroName));
        return TryFormat(destination, out charsWritten);
    }

    /// <inheritdoc/>
    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixLldMacroName));
        return TryFormat(utf8Destination, out bytesWritten);
    }

    /// <summary>Parses the macro's name from UTF-8 text, as <see cref="Parse(ReadOnlySpan{char})"/> parses characters.</summary>
    /// <param name="utf8Text">The macro's name, as UTF-8.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="FormatException"><paramref name="utf8Text"/> isn't UTF-8, or isn't an LLD macro's name.</exception>
    public static ZabbixLldMacroName Parse(ReadOnlySpan<byte> utf8Text)
    {
        _ = ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: true, out ZabbixLldMacroName result);
        return result;
    }

    /// <summary>Parses the macro's name from UTF-8 text, and says whether it is one.</summary>
    /// <param name="utf8Text">The macro's name, as UTF-8.</param>
    /// <param name="result">The macro's name, when <paramref name="utf8Text"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="utf8Text"/> is UTF-8 that spells an LLD macro's name; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ZabbixLldMacroName result) => ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: false, out result);

    /// <inheritdoc/>
    static ZabbixLldMacroName IUtf8SpanParsable<ZabbixLldMacroName>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

    /// <inheritdoc/>
    static bool IUtf8SpanParsable<ZabbixLldMacroName>.TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out ZabbixLldMacroName result) => TryParse(utf8Text, out result);

    /// <summary>Returns the macro as Zabbix writes it, in braces: <c>{#FSNAME}</c>.</summary>
    /// <returns>The macro's text; empty for the default value.</returns>
    public override string ToString() => _text ?? (_name is null ? string.Empty : "{#" + _name + "}");

    /// <summary>Indicates whether this is the same macro as <paramref name="other"/>, however each was written.</summary>
    /// <param name="other">The macro's name to compare with this one.</param>
    /// <returns><see langword="true"/> when both name the same macro; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixLldMacroName other)
        => string.Equals(_name, other._name, StringComparison.Ordinal) && (_name is not null || string.Equals(_text, other._text, StringComparison.Ordinal));

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixLldMacroName other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_name, _name is null ? _text : null);

    /// <summary>Indicates whether two macro names name the same macro.</summary>
    /// <param name="left">The first macro's name to compare.</param>
    /// <param name="right">The second macro's name to compare.</param>
    /// <returns><see langword="true"/> when both name the same macro; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(ZabbixLldMacroName left, ZabbixLldMacroName right) => left.Equals(right);

    /// <summary>Indicates whether two macro names name different macros.</summary>
    /// <param name="left">The first macro's name to compare.</param>
    /// <param name="right">The second macro's name to compare.</param>
    /// <returns><see langword="true"/> when they differ; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(ZabbixLldMacroName left, ZabbixLldMacroName right) => !left.Equals(right);

    /// <summary>The macro a reply or a caller's JSON names: a bare name put in braces, and text that names no macro kept as is.</summary>
    /// <param name="text">The text the JSON held.</param>
    /// <returns>The macro's name.</returns>
    internal static ZabbixLldMacroName FromReply(string text) => TryParse(text, out ZabbixLldMacroName macro) ? macro : new(null, text);
}

/// <summary>Writes a <see cref="ZabbixLldMacroName"/> as Zabbix spells it, in braces, and reads the text a reply holds.</summary>
internal sealed class ZabbixLldMacroNameConverter : JsonConverter<ZabbixLldMacroName>
{
    /// <inheritdoc/>
    public override ZabbixLldMacroName Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => ZabbixLldMacroName.FromReply(reader.GetString() ?? string.Empty),
        _ => throw new JsonException($"A low-level discovery macro's name is text, not a {reader.TokenType}."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixLldMacroName value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
