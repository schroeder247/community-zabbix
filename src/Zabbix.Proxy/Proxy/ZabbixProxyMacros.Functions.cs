// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Community.Zabbix.Proxy;

/// <content>The macro functions, <c>{{$MACRO}.function(arguments)}</c>.</content>
internal sealed partial class ZabbixProxyMacros
{
    // {{MACRO}.name(arguments)}: the end is past the whole expression when it reads as one, whether or not it has a value.
    private bool TryFunction(string text, int open, ZabbixProxyConfigurationHost host, [NotNullWhen(true)] out string? value, out int end)
    {
        value = null;
        end = 0;
        if (open + 1 >= text.Length || text[open + 1] != '{') return false;
        bool defined = TryMacro(text, open + 1, host, out string? inner, out int at);
        if (at == 0 || at >= text.Length || text[at] != '.') return false;
        int start = ++at;
        while (at < text.Length && char.IsAsciiLetterLower(text[at])) at++;
        if (at == start || at == text.Length || text[at] != '(') return false;
        string function = text[start..at++];
        if (!TryArguments(text, ref at, out List<string>? arguments) || at >= text.Length || text[at] != '}') return false;
        end = at + 1;
        if (!defined || inner is null) return false;
        value = Apply(function, inner, arguments) ?? Unknown;
        return true;
    }

    // Past the closing bracket: arguments between commas, quoted or not, the spaces before each not of it.
    private static bool TryArguments(string text, ref int at, [NotNullWhen(true)] out List<string>? arguments)
    {
        arguments = null;
        var read = new List<string>();
        while (true)
        {
            at = SkipSpaces(text, at);
            if (at >= text.Length) return false;
            if (text[at] == '"')
            {
                if (!TryQuoted(text, ref at, out string? quoted)) return false;
                read.Add(quoted);
                at = SkipSpaces(text, at);
            }
            else
            {
                int stop = text.AsSpan(at).IndexOfAny(',', ')');
                if (stop < 0) return false;
                read.Add(text.Substring(at, stop));
                at += stop;
            }
            if (at >= text.Length || text[at] is not (',' or ')')) return false;
            if (text[at++] == ')') break;
        }
        if (read is [""]) read.Clear();                                                       // () is no argument
        arguments = read;
        return true;
    }

    // Null for a function that isn't one, that has other arguments than it takes, or that cannot read the value.
    private string? Apply(string function, string value, List<string> arguments) => (function, arguments.Count) switch
    {
        ("btoa", 0) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)),
        ("uppercase", 0) => string.Create(value.Length, value, static (to, from) => Case(from, to, upper: true)),
        ("lowercase", 0) => string.Create(value.Length, value, static (to, from) => Case(from, to, upper: false)),
        ("htmlencode", 0) => value.Replace("&", "&amp;", Text).Replace("<", "&lt;", Text).Replace(">", "&gt;", Text).Replace("\"", "&quot;", Text).Replace("'", "&#39;", Text),
        ("htmldecode", 0) => value.Replace("&lt;", "<", Text).Replace("&gt;", ">", Text).Replace("&quot;", "\"", Text).Replace("&#39;", "'", Text).Replace("&amp;", "&", Text),
        ("urlencode", 0) => Uri.EscapeDataString(value),
        ("urldecode", 0) => UrlDecode(value),
        ("fmttime", 1 or 2) => FormatTime(value, arguments, time.GetUtcNow(), time.LocalTimeZone),
        ("fmtnum", 1) => FormatNumber(value, arguments[0]),
        ("regsub", 2) => Substitute(value, arguments[0], arguments[1], RegexOptions.None),
        ("iregsub", 2) => Substitute(value, arguments[0], arguments[1], RegexOptions.IgnoreCase),
        ("regrepl", >= 2) when arguments.Count % 2 == 0 => ReplaceAll(value, arguments),
        ("tr", 2) => Translate(value, arguments[0], arguments[1]),
        _ => null,
    };

    // Letters outside ASCII keep their case, as the C library's toupper leaves UTF-8's bytes.
    private static void Case(string from, Span<char> to, bool upper)
    {
        for (int i = 0; i < from.Length; i++) to[i] = upper ? char.IsAsciiLetterLower(from[i]) ? (char)(from[i] - 32) : from[i] : char.IsAsciiLetterUpper(from[i]) ? (char)(from[i] + 32) : from[i];
    }

    // A value with a % that no two hex digits follow is not an encoded one, and stays as it is.
    private static string UrlDecode(string value)
    {
        for (int at = value.IndexOf('%', Text); at >= 0; at = value.IndexOf('%', at + 1))
            if (at + 2 >= value.Length || !char.IsAsciiHexDigit(value[at + 1]) || !char.IsAsciiHexDigit(value[at + 2])) return value;
        return WebUtility.UrlDecode(value);
    }

    // printf's %.*f of a number with a point or an exponent; a whole number stays as it is, whatever the digits.
    private static string? FormatNumber(string value, string digits)
    {
        if (value.Length > 0 && value.All(char.IsAsciiDigit)) return value;
        if (!double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number)
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int places) || places > 20)
            return null;
        // C rounds an exact half to the even digit where .NET rounds it away from zero; enough digits show whether it is one.
        string exact = number.ToString("F100", CultureInfo.InvariantCulture);
        int cut = exact.IndexOf('.', Text) + 1 + places;
        char last = places == 0 ? exact[cut - 2] : exact[cut - 1];
        bool half = exact[cut] == '5' && exact.AsSpan(cut + 1).IndexOfAnyExcept('0') < 0;
        return half && (last - '0') % 2 == 0 ? exact[..(places == 0 ? cut - 1 : cut)] : number.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    private static string? Substitute(string value, string pattern, string output, RegexOptions options)
    {
        if (Pattern(pattern, options) is not { } regex) return null;
        try { return regex.Match(value) is { Success: true } match ? output.Length == 0 ? value : Expand(output, match) : string.Empty; }
        catch (RegexMatchTimeoutException) { return null; }
    }

    private static string? ReplaceAll(string value, List<string> arguments)
    {
        for (int i = 0; i < arguments.Count; i += 2)
        {
            if (Pattern(arguments[i], RegexOptions.None) is not { } regex) return null;
            string output = arguments[i + 1];
            try { value = regex.Replace(value, match => Expand(output, match)); }
            catch (RegexMatchTimeoutException) { return null; }
        }
        return value;
    }

    // \0 is the match, \1 to \9 its groups; one that matched nothing is empty.
    private static string Expand(string output, Match match)
    {
        var expanded = new StringBuilder(output.Length);
        for (int i = 0; i < output.Length; i++)
        {
            if (output[i] == '\\' && i + 1 < output.Length && char.IsAsciiDigit(output[i + 1])) _ = expanded.Append(match.Groups[output[++i] - '0'].Value);
            else if (output.AsSpan(i).StartsWith("\\\\")) _ = expanded.Append(output[i++]);            // \\ is a backslash
            else _ = expanded.Append(output[i]);
        }
        return expanded.ToString();
    }

    // tr: the last character of the second set stands for every further one of the first.
    private static string? Translate(string value, string from, string to)
    {
        if (CharacterSet(from) is not { } source || CharacterSet(to) is not { } target) return null;
        if (source.Length == 0 || target.Length == 0) return value;                           // nothing to replace, or nothing to replace it with
        return string.Create(value.Length, (value, source, target), static (result, state) =>
        {
            for (int i = 0; i < result.Length; i++)
            {
                int at = state.source.LastIndexOf(state.value[i]);
                result[i] = at < 0 ? state.value[i] : state.target[Math.Min(at, state.target.Length - 1)];
            }
        });
    }

    // a-z is every character between the two, \n and the like their characters; null for a range that runs backwards.
    private static string? CharacterSet(string written)
    {
        var characters = new List<char>();
        var plain = new List<bool>();
        for (int i = 0; i < written.Length; i++)
        {
            bool escaped = written[i] == '\\' && i + 1 < written.Length;
            characters.Add(!escaped ? written[i] : written[++i] switch { 'a' => '\a', 'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t', 'v' => '\v', char c => c });
            plain.Add(!escaped);
        }
        var set = new StringBuilder();
        for (int i = 0; i < characters.Count; i++)
        {
            if (i + 2 < characters.Count && characters[i + 1] == '-' && plain[i + 1])
            {
                if (characters[i] > characters[i + 2]) return null;
                for (int c = characters[i]; c <= characters[i + 2]; c++) _ = set.Append((char)c);
                i += 2;
            }
            else
            {
                _ = set.Append(characters[i]);
            }
        }
        return set.ToString();
    }
}
