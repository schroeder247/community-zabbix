// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.DotNet;

/// <summary>
/// How an application is named (docs/adr/0016-dotnet-application-monitoring.md, "Applications and their names"): its
/// <c>OTEL_SERVICE_NAME</c> when that can name an item, else its entry assembly's name, else the file name of its command
/// line's first word; a name a running application holds is told apart by the process id, <c>name@pid</c>. Names compare
/// ordinally, as item keys do, and the agent's filter by name ignores case.
/// </summary>
internal static class ZabbixDotNetNaming
{
    /// <summary>The longest name the agent takes from <c>OTEL_SERVICE_NAME</c>.</summary>
    public const int MaxNameLength = 256;

    /// <summary>
    /// <paramref name="candidate"/> trimmed, when it can name an application: not empty, at most
    /// <see cref="MaxNameLength"/> characters, no control character, and a parameter an item key can hold (one that needs
    /// quotes can't end with a backslash).
    /// </summary>
    /// <param name="candidate">The text.</param>
    /// <returns>The name, or <see langword="null"/>.</returns>
    public static string? Usable(string? candidate)
    {
        string? name = candidate?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength) return null;
        foreach (char c in name)
            if (char.IsControl(c)) return null;
        return ZabbixItemKey.TryCreate("dotnet.app.metrics", [name], out _) ? name : null;
    }

    /// <summary>
    /// The name a process takes: its <c>OTEL_SERVICE_NAME</c> when usable, else its entry assembly's name, else the file name
    /// of its command line's first word, else <c>process-{pid}</c>.
    /// </summary>
    /// <param name="serviceName">What the environment reader found.</param>
    /// <param name="entryAssembly">The entry assembly's name, empty when unknown.</param>
    /// <param name="commandLine">The command line.</param>
    /// <param name="processId">The process id.</param>
    /// <returns>The name, and whether a set <c>OTEL_SERVICE_NAME</c> was passed over as unusable.</returns>
    public static (string Name, string? ServiceName, bool ServiceNameUnusable) Choose(ZabbixDotNetServiceName serviceName, string entryAssembly, string commandLine, int processId)
    {
        if (Usable(serviceName.Value) is { } service) return (service, service, false);
        string name = Usable(entryAssembly) ?? Usable(ProgramOf(commandLine)) ?? string.Create(CultureInfo.InvariantCulture, $"process-{processId}");
        return (name, null, serviceName.IsSet);
    }

    /// <summary>
    /// The file name of a command line's first word: on Windows a quoted first word is taken whole and <c>.exe</c> dropped;
    /// on Unix the runtime writes <c>argv[0]</c>'s full path, then the arguments after a space.
    /// </summary>
    /// <param name="commandLine">The command line.</param>
    /// <returns>The program's file name, or <see langword="null"/>.</returns>
    public static string? ProgramOf(string commandLine)
    {
        ReadOnlySpan<char> text = commandLine.AsSpan().Trim();
        if (text.IsEmpty) return null;
        ReadOnlySpan<char> first;
        if (text[0] == '"')
        {
            int close = text[1..].IndexOf('"');
            first = close < 0 ? text[1..] : text.Slice(1, close);
        }
        else
        {
            int space = text.IndexOf(' ');
            first = space < 0 ? text : text[..space];
        }
        int separator = first.LastIndexOfAny('/', '\\');
        ReadOnlySpan<char> file = separator < 0 ? first : first[(separator + 1)..];
        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
        return file.IsEmpty ? null : file.ToString();
    }

    /// <summary>A name told apart by its process id: <c>orders-api@1234</c>.</summary>
    /// <param name="name">The name a running application holds.</param>
    /// <param name="processId">The newcomer's process id.</param>
    /// <returns>The newcomer's name.</returns>
    public static string WithProcessId(string name, int processId) => string.Create(CultureInfo.InvariantCulture, $"{name}@{processId}");

    /// <summary>
    /// Whether <paramref name="name"/> matches one of the filter's <paramref name="patterns"/>: a name, ignoring case, or a
    /// pattern whose one <c>*</c> stands for any text. No pattern matches every name.
    /// </summary>
    /// <param name="patterns">The filter.</param>
    /// <param name="name">The application's name.</param>
    /// <returns>Whether the agent answers for the application.</returns>
    public static bool Admits(IReadOnlyList<string> patterns, string name)
    {
        if (patterns.Count == 0) return true;
        foreach (string pattern in patterns)
            if (Matches(pattern, name)) return true;
        return false;
    }

    /// <summary>Whether <paramref name="name"/> matches <paramref name="pattern"/>, ignoring case, a <c>*</c> standing for any text.</summary>
    /// <param name="pattern">A name, or a pattern with one <c>*</c>.</param>
    /// <param name="name">The name.</param>
    /// <returns>Whether it matches.</returns>
    public static bool Matches(string pattern, string name)
    {
        int star = pattern.IndexOf('*', StringComparison.Ordinal);
        if (star < 0) return string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase);
        ReadOnlySpan<char> prefix = pattern.AsSpan(0, star);
        ReadOnlySpan<char> suffix = pattern.AsSpan(star + 1);
        return name.Length >= prefix.Length + suffix.Length
            && name.AsSpan().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && name.AsSpan().EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a meter is one the agent reads: <paramref name="spec"/> is its name, ignoring case, or, ending with <c>*</c>,
    /// a prefix of it, as the runtime's metrics event source matches its <c>Metrics</c> argument; <c>*</c> alone is every meter.
    /// </summary>
    /// <param name="spec">A meter's name, or a prefix ending with <c>*</c>.</param>
    /// <param name="meter">The meter's name.</param>
    /// <returns>Whether it matches.</returns>
    public static bool MeterMatches(string spec, string meter)
        => spec.EndsWith('*')
            ? meter.AsSpan().StartsWith(spec.AsSpan(0, spec.Length - 1), StringComparison.OrdinalIgnoreCase)
            : string.Equals(spec, meter, StringComparison.OrdinalIgnoreCase);
}
