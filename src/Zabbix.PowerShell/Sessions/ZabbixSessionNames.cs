// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>What the <c>Get-</c> session commands' <c>-Name</c> selects: names and wildcard patterns, as <c>Get-Job -Name</c> takes them.</summary>
internal static class ZabbixSessionNames
{
    /// <summary>
    /// The sessions of <paramref name="running"/> that <paramref name="names"/> select, in their order (oldest first), each
    /// once; every one when <paramref name="names"/> is <see langword="null"/>. A pattern that selects none is no error, as
    /// with <c>Get-Process</c>; a plain name that selects none is in <paramref name="missing"/>.
    /// </summary>
    /// <typeparam name="TSession">The kind of session.</typeparam>
    /// <param name="running">The running sessions of the kind, oldest first.</param>
    /// <param name="names">The names and patterns, compared without regard to case.</param>
    /// <param name="missing">The plain names no running session has.</param>
    public static IReadOnlyList<TSession> Select<TSession>(IEnumerable<TSession> running, string[]? names, out IReadOnlyList<string> missing)
        where TSession : IZabbixSession
    {
        if (names is null)
        {
            missing = [];
            return [.. running];
        }
        WildcardPattern[] patterns = [.. names.Select(name => WildcardPattern.Get(name, WildcardOptions.IgnoreCase))];
        TSession[] selected = [.. running.Where(session => patterns.Any(pattern => pattern.IsMatch(session.Name)))];
        missing = [.. names.Where(name => !WildcardPattern.ContainsWildcardCharacters(name)
            && !selected.Any(session => string.Equals(session.Name, name, StringComparison.OrdinalIgnoreCase)))];
        return selected;
    }
}
