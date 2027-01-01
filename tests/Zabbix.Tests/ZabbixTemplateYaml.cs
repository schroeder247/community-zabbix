// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Community.Zabbix.Tests;

/// <summary>
/// An ordered map of a YAML document: each value a string, another map, or a list of either. A null value, an empty list
/// and an empty map are left out, as Zabbix's export leaves out a field at its default.
/// </summary>
internal sealed class YamlMap : IEnumerable<KeyValuePair<string, object>>
{
    private readonly List<KeyValuePair<string, object>> _entries = [];

    /// <summary>Adds an entry, unless its value is null or empty.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">A string, a <see cref="YamlMap"/>, or a list of either; null leaves the entry out.</param>
    public void Add(string key, object? value)
    {
        switch (value)
        {
            case null:
            case YamlMap { Count: 0 }:
            case ICollection { Count: 0 }:
                return;
            case string or YamlMap or IReadOnlyList<object>:
                _entries.Add(new(key, value));
                return;
            default:
                throw new ArgumentException($"A YAML value is a string, a map or a list, not {value.GetType().Name}.", nameof(value));
        }
    }

    /// <summary>The number of entries.</summary>
    public int Count => _entries.Count;

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _entries.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// Writes Zabbix's YAML export as Zabbix 7.0 does (<c>CYamlExportWriter</c> calls Symfony's <c>Yaml::dump</c> with a
/// two-space indentation, multi-line literal blocks and compact nested mappings), so the file reads as an export does: a
/// list under its key two spaces in, a list item's first entry on its dash line, a multi-line string as a literal block, and
/// a string quoted with single quotes only where Symfony's dumper quotes it. Zabbix reads the file back with Symfony's
/// <c>Yaml::parse</c> (<c>CYamlImportReader</c>), which the live tests prove on each server version.
/// </summary>
internal static partial class ZabbixTemplateYaml
{
    private static readonly string[] Reserved = ["null", "~", "true", "false", "y", "n", "yes", "no", "on", "off"];

    /// <summary>The document: the comment lines, then the map, each line ending in a line feed.</summary>
    /// <param name="comments">The leading comment lines, without their <c>#</c>.</param>
    /// <param name="document">The document's map.</param>
    /// <returns>The YAML text.</returns>
    public static string Write(IEnumerable<string> comments, YamlMap document)
    {
        var text = new StringBuilder();
        foreach (string comment in comments) text.Append('#').Append(comment.Length == 0 ? string.Empty : " " + comment).Append('\n');
        Map(text, document, 0, null);
        return text.ToString();
    }

    /// <summary>
    /// A scalar as Symfony's dumper writes it: as it is, or in single quotes (a quote doubled) when it's empty, holds a
    /// character YAML gives a meaning to, starts with an indicator, reads as a number, a date or a hexadecimal, or is a word
    /// YAML 1.1 reads as a Boolean or null.
    /// </summary>
    /// <param name="value">The string.</param>
    /// <returns>The scalar.</returns>
    public static string Scalar(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Any(char.IsControl)) throw new ArgumentException($"A template string holds no control character: {value}", nameof(value));
        bool quoted = value.Length == 0 || Special().IsMatch(value) || Numeric().IsMatch(value) || Digits().IsMatch(value) || Hexadecimal().IsMatch(value) || Date().IsMatch(value)
            || Reserved.Contains(value, StringComparer.OrdinalIgnoreCase);
        return quoted ? "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'" : value;
    }

    private static void Map(StringBuilder text, YamlMap map, int indent, string? dash)
    {
        bool first = true;
        foreach ((string key, object value) in map)
        {
            string lead = first && dash is not null ? dash : new string(' ', indent);
            first = false;
            Value(text, lead + Scalar(key) + ":", value, indent);
        }
    }

    // A value after "key:": a scalar on the line, a literal block, or a map or a list below it, two spaces in.
    private static void Value(StringBuilder text, string head, object value, int indent)
    {
        switch (value)
        {
            case string multiline when multiline.Contains('\n', StringComparison.Ordinal):
                Block(text, head, multiline, indent);
                break;
            case string scalar:
                text.Append(head).Append(' ').Append(Scalar(scalar)).Append('\n');
                break;
            case YamlMap map:
                text.Append(head).Append('\n');
                Map(text, map, indent + 2, null);
                break;
            case IReadOnlyList<object> list:
                text.Append(head).Append('\n');
                List(text, list, indent + 2);
                break;
        }
    }

    private static void List(StringBuilder text, IReadOnlyList<object> list, int indent)
    {
        string dash = new string(' ', indent) + "- ";
        foreach (object item in list)
        {
            switch (item)
            {
                case YamlMap map:
                    Map(text, map, indent + 2, dash);
                    break;
                case string multiline when multiline.Contains('\n', StringComparison.Ordinal):
                    Block(text, dash.TrimEnd(), multiline, indent);
                    break;
                case string scalar:
                    text.Append(dash).Append(Scalar(scalar)).Append('\n');
                    break;
                default:
                    throw new ArgumentException($"A list holds strings and maps, not {item.GetType().Name}.", nameof(list));
            }
        }
    }

    // A literal block without its final line break ("|-"), each line two spaces in from its key or dash, an empty line empty.
    // A block that starts with a space would need an indentation indicator, and a line's trailing space can't be seen.
    private static void Block(StringBuilder text, string head, string value, int indent)
    {
        string[] lines = value.Split('\n');
        if (value.StartsWith(' ') || value.EndsWith('\n') || lines.Any(line => line.EndsWith(' ') || line.Contains('\t', StringComparison.Ordinal)))
            throw new ArgumentException("A block starts with no space, ends with no line break, and has no tab and no line that ends in a space.", nameof(value));
        text.Append(head).Append(" |-\n");
        foreach (string line in lines)
        {
            if (line.Length > 0) text.Append(' ', indent + 2).Append(line);
            text.Append('\n');
        }
    }

    /// <summary>Formats a whole number as a template's text.</summary>
    /// <param name="value">The number.</param>
    /// <returns>Its invariant text.</returns>
    public static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // Symfony's Escaper::requiresSingleQuoting: whitespace, a quote, ":", braces, brackets, ",", "&", "*", "#", "?", or a
    // leading indicator.
    [GeneratedRegex(@"[\s'"":{}\[\],&*#?]|\A[\-?|<>=!%@`]", RegexOptions.CultureInvariant)]
    private static partial Regex Special();

    // PHP's is_numeric: a sign, digits with a point, an exponent.
    [GeneratedRegex(@"\A[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Numeric();

    [GeneratedRegex(@"\A[0-9]+[_0-9]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Digits();

    [GeneratedRegex(@"\A0x[0-9a-fA-F_]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Hexadecimal();

    [GeneratedRegex(@"\A\d{4}-\d\d?-\d\d?", RegexOptions.CultureInvariant)]
    private static partial Regex Date();
}
