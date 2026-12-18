// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Community.Zabbix.Proxy;

namespace Community.Zabbix;

/// <summary>
/// Represents the configuration a proxy holds: the server's tables, merged revision by revision, frozen per revision. The
/// server sends a full sync on the first request (<c>full_sync</c>, revision 0) and deltas after it: only the hosts that
/// changed, each with all of its items; <c>del_hostids</c> for hosts that left; <c>globalmacro</c> whole when it
/// changed; <c>hostmacro</c>/<c>hosts_templates</c> for the hosts whose macros changed and <c>del_macro_hostids</c>
/// (upstream's <c>ZBX_PROTO_TAG_REMOVED_HOSTIDS</c>/<c>ZBX_PROTO_TAG_REMOVED_MACRO_HOSTIDS</c>, zbxjson.h 7.0:200-201, 8.0:204-205);
/// and, for a proxy in a group, <c>proxy_group.hostmap_revision</c> (<c>proxyconfigread.c</c>). <see cref="Merge"/>
/// applies a reply as the upstream proxy's <c>proxyconfig_sync_hosts</c> does — a delta's host replaces that host and all
/// its items; a host not in the delta keeps its own — and freezes the result, so a reader holds one immutable revision.
/// </summary>
/// <remarks>
/// Only the tables the SDK acts on are kept: hosts, items, and the macros that resolve <c>trapper_hosts</c>. A proxy that
/// polls (interfaces, preprocessing, discovery rules, web scenarios) is not what this type models.
/// </remarks>
public sealed class ZabbixProxyConfiguration
{
    private ZabbixProxyConfiguration(
        long configRevision,
        long hostmapRevision,
        FrozenDictionary<ZabbixHostId, ZabbixProxyConfigurationHost> hosts,
        FrozenDictionary<ZabbixItemId, ZabbixProxyConfigurationItem> items,
        IReadOnlyDictionary<string, string> globalMacros,
        FrozenDictionary<ZabbixHostId, IReadOnlyDictionary<string, string>> hostMacros,
        FrozenDictionary<ZabbixHostId, ImmutableArray<ZabbixHostId>> templates,
        ZabbixDuration? agentTimeout)
    {
        ConfigurationRevision = configRevision;
        AgentTimeout = agentTimeout;
        HostmapRevision = hostmapRevision;
        Hosts = hosts;
        Items = items;
        GlobalMacros = globalMacros;
        HostMacros = hostMacros;
        Templates = templates;
        var byKey = new Dictionary<(string Host, string Key), ZabbixProxyConfigurationItem>(items.Count);
        var byHost = new Dictionary<ZabbixHostId, List<ZabbixProxyConfigurationItem>>(hosts.Count);
        foreach (ZabbixProxyConfigurationItem item in items.Values)
        {
            if (hosts.TryGetValue(item.HostId, out ZabbixProxyConfigurationHost? host)) byKey[(host.HostName, item.Key)] = item;
            if (!byHost.TryGetValue(item.HostId, out List<ZabbixProxyConfigurationItem>? held)) byHost[item.HostId] = held = [];
            held.Add(item);
        }
        ItemsByKey = byKey.ToFrozenDictionary();
        ItemsByHost = byHost.ToFrozenDictionary(pair => pair.Key, pair => (IReadOnlyList<ZabbixProxyConfigurationItem>)[.. pair.Value]);
        HostsByName = hosts.Values.ToFrozenDictionary(host => host.HostName, StringComparer.Ordinal);
    }

    /// <summary>Nothing held: revision 0, which asks the server for a full sync.</summary>
    public static ZabbixProxyConfiguration Empty { get; } = new(0, 0,
        FrozenDictionary<ZabbixHostId, ZabbixProxyConfigurationHost>.Empty, FrozenDictionary<ZabbixItemId, ZabbixProxyConfigurationItem>.Empty,
        FrozenDictionary<string, string>.Empty, FrozenDictionary<ZabbixHostId, IReadOnlyDictionary<string, string>>.Empty, FrozenDictionary<ZabbixHostId, ImmutableArray<ZabbixHostId>>.Empty, null);

    /// <summary>The configuration revision held: what the next request says it has.</summary>
    public long ConfigurationRevision { get; }

    /// <summary>The host map's revision (a proxy in a proxy group); 0 otherwise.</summary>
    public long HostmapRevision { get; }

    /// <summary>The hosts, by id.</summary>
    public IReadOnlyDictionary<ZabbixHostId, ZabbixProxyConfigurationHost> Hosts { get; }

    /// <summary>The items, by id.</summary>
    public IReadOnlyDictionary<ZabbixItemId, ZabbixProxyConfigurationItem> Items { get; }

    /// <summary>The items by (host name, key), the key compared literally as Zabbix does.</summary>
    public IReadOnlyDictionary<(string Host, string Key), ZabbixProxyConfigurationItem> ItemsByKey { get; }

    /// <summary>Each host's items, by host id: what <c>active checks</c> answers a host from without a scan of every item.</summary>
    internal FrozenDictionary<ZabbixHostId, IReadOnlyList<ZabbixProxyConfigurationItem>> ItemsByHost { get; }

    /// <summary>The hosts by their technical name: what <c>active checks</c> looks a requesting agent up by.</summary>
    public IReadOnlyDictionary<string, ZabbixProxyConfigurationHost> HostsByName { get; }

    /// <summary>The global user macros, <c>{$NAME}</c> → value.</summary>
    public IReadOnlyDictionary<string, string> GlobalMacros { get; }

    /// <summary>Host and template user macros, by host id.</summary>
    public IReadOnlyDictionary<ZabbixHostId, IReadOnlyDictionary<string, string>> HostMacros { get; }

    /// <summary>The templates linked to each host (and template), by host id.</summary>
    public IReadOnlyDictionary<ZabbixHostId, ImmutableArray<ZabbixHostId>> Templates { get; }

    /// <summary>
    /// The Zabbix agent check timeout this proxy applies to an item without its own, as the server sent it (a user macro
    /// stays one); <see langword="null"/> until the server sends one. The server sends the proxy's own override when it has
    /// one, else the global value: 7.0 as the <c>config</c> table's <c>timeout_zabbix_agent</c> column, 7.4 and 8.0 as the
    /// <c>settings</c> row of that name (<c>proxyconfigread.c</c> 7.0:385-453, 8.0:370-470). <c>active checks</c> answers it
    /// for such an item, as the server's <c>timeout_orig</c> does (<c>dbconfig.c</c> <c>dc_get_global_item_type_timeout</c>).
    /// </summary>
    public ZabbixDuration? AgentTimeout { get; }

    /// <summary>Whether a reply was a full sync; <see langword="false"/> for a delta or an empty reply.</summary>
    /// <param name="reply">The server's reply.</param>
    /// <returns>Whether it replaces everything.</returns>
    public static bool IsFullSync(JsonElement reply)
        => reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("full_sync", out JsonElement full)
           && (full.ValueKind == JsonValueKind.True || Long(full) == 1);

    /// <summary>
    /// Applies a server reply: <c>{}</c> (nothing changed) returns this configuration; a full sync replaces it; a delta
    /// merges into it by id. The result is a new frozen configuration; this one is not changed.
    /// </summary>
    /// <param name="reply">The configuration frame's root.</param>
    /// <returns>The configuration after the reply.</returns>
    /// <exception cref="JsonException">The reply is not an object, a table's fields are not names or its rows do not match them, or two hosts
    /// would hold one technical name.</exception>
    public ZabbixProxyConfiguration Merge(JsonElement reply)
    {
        if (reply.ValueKind != JsonValueKind.Object) throw new JsonException($"A proxy configuration is a JSON object, not {reply.ValueKind}.");
        if (!reply.EnumerateObject().Any()) return this;                                  // no configuration updates

        ZabbixProxyConfiguration basis = IsFullSync(reply) ? Empty : this;
        JsonElement data = reply.TryGetProperty("data", out JsonElement tables) && tables.ValueKind == JsonValueKind.Object ? tables : default;
        var draft = new Draft(basis);
        draft.ApplyHosts(data);
        draft.ApplyItems(data);
        draft.DeleteHosts(reply);
        draft.ApplyMacros(data);
        draft.DeleteMacros(reply);
        draft.RefuseSharedNames();
        return new ZabbixProxyConfiguration(ConfigRevisionOf(reply, basis), HostmapRevisionOf(reply, basis), draft.Hosts.ToFrozenDictionary(), draft.Items.ToFrozenDictionary(),
            draft.GlobalMacros, draft.HostMacros.ToFrozenDictionary(), draft.Templates.ToFrozenDictionary(), AgentTimeoutOf(data, basis));
    }

    private static long ConfigRevisionOf(JsonElement reply, ZabbixProxyConfiguration basis)
        => reply.TryGetProperty("config_revision", out JsonElement revision) && Long(revision) is { } number ? number : basis.ConfigurationRevision;

    private static long HostmapRevisionOf(JsonElement reply, ZabbixProxyConfiguration basis)
        => reply.TryGetProperty("proxy_group", out JsonElement group) && group.ValueKind == JsonValueKind.Object
           && group.TryGetProperty("hostmap_revision", out JsonElement map) && Long(map) is { } mapNumber
            ? mapNumber
            : basis.HostmapRevision;

    // The agent timeout: sent with the settings when they changed, kept otherwise; an empty value is none.
    private static ZabbixDuration? AgentTimeoutOf(JsonElement data, ZabbixProxyConfiguration basis)
    {
        ZabbixDuration? agentTimeout = basis.AgentTimeout;
        if (TryTable(data, "config", out List<Dictionary<string, JsonElement>>? configRows) && configRows.Count > 0 && Text(configRows[0], "timeout_zabbix_agent") is { } configured)
            agentTimeout = DurationOf(configured);
        if (TryTable(data, "settings", out List<Dictionary<string, JsonElement>>? settingRows))
            foreach (Dictionary<string, JsonElement> row in settingRows)
                if (Text(row, "name") == "timeout_zabbix_agent" && Text(row, "value_str") is { } setting) agentTimeout = DurationOf(setting);
        return agentTimeout;
    }

    private static ZabbixDuration? DurationOf(string text) => text.Length > 0 ? ZabbixDuration.FromReply(text) : null;

    /// <summary>The configuration being built from a basis and a reply, one table at a time, in upstream's order.</summary>
    private sealed class Draft(ZabbixProxyConfiguration basis)
    {
        public Dictionary<ZabbixHostId, ZabbixProxyConfigurationHost> Hosts { get; } = new(basis.Hosts);

        public Dictionary<ZabbixItemId, ZabbixProxyConfigurationItem> Items { get; } = new(basis.Items);

        public Dictionary<ZabbixHostId, IReadOnlyDictionary<string, string>> HostMacros { get; } = basis.HostMacros.ToDictionary(pair => pair.Key, pair => pair.Value);

        public Dictionary<ZabbixHostId, ImmutableArray<ZabbixHostId>> Templates { get; } = new(basis.Templates);

        public IReadOnlyDictionary<string, string> GlobalMacros { get; private set; } = basis.GlobalMacros;

        // Hosts: a host in the reply replaces the one held, and its items are exactly the reply's.
        public void ApplyHosts(JsonElement data)
        {
            if (!TryTable(data, "hosts", out List<Dictionary<string, JsonElement>>? hostRows)) return;
            var updated = new HashSet<ZabbixHostId>();
            foreach (Dictionary<string, JsonElement> row in hostRows)
            {
                if (Id(row, "hostid") is not { } hostId || Text(row, "host") is not { } host) continue;
                Hosts[hostId] = new ZabbixProxyConfigurationHost(hostId, host, Text(row, "name") ?? host, (ZabbixHostStatus)(Long(row, "status") ?? 0));
                updated.Add(hostId);
            }
            RemoveItemsOf(Items, updated);
        }

        public void ApplyItems(JsonElement data)
        {
            if (!TryTable(data, "items", out List<Dictionary<string, JsonElement>>? itemRows)) return;
            foreach (Dictionary<string, JsonElement> row in itemRows)
            {
                if (Id(row, "itemid") is not { } itemId || Id(row, "hostid") is not { } hostId || Text(row, "key_") is not { } key) continue;
                Items[itemId] = new ZabbixProxyConfigurationItem(itemId, hostId, key, (ZabbixItemType)(Long(row, "type") ?? 0), (ZabbixItemStatus)(Long(row, "status") ?? 0),
                    [.. ZabbixPeer.FromReply(Text(row, "trapper_hosts") ?? string.Empty)], Long(row, "allow_traps") == 1, ZabbixInterval.FromReply(Text(row, "delay") ?? string.Empty),
                    Text(row, "timeout") is { Length: > 0 } timeout ? ZabbixDuration.FromReply(timeout) : null);
            }
        }

        public void DeleteHosts(JsonElement reply)
        {
            var removed = new HashSet<ZabbixHostId>(Ids(reply, "del_hostids").Select(static id => new ZabbixHostId(id)));
            foreach (ZabbixHostId hostId in removed)
            {
                Hosts.Remove(hostId);
                ForgetMacrosOf(hostId);
            }
            RemoveItemsOf(Items, removed);                                                 // one pass over the items, not one per host
        }

        // Macros: the global table arrives whole; host macros and template links arrive for the hosts whose macros changed.
        public void ApplyMacros(JsonElement data)
        {
            if (TryTable(data, "globalmacro", out List<Dictionary<string, JsonElement>>? globalRows))
                GlobalMacros = Macros(globalRows).ToFrozenDictionary(StringComparer.Ordinal);
            bool hostMacrosSent = TryTable(data, "hostmacro", out List<Dictionary<string, JsonElement>>? macroRows);
            bool templatesSent = TryTable(data, "hosts_templates", out List<Dictionary<string, JsonElement>>? templateRows);
            if (!hostMacrosSent && !templatesSent) return;
            macroRows ??= [];
            templateRows ??= [];
            foreach (ZabbixHostId hostId in macroRows.Concat(templateRows).Select(HostOf).ToHashSet()) ForgetMacrosOf(hostId);
            foreach (IGrouping<ZabbixHostId, Dictionary<string, JsonElement>> host in macroRows.GroupBy(HostOf))
                HostMacros[host.Key] = Macros(host).ToFrozenDictionary(StringComparer.Ordinal);
            foreach (IGrouping<ZabbixHostId, Dictionary<string, JsonElement>> host in templateRows.GroupBy(HostOf))
                Templates[host.Key] = [.. host.Select(row => Id(row, "templateid") ?? 0UL).Where(id => id != 0).Select(static id => new ZabbixHostId(id))];
        }

        // Host id 0 is the global host: upstream proxyconfigwrite.c (7.0 :2226, 8.0 :2431) reads it as "the global macros
        // are gone" and deletes them after the tables are applied, as this does.
        public void DeleteMacros(JsonElement reply)
        {
            foreach (ulong hostId in Ids(reply, "del_macro_hostids"))
            {
                if (hostId == 0) GlobalMacros = FrozenDictionary<string, string>.Empty;
                else ForgetMacrosOf(hostId);
            }
        }

        // A host's technical name is unique on the server (and in the upstream proxy's database), and agents and senders
        // name a host by it; a configuration that gives two hosts one name cannot be held, and is refused as a whole.
        public void RefuseSharedNames()
        {
            var named = new Dictionary<string, ZabbixHostId>(Hosts.Count, StringComparer.Ordinal);
            foreach (ZabbixProxyConfigurationHost host in Hosts.Values)
                if (!named.TryAdd(host.HostName, host.HostId))
                    throw new JsonException($"Hosts {named[host.HostName]} and {host.HostId} have one technical name, \"{host.HostName}\".");
        }

        private void ForgetMacrosOf(ZabbixHostId hostId)
        {
            HostMacros.Remove(hostId);
            Templates.Remove(hostId);
        }

        private static ZabbixHostId HostOf(Dictionary<string, JsonElement> row) => new(Id(row, "hostid") ?? 0UL);
    }

    private static void RemoveItemsOf(Dictionary<ZabbixItemId, ZabbixProxyConfigurationItem> items, HashSet<ZabbixHostId> hostIds)
    {
        if (hostIds.Count == 0) return;
        foreach (ZabbixItemId itemId in items.Values.Where(item => hostIds.Contains(item.HostId)).Select(item => item.ItemId).ToList()) items.Remove(itemId);
    }

    private static IEnumerable<KeyValuePair<string, string>> Macros(IEnumerable<Dictionary<string, JsonElement>> rows)
    {
        foreach (Dictionary<string, JsonElement> row in rows)
            if (Text(row, "macro") is { } macro) yield return new KeyValuePair<string, string>(macro, Text(row, "value") ?? string.Empty);
    }

    // A table is {"fields":[…],"data":[[…],…]}; each row becomes a field → cell map.
    private static bool TryTable(JsonElement data, string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<Dictionary<string, JsonElement>>? rows)
    {
        rows = null;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(name, out JsonElement table) || table.ValueKind != JsonValueKind.Object) return false;
        if (!table.TryGetProperty("fields", out JsonElement fields) || fields.ValueKind != JsonValueKind.Array) throw new JsonException($"The {name} table has no fields array.");
        string[] names = [.. fields.EnumerateArray().Select(field => field.ValueKind == JsonValueKind.String
            ? field.GetString()!
            : throw new JsonException($"The {name} table's fields are not all names: {field.ValueKind}."))];
        rows = [];
        if (!table.TryGetProperty("data", out JsonElement cells) || cells.ValueKind != JsonValueKind.Array) return true;
        foreach (JsonElement row in cells.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != names.Length)
                throw new JsonException($"A {name} row does not match the table's {names.Length} fields.");
            var record = new Dictionary<string, JsonElement>(names.Length, StringComparer.Ordinal);
            int i = 0;
            foreach (JsonElement cell in row.EnumerateArray()) record[names[i++]] = cell;   // read within Merge, while the reply lives: no clone
            rows.Add(record);
        }
        return true;
    }

    private static IEnumerable<ulong> Ids(JsonElement reply, string name)
    {
        if (!reply.TryGetProperty(name, out JsonElement ids) || ids.ValueKind != JsonValueKind.Array) yield break;
        foreach (JsonElement id in ids.EnumerateArray())
            if (Id(id) is { } value) yield return value;
    }

    private static string? Text(Dictionary<string, JsonElement> row, string field)
        => row.TryGetValue(field, out JsonElement cell) ? cell.ValueKind switch
        {
            JsonValueKind.String => cell.GetString(),
            JsonValueKind.Number => cell.GetRawText(),
            _ => null,
        } : null;

    private static long? Long(Dictionary<string, JsonElement> row, string field) => row.TryGetValue(field, out JsonElement cell) ? Long(cell) : null;

    private static ulong? Id(Dictionary<string, JsonElement> row, string field) => row.TryGetValue(field, out JsonElement cell) ? Id(cell) : null;

    // The tables carry ids as JSON numbers (7.0 and 8.0) and older senders as strings; both are read.
    private static ulong? Id(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number when value.TryGetUInt64(out ulong number) => number,
        JsonValueKind.String when ZabbixIds.TryParse(value.GetString(), out ulong id) => id,
        _ => null,
    };

    // A number the tables carry as a JSON number or as text.
    private static long? Long(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number when value.TryGetInt64(out long number) => number,
        JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) => number,
        _ => null,
    };
}
