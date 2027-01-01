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
    /// A shape whose selections go through the entity's typed client, <paramref name="get"/> (its <c>ListAsync</c>, and so
    /// its version gate: a server whose version has no such method refuses before anything is sent): by name, an exact
    /// <c>filter: {nameField: names}</c> with <c>output: [idField, nameField]</c> (a name is matched as Zabbix stores it,
    /// as the SDK's tree selects one); for completion, a <c>search</c> anchored at the start, which ignores case. Written
    /// through <see cref="IZabbixGetParameters"/>, so it holds for every generated <c>*GetParameters</c>.
    /// </summary>
    /// <typeparam name="TEntity">The read model record.</typeparam>
    /// <typeparam name="TParameters">The entity's <c>*GetParameters</c>.</typeparam>
    /// <param name="api">The API object's name.</param>
    /// <param name="idField">The id field on the wire.</param>
    /// <param name="nameField">The name field on the wire.</param>
    /// <param name="idOf">Reads the id off a record.</param>
    /// <param name="nameOf">Reads the name off a record.</param>
    /// <param name="get">The entity's typed read: <c>(client, parameters, cancellationToken) =&gt; client.Hosts.ListAsync(parameters, cancellationToken)</c>.</param>
    /// <param name="buildIdSelection">
    /// The <c>.get</c> parameters that select by id alone: the generator supplies either
    /// <c>ids => new TParameters { &lt;EntityIds&gt; = ... }</c> (the entity's own top-level <c>*ids</c> option, when
    /// its <c>*GetParameters</c> carries one) or its typed <c>filter.&lt;idfield&gt;</c>, for entities with no such option.
    /// </param>
    /// <param name="materialize">
    /// Builds the entity's <c>*GetParameters</c> from a selection's common options, supplying whatever the record requires
    /// beyond them (a <c>hostdashboard.get</c> needs its hosts); generated, because only the concrete record can set a
    /// required member.
    /// </param>
    /// <param name="nameFilterable">
    /// Whether the <c>.get</c>'s <c>filter</c> takes the name field (its parameters' <c>FilterableFields</c>). Where it
    /// doesn't (<c>mfa.get</c> and <c>userdirectory.get</c> refuse <c>filter.name</c>), a name is selected by
    /// <c>search</c> and matched exactly by the caller, which compares names ordinally.
    /// </param>
    /// <param name="forView">
    /// Adds the select options the object's view names other objects by (an item's hosts), each only where the parameters
    /// do not set it; <see langword="null"/> when the view shows the object's own fields alone.
    /// </param>
    public static ZabbixEntityShape<TEntity> Create<TEntity, TParameters>(
        string api, string idField, string nameField, Func<TEntity, ulong?> idOf, Func<TEntity, string?> nameOf,
        Func<ZabbixClient, TParameters, CancellationToken, Task<IReadOnlyList<TEntity>>> get,
        Func<IReadOnlyList<ulong>, TParameters> buildIdSelection,
        Func<ZabbixGetSelection, TParameters> materialize,
        bool nameFilterable,
        Func<TParameters, TParameters>? forView = null)
        where TParameters : IZabbixGetParameters
    {
        ArgumentNullException.ThrowIfNull(get);
        ArgumentNullException.ThrowIfNull(buildIdSelection);
        ArgumentNullException.ThrowIfNull(materialize);
        return new ZabbixEntityShape<TEntity>(api, idField, nameField, idOf, nameOf,
            // Exact, as Zabbix stores the name: filter, the database's own comparison, as the SDK's tree and a Get- -Name
            // without a wildcard select a name.
            selectByName: (client, names, cancellationToken) => get(client, materialize(nameFilterable || names.Count == 0
                ? new ZabbixGetSelection
                {
                    Output = [idField, nameField],
                    Filter = names.Count == 0 ? null : new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal) { [nameField] = names.ToArray() },
                }
                // A .get whose filter refuses the name field: the names as search terms (any of them). With wildcards
                // enabled zbx_db_search compares the whole name, ignoring case (a '*' in a name widens it), so the answer
                // is a superset the caller narrows by comparing names ordinally.
                : new ZabbixGetSelection
                {
                    Output = [idField, nameField],
                    Search = new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal) { [nameField] = names.ToArray() },
                    SearchWildcardsEnabled = true,
                    SearchByAny = true,
                }), cancellationToken),
            // No Output restriction (unlike selectByName's [idField, nameField]): the full default field set, the
            // same as ZabbixGetCmdlet<TEntity,TParameters>.Selection()'s ById case already sends for Get-Zbx<Entity> -Id.
            // buildIdSelection, not filter.<idfield> unconditionally: some objects' .get rejects a
            // filter-based id lookup outright (template.get {"filter":{"templateid":[...]}} answers [] even for a
            // real id) but does accept its own top-level *ids option (templateids).
            selectById: (client, ids, cancellationToken) => get(client, View(buildIdSelection(ids)), cancellationToken),
            buildIdSelection: ids => buildIdSelection(ids),
            // startSearch anchors the search at the start of the name; zbx_db_search compares UPPER() to UPPER(), so
            // completion ignores case; a '*' is the API's own wildcard. The answer is bounded by limit.
            selectStartingWith: (client, text, limit, cancellationToken) => get(client, materialize(new ZabbixGetSelection
            {
                Output = [idField, nameField],
                Search = text.Length == 0 ? null : new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal) { [nameField] = new[] { text } },
                StartSearch = text.Length == 0 ? null : true,
                SearchWildcardsEnabled = text.Contains('*', StringComparison.Ordinal) ? true : null,
                Limit = limit,
            }), cancellationToken),
            materialize: selection => materialize(selection),
            parametersType: typeof(TParameters),
            nameFilterable: nameFilterable,
            forView: parameters => View((TParameters)parameters));

        TParameters View(TParameters parameters) => forView is null ? parameters : forView(parameters);
    }
}
