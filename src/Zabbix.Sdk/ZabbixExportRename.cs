// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Community.Zabbix;

/// <summary>
/// Renames a host or a template of a <c>configuration.export</c> document, through the document's structure rather than
/// its text: the object's own technical and visible name, every reference to it (a graph item's or a widget's
/// <c>host</c>, the <c>/name/key</c> of a trigger expression, a calculated item's formula and an event name's expression
/// macro), and, for a template, every UUID but the groups' (the import
/// matches a template and its parts by UUID before name, so a copy that kept them would be taken for the source). A name
/// is a JSON string value, so a quote or a backslash in it is the serializer's to escape.
/// </summary>
internal static class ZabbixExportRename
{
    /// <summary>The document with its <paramref name="collection"/> object named <paramref name="oldName"/> renamed to <paramref name="newName"/>.</summary>
    /// <param name="document">The <c>configuration.export</c> answer (JSON).</param>
    /// <param name="collection"><c>hosts</c> or <c>templates</c>.</param>
    /// <param name="nameMember">The object's technical-name member: <c>host</c> or <c>template</c>.</param>
    /// <param name="oldName">The object's technical name.</param>
    /// <param name="newName">The copy's technical and visible name.</param>
    /// <exception cref="InvalidDataException">The document holds no <paramref name="collection"/> object named <paramref name="oldName"/>.</exception>
    public static string Rename(string document, string collection, string nameMember, string oldName, string newName)
    {
        JsonObject export = (JsonNode.Parse(document) as JsonObject)?["zabbix_export"] as JsonObject
            ?? throw new InvalidDataException("The document has no zabbix_export root: it is not a configuration export.");
        JsonObject target = (export[collection] as JsonArray)?.OfType<JsonObject>()
                .SingleOrDefault(candidate => candidate[nameMember] is JsonValue name && name.TryGetValue(out string? text) && text == oldName)
            ?? throw new InvalidDataException($"The document holds no single {collection[..^1]} named '{oldName}'.");
        bool renewIds = nameMember == "template";
        foreach ((string member, JsonNode? value) in export.ToArray())
        {
            if (member is "version" or "host_groups" or "template_groups") continue;
            Retarget(value, oldName, newName, renewIds);
        }
        target[nameMember] = newName;
        target["name"] = newName;
        return export.Root.ToJsonString();
    }

    /// <summary>
    /// <paramref name="expression"/> with each item query of host <paramref name="oldName"/> (<c>/oldName/key</c>) naming
    /// <paramref name="newName"/> instead. An item query is a function's parameter (the expression syntax, 7.0–8.0): it
    /// starts right after <c>(</c> or <c>,</c> and any white space, outside a string constant. The same text elsewhere is
    /// left as it is: in a string constant, in an item key's parameters (<c>vfs.file.exists[/etc/oldName/x.conf]</c>) and
    /// in a query's filter (<c>?[group="x"]</c>), so a renamed trigger still names its items' keys.
    /// </summary>
    /// <param name="expression">A trigger expression, a recovery expression or a calculated item's formula.</param>
    /// <param name="oldName">The host's technical name.</param>
    /// <param name="newName">The new technical name.</param>
    internal static string RenameInExpression(string expression, string oldName, string newName)
    {
        string query = "/" + oldName + "/";
        var renamed = new StringBuilder(expression.Length);
        bool parameter = false;                                        // right after "(" or ",", where an item query starts
        for (int at = 0; at < expression.Length; at++)
        {
            char c = expression[at];
            if (c == '"')
            {
                // A string constant, a backslash escaping the character after it.
                int end = at + 1;
                while (end < expression.Length && expression[end] != '"') end += expression[end] == '\\' ? 2 : 1;
                end = Math.Min(end + 1, expression.Length);
                renamed.Append(expression, at, end - at);
                at = end - 1;
                parameter = false;
            }
            else if (c == '[')
            {
                // An item key's parameters, or a query's filter after "?": copied whole.
                int end = at > 0 && expression[at - 1] == '?' ? FilterEnd(expression, at) : KeyParametersEnd(expression, at);
                renamed.Append(expression, at, end - at);
                at = end - 1;
                parameter = false;
            }
            else if (c == '/' && parameter && string.CompareOrdinal(expression, at, query, 0, query.Length) == 0)
            {
                renamed.Append('/').Append(newName).Append('/');
                at += query.Length - 1;
                parameter = false;
            }
            else
            {
                renamed.Append(c);
                if (c is '(' or ',') parameter = true;
                else if (!char.IsWhiteSpace(c)) parameter = false;
            }
        }
        return renamed.ToString();
    }

    /// <summary>
    /// <paramref name="text"/> with the item queries of host <paramref name="oldName"/> renamed inside its expression macros
    /// (<c>{?last(/oldName/key)}</c>), and the text around them as it is.
    /// </summary>
    /// <param name="text">A trigger's event name.</param>
    /// <param name="oldName">The host's technical name.</param>
    /// <param name="newName">The new technical name.</param>
    internal static string RenameInExpressionMacros(string text, string oldName, string newName)
    {
        var renamed = new StringBuilder(text.Length);
        int copied = 0;
        for (int start = text.IndexOf("{?", StringComparison.Ordinal); start >= 0; start = text.IndexOf("{?", copied, StringComparison.Ordinal))
        {
            int end = MacroEnd(text, start);
            renamed.Append(text, copied, start - copied).Append("{?").Append(RenameInExpression(text[(start + 2)..end], oldName, newName));
            copied = end;
        }
        return renamed.Append(text, copied, text.Length - copied).ToString();
    }

    // The "}" that closes the expression macro opened at start, past its string constants, its keys' parameters and the
    // macros inside it; the text's end when nothing closes it.
    private static int MacroEnd(string text, int start)
    {
        int depth = 0;
        for (int at = start + 2; at < text.Length; at++)
        {
            switch (text[at])
            {
                case '"':
                    at++;
                    while (at < text.Length && text[at] != '"') at += text[at] == '\\' ? 2 : 1;
                    break;
                case '[' when text[at - 1] != '?':
                    at = KeyParametersEnd(text, at) - 1;
                    break;
                case '{':
                    depth++;
                    break;
                case '}' when depth-- == 0:
                    return at;
            }
        }
        return text.Length;
    }

    // Just past the "]" that closes the item key parameters opened at start: parameters separated by commas, each quoted
    // (a backslash before a quote escapes it), an array of parameters in brackets, or unquoted up to a comma or a "]".
    private static int KeyParametersEnd(string expression, int start)
    {
        int depth = 0;
        bool parameterStart = true;
        for (int at = start; at < expression.Length; at++)
        {
            char c = expression[at];
            if (parameterStart && c == ' ') continue;
            if (parameterStart && c == '"')
            {
                at++;
                while (at < expression.Length && expression[at] != '"') at += expression[at] == '\\' && at + 1 < expression.Length && expression[at + 1] == '"' ? 2 : 1;
                parameterStart = false;
                continue;
            }
            if (c == '[' && parameterStart)
            {
                depth++;
                parameterStart = true;
                continue;
            }
            parameterStart = c == ',';
            if (c == ']' && --depth == 0) return at + 1;
        }
        return expression.Length;
    }

    // Just past the "]" that closes the filter opened at start, its string constants read as an expression's.
    private static int FilterEnd(string expression, int start)
    {
        for (int at = start + 1; at < expression.Length; at++)
        {
            if (expression[at] == '"')
            {
                at++;
                while (at < expression.Length && expression[at] != '"') at += expression[at] == '\\' ? 2 : 1;
            }
            else if (expression[at] == ']')
            {
                return at + 1;
            }
        }
        return expression.Length;
    }

    private static void Retarget(JsonNode? node, string oldName, string newName, bool renewIds)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (JsonNode? item in array) Retarget(item, oldName, newName, renewIds);
                break;
            case JsonObject value:
                // An item's params are a formula when it is calculated, and a script, a query or an address otherwise.
                bool calculated = value["type"] is JsonValue type && type.TryGetValue(out string? kind) && kind == "CALCULATED";
                foreach ((string member, JsonNode? child) in value.ToArray())
                {
                    if (child is JsonValue scalar && scalar.TryGetValue(out string? text))
                    {
                        if (member == "host" && text == oldName) value[member] = newName;
                        else if (member == "uuid" && renewIds) value[member] = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
                        // A trigger expression and a calculated item's formula name an item's host as "/<technical name>/<key>".
                        else if (member is "expression" or "recovery_expression" || (member == "params" && calculated)) value[member] = RenameInExpression(text, oldName, newName);
                        else if (member == "event_name") value[member] = RenameInExpressionMacros(text, oldName, newName);
                    }
                    else
                    {
                        Retarget(child, oldName, newName, renewIds);
                    }
                }
                break;
        }
    }
}
