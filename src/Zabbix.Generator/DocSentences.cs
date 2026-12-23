// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.Generator;

/// <summary>
/// The sentence a member is documented with when the description has none of its own: the description carries a
/// sentence written for it where the overlay has one, and otherwise only the extractor's mechanical fallback
/// (<c>Passwd check rules. Wire field passwd_check_rules.</c>), a define (<c>&lt;c&gt;HOST_ENCRYPTION_PSK&lt;/c&gt;.</c>) or a
/// family (<c>&lt;c&gt;PASSWD_CHECK_*&lt;/c&gt; (&lt;c&gt;defines.inc.php&lt;/c&gt;).</c>). Those read as a sentence made
/// of the member's own C# words with the wire or define beside it: <c>The password check rules
/// (&lt;c&gt;passwd_check_rules&lt;/c&gt;).</c> <see cref="IsFallback(string?)"/> tells the two apart, for the ratchet
/// <c>GeneratedApiTests</c> keeps on how many members still lack a sentence of their own.
/// </summary>
internal static class DocSentences
{
    private static readonly Regex s_mechanicalField = new(@"^([^.]*\. )?Wire field (<c>)?[^ <]+(</c>)?\.$", RegexOptions.CultureInvariant);

    private static readonly Regex s_defineOnly = new(@"^<c>[A-Z0-9_]+</c>\.$", RegexOptions.CultureInvariant);

    private static readonly Regex s_familyOnly = new(@"^<c>[A-Z0-9_:]+_\*</c> \(<c>defines\.inc\.php</c>\)\.$", RegexOptions.CultureInvariant);

    /// <summary>Whether <paramref name="summary"/> is absent or one of the extractor's mechanical fallbacks.</summary>
    /// <param name="summary">The description's sentence.</param>
    public static bool IsFallback(string? summary)
        => string.IsNullOrWhiteSpace(summary) || s_mechanicalField.IsMatch(summary!) || s_defineOnly.IsMatch(summary!) || s_familyOnly.IsMatch(summary!);

    /// <summary>A field's documentation: its own sentence, or <c>The {words} (&lt;c&gt;{wire}&lt;/c&gt;).</c></summary>
    /// <param name="summary">The description's sentence.</param>
    /// <param name="member">The C# member name.</param>
    /// <param name="wire">The wire name.</param>
    public static string Field(string? summary, string member, string wire)
    {
        string generated = "The " + Words(member) + " (<c>" + wire + "</c>).";
        if (IsFallback(summary)) return generated;
        // a sentence of its own that still carries the mechanical "Wire field x." (a default appended to it): the phrase goes
        string rest = s_wirePhrase.Replace(summary!, string.Empty).Trim();
        return rest.Length == 0 ? generated : rest.StartsWith("Left out", StringComparison.Ordinal) ? generated + " " + rest : rest;
    }

    /// <summary>A field's own sentence with the mechanical <c>Wire field x.</c> taken out, or empty when it has none.</summary>
    /// <param name="summary">The description's sentence.</param>
    public static string OwnSentence(string? summary)
        => IsFallback(summary) ? string.Empty : s_wirePhrase.Replace(summary!, string.Empty).Trim();

    private static readonly Regex s_wirePhrase = new(@"Wire field (<c>)?[^ <]+(</c>)?( on [^.]*)?\.\s*", RegexOptions.CultureInvariant);

    /// <summary>An enum member's documentation: its own sentence, or <c>{Words} (&lt;c&gt;{DEFINE}&lt;/c&gt;).</c></summary>
    /// <param name="summary">The description's sentence.</param>
    /// <param name="member">The C# member name.</param>
    /// <param name="define">The define, when the source names one.</param>
    /// <param name="value">The wire value.</param>
    public static string Member(string? summary, string member, string? define, long value)
    {
        if (!IsFallback(summary)) return summary!;
        string words = Words(member);
        string sentence = char.ToUpperInvariant(words[0]) + words.Substring(1);
        return sentence + " (" + (define is not null ? "<c>" + define + "</c>, " : string.Empty) + value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " on the wire).";
    }

    /// <summary>An enum's documentation: its own sentence, or <c>The {words} values: &lt;c&gt;{FAMILY}_*&lt;/c&gt; in &lt;c&gt;defines.inc.php&lt;/c&gt;.</c></summary>
    /// <param name="summary">The description's sentence.</param>
    /// <param name="name">The enum's C# name, without its <c>Zabbix</c> prefix.</param>
    /// <param name="family">The define family.</param>
    /// <param name="flags">Whether the values combine.</param>
    public static string Enum(string? summary, string name, string family, bool flags)
        => IsFallback(summary)
            ? (flags ? "A set of " : "The ") + Words(name) + (flags ? " bits" : " values") + ": <c>" + family + "_*</c> in <c>defines.inc.php</c>."
            : summary!;

    /// <summary>
    /// <c>PasswordCheckRules</c> → <c>password check rules</c>, <c>HostId</c> → <c>host ID</c>, <c>TlsPsk</c> → <c>TLS PSK</c>,
    /// <c>IPRange</c> → <c>IP range</c>: a two-letter acronym in capitals is one word.
    /// </summary>
    /// <param name="pascal">A C# name.</param>
    public static string Words(string pascal)
    {
        string name = pascal.TrimStart('@');
        var words = new List<string>();
        int start = 0;
        for (int i = 1; i <= name.Length; i++)
        {
            // a word starts at a capital, unless it continues a run of capitals that the next capital ends (IPRange: IP,
            // Range), and at the first digit after a letter
            bool starts = i == name.Length
                || (char.IsUpper(name[i]) && (!char.IsUpper(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                || (char.IsDigit(name[i]) && !char.IsDigit(name[i - 1]));
            if (!starts) continue;
            words.Add(name.Substring(start, i - start));
            start = i;
        }
        return string.Join(" ", words.Select(Render));
    }

    private static readonly HashSet<string> s_acronyms = new(StringComparer.Ordinal)
    {
        "Id", "Ids", "Tls", "Psk", "Ip", "Dns", "Url", "Uri", "Api", "Http", "Https", "Snmp", "Ssl", "Ldap", "Saml", "Mfa", "Jmx", "Ipmi", "Oid", "Lld", "Sla", "Sli", "Gui", "Smtp", "Json", "Xml", "Ssh",
    };

    private static string Render(string word)
        => s_acronyms.Contains(word) ? (word == "Ids" ? "IDs" : word.ToUpperInvariant())
            : word.Length > 1 && word.All(char.IsUpper) ? word
            : ToLowerAscii(word);

    private static string ToLowerAscii(string text) => new([.. text.Select(c => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c)]);
}
