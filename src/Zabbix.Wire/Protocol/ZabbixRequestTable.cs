// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;

namespace Community.Zabbix.Protocol;

/// <summary>
/// The protocol's requests by what a retry may do with one the server may have received: a read asks again and changes
/// nothing, and a write the server de-duplicates is dropped when it has it already; any other write is never sent twice
/// (docs/adr/0014-connection-resilience.md, section 4). The request's name is the pipeline's operation key, and a name this
/// table doesn't hold, a request a caller made up among them, is a write.
/// </summary>
internal static class ZabbixRequestTable
{
    /// <summary>
    /// The passive check an agent answers (<c>zabbix_get</c>'s request): its name in the JSON form, and the operation key of
    /// a read from an agent in either form.
    /// </summary>
    public const string PassiveChecks = "passive checks";

    /// <summary>
    /// The operation key of a passive check of <c>system.run</c>, which runs a command on the agent: no read, so not in the
    /// table, and a write is never asked again once the agent may have received it.
    /// </summary>
    public const string PassiveCommand = "passive checks: system.run";

    /// <summary>The operation key of a passive check of <paramref name="keyName"/>: <see cref="PassiveCommand"/> for <c>system.run</c>, else <see cref="PassiveChecks"/>.</summary>
    /// <param name="keyName">The item key's name, without its parameters.</param>
    /// <returns>The operation key.</returns>
    public static string PassiveCheck(string keyName) => string.Equals(keyName, "system.run", StringComparison.Ordinal) ? PassiveCommand : PassiveChecks;

    private static readonly FrozenDictionary<string, ZabbixRequestKind> s_kinds = new Dictionary<string, ZabbixRequestKind>(StringComparer.Ordinal)
    {
        // Reads: the server, the proxy or the agent answers what it holds (an agent's system.run is the exception, PassiveCommand).
        ["active checks"] = ZabbixRequestKind.Read,
        ["proxy config"] = ZabbixRequestKind.Read,
        ["status.get"] = ZabbixRequestKind.Read,
        ["queue.get"] = ZabbixRequestKind.Read,
        ["zabbix.stats"] = ZabbixRequestKind.Read,
        ["expressions.evaluate"] = ZabbixRequestKind.Read,
        [PassiveChecks] = ZabbixRequestKind.Read,

        // De-duplicated: the server drops a value it already has, by the session and the value's id (proxy.c, the session's
        // last value id).
        ["agent data"] = ZabbixRequestKind.Deduplicated,
        ["proxy data"] = ZabbixRequestKind.Deduplicated,

        // Writes: sender data carries no id, and the others act each time they arrive (a message sent, a report mailed, an
        // item collected, history stored).
        ["sender data"] = ZabbixRequestKind.Write,
        ["alert.send"] = ZabbixRequestKind.Write,
        ["report.test"] = ZabbixRequestKind.Write,
        ["item.test"] = ZabbixRequestKind.Write,
        ["history.push"] = ZabbixRequestKind.Write,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Every request the table holds, by its name.</summary>
    public static IEnumerable<string> Requests => s_kinds.Keys;

    /// <summary>What <paramref name="request"/> is: <see cref="ZabbixRequestKind.Write"/> for a name the table doesn't hold.</summary>
    /// <param name="request">The request's name, as its frame's <c>request</c> spells it.</param>
    /// <returns>The request's kind.</returns>
    public static ZabbixRequestKind KindOf(string? request)
        => request is not null && s_kinds.TryGetValue(request, out ZabbixRequestKind kind) ? kind : ZabbixRequestKind.Write;

    /// <summary>Whether <paramref name="request"/> may be sent again after the server may have received it: a read, or a write the server de-duplicates.</summary>
    /// <param name="request">The request's name.</param>
    /// <returns>Whether a committed attempt may be repeated.</returns>
    public static bool MayRepeat(string? request) => KindOf(request) != ZabbixRequestKind.Write;
}

/// <summary>Specifies what a retry may do with a request the server may have received.</summary>
internal enum ZabbixRequestKind
{
    /// <summary>A write: never sent again once committed.</summary>
    Write,

    /// <summary>A read: sent again as often as the retry allows.</summary>
    Read,

    /// <summary>A write the server drops when it already has it: sent again as a read is.</summary>
    Deduplicated,
}
