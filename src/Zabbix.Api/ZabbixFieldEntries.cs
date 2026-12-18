// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;

namespace Community.Zabbix;

/// <summary>
/// The values a generated <c>.get</c> filter or search sends for one field, and the lookup its dictionary view answers
/// with. A filter's member is a list of the field's own type (an enum, a number, text); the API takes an array of text
/// or of integers, which is what <see cref="ZabbixFieldValue"/> holds.
/// </summary>
internal static class ZabbixFieldEntries
{
    /// <summary>The text values, as an array.</summary>
    /// <param name="values">The values the member holds, in order.</param>
    public static ZabbixFieldValue Of(IReadOnlyList<string> values) => ZabbixFieldValue.FromStringArray([.. values]);

    /// <summary>The values as integers, as an array.</summary>
    /// <typeparam name="T">The member's element type: an enum or an integer.</typeparam>
    /// <param name="values">The values the member holds, in order.</param>
    /// <param name="number">The value's integer on the wire.</param>
    public static ZabbixFieldValue Of<T>(IReadOnlyList<T> values, Func<T, long> number)
    {
        long[] numbers = new long[values.Count];
        for (int i = 0; i < numbers.Length; i++) numbers[i] = number(values[i]);
        return ZabbixFieldValue.FromInt64Array(numbers);
    }

    /// <summary>A condition's values read back as text, one or a list; <see langword="null"/> where one isn't text.</summary>
    /// <param name="value">The condition, as the wire writes it.</param>
    /// <returns>The values, or <see langword="null"/>.</returns>
    public static IReadOnlyList<string>? Texts(ZabbixFieldValue value) => Texts(value, static text => text);

    /// <summary>A condition's text values parsed as <typeparamref name="T"/>; <see langword="null"/> where one isn't text or doesn't parse.</summary>
    /// <typeparam name="T">The member's element type.</typeparam>
    /// <param name="value">The condition, as the wire writes it.</param>
    /// <param name="parse">Reads one text as the element.</param>
    /// <returns>The values, or <see langword="null"/>.</returns>
    public static IReadOnlyList<T>? Texts<T>(ZabbixFieldValue value, Func<string, T> parse)
    {
        if (Elements(value) is not { } elements) return null;
        var read = new List<T>(elements.Count);
        foreach (JsonElement element in elements)
        {
            if (element.ValueKind != JsonValueKind.String || element.GetString() is not { } text || !TryConvert(text, parse, out T? one)) return null;
            read.Add(one);
        }
        return read;
    }

    /// <summary>A condition's values read back as integers (numbers or their decimal text), then as <typeparamref name="T"/>; <see langword="null"/> where one isn't.</summary>
    /// <typeparam name="T">The member's element type: an integer, an enum, a flag, an instant.</typeparam>
    /// <param name="value">The condition, as the wire writes it.</param>
    /// <param name="convert">Reads one integer as the element.</param>
    /// <returns>The values, or <see langword="null"/>.</returns>
    public static IReadOnlyList<T>? Numbers<T>(ZabbixFieldValue value, Func<long, T> convert)
    {
        if (Elements(value) is not { } elements) return null;
        var read = new List<T>(elements.Count);
        foreach (JsonElement element in elements)
        {
            if (!TryInt64(element, out long number) || !TryConvert(number, convert, out T? one)) return null;
            read.Add(one);
        }
        return read;
    }

    /// <summary>A condition's values read back as ids (their decimal text, or numbers); <see langword="null"/> where one isn't.</summary>
    /// <param name="value">The condition, as the wire writes it.</param>
    /// <returns>The values, or <see langword="null"/>.</returns>
    public static IReadOnlyList<ulong>? Ids(ZabbixFieldValue value)
    {
        if (Elements(value) is not { } elements) return null;
        var read = new List<ulong>(elements.Count);
        foreach (JsonElement element in elements)
        {
            if (!TryUInt64(element, out ulong id)) return null;
            read.Add(id);
        }
        return read;
    }

    /// <summary>A condition's values read back as typed ids; <see langword="null"/> where one isn't an id.</summary>
    /// <typeparam name="T">The id type.</typeparam>
    /// <param name="value">The condition, as the wire writes it.</param>
    /// <param name="convert">Makes the id from its number.</param>
    /// <returns>The values, or <see langword="null"/>.</returns>
    public static IReadOnlyList<T>? Ids<T>(ZabbixFieldValue value, Func<ulong, T> convert)
    {
        if (Ids(value) is not { } ids) return null;
        var read = new List<T>(ids.Count);
        foreach (ulong id in ids) read.Add(convert(id));
        return read;
    }

    /// <summary>A condition's values read back as floats (numbers or their decimal text); <see langword="null"/> where one isn't.</summary>
    /// <param name="value">The condition, as the wire writes it.</param>
    /// <returns>The values, or <see langword="null"/>.</returns>
    public static IReadOnlyList<double>? Doubles(ZabbixFieldValue value)
    {
        if (Elements(value) is not { } elements) return null;
        var read = new List<double>(elements.Count);
        foreach (JsonElement element in elements)
        {
            if (!TryDouble(element, out double number) || !double.IsFinite(number)) return null;
            read.Add(number);
        }
        return read;
    }

    /// <summary>A search's one text; <see langword="null"/> where the condition isn't one text.</summary>
    /// <param name="value">The condition, as the wire writes it.</param>
    /// <returns>The text, or <see langword="null"/>.</returns>
    public static string? Text(ZabbixFieldValue value) => value.Element.ValueKind == JsonValueKind.String ? value.Element.GetString() : null;

    // One element as an integer, an id or a float: the number, or its decimal text as the API writes numbers.
    private static bool TryInt64(JsonElement element, out long value)
    {
        value = 0;
        return element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetInt64(out value),
            JsonValueKind.String => long.TryParse(element.GetString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value),
            _ => false,
        };
    }

    private static bool TryUInt64(JsonElement element, out ulong value)
    {
        value = 0;
        return element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetUInt64(out value),
            JsonValueKind.String => ulong.TryParse(element.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value),
            _ => false,
        };
    }

    private static bool TryDouble(JsonElement element, out double value)
    {
        value = 0;
        return element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetDouble(out value),
            JsonValueKind.String => double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value),
            _ => false,
        };
    }

    // A list's elements, or the one value; null for an absent or null condition, which no member holds.
    private static List<JsonElement>? Elements(ZabbixFieldValue value) => value.Element.ValueKind switch
    {
        JsonValueKind.Array => [.. value.Element.EnumerateArray()],
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        _ => [value.Element],
    };

    // One wire value as the member's element: a value the element can't be (a malformed text, an out-of-range number) is
    // no element, and the condition stays by its wire name.
    private static bool TryConvert<TIn, T>(TIn wire, Func<TIn, T> convert, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? value)
    {
        try
        {
            value = convert(wire);
            return value is not null;
        }
        catch (Exception failure) when (failure is FormatException or OverflowException or ArgumentException)
        {
            value = default;
            return false;
        }
    }

    /// <summary>The values as text, as an array.</summary>
    /// <typeparam name="T">The member's element type: a number the wire writes as text.</typeparam>
    /// <param name="values">The values the member holds, in order.</param>
    /// <param name="text">The value's text on the wire.</param>
    public static ZabbixFieldValue Of<T>(IReadOnlyList<T> values, Func<T, string> text)
    {
        string[] texts = new string[values.Count];
        for (int i = 0; i < texts.Length; i++) texts[i] = text(values[i]);
        return ZabbixFieldValue.FromStringArray(texts);
    }
}
