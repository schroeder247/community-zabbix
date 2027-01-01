// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

/// <summary>
/// Provides the capability table: every method of every described version, generated from the Zabbix source. A
/// method the table does not know is the server's to judge: the gate lets it through and the server answers.
/// </summary>
public static partial class ZabbixApiMethods
{
    private static readonly FrozenDictionary<ZabbixApiMethod, ZabbixApiMethodInfo> s_all = Describe();

    /// <summary>Gets every described method, ignoring case as Zabbix does.</summary>
    /// <value>A read-only table; frozen, so a lookup costs no more than a hash.</value>
    public static IReadOnlyDictionary<ZabbixApiMethod, ZabbixApiMethodInfo> All => s_all;

    /// <summary>What the table says about <paramref name="method"/>.</summary>
    /// <param name="method">The API method.</param>
    /// <param name="info">The entry, when there is one.</param>
    /// <returns><see langword="true"/> when the model knows the method; otherwise <see langword="false"/>.</returns>
    public static bool TryGet(ZabbixApiMethod method, [NotNullWhen(true)] out ZabbixApiMethodInfo? info) => s_all.TryGetValue(method, out info);

    /// <summary>Whether <paramref name="method"/> only reads.</summary>
    /// <param name="method">The API method.</param>
    /// <returns><see langword="true"/> when the method only reads.</returns>
    public static bool IsRead(ZabbixApiMethod method) => s_all.TryGetValue(method, out ZabbixApiMethodInfo? m) && m.IsRead;

    /// <summary>
    /// Whether <paramref name="method"/> may be sent again after a failure the caller cannot see the end of. Every method is
    /// a POST, so the HTTP verb says nothing about safety; the JSON-RPC method does, and a method the table doesn't know is
    /// never sent twice.
    /// </summary>
    /// <param name="method">The API method.</param>
    /// <returns><see langword="true"/> when sending the method twice has the effect of sending it once.</returns>
    public static bool IsIdempotent(ZabbixApiMethod method) => s_all.TryGetValue(method, out ZabbixApiMethodInfo? m) && m.IsIdempotent;

    /// <summary>Whether <paramref name="method"/> needs a session; a method the table does not know does.</summary>
    /// <param name="method">The API method.</param>
    /// <returns><see langword="true"/> when the method needs a session or a token.</returns>
    public static bool RequiresAuthentication(ZabbixApiMethod method) => !s_all.TryGetValue(method, out ZabbixApiMethodInfo? m) || m.RequiresAuthentication;

    /// <summary>Whether a server of <paramref name="serverVersion"/> has <paramref name="method"/> (the Tester-Doer of <see cref="EnsureSupported"/>).</summary>
    /// <param name="method">The API method.</param>
    /// <param name="serverVersion">The server's version (<c>apiinfo.version</c>).</param>
    /// <returns><see langword="true"/> when the version has the method.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="serverVersion"/> is <see langword="null"/>.</exception>
    public static bool Supports(ZabbixApiMethod method, Version serverVersion)
    {
        ZabbixApiMethod.ThrowIfDefault(method);
        ArgumentNullException.ThrowIfNull(serverVersion);
        if (!s_all.TryGetValue(method, out ZabbixApiMethodInfo? m)) return true;
        return AtLeast(serverVersion, m.Since) && (m.RemovedIn is null || !AtLeast(serverVersion, m.RemovedIn));
    }

    /// <summary>Throws <see cref="ZabbixVersionException"/> when a server of <paramref name="serverVersion"/> does not have <paramref name="method"/>.</summary>
    /// <param name="method">The API method.</param>
    /// <param name="serverVersion">The server's version.</param>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="serverVersion"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixVersionException">It does not.</exception>
    public static void EnsureSupported(ZabbixApiMethod method, Version serverVersion)
    {
        if (!Supports(method, serverVersion)) throw new ZabbixVersionException(method, serverVersion, s_all[method]);
    }

    // method (ignoring case, as Zabbix routes it) → wire field (exact, as the validator reads it) → the versions that take it
    private static readonly FrozenDictionary<ZabbixApiMethod, FrozenDictionary<string, ZabbixApiField>> s_fields = DescribeFields();

    /// <summary>What the table says about <paramref name="field"/> of <paramref name="method"/>'s request or get parameters, when not every version takes it.</summary>
    /// <param name="method">The API method.</param>
    /// <param name="field">The wire field.</param>
    /// <param name="info">The entry, when there is one.</param>
    /// <returns><see langword="true"/> when the model knows the field; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> is <see langword="null"/>.</exception>
    public static bool TryGetField(ZabbixApiMethod method, string field, [NotNullWhen(true)] out ZabbixApiField? info)
    {
        ArgumentNullException.ThrowIfNull(field);
        info = null;
        return s_fields.TryGetValue(method, out FrozenDictionary<string, ZabbixApiField>? fields) && fields.TryGetValue(field, out info);
    }

    /// <summary>Whether a server of <paramref name="serverVersion"/> takes <paramref name="field"/> in <paramref name="method"/>'s request or get parameters (the Tester-Doer of <see cref="EnsureFieldSupported"/>): it has arrived and not left; a field the table does not know is the server's to judge.</summary>
    /// <param name="method">The API method.</param>
    /// <param name="field">The wire field.</param>
    /// <param name="serverVersion">The server's version (<c>apiinfo.version</c>).</param>
    /// <returns><see langword="true"/> when the version takes the field in the method's request.</returns>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> or <paramref name="serverVersion"/> is <see langword="null"/>.</exception>
    public static bool SupportsField(ZabbixApiMethod method, string field, Version serverVersion)
    {
        ZabbixApiMethod.ThrowIfDefault(method);
        ArgumentNullException.ThrowIfNull(serverVersion);
        return !TryGetField(method, field, out ZabbixApiField? f)
               || (AtLeast(serverVersion, f.Since) && (f.RemovedIn is null || !AtLeast(serverVersion, f.RemovedIn)));
    }

    /// <summary>Throws <see cref="ZabbixVersionException"/> when a server of <paramref name="serverVersion"/> does not take <paramref name="field"/> in <paramref name="method"/>'s request or get parameters.</summary>
    /// <param name="method">The API method.</param>
    /// <param name="field">The wire field.</param>
    /// <param name="serverVersion">The server's version.</param>
    /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> or <paramref name="serverVersion"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixVersionException">It does not; the message names the version the field arrived in, or the one it left in and the field to send instead.</exception>
    public static void EnsureFieldSupported(ZabbixApiMethod method, string field, Version serverVersion)
    {
        if (!SupportsField(method, field, serverVersion)) throw new ZabbixVersionException(serverVersion, s_fields[method][field]);
    }

    // method → select option (exact, as the validator reads it) → the fields it takes, per version
    private static readonly FrozenDictionary<ZabbixApiMethod, FrozenDictionary<string, OutputFieldList>> s_outputFields = DescribeOutputFields();

    /// <summary>
    /// The fields <paramref name="option"/>, a select option of <paramref name="method"/>, takes on a server of
    /// <paramref name="serverVersion"/>: its rule's list, the server refusing any other field with "value must be one of".
    /// </summary>
    /// <param name="method">The API method.</param>
    /// <param name="option">The select option, as the API spells it (<c>selectParentTemplates</c>).</param>
    /// <param name="serverVersion">The server's version (<c>apiinfo.version</c>).</param>
    /// <param name="fields">The wire names of the fields, in the order the source lists them, when the version has a list.</param>
    /// <returns><see langword="true"/> when the version takes only the listed fields; <see langword="false"/> when the table has no list for the option there, and the server judges.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="option"/> or <paramref name="serverVersion"/> is <see langword="null"/>.</exception>
    public static bool TryGetOutputFields(ZabbixApiMethod method, string option, Version serverVersion, [NotNullWhen(true)] out IReadOnlyList<string>? fields)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(serverVersion);
        fields = s_outputFields.TryGetValue(method, out FrozenDictionary<string, OutputFieldList>? options) && options.TryGetValue(option, out OutputFieldList? list)
            ? list.For(serverVersion)
            : null;
        return fields is not null;
    }

    /// <summary>
    /// Throws <see cref="ArgumentException"/> when <paramref name="output"/> names a field that <paramref name="option"/>, a
    /// select option of <paramref name="method"/>, does not take, which the server would refuse with "value must be one of".
    /// <see cref="ZabbixOutput.Extend"/> and an unset option always pass, as does an option the table has no list for.
    /// </summary>
    /// <typeparam name="TRecord">The record the option returns.</typeparam>
    /// <param name="method">The API method.</param>
    /// <param name="option">The select option, as the API spells it (<c>selectParentTemplates</c>).</param>
    /// <param name="output">What the option asks for.</param>
    /// <param name="serverVersion">The server's version; <see langword="null"/> when it was not read, and then a field is refused only when no version takes it.</param>
    /// <param name="paramName">The name the exception gives the argument: the caller's parameter that holds the option.</param>
    /// <exception cref="ArgumentNullException"><paramref name="option"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A field is not one the option takes; the message names it and the fields the option takes.</exception>
    public static void EnsureOutputFields<TRecord>(ZabbixApiMethod method, string option, ZabbixOutput<TRecord>? output, Version? serverVersion, string? paramName)
    {
        ArgumentNullException.ThrowIfNull(option);
        if (output?.Fields is not { } named || !s_outputFields.TryGetValue(method, out FrozenDictionary<string, OutputFieldList>? options)
            || !options.TryGetValue(option, out OutputFieldList? list)) return;
        IReadOnlyList<string>? taken = serverVersion is null ? list.AnyVersion() : list.For(serverVersion);
        if (taken is null) return;
        foreach (ZabbixField<TRecord> field in named)
        {
            if (taken.Contains(field.Name, StringComparer.Ordinal)) continue;
            string where = serverVersion is null ? string.Empty : " on Zabbix " + serverVersion.ToString(2);
            throw new ArgumentException($"{method}'s {option} does not take the field '{field.Name}'{where}; it takes {string.Join(", ", taken)}.", paramName);
        }
    }

    /// <summary>
    /// A select option's fields: each with the versions that take it (<see langword="null"/> edges: every version with a
    /// list), and the first version with a list, when an older one takes any field.
    /// </summary>
    private sealed class OutputFieldList(Version? since, (string Wire, Version? Since, Version? RemovedIn)[] fields)
    {
        /// <summary>The fields a server of <paramref name="server"/> takes, or null when its rule has no list.</summary>
        public IReadOnlyList<string>? For(Version server)
            => since is not null && !AtLeast(server, since)
                ? null
                : [.. fields.Where(f => (f.Since is null || AtLeast(server, f.Since)) && (f.RemovedIn is null || !AtLeast(server, f.RemovedIn))).Select(f => f.Wire).Distinct(StringComparer.Ordinal)];

        /// <summary>The fields some version takes, or null when a version takes any field.</summary>
        public IReadOnlyList<string>? AnyVersion() => since is not null ? null : [.. fields.Select(f => f.Wire).Distinct(StringComparer.Ordinal)];
    }

    // Versions compare by major.minor: 7.4.15 has what 7.4 has; 8.0.0 (8.0.0rc1 reports "8.0.0") lacks what 8.0 removed.
    internal static bool AtLeast(Version server, Version threshold)
        => server.Major > threshold.Major || (server.Major == threshold.Major && server.Minor >= threshold.Minor);
}
