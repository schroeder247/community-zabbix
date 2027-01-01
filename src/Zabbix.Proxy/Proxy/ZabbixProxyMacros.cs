// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;

namespace Community.Zabbix.Proxy;

/// <summary>
/// Resolves the macros of a proxy's configuration as the server resolves them for an agent it serves itself: user macros
/// with their contexts, the host and interface macros a key may hold, and the macro functions around either.
/// </summary>
/// <remarks>
/// The rules are those the servers were seen to apply (7.0.33, 7.4.17 and 8.0.0, the same host asked for its
/// <c>active checks</c> directly and through this proxy):
/// <list type="bullet">
/// <item>the host's macros first, then its templates' level by level, the lowest template id first within a level, then the
/// global ones;</item>
/// <item>a macro with a context takes, at the first level that has either, the macro with that very context or the one whose
/// <c>regex:</c> matches it; the macro without a context is taken only when no level has a match, wherever it is defined;</item>
/// <item>a macro no level defines, and a function around one, stay as written;</item>
/// <item>a function that fails or isn't one gives <c>*UNKNOWN*</c>;</item>
/// <item>in a key each parameter is resolved on its own, and quoted afterwards when its value needs quotes.</item>
/// </list>
/// </remarks>
internal sealed partial class ZabbixProxyMacros(ZabbixProxyConfiguration config, TimeProvider time)
{
    internal const string Unknown = "*UNKNOWN*";

    // A pattern comes from the server's configuration, so it is trusted to mean well but not to be cheap.
    private static readonly TimeSpan s_patternTimeout = TimeSpan.FromSeconds(1);

    private const StringComparison Text = StringComparison.Ordinal;

    // Each host's, template's and the global macros read once, on first use, for the life of the configuration.
    private readonly ConcurrentDictionary<ZabbixHostId, MacroTable> _tables = new();
    private readonly ConcurrentDictionary<ZabbixHostId, ImmutableArray<ZabbixHostId>> _levels = new();
    private readonly Lazy<MacroTable> _global = new(() => new MacroTable(default, config.GlobalMacros, config));

    /// <summary>An item's key with its macros resolved: what the server tells an agent to check.</summary>
    public ZabbixItemKey ResolveKey(string key, ZabbixProxyConfigurationHost host)
        => ZabbixItemKey.FromReply(key.Contains('{', Text) ? ResolveKeyText(key, host) : key);

    /// <summary>A text with its macros resolved.</summary>
    public string Resolve(string text, ZabbixProxyConfigurationHost host)
    {
        int open = text.IndexOf('{', Text);
        if (open < 0) return text;
        var resolved = new StringBuilder(text.Length);
        int at = 0;
        while (open >= 0)
        {
            _ = resolved.Append(text, at, open - at);
            at = open;
            if (TryFunction(text, open, host, out string? value, out int end) || TryMacro(text, open, host, out value, out end))
            {
                _ = resolved.Append(value);
                at = end;
            }
            else
            {
                // Not a macro, or one nobody defines: passed over whole, so a function around an undefined macro stays as written.
                int next = Math.Max(end, open + 1);
                _ = resolved.Append(text, open, next - open);
                at = next;
            }
            open = at < text.Length ? text.IndexOf('{', at) : -1;
        }
        return resolved.Append(text, at, text.Length - at).ToString();
    }

    // ----- keys: each parameter on its own (zbx_substitute_item_key_params) -----------------------------------------------

    private string ResolveKeyText(string key, ZabbixProxyConfigurationHost host)
    {
        if (!ZabbixItemKey.TryParse(key, out _)) return Resolve(key, host);
        var resolved = new StringBuilder(key.Length);
        int at = key.IndexOf('[', Text) + 1;
        _ = resolved.Append(key, 0, at);
        while (at < key.Length)
        {
            char c = key[at];
            if (c is ',' or '[' or ']' or ' ')
            {
                _ = resolved.Append(c);
                at++;
                continue;
            }
            int start = at;
            string? parameter;
            if (c == '"')
            {
                at++;
                while (key[at] != '"') at += key[at] == '\\' && key[at + 1] == '"' ? 2 : 1;   // the key parsed, so the quote closes
                at++;
                parameter = Quote(Resolve(key[(start + 1)..(at - 1)].Replace("\\\"", "\"", Text), host), always: true);
            }
            else
            {
                while (key[at] is not (',' or ']')) at++;
                parameter = Quote(Resolve(key[start..at], host), always: false);
            }
            _ = resolved.Append(parameter ?? key[start..at]);                                 // a value no quotes can hold leaves the parameter as written
        }
        return resolved.ToString();
    }

    // zbx_quote_key_param: null for a value that needs quotes and ends with a backslash, which cannot be quoted.
    private static string? Quote(string value, bool always)
    {
        bool needed = (value.Length > 0 && (value[0] is '"' or ' ' or '[' || value.AsSpan().IndexOfAny(",]") >= 0));
        if (value.EndsWith('\\')) return needed ? null : value;
        return !needed && !always ? value : $"\"{value.Replace("\"", "\\\"", Text)}\"";
    }

    // ----- one macro at a position ----------------------------------------------------------------------------------------

    // {$NAME}, {$NAME:context} or a host macro. The end is past the macro even when it has no value, 0 when there is none.
    private bool TryMacro(string text, int open, ZabbixProxyConfigurationHost host, [NotNullWhen(true)] out string? value, out int end)
    {
        if (MacroName.TryParse(text, open, stored: false, out MacroName name, out end))
        {
            value = UserMacro(name, host.HostId);
            return value is not null;
        }
        value = null;
        int close = text.IndexOf('}', open);
        if (close < 0) return false;
        value = HostMacro(text.AsSpan(open, close + 1 - open), host);
        if (value is null) return false;
        end = close + 1;
        return true;
    }

    // A host without an interface has none to name, which the server writes as *UNKNOWN*.
    // {HOST.*} of the interface the server would check the host at: the main one, an agent's before SNMP, JMX and IPMI.
    // {HOSTNAME} and {IPADDRESS} are the old names, which 8.0 no longer reads; {HOST.PORT} is one 7.0 leaves as it is.
    private string? HostMacro(ReadOnlySpan<char> macro, ZabbixProxyConfigurationHost host) => macro switch
    {
        "{HOST.HOST}" or "{HOSTNAME}" => host.HostName,
        "{HOST.NAME}" => host.Name,
        "{HOST.IP}" or "{IPADDRESS}" => MainInterface(host)?.IP ?? Unknown,
        "{HOST.DNS}" => MainInterface(host)?.Dns ?? Unknown,
        "{HOST.CONN}" => MainInterface(host) is { } at ? at.UseIP ? at.IP : at.Dns : Unknown,
        "{HOST.PORT}" => MainInterface(host) is { } at ? Resolve(at.Port.ToString(), host) : Unknown,
        _ => null,
    };

    private static ZabbixProxyConfigurationInterface? MainInterface(ZabbixProxyConfigurationHost host)
    {
        ReadOnlySpan<ZabbixInterfaceType> order = [ZabbixInterfaceType.Agent, ZabbixInterfaceType.Snmp, ZabbixInterfaceType.Jmx, ZabbixInterfaceType.Ipmi];
        foreach (ZabbixInterfaceType type in order)
            foreach (ZabbixProxyConfigurationInterface candidate in host.Interfaces)
                if (candidate.IsMain && candidate.Type == type) return candidate;
        return null;
    }

    private string? UserMacro(in MacroName name, ZabbixHostId hostId)
    {
        string? plain = null;
        foreach (MacroTable table in Tables(hostId))
        {
            if (name.Context is { } context && table.Match(name.Name, context) is { } matched) return matched;
            plain ??= table.Plain(name.Name);
            if (plain is not null && name.Context is null) return plain;
        }
        return plain;
    }

    // The host's macros, its templates' and the global ones, nearest first.
    private IEnumerable<MacroTable> Tables(ZabbixHostId hostId)
    {
        foreach (ZabbixHostId id in _levels.GetOrAdd(hostId, Levels))
            if (config.HostMacros.TryGetValue(id, out IReadOnlyDictionary<string, string>? macros)) yield return _tables.GetOrAdd(id, _ => new MacroTable(id, macros, config));
        yield return _global.Value;
    }

    private ImmutableArray<ZabbixHostId> Levels(ZabbixHostId hostId)
    {
        var seen = new HashSet<ZabbixHostId> { hostId };
        ImmutableArray<ZabbixHostId>.Builder order = ImmutableArray.CreateBuilder<ZabbixHostId>();
        List<ZabbixHostId> level = [hostId];
        while (level.Count > 0)
        {
            order.AddRange(level);
            level = [.. level.SelectMany(id => config.Templates.TryGetValue(id, out ImmutableArray<ZabbixHostId> linked) ? linked : []).Where(seen.Add).OrderBy(static id => id.Value)];
        }
        return order.ToImmutable();
    }

    /// <summary>The macros of one host, template or of the whole installation, by name and context.</summary>
    private sealed class MacroTable
    {
        private readonly Dictionary<string, string> _plain = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Name, string Context), string> _exact = [];
        private readonly Dictionary<string, List<(Regex Pattern, string Value)>> _patterns = new(StringComparer.Ordinal);

        public MacroTable(ZabbixHostId owner, IReadOnlyDictionary<string, string> macros, ZabbixProxyConfiguration config)
        {
            // Zabbix leaves open which of several matching patterns wins; ordered by their text, the answer is at least always the same.
            foreach ((string macro, string written) in macros.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                if (!MacroName.TryParse(macro, 0, stored: true, out MacroName name, out int end) || end != macro.Length) continue;
                string value = config.MacroValue(owner, macro, written);
                if (name.Context is null) _plain[name.Name] = value;
                else if (!name.IsPattern) _exact[(name.Name, name.Context)] = value;
                else if (Pattern(name.Context, RegexOptions.None) is { } pattern)
                {
                    if (!_patterns.TryGetValue(name.Name, out List<(Regex, string)>? held)) _patterns[name.Name] = held = [];
                    held.Add((pattern, value));
                }
            }
        }

        public string? Plain(string name) => _plain.GetValueOrDefault(name);

        public string? Match(string name, string context)
        {
            if (_exact.TryGetValue((name, context), out string? value)) return value;
            if (_patterns.TryGetValue(name, out List<(Regex Pattern, string Value)>? patterns))
                foreach ((Regex pattern, string found) in patterns)
                    if (IsMatch(pattern, context)) return found;
            return null;
        }

        private static bool IsMatch(Regex pattern, string context)
        {
            try { return pattern.IsMatch(context); }
            catch (RegexMatchTimeoutException) { return false; }
        }
    }

    /// <summary>A user macro's name and context, read as <c>zbx_user_macro_parse</c> reads them.</summary>
    private readonly record struct MacroName(string Name, string? Context, bool IsPattern)
    {
        // A stored macro may have a regex: context; one used in a text has only ever a context.
        public static bool TryParse(string text, int open, bool stored, out MacroName macro, out int end)
        {
            macro = default;
            end = 0;
            int at = open;
            if (!text.AsSpan(at).StartsWith("{$")) return false;
            int start = at += 2;
            while (at < text.Length && (text[at] is (>= 'A' and <= 'Z') or '_' or '.' || char.IsAsciiDigit(text[at]))) at++;
            if (at == start || at == text.Length) return false;
            string name = text[start..at];
            if (text[at] == '}')
            {
                end = at + 1;
                macro = new MacroName(name, null, IsPattern: false);
                return true;
            }
            if (text[at++] != ':') return false;
            at = SkipSpaces(text, at);
            bool pattern = stored && text.AsSpan(at).StartsWith("regex:");
            if (pattern) at = SkipSpaces(text, at + "regex:".Length);
            if (at == text.Length) return false;
            string context;
            if (text[at] == '"')
            {
                if (!TryQuoted(text, ref at, out string? quoted)) return false;
                at = SkipSpaces(text, at);
                if (at == text.Length || text[at] != '}') return false;
                context = quoted;
            }
            else
            {
                int close = text.IndexOf('}', at);
                if (close < 0) return false;
                context = text[at..close];                                                    // spaces before a context are not of it, those after it are
                at = close;
            }
            end = at + 1;
            macro = new MacroName(name, context, pattern);
            return true;
        }
    }

    private static int SkipSpaces(string text, int at)
    {
        while (at < text.Length && text[at] == ' ') at++;
        return at;
    }

    // From an opening quote to past the closing one, \" read as a quote.
    private static bool TryQuoted(string text, ref int at, [NotNullWhen(true)] out string? value)
    {
        value = null;
        var read = new StringBuilder();
        int i = at + 1;
        for (; i < text.Length && text[i] != '"'; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '"') i++;
            _ = read.Append(text[i]);
        }
        if (i == text.Length) return false;
        at = i + 1;
        value = read.ToString();
        return true;
    }

    private static Regex? Pattern(string pattern, RegexOptions options)
    {
        try { return new Regex(pattern, options | RegexOptions.CultureInvariant, s_patternTimeout); }
        catch (ArgumentException) { return null; }
    }
}
