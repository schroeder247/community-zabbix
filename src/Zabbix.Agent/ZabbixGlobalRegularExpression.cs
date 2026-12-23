// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Community.Zabbix.Hosting;

namespace Community.Zabbix;

/// <summary>
/// Represents a global regular expression of the server's (<b>Administration, General, Regular expressions</b>), which an
/// item key names as <c>@name</c>: <c>log[/var/log/app.log,@Errors]</c>.
/// </summary>
/// <remarks>
/// A global regular expression is a list of expressions, each a pattern or a text to find, that hold or must not hold. A
/// text matches when every one of them is satisfied.
/// </remarks>
public sealed class ZabbixGlobalRegularExpression
{
    // An expression is the server administrator's: well meant, but not known to be cheap.
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(1);

    private readonly ImmutableArray<ZabbixGlobalRegularExpressionRow> _rows;
    private readonly Lazy<ImmutableArray<Func<string, bool>>> _tests;

    internal ZabbixGlobalRegularExpression(string name, ImmutableArray<ZabbixGlobalRegularExpressionRow> rows)
    {
        Name = name;
        _rows = rows;
        _tests = new Lazy<ImmutableArray<Func<string, bool>>>(() => [.. rows.Select(Test)]);
    }

    /// <summary>Gets the name, as a key writes it after the <c>@</c>.</summary>
    public string Name { get; }

    /// <summary>The expressions as they go on the wire.</summary>
    internal IReadOnlyList<ZabbixGlobalRegularExpressionRow> Rows => _rows;

    /// <summary>Determines whether a text satisfies every expression.</summary>
    /// <param name="input">The text: a log line, for a log item.</param>
    /// <returns><see langword="true"/> when every expression is satisfied; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is <see langword="null"/>.</exception>
    /// <exception cref="RegexParseException">A pattern isn't one .NET reads. Zabbix's are PCRE2's, which differ in a few constructs.</exception>
    /// <exception cref="RegexMatchTimeoutException">A pattern took more than a second.</exception>
    public bool IsMatch(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        foreach (Func<string, bool> test in _tests.Value)
            if (!test(input)) return false;
        return true;
    }

    /// <summary>The expressions grouped by the name they repeat.</summary>
    internal static FrozenDictionary<string, ZabbixGlobalRegularExpression> FromRows(IEnumerable<ZabbixGlobalRegularExpressionRow> rows)
        => rows.GroupBy(static row => row.Name, StringComparer.Ordinal).ToFrozenDictionary(static group => group.Key, static group => new ZabbixGlobalRegularExpression(group.Key, [.. group]), StringComparer.Ordinal);

    // regexp.create's expression_type: 0 the text is included, 1 any text of a list is, 2 the text is not, 3 the pattern
    // matches, 4 it doesn't.
    private static Func<string, bool> Test(ZabbixGlobalRegularExpressionRow row)
    {
        StringComparison comparison = row.CaseSensitive == 1 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        switch (row.ExpressionType)
        {
            case 0:
                return input => input.Contains(row.Expression, comparison);
            case 1:
                string[] texts = string.IsNullOrEmpty(row.Delimiter) ? [row.Expression] : row.Expression.Split(row.Delimiter);
                return input => texts.Any(text => input.Contains(text, comparison));
            case 2:
                return input => !input.Contains(row.Expression, comparison);
            default:
                var pattern = new Regex(row.Expression, (row.CaseSensitive == 1 ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, s_timeout);
                bool expected = row.ExpressionType != 4;
                return input => pattern.IsMatch(input) == expected;
        }
    }
}
