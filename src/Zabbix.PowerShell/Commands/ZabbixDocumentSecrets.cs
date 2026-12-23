// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Finds the plaintext secrets of a configuration document in any of its formats: what <c>Export-ZbxConfiguration</c>,
/// <c>Export-ZbxAgentHost</c> and <c>Compare-ZbxConfiguration</c> redact, and what <c>Test-ZbxConfiguration</c> counts; and
/// the secrets a redaction left as its placeholder, which <c>Import-ZbxConfiguration</c> refuses. A JSON document is the
/// SDK's (<see cref="ZabbixConfigurationDocument"/> finds and redacts its secrets); XML and YAML are the module's edge, read
/// here for the same fields (<see cref="ZabbixConfigurationDocument.SecretFields"/>) and values
/// (<see cref="ZabbixConfigurationDocument.IsPlaintextSecret(string?)"/>).
/// </summary>
/// <remarks>
/// <para>
/// A document is read, never matched as text: XML with <see cref="XDocument"/>. A secret's value goes whole wherever the
/// field is and however it is written, and the rest of the document is kept as written. A value that is null or empty is
/// not a finding: an unset secret discloses nothing; nor is one that is a user or LLD macro, whose value is kept apart; nor
/// the placeholder a redaction wrote, which is counted apart.
/// </para>
/// <para>
/// The module carries no YAML parser, so YAML is read by its block structure (<see cref="Yaml"/>), which is how Symfony's
/// dumper writes an export: a value written on its key's line owns every line below it indented deeper than the key, so a
/// block scalar (<c>password: |-</c>) or a multi-line quoted scalar goes whole, and the lines of another key's value are
/// never read as keys. What that structure cannot bound is refused rather than guessed: a secret field inside a flow
/// collection (<c>{password: x}</c>), or one whose value is an alias of a node elsewhere.
/// </para>
/// </remarks>
internal static class ZabbixDocumentSecrets
{
    private const string Placeholder = "***REDACTED***";

    /// <summary>The field names a secret is written under: the SDK's, which its JSON redaction reads.</summary>
    internal static IReadOnlySet<string> Fields => ZabbixConfigurationDocument.SecretFields;

    // A secret field's key anywhere in a YAML flow collection, bare or quoted (a longer name first, so ipmi_password is
    // not read as password).
    private static readonly Regex s_flowSecretKey = new(
        "(?<![\\w-])[\"']?(?:" + string.Join('|', Fields.OrderByDescending(field => field.Length).Select(Regex.Escape)) + ")[\"']?[ \\t]*:",
        RegexOptions.CultureInvariant);

    /// <summary>Redacts every plaintext secret in <paramref name="text"/> and counts them.</summary>
    /// <param name="text">The document.</param>
    /// <param name="format">Its wire format: <c>xml</c>, <c>yaml</c>, else JSON (a JSON diff too).</param>
    /// <returns>The document with each secret's value replaced (<paramref name="text"/> itself when it has none), and how many there were.</returns>
    /// <exception cref="InvalidDataException">
    /// The document cannot be read as <paramref name="format"/>, or it is YAML that holds a secret its block structure cannot
    /// bound: nothing was redacted, so nothing of it may be written.
    /// </exception>
    public static (string Text, int Count) Redact(string text, string format)
    {
        ArgumentNullException.ThrowIfNull(text);
        (string redacted, int count, _) = Find(text, format, write: true);
        return (redacted, count);
    }

    /// <summary>
    /// How many plaintext secrets <paramref name="text"/> carries; 0 when it cannot be read as <paramref name="format"/>. A
    /// YAML secret inside a flow collection counts, though <see cref="Redact"/> refuses it.
    /// </summary>
    /// <param name="text">The document.</param>
    /// <param name="format">Its wire format, as <see cref="Redact"/> takes it.</param>
    public static int Count(string text, string format)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return Find(text, format, write: false).Count;
        }
        catch (InvalidDataException)
        {
            return 0;
        }
    }

    /// <summary>
    /// How many secrets <paramref name="text"/> holds as the placeholder a redaction writes (<c>***REDACTED***</c>: this
    /// module's, in any format, or the SDK's); 0 when it cannot be read as <paramref name="format"/>.
    /// </summary>
    /// <param name="text">The document.</param>
    /// <param name="format">Its wire format, as <see cref="Redact"/> takes it.</param>
    public static int Redacted(string text, string format)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return Find(text, format, write: false).Redacted;
        }
        catch (InvalidDataException)
        {
            return 0;
        }
    }

    private static (string Text, int Count, int Redacted) Find(string text, string format, bool write)
        => string.Equals(format, "xml", StringComparison.OrdinalIgnoreCase) ? Xml(text, write)
            : string.Equals(format, "yaml", StringComparison.OrdinalIgnoreCase) ? Yaml(text, write)
            : Json(text, write);

    // The SDK's document: each secret's value token, from the reader's own positions, spliced out of the text.
    private static (string Text, int Count, int Redacted) Json(string text, bool write)
    {
        ZabbixConfigurationDocument document;
        try
        {
            document = ZabbixConfigurationDocument.Parse(text);
        }
        catch (JsonException failure)
        {
            throw new InvalidDataException("The document cannot be read as JSON, so its secrets cannot be found: " + failure.Message, failure);
        }
        if (!write || document.SecretCount == 0) return (text, document.SecretCount, document.RedactedSecretCount);
        return (document.Redact().ToString(), document.SecretCount, document.RedactedSecretCount);
    }

    // Each outermost secret element with any content, its content replaced; the document written back with its
    // declaration and the whitespace it was read with.
    private static (string Text, int Count, int Redacted) Xml(string text, bool write)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(text, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException failure)
        {
            throw new InvalidDataException("The document cannot be read as XML, so its secrets cannot be found: " + failure.Message, failure);
        }
        // A pair whose name says its value is a secret (a webhook's token, a header, a text macro).
        List<XElement> named = [.. document.Descendants("value").Where(element => !element.HasElements && PairName(element) is { } name && ZabbixConfigurationDocument.IsPlaintextSecret(name, element.Value))];
        XElement[] outermost = [.. document.Descendants().Where(element => IsSecret(element) && !element.Ancestors().Any(IsSecret))];
        List<XElement> secrets = [.. outermost.Where(element => element.HasElements || ZabbixConfigurationDocument.IsPlaintextSecret(element.Value)), .. named];
        int redacted = outermost.Count(element => !element.HasElements && element.Value == Placeholder)
            + document.Descendants("value").Count(element => element.Value == Placeholder && PairName(element) is not null);
        if (!write || secrets.Count == 0) return (text, secrets.Count, redacted);

        foreach (XElement secret in secrets) secret.ReplaceNodes(Placeholder);
        var written = new StringBuilder(text.Length);
        written.Append(document.Declaration?.ToString());
        // A carriage return in a value is written as a character reference, so it reads back as itself.
        using (var writer = XmlWriter.Create(written, new XmlWriterSettings { OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.Entitize }))
            document.Save(writer);
        return (written.ToString(), secrets.Count, redacted);

        static bool IsSecret(XElement element) => Fields.Contains(element.Name.LocalName);
        static string? PairName(XElement value) => (value.Parent?.Element("name") ?? value.Parent?.Element("macro"))?.Value;
    }

    // YAML by its block structure. A node line is a mapping entry (key: value, after any sequence dashes), a sequence
    // entry (- value) or a bare value. A value written on its line (a scalar of any style, a flow collection, an alias)
    // owns the lines after it indented deeper than its key or dash, and the blank and comment lines among them: a block
    // scalar, a multi-line quoted or plain scalar and a multi-line flow collection are each one value, whose lines are
    // never read as keys. A value not written on its line is the nested node below, read line by line, except a
    // secret's, which goes whole with the lines it owns (and a sequence written at the secret's own column).
    private static (string Text, int Count, int Redacted) Yaml(string text, bool write)
    {
        string[] lines = text.Split('\n');
        List<(int Line, int End, string Replacement)> redactions = [];
        int count = 0;
        int redacted = 0;
        var pairs = new SortedDictionary<int, string>();                  // by column: the name of the pair being read there
        for (int index = 0; index < lines.Length;)
        {
            if (!TryReadYamlLine(lines[index], out YamlLine node))
            {
                index++;
                continue;
            }
            // What was read deeper is over, and a new sequence entry starts a new pair.
            int first = Indent(lines[index]);
            foreach (int column in pairs.Keys.Where(column => column > node.Column || (first < node.Column && column == node.Column)).ToArray()) pairs.Remove(column);
            if (node.Key is "name" or "macro") pairs[node.Column] = Unquoted(node.Value);
            string? pair = node.Key == "value" ? pairs.GetValueOrDefault(node.Column) : null;
            if (pair is not null && Unquoted(node.Value) == Placeholder) redacted++;
            // A value on the lines below its key is a secret when its name says so: there is no text here to tell a reference by.
            bool secret = node.Key is not null && (Fields.Contains(node.Key)
                || (pair is not null && node.Value.Length > 0 && ZabbixConfigurationDocument.IsPlaintextSecret(pair, IsBlockIndicator(node.Value) ? "|" : Unquoted(node.Value))));
            bool nested = node.Value.Length == 0;
            if (!secret && nested)
            {
                index++;
                continue;
            }
            int end = Owned(lines, index, node.Column, sequenceAtColumn: secret && nested);
            if (!secret)
            {
                // Another field's flow collection: a secret inside it has no line of its own to redact.
                int inside = node.Value[0] is '{' or '[' ? s_flowSecretKey.Count(Joined(lines, index, end, node.ValueStart)) : 0;
                if (inside > 0 && write) throw Unbounded(index, "inside a flow collection ({…} or […])");
                count += inside;
                index = end;
                continue;
            }
            if (node.Value[0] == '*' && write) throw Unbounded(index, "whose value is an alias of a node elsewhere");
            // A block scalar's or a nested node's value is the lines it owns; any other is on its line, and may go on.
            bool inline = !nested && !IsBlockIndicator(node.Value);
            bool continued = HasContent(lines, index + 1, end);
            bool content = continued || (inline && !IsNullOrEmptyScalar(node.Value) && ZabbixConfigurationDocument.IsPlaintextSecret(Unquoted(node.Value)));
            if (inline && !continued && Unquoted(node.Value) == Placeholder) redacted++;
            if (content)
            {
                count++;
                string line = lines[index];
                redactions.Add((index, end, line[..node.ValueStart] + " '" + Placeholder + "'" + (line.EndsWith('\r') ? "\r" : string.Empty)));
            }
            index = end;
        }
        if (!write || redactions.Count == 0) return (text, count, redacted);

        var kept = new List<string>(lines.Length);
        int next = 0;
        foreach ((int line, int end, string replacement) in redactions)
        {
            kept.AddRange(lines.AsSpan(next, line - next));
            kept.Add(replacement);
            next = end;
        }
        kept.AddRange(lines.AsSpan(next));
        return (string.Join('\n', kept), count, redacted);
    }

    private static InvalidDataException Unbounded(int index, string where)
        => new(string.Create(CultureInfo.InvariantCulture,
            $"Line {index + 1} holds a secret field {where}, which the module cannot redact: it redacts YAML written in block style, as Zabbix writes it. Convert the document, or pass -Unredacted to take it as it is."));

    // One node line of a YAML document: the column its value's lines are indented past (its key's, or its last dash's),
    // its key when it is a mapping entry, where its value starts on the line, and that value without its node properties
    // (an anchor, a tag) and its comment.
    private readonly record struct YamlLine(int Column, string? Key, int ValueStart, string Value);

    private static bool TryReadYamlLine(string line, out YamlLine node)
    {
        node = default;
        string content = line.EndsWith('\r') ? line[..^1] : line;
        int position = Indent(content);
        if (position == content.Length || content[position] == '#') return false;
        if (position == 0 && (content[0] == '%' || IsMarker(content, "---") || IsMarker(content, "..."))) return false;
        int column = position;
        while (position < content.Length && content[position] == '-' && (position + 1 == content.Length || content[position + 1] is ' ' or '\t'))
        {
            column = position;
            position++;
            while (position < content.Length && content[position] is ' ' or '\t') position++;
        }
        node = TryReadKey(content, position, out string? key, out int valueStart)
            ? new(position, key, valueStart, InlineValue(content, valueStart))
            : new(column, null, position, InlineValue(content, position));
        return true;
    }

    // A mapping key at start: plain (up to a colon followed by a space or the line's end) or quoted, then its colon.
    private static bool TryReadKey(string content, int start, [NotNullWhen(true)] out string? key, out int valueStart)
    {
        key = null;
        valueStart = start;
        if (start >= content.Length) return false;
        if (content[start] is '\'' or '"')
        {
            int close = QuotedEnd(content, start);
            if (close < 0) return false;
            int colon = close;
            while (colon < content.Length && content[colon] is ' ' or '\t') colon++;
            if (colon == content.Length || content[colon] != ':') return false;
            key = content[(start + 1)..(close - 1)];
            valueStart = colon + 1;
            return true;
        }
        if (content[start] is '[' or ']' or '{' or '}' or ',' or '|' or '>' or '&' or '!' or '*' or '@' or '`' or '%') return false;
        for (int at = start; at < content.Length; at++)
        {
            if (content[at] == '#' && at > 0 && content[at - 1] is ' ' or '\t') return false;
            if (content[at] != ':' || (at + 1 < content.Length && content[at + 1] is not (' ' or '\t'))) continue;
            key = content[start..at].TrimEnd(' ', '\t');
            valueStart = at + 1;
            return key.Length > 0;
        }
        return false;
    }

    // The value as written on its line: node properties and a trailing comment dropped, and a quoted scalar closed on
    // the line kept to its closing quote.
    private static string InlineValue(string content, int start)
    {
        string value = content[start..].Trim();
        while (value.Length > 0 && value[0] is '&' or '!')
        {
            int space = value.IndexOfAny([' ', '\t']);
            value = space < 0 ? string.Empty : value[space..].TrimStart();
        }
        if (value.Length == 0) return value;
        if (value[0] is '\'' or '"') return QuotedEnd(value, 0) is > 0 and int close ? value[..close] : value;
        for (int at = 0; at < value.Length; at++)
            if (value[at] == '#' && (at == 0 || value[at - 1] is ' ' or '\t')) return value[..at].TrimEnd();
        return value;
    }

    // Just past the quoted scalar that starts at start, or -1 when it does not close on the line.
    private static int QuotedEnd(string content, int start)
    {
        char quote = content[start];
        for (int at = start + 1; at < content.Length; at++)
        {
            if (quote == '"' && content[at] == '\\')
            {
                at++;
                continue;
            }
            if (content[at] != quote) continue;
            if (quote == '\'' && at + 1 < content.Length && content[at + 1] == '\'')
            {
                at++;
                continue;
            }
            return at + 1;
        }
        return -1;
    }

    // Just past the lines the value at index owns: every line indented deeper than column, whatever it holds (a
    // block scalar's line that starts with # is the value's), and the blank lines and shallower comment lines among them
    // (not after them); with sequenceAtColumn, also a sequence's entries written at the column itself.
    private static int Owned(string[] lines, int index, int column, bool sequenceAtColumn)
    {
        int end = index + 1;
        for (int next = index + 1; next < lines.Length; next++)
        {
            string line = lines[next];
            if (string.IsNullOrWhiteSpace(line)) continue;
            int indent = Indent(line);
            bool entry = line[indent] == '-' && (indent + 1 == line.Length || line[indent + 1] is ' ' or '\t' or '\r');
            if (indent > column || (sequenceAtColumn && indent == column && entry)) end = next + 1;
            else if (line[indent] != '#') break;
        }
        return end;
    }

    private static bool HasContent(string[] lines, int from, int end)
    {
        for (int at = from; at < end; at++)
            if (!string.IsNullOrWhiteSpace(lines[at])) return true;
        return false;
    }

    private static string Joined(string[] lines, int index, int end, int valueStart)
        => string.Join('\n', lines.Skip(index + 1).Take(end - index - 1).Prepend(lines[index][valueStart..]));

    private static int Indent(string line)
    {
        int indent = 0;
        while (indent < line.Length && line[indent] == ' ') indent++;
        return indent;
    }

    private static bool IsMarker(string content, string marker)
        => content.StartsWith(marker, StringComparison.Ordinal) && (content.Length == marker.Length || content[marker.Length] is ' ' or '\t');

    // A literal or folded block scalar's header: | or >, with an indentation and a chomping indicator.
    private static bool IsBlockIndicator(string value)
        => value.Length > 0 && value[0] is '|' or '>' && value.AsSpan(1).TrimStart("+-0123456789").IsEmpty;

    private static bool IsNullOrEmptyScalar(string value) => value is "''" or "\"\"" or "~" or "null" or "Null" or "NULL";

    // A scalar written on its line, without its quotes: a single-quoted one's '' read as '; a double-quoted one as it is
    // between them, which is all a user macro needs; a plain one as it is.
    private static string Unquoted(string value)
        => value.Length >= 2 && value[0] == '\'' && value[^1] == '\'' ? value[1..^1].Replace("''", "'", StringComparison.Ordinal)
            : value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1]
            : value;
}
