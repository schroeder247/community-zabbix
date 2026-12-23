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
/// Represents a user macro's name, as a host's, a template's or a global macro is named: <c>SNMP_COMMUNITY</c>, with a
/// context when the macro has one (<c>{$LOW_SPACE_LIMIT:"/tmp"}</c>). Write the bare name, <c>"SNMP_COMMUNITY"</c>: the
/// SDK adds the <c>{$…}</c> Zabbix needs on the wire. The full form, <c>"{$SNMP_COMMUNITY}"</c>, is read too.
/// </summary>
/// <remarks>
/// <para>
/// A name is upper-case letters, digits, dots and underscores; one written in lower case is taken in upper case, as
/// Zabbix takes no other. A string converts to a name implicitly, so <c>Macros = [("SNMP_COMMUNITY", "public")]</c> reads as
/// it would by hand. <see cref="WithContext"/> and <see cref="WithRegexContext"/> add a context, and
/// <see cref="Parse(string)"/> reads one written after a colon: <c>"LOW_SPACE_LIMIT:/tmp"</c>,
/// <c>"PASS:regex:\"^db\""</c>.
/// </para>
/// <para>
/// <see cref="ToString()"/> writes the macro as Zabbix does, braces and all, so it can go into an expression or an item
/// key as written. A name read from a reply is kept as the server wrote it.
/// </para>
/// </remarks>
[JsonConverter(typeof(ZabbixMacroNameConverter))]
public readonly struct ZabbixMacroName :
    IEquatable<ZabbixMacroName>, IParsable<ZabbixMacroName>, ISpanParsable<ZabbixMacroName>, ISpanFormattable, IUtf8SpanParsable<ZabbixMacroName>, IUtf8SpanFormattable
{
    private readonly string? _name;
    private readonly string? _context;
    private readonly bool _regex;

    // The macro as the server wrote it, or a reply's text that isn't a macro; null for one made here.
    private readonly string? _text;

    private ZabbixMacroName(string? name, string? context, bool regex, string? text)
    {
        _name = name;
        _context = context;
        _regex = regex;
        _text = text;
    }

    /// <summary>Gets the macro's name without its braces or context, such as <c>SNMP_COMMUNITY</c>.</summary>
    /// <remarks>Empty for the default value, and for a reply's text that wasn't a macro.</remarks>
    public string Name => _name ?? string.Empty;

    /// <summary>Gets the macro's context, without quotes: the text, or the pattern when <see cref="IsRegexContext"/> is set; <see langword="null"/> when it has none.</summary>
    public string? Context => _context;

    /// <summary>Gets a value indicating whether <see cref="Context"/> is a regular expression (<c>{$NAME:regex:"…"}</c>) rather than text to match exactly.</summary>
    public bool IsRegexContext => _regex;

    /// <summary>Creates the name of a user macro with no context: the named form of the implicit conversion.</summary>
    /// <param name="name">The macro's name, such as <c>SNMP_COMMUNITY</c>; the full form, <c>{$SNMP_COMMUNITY}</c>, is read too.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="name"/> isn't a macro's name.</exception>
    public static ZabbixMacroName FromString(string name) => Parse(name);

    /// <summary>Returns this macro with <paramref name="context"/> as its context, matched exactly: <c>{$NAME:"context"}</c>.</summary>
    /// <param name="context">The context, as Zabbix matches it; it is sent in quotes.</param>
    /// <returns>The macro's name with the context.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public ZabbixMacroName WithContext(string context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new(_name, context, false, null);
    }

    /// <summary>Returns this macro with a regular expression as its context: <c>{$NAME:regex:"^db"}</c>.</summary>
    /// <param name="regex">The regular expression, as Zabbix's PCRE reads it, that a context must match.</param>
    /// <returns>The macro's name with the context.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="regex"/> is <see langword="null"/>.</exception>
    public ZabbixMacroName WithRegexContext(string regex)
    {
        ArgumentNullException.ThrowIfNull(regex);
        return new(_name, regex, true, null);
    }

    /// <summary>Converts a macro's name as written, bare or in braces, to the name.</summary>
    /// <param name="name">The macro's name, such as <c>SNMP_COMMUNITY</c> or <c>{$SNMP_COMMUNITY}</c>.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="name"/> isn't a macro's name.</exception>
    public static implicit operator ZabbixMacroName(string name) => Parse(name);

    /// <summary>Parses a user macro's name: bare (<c>SNMP_COMMUNITY</c>, <c>$SNMP_COMMUNITY</c>) or in braces (<c>{$SNMP_COMMUNITY}</c>), with a context after a colon.</summary>
    /// <param name="s">The macro's name as written, such as <c>SNMP_COMMUNITY</c> or <c>LOW_SPACE_LIMIT:/tmp</c>.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> isn't a macro's name.</exception>
    public static ZabbixMacroName Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(s.AsSpan());
    }

    /// <summary>Parses a user macro's name: bare (<c>SNMP_COMMUNITY</c>, <c>$SNMP_COMMUNITY</c>) or in braces (<c>{$SNMP_COMMUNITY}</c>), with a context after a colon.</summary>
    /// <param name="s">The macro's name as written, such as <c>SNMP_COMMUNITY</c> or <c>LOW_SPACE_LIMIT:/tmp</c>.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> isn't a macro's name.</exception>
    public static ZabbixMacroName Parse(ReadOnlySpan<char> s)
        => TryParse(s, out ZabbixMacroName result) ? result
            : throw new FormatException($"'{s}' isn't a user macro's name: write upper-case letters, digits, dots and underscores, such as SNMP_COMMUNITY, with a context after a colon.");

    /// <summary>Parses a user macro's name, and says whether it is one.</summary>
    /// <param name="s">The macro's name as written, such as <c>SNMP_COMMUNITY</c> or <c>{$SNMP_COMMUNITY}</c>.</param>
    /// <param name="result">The macro's name, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is a macro's name; otherwise <see langword="false"/>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, out ZabbixMacroName result)
    {
        result = default;
        return s is not null && TryParse(s.AsSpan(), out result);
    }

    /// <summary>Parses a user macro's name, and says whether it is one.</summary>
    /// <param name="s">The macro's name as written, such as <c>SNMP_COMMUNITY</c> or <c>{$SNMP_COMMUNITY}</c>.</param>
    /// <param name="result">The macro's name, when <paramref name="s"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is a macro's name; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<char> s, out ZabbixMacroName result)
    {
        result = default;
        s = s.Trim();
        if (s.StartsWith("{$", StringComparison.Ordinal))
        {
            if (!s.EndsWith('}')) return false;
            s = s[2..^1];
        }
        else if (s.StartsWith('$'))
        {
            s = s[1..];
        }
        int colon = s.IndexOf(':');
        ReadOnlySpan<char> name = colon < 0 ? s : s[..colon];
        if (name.IsEmpty) return false;
        foreach (char c in name)
            if (!(char.IsAsciiLetter(c) || char.IsAsciiDigit(c) || c is '.' or '_')) return false;
        string upper = name.ToString().ToUpperInvariant();
        if (colon < 0)
        {
            result = new(upper, null, false, null);
            return true;
        }
        ReadOnlySpan<char> context = s[(colon + 1)..].TrimStart(' ');
        bool regex = context.StartsWith("regex:", StringComparison.Ordinal);
        if (regex) context = context["regex:".Length..].TrimStart(' ');
        if (!TryContext(context, out string? text)) return false;
        result = new(upper, text, regex, null);
        return true;
    }

    // A context as Zabbix writes one: in quotes, with \" for a quote, or bare up to the closing brace.
    private static bool TryContext(ReadOnlySpan<char> context, [NotNullWhen(true)] out string? text)
    {
        text = null;
        if (!context.StartsWith('"'))
        {
            if (context.Contains('}')) return false;
            text = context.ToString();
            return true;
        }
        var unquoted = new StringBuilder(context.Length);
        int p = 1;
        for (; p < context.Length; p++)
        {
            char c = context[p];
            if (c == '\\' && p + 1 < context.Length && context[p + 1] == '"')
            {
                unquoted.Append('"');
                p++;
            }
            else if (c == '"')
            {
                break;
            }
            else
            {
                unquoted.Append(c);
            }
        }
        if (p >= context.Length || !context[(p + 1)..].Trim(' ').IsEmpty) return false;
        text = unquoted.ToString();
        return true;
    }

    /// <inheritdoc/>
    static ZabbixMacroName IParsable<ZabbixMacroName>.Parse(string s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool IParsable<ZabbixMacroName>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ZabbixMacroName result) => TryParse(s, out result);

    /// <inheritdoc/>
    static ZabbixMacroName ISpanParsable<ZabbixMacroName>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool ISpanParsable<ZabbixMacroName>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ZabbixMacroName result) => TryParse(s, out result);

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
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixMacroName));
        return ToString();
    }

    /// <inheritdoc/>
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixMacroName));
        return TryFormat(destination, out charsWritten);
    }

    /// <inheritdoc/>
    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixMacroName));
        return TryFormat(utf8Destination, out bytesWritten);
    }

    /// <summary>Parses the macro's name from UTF-8 text, as <see cref="Parse(ReadOnlySpan{char})"/> parses characters.</summary>
    /// <param name="utf8Text">The macro's name, as UTF-8.</param>
    /// <returns>The macro's name.</returns>
    /// <exception cref="FormatException"><paramref name="utf8Text"/> isn't UTF-8, or isn't a macro's name.</exception>
    public static ZabbixMacroName Parse(ReadOnlySpan<byte> utf8Text)
    {
        _ = ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: true, out ZabbixMacroName result);
        return result;
    }

    /// <summary>Parses the macro's name from UTF-8 text, and says whether it is one.</summary>
    /// <param name="utf8Text">The macro's name, as UTF-8.</param>
    /// <param name="result">The macro's name, when <paramref name="utf8Text"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="utf8Text"/> is UTF-8 that spells a macro's name; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ZabbixMacroName result) => ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: false, out result);

    /// <inheritdoc/>
    static ZabbixMacroName IUtf8SpanParsable<ZabbixMacroName>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

    /// <inheritdoc/>
    static bool IUtf8SpanParsable<ZabbixMacroName>.TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out ZabbixMacroName result) => TryParse(utf8Text, out result);

    /// <summary>Returns the macro as Zabbix writes it, in braces: <c>{$SNMP_COMMUNITY}</c>, <c>{$LOW_SPACE_LIMIT:"/tmp"}</c>.</summary>
    /// <returns>The macro's text; empty for the default value.</returns>
    public override string ToString()
    {
        if (_text is not null) return _text;
        if (_name is null) return string.Empty;
        if (_context is null) return "{$" + _name + "}";
        string context = "\"" + _context.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        return "{$" + _name + ":" + (_regex ? "regex:" : string.Empty) + context + "}";
    }

    /// <summary>Indicates whether this is the same macro as <paramref name="other"/>: the same name and context, however each was written.</summary>
    /// <param name="other">The macro's name to compare with this one.</param>
    /// <returns><see langword="true"/> when both name the same macro; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixMacroName other)
        => string.Equals(_name, other._name, StringComparison.Ordinal) && string.Equals(_context, other._context, StringComparison.Ordinal) && _regex == other._regex
            && (_name is not null || string.Equals(_text, other._text, StringComparison.Ordinal));

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixMacroName other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _name is null ? HashCode.Combine(_text) : HashCode.Combine(_name, _context, _regex);

    /// <summary>Indicates whether two macro names name the same macro.</summary>
    /// <param name="left">The first macro's name to compare.</param>
    /// <param name="right">The second macro's name to compare.</param>
    /// <returns><see langword="true"/> when both name the same macro; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(ZabbixMacroName left, ZabbixMacroName right) => left.Equals(right);

    /// <summary>Indicates whether two macro names name different macros.</summary>
    /// <param name="left">The first macro's name to compare.</param>
    /// <param name="right">The second macro's name to compare.</param>
    /// <returns><see langword="true"/> when they differ; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(ZabbixMacroName left, ZabbixMacroName right) => !left.Equals(right);

    /// <summary>The macro a reply or a caller's JSON names: kept as the server wrote it in braces, a bare name put in them, and any other text kept as is.</summary>
    /// <param name="text">The text the JSON held.</param>
    /// <returns>The macro's name.</returns>
    internal static ZabbixMacroName FromReply(string text)
        => !TryParse(text, out ZabbixMacroName macro) ? new(null, null, false, text)
            : text.StartsWith("{$", StringComparison.Ordinal) ? new(macro._name, macro._context, macro._regex, text) : macro;
}

/// <summary>Writes a <see cref="ZabbixMacroName"/> as Zabbix spells it, in braces, and reads the text a reply holds.</summary>
internal sealed class ZabbixMacroNameConverter : JsonConverter<ZabbixMacroName>
{
    /// <inheritdoc/>
    public override ZabbixMacroName Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => ZabbixMacroName.FromReply(reader.GetString() ?? string.Empty),
        _ => throw new JsonException($"A user macro's name is text, not a {reader.TokenType}."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixMacroName value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
