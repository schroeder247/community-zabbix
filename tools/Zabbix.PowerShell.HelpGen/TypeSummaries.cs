// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Xml.Linq;

namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>
/// What a type a command takes or writes is, from the compiler's XML documentation files beside the module: the source
/// parser reads only the module's own sources, while the record a <c>Get-</c> writes is documented in
/// <c>Community.Zabbix.Api.xml</c>, so the help's INPUTS and OUTPUTS read it here. Keyed by the type's full name
/// (<c>Community.Zabbix.ZabbixHost</c>), since two assemblies may document types of one simple name.
/// </summary>
internal static class TypeSummaries
{
    /// <summary>The types' one-line summaries, by full name without generic arity.</summary>
    /// <param name="files">The XML documentation files (<c>&lt;assembly&gt;.xml</c>).</param>
    public static Dictionary<string, string> Load(IEnumerable<string> files)
    {
        var summaries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in files.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            XDocument document;
            try { document = XDocument.Load(file); }
            catch (System.Xml.XmlException) { continue; }
            if (document.Root?.Name != "doc") continue;
            foreach (XElement member in document.Descendants("member"))
            {
                string? id = member.Attribute("name")?.Value;
                if (id is null || !id.StartsWith("T:", StringComparison.Ordinal)) continue;
                string name = id[2..];
                int arity = name.IndexOf('`', StringComparison.Ordinal);
                if (arity >= 0) name = name[..arity];
                if (summaries.ContainsKey(name) || member.Element("summary") is not { } summary) continue;
                string text = CommandSourceParser.PlainText(string.Concat(summary.Nodes()));
                if (text.Length > 0) summaries[name] = ForReader(text);
            }
        }
        return summaries;
    }

    /// <summary>
    /// The summary of the type a command's source names, found as the compiler finds the type: a name written with its
    /// namespace is that type; a bare name is looked up in the command's namespace and then in each enclosing one, and
    /// only then among every documented type of that name, nearest the root namespace first. Two assemblies document a
    /// <c>ZabbixModule</c> (the API's record of a frontend module, and the PowerShell module's import hook) and a
    /// <c>ZabbixAgentSession</c>; the name alone would describe the wrong one on some page.
    /// </summary>
    /// <param name="summaries">The loaded summaries.</param>
    /// <param name="writtenType">The type as the source writes it (<c>global::Community.Zabbix.ZabbixHost[]?</c>, <c>ZabbixAgentSession</c>).</param>
    /// <param name="scope">The namespace of the command's class.</param>
    public static string? Of(IReadOnlyDictionary<string, string> summaries, string writtenType, string scope = "")
    {
        string name = writtenType.Replace("global::", string.Empty, StringComparison.Ordinal);
        int generic = name.IndexOfAny(['<', '[', '?']);
        if (generic >= 0) name = name[..generic];
        string simple = name[(name.LastIndexOf('.') + 1)..];
        if (simple == "ZabbixReference" && Reference(ParameterDoc.DisplayTypeOf(writtenType)) is { } reference) return reference;
        for (string enclosing = scope; ; enclosing = enclosing.Contains('.', StringComparison.Ordinal) ? enclosing[..enclosing.LastIndexOf('.')] : string.Empty)
        {
            if (summaries.TryGetValue(enclosing.Length > 0 ? enclosing + "." + name : name, out string? summary)) return summary;
            if (enclosing.Length == 0) break;
        }
        if (BuiltIn(simple) is { } builtIn) return builtIn;
        string suffix = "." + simple;
        return summaries.Where(entry => entry.Key == simple || entry.Key.EndsWith(suffix, StringComparison.Ordinal))
            .OrderBy(entry => entry.Key.Count(character => character == '.')).ThenBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => entry.Value).FirstOrDefault();
    }

    // ZabbixReference<ZabbixHost>[]: what a reader gives such a parameter, in a shell's words, with the object's type
    // by name. The type's own summary explains the design to the SDK's readers.
    private static string? Reference(string displayType)
    {
        int open = displayType.IndexOf('<', StringComparison.Ordinal);
        int close = displayType.LastIndexOf('>');
        if (open < 0 || close <= open) return null;
        string target = displayType[(open + 1)..close];
        return "A name, an id, or the object itself: a " + target + " that a Get- command wrote.";
    }

    // The engine's and the runtime's own types a command takes or writes, which no file here documents.
    private static string? BuiltIn(string name) => name switch
    {
        "string" => "Text.",
        "long" or "int" => "A number.",
        "bool" => "True or false.",
        "object" or "PSObject" => "Each object as the API answers it.",
        "Hashtable" => "A hashtable.",
        "ScriptBlock" => "A script block.",
        "Version" => "A version number.",
        "SwitchParameter" => "A switch.",
        _ => null,
    };

    // A type's summary is written for the code's readers: the help takes its first sentence, without what it puts in
    // parentheses (an upstream citation, a design reason, a measured case), without what follows a colon (how the type
    // is built), and without the "Represents" a .NET summary opens with.
    private static string ForReader(string text)
    {
        string plain = text;
        for (string previous = string.Empty; previous != plain;)
        {
            previous = plain;
            plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\s*\([^()]*\)", string.Empty);
        }
        int end = plain.IndexOf(". ", StringComparison.Ordinal);
        string sentence = (end > 0 ? plain[..end] : plain).Trim().TrimEnd('.');
        int colon = sentence.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0) sentence = sentence[..colon];
        const string Represents = "Represents ";
        if (sentence.StartsWith(Represents, StringComparison.Ordinal) && sentence.Length > Represents.Length)
            sentence = char.ToUpperInvariant(sentence[Represents.Length]) + sentence[(Represents.Length + 1)..];
        return sentence + ".";
    }
}
