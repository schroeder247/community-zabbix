// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Community.Zabbix;

/// <summary>
/// Represents a Zabbix API method: <c>host.get</c>, <c>configuration.import</c>. Its members name every method of every
/// version the SDK describes, <see cref="HostGet"/> and <see cref="ConfigurationImport"/> among them, as
/// <see cref="System.Net.Http.HttpMethod.Get"/> names an HTTP method; a method the SDK doesn't name is
/// <c>new ZabbixApiMethod("object.method")</c>, or <see cref="Parse(string)"/>.
/// </summary>
/// <remarks>
/// Two methods are equal when their names are, ignoring case: Zabbix lower-cases a method before it routes it
/// (<c>CLocalApiClient::callMethod</c>). The default value names no method, and a member that takes a method refuses it.
/// </remarks>
/// <example>
/// <code language="csharp">
/// bool hasRules = ZabbixApiMethods.Supports(ZabbixApiMethod.CepRuleGet, version);
/// builder.WithTimeout(ZabbixApiMethod.ConfigurationImport, TimeSpan.FromMinutes(5));
/// </code>
/// </example>
public readonly partial struct ZabbixApiMethod :
    IEquatable<ZabbixApiMethod>, IParsable<ZabbixApiMethod>, ISpanParsable<ZabbixApiMethod>, ISpanFormattable, IUtf8SpanParsable<ZabbixApiMethod>, IUtf8SpanFormattable
{
    private static readonly System.Buffers.SearchValues<char> s_letters = System.Buffers.SearchValues.Create("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");

    private readonly string? _name;

    /// <summary>Initializes a method from its name.</summary>
    /// <param name="name">The method, as Zabbix routes it: an object and a method, such as <c>host.get</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or white space.</exception>
    /// <exception cref="FormatException"><paramref name="name"/> isn't an object and a method, each of letters and digits, joined by a dot.</exception>
    public ZabbixApiMethod(string name)
        : this(name, check: true)
    {
    }

    // A method the transport carries as text (check: false) is named as its caller sent it: the server judges a name that
    // isn't one.
    private ZabbixApiMethod(string name, bool check)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (check && !IsMethodName(name))
            throw new FormatException($"'{name}' isn't a Zabbix API method: write an object and a method, each of letters and digits, joined by a dot, such as host.get.");
        _name = name;
    }

    /// <summary>Gets the method's name, as Zabbix routes it: <c>host.get</c>; empty for the default value.</summary>
    public string Name => _name ?? string.Empty;

    /// <summary>Gets the method <paramref name="s"/> names: a method the SDK describes, spelled as its member is, or another method.</summary>
    /// <param name="s">The method's name, in any case: <c>host.get</c>, <c>HOST.GET</c>.</param>
    /// <returns>The method.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> isn't an object and a method joined by a dot.</exception>
    public static ZabbixApiMethod Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return TryParse(s, out ZabbixApiMethod result) ? result
            : throw InvalidName(s);
    }

    private static FormatException InvalidName(ReadOnlySpan<char> s)
        => new($"'{s}' isn't a Zabbix API method: write an object and a method, each of letters and digits, joined by a dot, such as host.get.");

    /// <summary>Gets the method a span of characters names: a method the SDK describes, spelled as its member is, or another method.</summary>
    /// <param name="s">The method's name, in any case: <c>host.get</c>, <c>HOST.GET</c>.</param>
    /// <returns>The method.</returns>
    /// <exception cref="FormatException"><paramref name="s"/> isn't an object and a method, each of letters and digits, joined by a dot.</exception>
    public static ZabbixApiMethod Parse(ReadOnlySpan<char> s)
        => TryParse(s, out ZabbixApiMethod result) ? result
            : throw InvalidName(s);

    /// <summary>Gets the method <paramref name="s"/> names, and says whether it names one.</summary>
    /// <param name="s">The method's name, in any case: <c>host.get</c>, <c>HOST.GET</c>.</param>
    /// <param name="result">The method, when <paramref name="s"/> names one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is an object and a method joined by a dot; otherwise <see langword="false"/>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, out ZabbixApiMethod result)
    {
        result = s is not null && IsMethodName(s) ? Known(new ZabbixApiMethod(s, check: false)) : default;
        return result._name is not null;
    }

    /// <summary>Gets the method a span of characters names, and says whether it names one.</summary>
    /// <param name="s">The method's name, in any case: <c>host.get</c>, <c>HOST.GET</c>.</param>
    /// <param name="result">The method, when <paramref name="s"/> names one.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> is an object and a method joined by a dot; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<char> s, out ZabbixApiMethod result)
    {
        result = IsMethodName(s) ? Known(new ZabbixApiMethod(s.ToString(), check: false)) : default;
        return result._name is not null;
    }

    /// <inheritdoc/>
    static ZabbixApiMethod IParsable<ZabbixApiMethod>.Parse(string s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool IParsable<ZabbixApiMethod>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ZabbixApiMethod result) => TryParse(s, out result);

    /// <inheritdoc/>
    static ZabbixApiMethod ISpanParsable<ZabbixApiMethod>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool ISpanParsable<ZabbixApiMethod>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ZabbixApiMethod result) => TryParse(s, out result);

    /// <summary>Writes the method into a span of characters, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="destination">The span to write to.</param>
    /// <param name="charsWritten">The number of characters written; 0 when <paramref name="destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the method fit in <paramref name="destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<char> destination, out int charsWritten) => ZabbixFormat.TryWrite(ToString(), destination, out charsWritten);

    /// <summary>Writes the method into a span of bytes as UTF-8, as <see cref="ToString()"/> spells it.</summary>
    /// <param name="utf8Destination">The span to write to.</param>
    /// <param name="bytesWritten">The number of bytes written; 0 when <paramref name="utf8Destination"/> is too short.</param>
    /// <returns><see langword="true"/> when the method fit in <paramref name="utf8Destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten) => ZabbixFormat.TryWriteUtf8(ToString(), utf8Destination, out bytesWritten);

    // The format and the provider are taken only because the interfaces take them: the method has one spelling, the empty
    // format, and Zabbix's spelling doesn't depend on culture.
    /// <inheritdoc/>
    string IFormattable.ToString(string? format, IFormatProvider? formatProvider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixApiMethod));
        return ToString();
    }

    /// <inheritdoc/>
    bool ISpanFormattable.TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixApiMethod));
        return TryFormat(destination, out charsWritten);
    }

    /// <inheritdoc/>
    bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ZabbixFormat.ThrowIfNotEmpty(format, nameof(ZabbixApiMethod));
        return TryFormat(utf8Destination, out bytesWritten);
    }

    /// <summary>Parses the method from UTF-8 text, as <see cref="Parse(ReadOnlySpan{char})"/> parses characters: the JSON-RPC <c>method</c> as a request carries it.</summary>
    /// <param name="utf8Text">The method's text, as UTF-8.</param>
    /// <returns>The method.</returns>
    /// <exception cref="FormatException"><paramref name="utf8Text"/> isn't UTF-8, or isn't a method.</exception>
    public static ZabbixApiMethod Parse(ReadOnlySpan<byte> utf8Text)
    {
        _ = ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: true, out ZabbixApiMethod result);
        return result;
    }

    /// <summary>Parses the method from UTF-8 text, and says whether it is one.</summary>
    /// <param name="utf8Text">The method's text, as UTF-8.</param>
    /// <param name="result">The method, when <paramref name="utf8Text"/> is one.</param>
    /// <returns><see langword="true"/> when <paramref name="utf8Text"/> is UTF-8 that spells a method; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ZabbixApiMethod result) => ZabbixFormat.ParseUtf8(utf8Text, throwOnFailure: false, out result);

    /// <inheritdoc/>
    static ZabbixApiMethod IUtf8SpanParsable<ZabbixApiMethod>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text);

    /// <inheritdoc/>
    static bool IUtf8SpanParsable<ZabbixApiMethod>.TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out ZabbixApiMethod result) => TryParse(utf8Text, out result);

    // The SDK's own instance of a method it describes, so its name is spelled as the member is.
    private static ZabbixApiMethod Known(ZabbixApiMethod method) => ZabbixApiMethods.TryGet(method, out ZabbixApiMethodInfo? info) ? info.Method : method;

    /// <summary>Indicates whether this method is <paramref name="other"/>, their names compared without regard to case.</summary>
    /// <param name="other">The method to compare with this one.</param>
    /// <returns><see langword="true"/> when both name the same method; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixApiMethod other) => string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixApiMethod other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);

    /// <summary>Returns the method's name.</summary>
    /// <returns>The name, as Zabbix routes it: <c>host.get</c>.</returns>
    public override string ToString() => Name;

    /// <summary>Indicates whether two methods are the same.</summary>
    /// <param name="left">The first method.</param>
    /// <param name="right">The second method.</param>
    /// <returns><see langword="true"/> when both name the same method; otherwise <see langword="false"/>.</returns>
    public static bool operator ==(ZabbixApiMethod left, ZabbixApiMethod right) => left.Equals(right);

    /// <summary>Indicates whether two methods differ.</summary>
    /// <param name="left">The first method.</param>
    /// <param name="right">The second method.</param>
    /// <returns><see langword="true"/> when they name different methods; otherwise <see langword="false"/>.</returns>
    public static bool operator !=(ZabbixApiMethod left, ZabbixApiMethod right) => !left.Equals(right);

    /// <summary>The method a request names, as its text was sent: no check, the server judges it.</summary>
    /// <param name="name">The method's name, as the transport sends it.</param>
    /// <returns>The method.</returns>
    internal static ZabbixApiMethod FromWire(string name) => new(name, check: false);

    /// <summary>Throws when <paramref name="method"/> is the default value, which names no method.</summary>
    /// <param name="method">The caller's method.</param>
    /// <param name="parameter">The caller's parameter.</param>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    internal static void ThrowIfDefault(ZabbixApiMethod method, [CallerArgumentExpression(nameof(method))] string? parameter = null)
    {
        if (method._name is null) throw new ArgumentException("The method is the default value, which names no method: use a member such as ZabbixApiMethod.HostGet, or new ZabbixApiMethod(\"object.method\").", parameter);
    }

    // object.method: letters and digits on each side of one dot (apiinfo.version, user.checkAuthentication).
    private static bool IsMethodName(ReadOnlySpan<char> name)
    {
        int dot = name.IndexOf('.');
        return dot > 0 && dot < name.Length - 1 && name[(dot + 1)..].IndexOf('.') < 0
            && !name[..dot].ContainsAnyExcept(s_letters) && !name[(dot + 1)..].ContainsAnyExcept(s_letters);
    }
}
