// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;

namespace Community.Zabbix.PowerShell;

/// <summary>Builds entity shapes over the generated parameter records.</summary>
internal static class ZabbixEntityShape
{
    // The API objects whose names run words together, in the words the frontend's menus use; every other API name is
    // already a word (host, item, trigger).
    private static readonly FrozenDictionary<string, string> s_nouns = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ceprule"] = "CEP rule",
        ["dcheck"] = "discovery check",
        ["dhost"] = "discovered host",
        ["discoveryrule"] = "discovery rule",
        ["discoveryruleprototype"] = "discovery rule prototype",
        ["drule"] = "network discovery rule",
        ["dservice"] = "discovered service",
        ["graphitem"] = "graph item",
        ["graphprototype"] = "graph prototype",
        ["hanode"] = "HA node",
        ["hostdashboard"] = "host dashboard",
        ["hostgroup"] = "host group",
        ["hostinterface"] = "host interface",
        ["hostprototype"] = "host prototype",
        ["httptest"] = "web scenario",
        ["iconmap"] = "icon map",
        ["itemprototype"] = "item prototype",
        ["mediatype"] = "media type",
        ["proxygroup"] = "proxy group",
        ["regexp"] = "regular expression",
        ["templatedashboard"] = "template dashboard",
        ["templategroup"] = "template group",
        ["token"] = "API token",
        ["triggerprototype"] = "trigger prototype",
        ["userdirectory"] = "user directory",
        ["usergroup"] = "user group",
        ["usermacro"] = "user macro",
        ["valuemap"] = "value map",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The API object <paramref name="api"/> as a message names it: <c>host group</c> for <c>hostgroup</c>.</summary>
    /// <param name="api">The API object's name.</param>
    public static string NounOf(string api) => s_nouns.TryGetValue(api, out string? noun) ? noun : api;

    /// <summary>
    /// A shape whose every selection is one of the SDK's typed queries (docs/adr/0032-typed-linq-query.md), as an application
    /// writes them: <c>client.Hosts.Where(h => h.HostName.In(names))</c>. The generator emits the entity's own query,
    /// conditions and fields; the query runs through the entity's typed client, its version gate included.
    /// </summary>
    /// <typeparam name="TEntity">The read model record.</typeparam>
    /// <typeparam name="TWhere">The conditions the entity's query takes.</typeparam>
    /// <typeparam name="TSort">The fields the entity's query sorts by.</typeparam>
    /// <typeparam name="TParameters">The entity's <c>*GetParameters</c>.</typeparam>
    /// <param name="api">The API object's name.</param>
    /// <param name="idField">The id field on the wire.</param>
    /// <param name="nameField">The name field on the wire.</param>
    /// <param name="idOf">Reads the id off a record.</param>
    /// <param name="nameOf">Reads the name off a record.</param>
    /// <param name="query">The entity's query, with what its get requires stated: <c>client => client.Hosts.AsQuery()</c>.</param>
    /// <param name="withId">The condition on its id: <c>(where, ids) => where.HostId.In([.. ids])</c>.</param>
    /// <param name="named">
    /// The condition on its name, exact as Zabbix stores it: <c>(where, names) => where.HostName.In([.. names])</c>.
    /// <see langword="null"/> where the get's filter refuses the name (<c>mfa.get</c> and <c>userdirectory.get</c>), which is
    /// then selected by <paramref name="like"/> and matched exactly by the caller.
    /// </param>
    /// <param name="like">A name's wildcard pattern: <c>(where, pattern) => where.HostName.Like(pattern)</c>; <see langword="null"/> for an object named by its id.</param>
    /// <param name="brief">Asks for the id and the name only.</param>
    /// <param name="copy">Copies a record of parameters: <c>parameters => parameters with { }</c>.</param>
    /// <param name="forView">
    /// Adds the select options the object's view names other objects by (an item's hosts), each only where the parameters
    /// do not set it; <see langword="null"/> when the view shows the object's own fields alone.
    /// </param>
    public static ZabbixEntityShape<TEntity> Create<TEntity, TWhere, TSort, TParameters>(
        string api, string idField, string nameField, Func<TEntity, ulong?> idOf, Func<TEntity, string?> nameOf,
        Func<ZabbixClient, ZabbixQuery<TEntity, TWhere, TSort, TParameters>> query,
        Func<TWhere, IReadOnlyList<ulong>, ZabbixCondition<TEntity>> withId,
        Func<TWhere, IReadOnlyList<string>, ZabbixCondition<TEntity>>? named,
        Func<TWhere, string, ZabbixSearch<TEntity>>? like,
        Action<TParameters> brief,
        Func<TParameters, TParameters> copy,
        Action<TParameters>? forView = null)
        where TParameters : class, IZabbixGetParameters
        => new ZabbixEntityShape<TEntity, TWhere, TSort, TParameters>(api, idField, nameField, idOf, nameOf, query, withId, named, like, brief, copy, forView);
}
