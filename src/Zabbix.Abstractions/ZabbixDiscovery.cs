// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;

namespace Community.Zabbix;

/// <summary>
/// Represents low-level discovery data: the rows a discovery rule reads, each a set of LLD macros and their values, written as
/// Zabbix's discovery JSON, an array of objects whose members are the macros.
/// </summary>
/// <remarks>
/// <see cref="Create{T}"/> makes a row of each element of a sequence. A macro is named as <see cref="ZabbixLldMacroName"/>
/// names one: bare (<c>"QUEUE"</c>) or in braces (<c>"{#QUEUE}"</c>), its name letters, digits, dots and underscores, taken
/// in upper case as Zabbix reads one, and written <c>{#QUEUE}</c>. A <see langword="null"/> value is written as an
/// empty string, because Zabbix leaves a macro whose value is <c>null</c> unexpanded. An item answers with it through a typed
/// key, <c>ZabbixItemKey&lt;ZabbixDiscovery&gt;</c>, or as text, <see cref="ToString()"/>. Two instances are equal when they
/// hold the same rows in the same order, each with the same macros and values in the same order, compared ordinally.
/// </remarks>
/// <example>
/// <code language="csharp">
/// static readonly ZabbixItemKey&lt;ZabbixDiscovery&gt; Queues = new("orders.queue.discovery");
///
/// builder.AddItem(
///     Queues,
///     () =&gt; ZabbixDiscovery.Create(queues, queue =&gt; [("QUEUE", queue.Name), ("KIND", queue.Kind)]));
/// </code>
/// </example>
public sealed class ZabbixDiscovery : IReadOnlyList<IReadOnlyDictionary<string, string>>, ISpanParsable<ZabbixDiscovery>, IEquatable<ZabbixDiscovery>
{
    // The writer the bundled discovery keys use: Zabbix's agents write non-ASCII text as it is, not as \u escapes.
    private static readonly JsonWriterOptions s_writing = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Row[] _rows;

    private ZabbixDiscovery(Row[] rows) => _rows = rows;

    /// <summary>Gets discovery data with no rows: nothing discovered.</summary>
    public static ZabbixDiscovery Empty { get; } = new([]);

    /// <summary>Creates discovery data with a row for each element of <paramref name="source"/>, whose macros and values <paramref name="macros"/> selects.</summary>
    /// <typeparam name="T">The type of the elements of <paramref name="source"/>.</typeparam>
    /// <param name="source">What was discovered: one row for each element.</param>
    /// <param name="macros">
    /// An element's macros and their values, in the order the row writes them: <c>queue =&gt; [("QUEUE", queue.Name)]</c>. A
    /// macro is named as <see cref="ZabbixLldMacroName"/> names one, so a string converts: bare (<c>"QUEUE"</c>) or in
    /// braces (<c>"{#QUEUE}"</c>).
    /// </param>
    /// <returns>The discovery data.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="macros"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// A macro has no name (the default <see cref="ZabbixLldMacroName"/>, or a reply's text that isn't an LLD macro), a row
    /// names one macro twice, or <paramref name="macros"/> returns <see langword="null"/> for an element.
    /// </exception>
    /// <exception cref="FormatException">
    /// A string <paramref name="macros"/> writes as a macro isn't an LLD macro's name: the conversion to
    /// <see cref="ZabbixLldMacroName"/> refuses it, as <see cref="ZabbixLldMacroName.Parse(string)"/> does.
    /// </exception>
    public static ZabbixDiscovery Create<T>(IEnumerable<T> source, Func<T, IEnumerable<(ZabbixLldMacroName Macro, string? Value)>> macros)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(macros);
        return FromMacroText(source, element => macros(element)?.Select(static pair => (pair.Macro.ToString(), pair.Value)), nameof(macros));
    }

    /// <summary>
    /// Discovery data from macros already written as Zabbix writes them, <c>{#NAME}</c>: what the SDK's own discovery
    /// keys hold, which make each macro once and write a row many times. Each is checked, and none is rewritten.
    /// </summary>
    /// <typeparam name="T">The type of the elements of <paramref name="source"/>.</typeparam>
    /// <param name="source">What was discovered: one row for each element.</param>
    /// <param name="macros">An element's macros, each in braces, and their values.</param>
    /// <param name="parameterName">The caller's parameter an <see cref="ArgumentException"/> names.</param>
    /// <returns>The discovery data.</returns>
    internal static ZabbixDiscovery FromMacroText<T>(IEnumerable<T> source, Func<T, IEnumerable<(string Macro, string? Value)>?> macros, string parameterName = "macros")
    {
        var rows = new List<Row>();
        foreach (T element in source)
        {
            IEnumerable<(string Macro, string? Value)> pairs = macros(element)
                ?? throw new ArgumentException("The macro selector returned no macros for a row; return an empty list for a row without macros.", parameterName);
            var row = new OrderedDictionary<string, string>(StringComparer.Ordinal);
            foreach ((string macro, string? value) in pairs)
            {
                if (!IsMacro(macro))
                    throw new ArgumentException($"'{macro}' isn't an LLD macro: write NAME or {{#NAME}}, its name letters, digits, dots and underscores.", parameterName);
                if (!row.TryAdd(macro, value ?? string.Empty))
                    throw new ArgumentException($"A row names the macro {macro} twice; each macro is one value of the row.", parameterName);
            }
            rows.Add(new Row(row));
        }
        return rows.Count == 0 ? Empty : new ZabbixDiscovery([.. rows]);
    }

    /// <summary>Gets the number of rows.</summary>
    public int Count => _rows.Length;

    /// <summary>Gets the row at <paramref name="index"/>: its macros and their values, in the order they were given.</summary>
    /// <param name="index">The row's position, counted from zero.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative, or not less than <see cref="Count"/>.</exception>
    public IReadOnlyDictionary<string, string> this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _rows.Length);
            return _rows[index].View;
        }
    }

    /// <summary>Returns an enumerator over the rows, in order.</summary>
    /// <returns>The enumerator.</returns>
    public IEnumerator<IReadOnlyDictionary<string, string>> GetEnumerator()
    {
        foreach (Row row in _rows) yield return row.View;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Returns the rows as Zabbix's discovery JSON: <c>[{"{#QUEUE}":"orders"}]</c>.</summary>
    /// <returns>The JSON, compact, with each row's macros in their order.</returns>
    public override string ToString()
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, s_writing))
        {
            writer.WriteStartArray();
            foreach (Row row in _rows)
            {
                writer.WriteStartObject();
                foreach (KeyValuePair<string, string> pair in row.Macros) writer.WriteString(pair.Key, pair.Value);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Parses discovery JSON: an array of objects, or the <c>{"data":[…]}</c> form Zabbix still reads.</summary>
    /// <param name="s">The JSON a discovery item holds.</param>
    /// <returns>The discovery data, each member a row's macro, its value the member's text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException">
    /// <paramref name="s"/> isn't an array of objects whose values are strings, numbers or Booleans, or an object names one member twice.
    /// </exception>
    public static ZabbixDiscovery Parse(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Read(s, out string? reason) ?? throw new FormatException($"The text is not discovery data: {reason}.");
    }

    /// <summary>Parses discovery JSON from a span of characters: an array of objects, or the <c>{"data":[…]}</c> form.</summary>
    /// <param name="s">The JSON a discovery item holds.</param>
    /// <returns>The discovery data, each member a row's macro, its value the member's text.</returns>
    /// <exception cref="FormatException">
    /// <paramref name="s"/> isn't an array of objects whose values are strings, numbers or Booleans, or an object names one member twice.
    /// </exception>
    public static ZabbixDiscovery Parse(ReadOnlySpan<char> s) => Parse(s.ToString());

    /// <summary>Parses discovery JSON, and says whether the text was discovery data.</summary>
    /// <param name="s">The JSON a discovery item holds.</param>
    /// <param name="result">The discovery data, when the text was some.</param>
    /// <returns>Whether <paramref name="s"/> is discovery JSON.</returns>
    public static bool TryParse([NotNullWhen(true)] string? s, [MaybeNullWhen(false)] out ZabbixDiscovery result)
    {
        result = s is null ? null : Read(s, out _);
        return result is not null;
    }

    /// <summary>Parses discovery JSON from a span of characters, and says whether the text was discovery data.</summary>
    /// <param name="s">The JSON a discovery item holds.</param>
    /// <param name="result">The discovery data, when the text was some.</param>
    /// <returns>Whether <paramref name="s"/> is discovery JSON.</returns>
    public static bool TryParse(ReadOnlySpan<char> s, [MaybeNullWhen(false)] out ZabbixDiscovery result) => TryParse(s.ToString(), out result);

    // Discovery JSON has no culture: the provider the interfaces pass is ignored, and the public forms take none.
    /// <inheritdoc/>
    static ZabbixDiscovery IParsable<ZabbixDiscovery>.Parse(string s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool IParsable<ZabbixDiscovery>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out ZabbixDiscovery result) => TryParse(s, out result);

    /// <inheritdoc/>
    static ZabbixDiscovery ISpanParsable<ZabbixDiscovery>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s);

    /// <inheritdoc/>
    static bool ISpanParsable<ZabbixDiscovery>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, [MaybeNullWhen(false)] out ZabbixDiscovery result) => TryParse(s, out result);

    /// <summary>
    /// Tells whether <paramref name="other"/> holds the same rows in the same order, each with the same macros and values in
    /// the same order, compared ordinally.
    /// </summary>
    /// <param name="other">The discovery data to compare with.</param>
    /// <returns><see langword="true"/> when both hold the same rows.</returns>
    public bool Equals([NotNullWhen(true)] ZabbixDiscovery? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (_rows.Length != other._rows.Length) return false;
        for (int i = 0; i < _rows.Length; i++)
            if (!_rows[i].SameAs(other._rows[i])) return false;
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is ZabbixDiscovery other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (Row row in _rows)
        {
            hash.Add(row.Macros.Count);
            foreach (KeyValuePair<string, string> pair in row.Macros)
            {
                hash.Add(pair.Key, StringComparer.Ordinal);
                hash.Add(pair.Value, StringComparer.Ordinal);
            }
        }
        return hash.ToHashCode();
    }

    /// <summary>
    /// Whether <paramref name="macro"/> is an LLD macro as Zabbix reads one: <c>{#</c>, a name of upper-case letters, digits,
    /// dots and underscores, and <c>}</c>. The characters are Zabbix's macro characters (its server's macro parser and its
    /// frontend's <c>CLLDMacroParser</c> accept the same set).
    /// </summary>
    /// <param name="macro">The text to check.</param>
    /// <returns>Whether it's an LLD macro.</returns>
    internal static bool IsMacro([NotNullWhen(true)] string? macro)
    {
        if (macro is null || macro.Length < 4 || !macro.StartsWith("{#", StringComparison.Ordinal) || macro[^1] != '}') return false;
        foreach (char c in macro.AsSpan(2, macro.Length - 3))
            if (!IsMacroCharacter(c)) return false;
        return true;
    }

    /// <summary>Whether <paramref name="c"/> may be in a macro's name: an upper-case ASCII letter, a digit, a dot or an underscore.</summary>
    /// <param name="c">The character.</param>
    /// <returns>Whether a macro's name may hold it.</returns>
    internal static bool IsMacroCharacter(char c) => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c is '.' or '_';

    // The JSON, or null with the reason it isn't discovery data. Utf8JsonReader reads without reflection, so this holds under
    // trimming and Native AOT.
    private static ZabbixDiscovery? Read(string text, out string? reason)
    {
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
            if (!reader.Read()) { reason = "it is empty"; return null; }
            bool wrapped = reader.TokenType == JsonTokenType.StartObject;
            if (wrapped && !SeekData(ref reader, out reason)) return null;
            if (reader.TokenType != JsonTokenType.StartArray) { reason = "it is not an array of rows"; return null; }
            var rows = new List<Row>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.StartObject) { reason = "a row is not an object"; return null; }
                var row = new OrderedDictionary<string, string>(StringComparer.Ordinal);
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    string name = reader.GetString() ?? string.Empty;
                    if (!reader.Read() || ValueOf(ref reader) is not { } value) { reason = $"the value of {name} is not a string, a number or a Boolean"; return null; }
                    if (!row.TryAdd(name, value)) { reason = $"a row names {name} twice"; return null; }
                }
                rows.Add(new Row(row));
            }
            if (!wrapped && reader.Read()) { reason = "it holds more than the array of rows"; return null; }
            reason = null;
            return rows.Count == 0 ? Empty : new ZabbixDiscovery([.. rows]);
        }
        catch (JsonException)
        {
            reason = "it is not JSON";
            return null;
        }
    }

    // The old form, {"data":[…]}: moves the reader to the array its "data" member holds.
    private static bool SeekData(ref Utf8JsonReader reader, out string? reason)
    {
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals("data"u8))
            {
                reason = null;
                return reader.Read();
            }
            reader.Read();
            reader.Skip();
        }
        reason = "it is an object without a \"data\" array";
        return false;
    }

    // A member's value as text: a string as it is, a number as written, a Boolean as true or false, null as empty.
    private static string? ValueOf(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Number => Encoding.UTF8.GetString(reader.ValueSpan),                  // one buffer: never a sequence
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        JsonTokenType.Null => string.Empty,
        _ => null,
    };

    /// <summary>One row: its macros in order, and the read-only view the list hands out.</summary>
    private sealed class Row(OrderedDictionary<string, string> macros)
    {
        public OrderedDictionary<string, string> Macros { get; } = macros;

        public IReadOnlyDictionary<string, string> View { get; } = new ReadOnlyDictionary<string, string>(macros);

        public bool SameAs(Row other)
        {
            if (Macros.Count != other.Macros.Count) return false;
            for (int i = 0; i < Macros.Count; i++)
            {
                KeyValuePair<string, string> mine = Macros.GetAt(i);
                KeyValuePair<string, string> theirs = other.Macros.GetAt(i);
                if (!string.Equals(mine.Key, theirs.Key, StringComparison.Ordinal) || !string.Equals(mine.Value, theirs.Value, StringComparison.Ordinal)) return false;
            }
            return true;
        }
    }
}
