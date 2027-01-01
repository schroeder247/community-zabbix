// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;

namespace Community.Zabbix.Generator;

internal sealed partial class ZabbixApiEmitter
{
    /// <summary>
    /// One API object's id type (docs/adr/0034-typed-ids.md): a <c>readonly record struct</c> over the number, which a
    /// <see cref="ulong"/> converts to implicitly and which converts back only explicitly, so one object's id doesn't
    /// compile where another's belongs.
    /// </summary>
    private IEnumerable<GeneratedSource> EmitIdTypes()
    {
        foreach ((string apiObject, string type) in _ids.Declared.OrderBy(d => d.Type, StringComparer.Ordinal))
            yield return new(type + ".g.cs", EmitIdType(apiObject, type));
    }

    private string EmitIdType(string apiObject, string type)
    {
        string noun = api.Services.FirstOrDefault(s => s.Object == apiObject) is { } service ? Nouns(service).WithArticle : "an object";
        // no using of the requests' namespace: the ids live in Zabbix.Abstractions, below the records
        var code = new StringBuilder("// Emitted by Zabbix.Generator from the Zabbix " + api.Range + " API description (schema/zabbix-api.json). Do not edit.\n#nullable enable\nnamespace Community.Zabbix;\n\n");
        code.Append("/// <summary>\n/// The id of ").Append(CodeText.Doc(noun, apiObject)).Append(" (<c>").Append(apiObject).Append("</c>): the number the server gives it, typed so that another object's id\n")
            .Append("/// doesn't compile where this one belongs. A <see cref=\"ulong\"/> converts to one implicitly; one converts back with an\n")
            .Append("/// explicit cast or <see cref=\"Value\"/>. On the wire it is the decimal string Zabbix sends.\n/// </summary>\n")
            .Append("[global::System.Text.Json.Serialization.JsonConverter(typeof(global::Community.Zabbix.ZabbixIdJsonConverter<").Append(type).Append(">))]\n")
            .Append("public readonly record struct ").Append(type).Append(" : global::Community.Zabbix.IZabbixId<").Append(type).Append(">\n{\n");
        // nominal, not positional: an id has no parts to deconstruct (the records' rule, DesignConformanceTests.NominalRecords)
        code.Append("    /// <summary>Initializes the id that <paramref name=\"value\"/> numbers.</summary>\n    /// <param name=\"value\">The number the server gave the object.</param>\n")
            .Append("    public ").Append(type).Append("(ulong value) => Value = value;\n\n");
        code.Append("    /// <summary>The id's number, as the server gave it.</summary>\n    public ulong Value { get; }\n\n");
        code.Append("    /// <summary>Converts a number to the id it numbers.</summary>\n    /// <param name=\"value\">The number the server gave the object.</param>\n    /// <returns>The id that number names.</returns>\n")
            .Append("    public static implicit operator ").Append(type).Append("(ulong value) => new(value);\n\n");
        code.Append("    /// <summary>Converts the id to its number.</summary>\n    /// <param name=\"id\">The id to read the number of.</param>\n    /// <returns>The id's number.</returns>\n")
            .Append("    public static explicit operator ulong(").Append(type).Append(" id) => id.Value;\n\n");
        code.Append("    /// <inheritdoc/>\n    public static ").Append(type).Append(" FromUInt64(ulong value) => new(value);\n\n");
        code.Append("    /// <summary>Converts the id to its number.</summary>\n    /// <returns>The number.</returns>\n    public ulong ToUInt64() => Value;\n\n");
        code.Append("    /// <inheritdoc/>\n    public int CompareTo(").Append(type).Append(" other) => Value.CompareTo(other.Value);\n\n");
        code.Append("    /// <inheritdoc/>\n    public int CompareTo(object? obj) => obj switch\n    {\n        null => 1,\n        ").Append(type)
            .Append(" other => CompareTo(other),\n        _ => throw new global::System.ArgumentException(\"The object is not a ").Append(type).Append(".\", nameof(obj)),\n    };\n\n");
        code.Append("    /// <summary>Whether <paramref name=\"left\"/> is less than <paramref name=\"right\"/>, as their numbers compare.</summary>\n    /// <param name=\"left\">The id on the left of the comparison.</param>\n    /// <param name=\"right\">The id on the right of the comparison.</param>\n    /// <returns><see langword=\"true\"/> when it is; <see langword=\"false\"/> otherwise.</returns>\n")
            .Append("    public static bool operator <(").Append(type).Append(" left, ").Append(type).Append(" right) => left.Value < right.Value;\n\n");
        code.Append("    /// <summary>Whether <paramref name=\"left\"/> is greater than <paramref name=\"right\"/>, as their numbers compare.</summary>\n    /// <param name=\"left\">The id on the left of the comparison.</param>\n    /// <param name=\"right\">The id on the right of the comparison.</param>\n    /// <returns><see langword=\"true\"/> when it is; <see langword=\"false\"/> otherwise.</returns>\n")
            .Append("    public static bool operator >(").Append(type).Append(" left, ").Append(type).Append(" right) => left.Value > right.Value;\n\n");
        code.Append("    /// <summary>Whether <paramref name=\"left\"/> is less than or equal to <paramref name=\"right\"/>, as their numbers compare.</summary>\n    /// <param name=\"left\">The id on the left of the comparison.</param>\n    /// <param name=\"right\">The id on the right of the comparison.</param>\n    /// <returns><see langword=\"true\"/> when it is; <see langword=\"false\"/> otherwise.</returns>\n")
            .Append("    public static bool operator <=(").Append(type).Append(" left, ").Append(type).Append(" right) => left.Value <= right.Value;\n\n");
        code.Append("    /// <summary>Whether <paramref name=\"left\"/> is greater than or equal to <paramref name=\"right\"/>, as their numbers compare.</summary>\n    /// <param name=\"left\">The id on the left of the comparison.</param>\n    /// <param name=\"right\">The id on the right of the comparison.</param>\n    /// <returns><see langword=\"true\"/> when it is; <see langword=\"false\"/> otherwise.</returns>\n")
            .Append("    public static bool operator >=(").Append(type).Append(" left, ").Append(type).Append(" right) => left.Value >= right.Value;\n\n");
        code.Append("    /// <summary>Writes the id's number, in decimal.</summary>\n    /// <returns>The number's text.</returns>\n")
            .Append("    public override string ToString() => Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);\n\n");
        code.Append("    /// <summary>The id in decimal digits, as <paramref name=\"provider\"/> formats a number.</summary>\n    /// <param name=\"provider\">The culture's number format; digits alone whatever it is.</param>\n    /// <returns>The id's text.</returns>\n    public string ToString(global::System.IFormatProvider? provider) => Value.ToString(provider);\n\n");
        code.Append("    /// <inheritdoc/>\n    public string ToString(string? format, global::System.IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);\n\n");
        code.Append("    /// <inheritdoc/>\n    public bool TryFormat(global::System.Span<char> destination, out int charsWritten, global::System.ReadOnlySpan<char> format, global::System.IFormatProvider? provider)\n        => Value.TryFormat(destination, out charsWritten, format, provider);\n\n");
        code.Append("    /// <inheritdoc/>\n    public bool TryFormat(global::System.Span<byte> utf8Destination, out int bytesWritten, global::System.ReadOnlySpan<char> format, global::System.IFormatProvider? provider)\n        => Value.TryFormat(utf8Destination, out bytesWritten, format, provider);\n\n");
        code.Append("    /// <summary>Reads an id: decimal digits and nothing else, as the server writes one.</summary>\n    /// <param name=\"s\">The text to read, such as <c>10084</c>.</param>\n    /// <returns>The id the text writes.</returns>\n    /// <exception cref=\"global::System.FormatException\"><paramref name=\"s\"/> is not an id.</exception>\n")
            .Append("    public static ").Append(type).Append(" Parse(string s) => Parse(s, null);\n\n");
        code.Append("    /// <inheritdoc/>\n    public static ").Append(type).Append(" Parse(string s, global::System.IFormatProvider? provider)\n    {\n        global::System.ArgumentNullException.ThrowIfNull(s);\n        return Parse(s.AsSpan(), provider);\n    }\n\n");
        code.Append("    /// <inheritdoc/>\n    public static ").Append(type).Append(" Parse(global::System.ReadOnlySpan<char> s, global::System.IFormatProvider? provider)\n")
            .Append("        => TryParse(s, provider, out ").Append(type).Append(" id) ? id : throw new global::System.FormatException(\"Not a Zabbix id: an id is a decimal number such as 10084.\");\n\n");
        code.Append("    /// <inheritdoc/>\n    public static bool TryParse([global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? s, global::System.IFormatProvider? provider, out ").Append(type).Append(" result)\n        => TryParse(s.AsSpan(), provider, out result);\n\n");
        code.Append("    /// <inheritdoc/>\n    public static bool TryParse(global::System.ReadOnlySpan<char> s, global::System.IFormatProvider? provider, out ").Append(type).Append(" result)\n    {\n")
            .Append("        bool parsed = global::Community.Zabbix.ZabbixIds.TryParse(s, out ulong value);\n")
            .Append("        result = new(value);\n        return parsed;\n    }\n\n");
        code.Append("    /// <inheritdoc/>\n    public static ").Append(type).Append(" Parse(global::System.ReadOnlySpan<byte> utf8Text, global::System.IFormatProvider? provider)\n")
            .Append("        => TryParse(utf8Text, provider, out ").Append(type).Append(" id) ? id : throw new global::System.FormatException(\"Not a Zabbix id: an id is a decimal number such as 10084.\");\n\n");
        code.Append("    /// <inheritdoc/>\n    public static bool TryParse(global::System.ReadOnlySpan<byte> utf8Text, global::System.IFormatProvider? provider, out ").Append(type).Append(" result)\n    {\n")
            .Append("        bool parsed = global::Community.Zabbix.ZabbixIds.TryParse(utf8Text, out ulong value);\n")
            .Append("        result = new(value);\n        return parsed;\n    }\n}\n");
        return code.ToString();
    }
}
