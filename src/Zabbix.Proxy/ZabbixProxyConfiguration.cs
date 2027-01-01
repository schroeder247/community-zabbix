// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Community.Zabbix.Hosting;
using Community.Zabbix.Proxy;

namespace Community.Zabbix;

/// <summary>
/// Represents the configuration a proxy holds: the server's tables, merged revision by revision, frozen per revision. The
/// server sends a full sync on the first request (<c>full_sync</c>, revision 0) and deltas after it: only the hosts that
/// changed, each with all of its items; <c>del_hostids</c> for hosts that left; <c>globalmacro</c> whole when it
/// changed; <c>hostmacro</c>/<c>hosts_templates</c> for the hosts whose macros changed and <c>del_macro_hostids</c>
/// (upstream's <c>ZBX_PROTO_TAG_REMOVED_HOSTIDS</c>/<c>ZBX_PROTO_TAG_REMOVED_MACRO_HOSTIDS</c>, zbxjson.h 7.0:200-201, 8.0:204-205);
/// <c>drules</c> and <c>dchecks</c> whole, the enabled rules only, in every delta that carries tables; and, for a proxy in a group, <c>proxy_group</c> with the group's host map (<c>proxy</c>, <c>host_proxy</c>; <c>proxyconfigread.c</c>). <see cref="Merge"/>
/// applies a reply as the upstream proxy's <c>proxyconfig_sync_hosts</c> does — a delta's host replaces that host and all
/// its items; a host not in the delta keeps its own — and freezes the result, so a reader holds one immutable revision.
/// </summary>
/// <remarks>
/// Kept are the tables the SDK acts on and those a proxy of your own needs to run its own checks: hosts (with the <c>tls_accept</c>, <c>tls_psk_identity</c>, <c>tls_issuer</c>
/// and <c>tls_subject</c> a connection is held to; its <c>tls_psk</c>, the key itself, is held for the proxy's listener and not shown) and their
/// interfaces, items, the macros that resolve <c>trapper_hosts</c>, and the network discovery rules with their checks. An
/// SNMP interface's or check's community and passphrases are not kept. The SDK's proxies run none
/// of these checks themselves. Preprocessing and web scenarios are not modelled.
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
        FrozenDictionary<ZabbixNetworkDiscoveryRuleId, ZabbixProxyConfigurationNetworkDiscoveryRule> discoveryRules,
        ZabbixDuration? agentTimeout,
        FrozenDictionary<string, ZabbixGlobalRegularExpression> regularExpressions,
        Private secrets,
        TimeProvider? time)
    {
        ConfigurationRevision = configRevision;
        AgentTimeout = agentTimeout;
        HostmapRevision = hostmapRevision;
        Hosts = hosts;
        Items = items;
        GlobalMacros = globalMacros;
        HostMacros = hostMacros;
        Templates = templates;
        NetworkDiscoveryRules = discoveryRules;
        GlobalRegularExpressions = regularExpressions;
        _private = secrets;
        _time = time ?? TimeProvider.System;
        _macros = new ZabbixProxyMacros(this, _time);
        _hostPsks = new Lazy<FrozenDictionary<string, string>>(HostPsksOf);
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

    private readonly Private _private;
    private readonly TimeProvider _time;
    private readonly ZabbixProxyMacros _macros;
    private readonly Lazy<FrozenDictionary<string, string>> _hostPsks;

    /// <summary>
    /// What the configuration holds and doesn't show: the autoregistration key, the macros whose value is a vault path (by
    /// host; the global ones under no host), and the vault's secrets, <c>path:key</c> to value.
    /// </summary>
    private sealed class Private
    {
        public static Private None { get; } = new();

        public ZabbixTlsAcceptModes AutoregistrationAccept { get; init; } = ZabbixTlsAcceptModes.Unencrypted;

        public string AutoregistrationIdentity { get; init; } = string.Empty;

        [ZabbixSecret]
        public string AutoregistrationPsk { get; init; } = string.Empty;

        public FrozenDictionary<ZabbixHostId, FrozenSet<string>> VaultMacros { get; init; } = FrozenDictionary<ZabbixHostId, FrozenSet<string>>.Empty;

        [ZabbixSecret]
        public FrozenDictionary<string, string> VaultSecrets { get; init; } = FrozenDictionary<string, string>.Empty;

        // The other hosts' keys are among its rows.
        [ZabbixSecret]
        public ZabbixProxyGroupMap Group { get; init; } = ZabbixProxyGroupMap.None;
    }

    /// <summary>Nothing held: revision 0, which asks the server for a full sync.</summary>
    public static ZabbixProxyConfiguration Empty { get; } = new(0, 0,
        FrozenDictionary<ZabbixHostId, ZabbixProxyConfigurationHost>.Empty, FrozenDictionary<ZabbixItemId, ZabbixProxyConfigurationItem>.Empty,
        FrozenDictionary<string, string>.Empty, FrozenDictionary<ZabbixHostId, IReadOnlyDictionary<string, string>>.Empty, FrozenDictionary<ZabbixHostId, ImmutableArray<ZabbixHostId>>.Empty,
        FrozenDictionary<ZabbixNetworkDiscoveryRuleId, ZabbixProxyConfigurationNetworkDiscoveryRule>.Empty, null,
        FrozenDictionary<string, ZabbixGlobalRegularExpression>.Empty, Private.None, null);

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
    /// The network discovery rules this proxy is to run, with their checks, by id. The server sends the enabled ones only. The
    /// SDK runs none of them: a proxy of your own reads the rule here, scans, and writes what it found to its
    /// <c>DiscoveryStore</c>.
    /// </summary>
    public IReadOnlyDictionary<ZabbixNetworkDiscoveryRuleId, ZabbixProxyConfigurationNetworkDiscoveryRule> NetworkDiscoveryRules { get; }

    /// <summary>
    /// The server's global regular expressions, by name, which an item key names as <c>@name</c>. An agent that asks this
    /// proxy for its checks is sent the ones its log items name.
    /// </summary>
    public IReadOnlyDictionary<string, ZabbixGlobalRegularExpression> GlobalRegularExpressions { get; }

    /// <summary>
    /// The Zabbix agent check timeout this proxy applies to an item without its own, as the server sent it (a user macro
    /// stays one); <see langword="null"/> until the server sends one. The server sends the proxy's own override when it has
    /// one, else the global value: 7.0 as the <c>config</c> table's <c>timeout_zabbix_agent</c> column, 7.4 and 8.0 as the
    /// <c>settings</c> row of that name (<c>proxyconfigread.c</c> 7.0:385-453, 8.0:370-470). <c>active checks</c> answers it
    /// for such an item, as the server's <c>timeout_orig</c> does (<c>dbconfig.c</c> <c>dc_get_global_item_type_timeout</c>).
    /// </summary>
    public ZabbixDuration? AgentTimeout { get; }

    /// <summary>
    /// Resolves an item's key as the server resolves it for the agent or the poller that checks it: user macros with their
    /// contexts and functions, and the host and interface macros a key may hold (<c>{HOST.HOST}</c>, <c>{HOST.NAME}</c>,
    /// <c>{HOST.IP}</c>, <c>{HOST.DNS}</c>, <c>{HOST.CONN}</c>, <c>{HOST.PORT}</c>), each parameter quoted when its value
    /// needs it. A proxy that runs checks of its own checks this key, and reports the value under the item's own.
    /// </summary>
    /// <param name="item">An item of this configuration.</param>
    /// <returns>The key to check.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The key can hold what a secret macro holds, so it is as secret as the macro. A macro the configuration doesn't define
    /// stays as written, and one that can't be resolved, such as a vault macro the server sent no secret for, is
    /// <c>*UNKNOWN*</c>, as the server writes them. <c>{{$MACRO}.fmttime()}</c> writes a time in this process's time zone, as Zabbix's own proxy does.
    /// </remarks>
    public ZabbixItemKey ResolveKey(ZabbixProxyConfigurationItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Hosts.TryGetValue(item.HostId, out ZabbixProxyConfigurationHost? host) ? _macros.ResolveKey(item.Key, host) : ZabbixItemKey.FromReply(item.Key);
    }

    /// <summary>
    /// Resolves the macros in a text of a host's, such as an item's update interval, as <see cref="ResolveKey"/> does without
    /// a key's quoting.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="host">The host whose macros, templates and interfaces apply.</param>
    /// <returns>The text with its macros resolved.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="host"/> is <see langword="null"/>.</exception>
    public string ResolveMacros(string text, ZabbixProxyConfigurationHost host)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(host);
        return _macros.Resolve(text, host);
    }

    /// <summary>The proxy group's host map: which proxy monitors each of the group's hosts.</summary>
    internal ZabbixProxyGroupMap Group => _private.Group;

    /// <summary>Resolves a text's macros by the global ones alone, as the server resolves a proxy's own settings.</summary>
    internal string ResolveGlobalMacros(string text) => _macros.Resolve(text, s_noHost);

    private static readonly ZabbixProxyConfigurationHost s_noHost = new(default, string.Empty, string.Empty, ZabbixHostStatus.Enabled);

    /// <summary>The connections the server's autoregistration accepts, its <c>autoreg_tls_accept</c>.</summary>
    internal ZabbixTlsAcceptModes AutoregistrationTlsAccept => _private.AutoregistrationAccept;

    /// <summary>The identity of autoregistration's pre-shared key; empty when it has none.</summary>
    internal string AutoregistrationPskIdentity => _private.AutoregistrationIdentity;

    /// <summary>
    /// The pre-shared key under an identity: a host's, one of its proxy group's hosts' (which connects here to be told where to go), else autoregistration's, else <see langword="null"/>. Two hosts may
    /// share an identity, and the server holds them to one key.
    /// </summary>
    internal string? FindPsk(string identity)
        => _hostPsks.Value.TryGetValue(identity, out string? key) ? key
            : _private.AutoregistrationPsk.Length > 0 && string.Equals(identity, _private.AutoregistrationIdentity, StringComparison.Ordinal) ? _private.AutoregistrationPsk
            : null;

    /// <summary>Whether the server gave this proxy any pre-shared key to accept.</summary>
    internal bool HasPsks => _hostPsks.Value.Count > 0 || _private.AutoregistrationPsk.Length > 0;

    private FrozenDictionary<string, string> HostPsksOf()
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ZabbixProxyConfigurationHost host in Group.HostsWithPsks.Concat(Hosts.Values))        // a host of its own last: its key wins
            if (host.TlsPskIdentity.Length > 0 && host.TlsPsk.Length > 0 && (host.TlsAccept & ZabbixTlsAcceptModes.Psk) != 0) keys[host.TlsPskIdentity] = host.TlsPsk;
        return keys.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// A macro's value: what the table holds, or a vault macro's secret, which the server sends beside the tables
    /// (<c>macro.secrets</c>); <c>*UNKNOWN*</c> when it sent none, as the server itself resolves it.
    /// </summary>
    /// <param name="owner">The host or template that defines it; none for a global macro.</param>
    /// <param name="macro">The macro as defined.</param>
    /// <param name="written">Its value in the table.</param>
    internal string MacroValue(ZabbixHostId owner, string macro, string written)
        => !_private.VaultMacros.TryGetValue(owner, out FrozenSet<string>? vault) || !vault.Contains(macro) ? written
            : _private.VaultSecrets.GetValueOrDefault(written) ?? ZabbixProxyMacros.Unknown;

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
    public ZabbixProxyConfiguration Merge(JsonElement reply) => MergeAt(reply, _time);

    /// <summary>As <see cref="Merge(JsonElement)"/>, for a proxy with a clock of its own, which the macro function <c>fmttime</c> reads.</summary>
    internal ZabbixProxyConfiguration MergeAt(JsonElement reply, TimeProvider time)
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
            draft.GlobalMacros, draft.HostMacros.ToFrozenDictionary(), draft.Templates.ToFrozenDictionary(),
            NetworkDiscoveryRulesOf(data) ?? (FrozenDictionary<ZabbixNetworkDiscoveryRuleId, ZabbixProxyConfigurationNetworkDiscoveryRule>)basis.NetworkDiscoveryRules, AgentTimeoutOf(data, basis),
            RegularExpressionsOf(data) ?? (FrozenDictionary<string, ZabbixGlobalRegularExpression>)basis.GlobalRegularExpressions, PrivateOf(reply, data, draft, basis._private), time);
    }

    private static long ConfigRevisionOf(JsonElement reply, ZabbixProxyConfiguration basis)
        => reply.TryGetProperty("config_revision", out JsonElement revision) && Long(revision) is { } number ? number : basis.ConfigurationRevision;

    private static long HostmapRevisionOf(JsonElement reply, ZabbixProxyConfiguration basis)
        => !TryGroup(reply, out JsonElement group) ? 0                                            // every reply to a proxy in a group names it
            : group.TryGetProperty("hostmap_revision", out JsonElement map) && Long(map) is { } mapNumber ? mapNumber
            : basis.HostmapRevision;

    private static bool TryGroup(JsonElement reply, out JsonElement group)
        => reply.TryGetProperty("proxy_group", out group) && group.ValueKind == JsonValueKind.Object;

    // The group's host map. Its proxies come whole whenever they come; its hosts come whole on a full sync of the map and
    // otherwise as the rows that changed, with the ids of those that left (del_hostproxyids).
    private static ZabbixProxyGroupMap GroupOf(JsonElement reply, JsonElement data, ZabbixProxyGroupMap held)
    {
        if (!TryGroup(reply, out JsonElement group)) return ZabbixProxyGroupMap.None;
        FrozenDictionary<ulong, ZabbixProxyGroupMap.Member> proxies = held.Proxies;
        if (TryTable(data, "proxy", out List<Dictionary<string, JsonElement>>? proxyRows))
        {
            var members = new Dictionary<ulong, ZabbixProxyGroupMap.Member>();
            foreach (Dictionary<string, JsonElement> row in proxyRows)
                if (Id(row, "proxyid") is { } id && Text(row, "name") is { } name) members[id] = new(name, Text(row, "local_address") ?? string.Empty, Text(row, "local_port") ?? string.Empty);
            proxies = members.ToFrozenDictionary();
        }
        Dictionary<ulong, ZabbixProxyGroupMap.Assignment> hosts = IsFullSync(group) ? [] : new(held.Hosts);
        foreach (ulong gone in Ids(group, "del_hostproxyids")) _ = hosts.Remove(gone);
        if (TryTable(data, "host_proxy", out List<Dictionary<string, JsonElement>>? hostRows))
            foreach (Dictionary<string, JsonElement> row in hostRows)
            {
                if (Id(row, "hostproxyid") is not { } id || Id(row, "proxyid") is not { } proxyId || Text(row, "host") is not { Length: > 0 } host) continue;
                hosts[id] = new(proxyId, Long(row, "revision") ?? 0, new ZabbixProxyConfigurationHost(default, host, host, ZabbixHostStatus.Enabled)
                {
                    TlsAccept = Long(row, "tls_accept") is { } accept ? (ZabbixTlsAcceptModes)accept : ZabbixTlsAcceptModes.Unencrypted,
                    TlsPskIdentity = Text(row, "tls_psk_identity") ?? string.Empty,
                    TlsPsk = Text(row, "tls_psk") ?? string.Empty,
                    TlsIssuer = Text(row, "tls_issuer") ?? string.Empty,
                    TlsSubject = Text(row, "tls_subject") ?? string.Empty,
                });
            }
        TimeSpan delay = group.TryGetProperty("failover_delay", out JsonElement written) && written.ValueKind == JsonValueKind.String
            && written.GetString() is { } period && ZabbixDuration.FromReply(period).Length is { } length ? length : s_failoverDelay;
        return new ZabbixProxyGroupMap(delay, proxies, hosts.ToFrozenDictionary());
    }

    // A proxy group's failover period by default (proxy_group.failover_delay).
    private static readonly TimeSpan s_failoverDelay = TimeSpan.FromMinutes(1);

    // The discovery rules: the server sends every enabled rule with every check whenever it sends any, so the tables replace
    // what was held (seen on 7.0.33, 7.4.17 and 8.0.0: a rule deleted or disabled is only missing). Null when not sent.
    private static FrozenDictionary<ZabbixNetworkDiscoveryRuleId, ZabbixProxyConfigurationNetworkDiscoveryRule>? NetworkDiscoveryRulesOf(JsonElement data)
    {
        if (!TryTable(data, "drules", out List<Dictionary<string, JsonElement>>? ruleRows)) return null;
        var checks = new Dictionary<ZabbixNetworkDiscoveryRuleId, List<ZabbixProxyConfigurationNetworkDiscoveryCheck>>();
        if (TryTable(data, "dchecks", out List<Dictionary<string, JsonElement>>? checkRows))
            foreach (Dictionary<string, JsonElement> row in checkRows)
            {
                if (Id(row, "dcheckid") is not { } checkId || Id(row, "druleid") is not { } owner) continue;
                if (!checks.TryGetValue(owner, out List<ZabbixProxyConfigurationNetworkDiscoveryCheck>? held)) checks[owner] = held = [];
                held.Add(new ZabbixProxyConfigurationNetworkDiscoveryCheck(checkId, (ZabbixNetworkDiscoveryCheckType)(Long(row, "type") ?? 0))
                {
                    Key = Text(row, "key_") ?? string.Empty,
                    Ports = Text(row, "ports") ?? string.Empty,
                    Unique = Long(row, "uniq") == 1,
                    HostSource = (ZabbixDiscoveredNameSource)(Long(row, "host_source") ?? 0),
                    NameSource = (ZabbixDiscoveredNameSource)(Long(row, "name_source") ?? 0),
                    AllowRedirect = Long(row, "allow_redirect") == 1,
                });
            }
        var rules = new Dictionary<ZabbixNetworkDiscoveryRuleId, ZabbixProxyConfigurationNetworkDiscoveryRule>();
        foreach (Dictionary<string, JsonElement> row in ruleRows)
        {
            if (Id(row, "druleid") is not { } id || Text(row, "name") is not { } name) continue;
            rules[id] = new ZabbixProxyConfigurationNetworkDiscoveryRule(id, name, Text(row, "iprange") ?? string.Empty,
                ZabbixDuration.FromReply(Text(row, "delay") ?? string.Empty), checks.TryGetValue(id, out List<ZabbixProxyConfigurationNetworkDiscoveryCheck>? own) ? [.. own] : [])
            {
                ConcurrencyMax = (int)(Long(row, "concurrency_max") ?? 0),
            };
        }
        return rules.ToFrozenDictionary();
    }

    // The global regular expressions: both tables come whole when any of them changed (seen on 7.0.33, 7.4.17 and 8.0.0), so
    // they replace what was held. Null when not sent.
    private static FrozenDictionary<string, ZabbixGlobalRegularExpression>? RegularExpressionsOf(JsonElement data)
    {
        if (!TryTable(data, "regexps", out List<Dictionary<string, JsonElement>>? nameRows)) return null;
        var names = new Dictionary<ulong, string>();
        foreach (Dictionary<string, JsonElement> row in nameRows)
            if (Id(row, "regexpid") is { } id && Text(row, "name") is { } name) names[id] = name;
        var rows = new List<ZabbixGlobalRegularExpressionRow>();
        if (TryTable(data, "expressions", out List<Dictionary<string, JsonElement>>? expressionRows))
            foreach (Dictionary<string, JsonElement> row in expressionRows)
                if (Id(row, "regexpid") is { } owner && names.TryGetValue(owner, out string? name) && Text(row, "expression") is { } expression)
                    rows.Add(new ZabbixGlobalRegularExpressionRow(name, expression, (int)(Long(row, "expression_type") ?? 0), Text(row, "exp_delimiter"), (int)(Long(row, "case_sensitive") ?? 0)));
        return ZabbixGlobalRegularExpression.FromRows(rows);
    }

    // Autoregistration's connections and key, and the vault: each kept when the reply doesn't carry it.
    private static Private PrivateOf(JsonElement reply, JsonElement data, Draft draft, Private held)
    {
        bool keyed = TryTable(data, "config_autoreg_tls", out List<Dictionary<string, JsonElement>>? rows);
        Dictionary<string, JsonElement>? key = rows is [var first, ..] ? first : null;
        return new Private
        {
            AutoregistrationAccept = AutoregistrationAcceptOf(data) is { } accept ? (ZabbixTlsAcceptModes)accept : held.AutoregistrationAccept,
            AutoregistrationIdentity = keyed ? KeyText("tls_psk_identity") : held.AutoregistrationIdentity,
            AutoregistrationPsk = keyed ? KeyText("tls_psk") : held.AutoregistrationPsk,
            VaultMacros = draft.VaultMacros.ToFrozenDictionary(),
            VaultSecrets = VaultSecretsOf(reply, held.VaultSecrets),
            Group = GroupOf(reply, data, held.Group),
        };

        string KeyText(string column) => key is null ? string.Empty : Text(key, column) ?? string.Empty;
    }

    // {"path":{"key":"value"}}, the paths the reply's macros name; a path sent again replaces what it held.
    private static FrozenDictionary<string, string> VaultSecretsOf(JsonElement reply, FrozenDictionary<string, string> held)
    {
        if (!reply.TryGetProperty("macro.secrets", out JsonElement paths) || paths.ValueKind != JsonValueKind.Object || !paths.EnumerateObject().Any()) return held;
        var vault = new Dictionary<string, string>(held, StringComparer.Ordinal);
        foreach (JsonProperty path in paths.EnumerateObject().Where(static path => path.Value.ValueKind == JsonValueKind.Object))
        {
            foreach (string stale in vault.Keys.Where(name => name.StartsWith(path.Name + ":", StringComparison.Ordinal)).ToList()) _ = vault.Remove(stale);
            foreach (JsonProperty secret in path.Value.EnumerateObject())
                if (secret.Value.ValueKind == JsonValueKind.String && secret.Value.GetString() is { } value) vault[$"{path.Name}:{secret.Name}"] = value;
        }
        return vault.ToFrozenDictionary(StringComparer.Ordinal);
    }

    // 7.0 sends autoreg_tls_accept as a column of config, 7.4 and 8.0 as a row of settings.
    private static long? AutoregistrationAcceptOf(JsonElement data)
    {
        if (TryTable(data, "config", out List<Dictionary<string, JsonElement>>? configRows) && configRows.Count > 0) return Long(configRows[0], "autoreg_tls_accept");
        if (TryTable(data, "settings", out List<Dictionary<string, JsonElement>>? settingRows))
            foreach (Dictionary<string, JsonElement> row in settingRows)
                if (Text(row, "name") == "autoreg_tls_accept") return Long(row, "value_int");
        return null;
    }

    // The interfaces in the reply, by host: the server sends a host's with the host, all of them.
    private static Dictionary<ZabbixHostId, List<ZabbixProxyConfigurationInterface>> InterfacesOf(JsonElement data)
    {
        var interfaces = new Dictionary<ZabbixHostId, List<ZabbixProxyConfigurationInterface>>();
        if (!TryTable(data, "interface", out List<Dictionary<string, JsonElement>>? rows)) return interfaces;
        foreach (Dictionary<string, JsonElement> row in rows)
        {
            if (Id(row, "interfaceid") is not { } interfaceId || Id(row, "hostid") is not { } hostId) continue;
            if (!interfaces.TryGetValue(hostId, out List<ZabbixProxyConfigurationInterface>? held)) interfaces[hostId] = held = [];
            held.Add(new ZabbixProxyConfigurationInterface(interfaceId, (ZabbixInterfaceType)(Long(row, "type") ?? 0))
            {
                IsMain = Long(row, "main") == 1,
                UseIP = Long(row, "useip") == 1,
                IP = Text(row, "ip") ?? string.Empty,
                Dns = Text(row, "dns") ?? string.Empty,
                Port = ZabbixPort.FromReply(Text(row, "port") ?? string.Empty),
            });
        }
        return interfaces;
    }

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

        public Dictionary<ZabbixHostId, FrozenSet<string>> VaultMacros { get; } = new(basis._private.VaultMacros);

        // Hosts: a host in the reply replaces the one held, and its items and interfaces are exactly the reply's.
        public void ApplyHosts(JsonElement data)
        {
            if (!TryTable(data, "hosts", out List<Dictionary<string, JsonElement>>? hostRows)) return;
            Dictionary<ZabbixHostId, List<ZabbixProxyConfigurationInterface>> interfaces = InterfacesOf(data);
            var updated = new HashSet<ZabbixHostId>();
            foreach (Dictionary<string, JsonElement> row in hostRows)
            {
                if (Id(row, "hostid") is not { } hostId || Text(row, "host") is not { } host) continue;
                // The TLS columns are what zbx_host_check_permissions holds a connection to; a server that sends none (a
                // table without the columns) leaves the column defaults: unencrypted only, no identity, no names.
                Hosts[hostId] = new ZabbixProxyConfigurationHost(hostId, host, Text(row, "name") ?? host, (ZabbixHostStatus)(Long(row, "status") ?? 0))
                {
                    TlsAccept = Long(row, "tls_accept") is { } accept ? (ZabbixTlsAcceptModes)accept : ZabbixTlsAcceptModes.Unencrypted,
                    TlsPskIdentity = Text(row, "tls_psk_identity") ?? string.Empty,
                    TlsPsk = Text(row, "tls_psk") ?? string.Empty,
                    TlsIssuer = Text(row, "tls_issuer") ?? string.Empty,
                    TlsSubject = Text(row, "tls_subject") ?? string.Empty,
                    Interfaces = interfaces.TryGetValue(hostId, out List<ZabbixProxyConfigurationInterface>? own) ? [.. own] : [],
                };
                updated.Add(hostId);
            }
            RemoveItemsOf(Items, updated);
        }

        public void ApplyItems(JsonElement data)
        {
            if (!TryTable(data, "items", out List<Dictionary<string, JsonElement>>? itemRows)) return;
            var positions = new Dictionary<ulong, (long, long)>();
            if (TryTable(data, "item_rtdata", out List<Dictionary<string, JsonElement>>? positionRows))
                foreach (Dictionary<string, JsonElement> row in positionRows)
                    if (Id(row, "itemid") is { } id) positions[id] = (Long(row, "lastlogsize") ?? 0, Long(row, "mtime") ?? 0);
            foreach (Dictionary<string, JsonElement> row in itemRows)
            {
                if (Id(row, "itemid") is not { } itemId || Id(row, "hostid") is not { } hostId || Text(row, "key_") is not { } key) continue;
                Items[itemId] = new ZabbixProxyConfigurationItem(itemId, hostId, key, (ZabbixItemType)(Long(row, "type") ?? 0), (ZabbixItemStatus)(Long(row, "status") ?? 0),
                    [.. ZabbixPeer.FromReply(Text(row, "trapper_hosts") ?? string.Empty)], Long(row, "allow_traps") == 1, ZabbixInterval.FromReply(Text(row, "delay") ?? string.Empty),
                    Text(row, "timeout") is { Length: > 0 } timeout ? ZabbixDuration.FromReply(timeout) : null)
                {
                    LogPosition = positions.GetValueOrDefault(itemId),
                };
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
            {
                GlobalMacros = Macros(globalRows).ToFrozenDictionary(StringComparer.Ordinal);
                HoldVaultMacros(default, globalRows);
            }
            bool hostMacrosSent = TryTable(data, "hostmacro", out List<Dictionary<string, JsonElement>>? macroRows);
            bool templatesSent = TryTable(data, "hosts_templates", out List<Dictionary<string, JsonElement>>? templateRows);
            if (!hostMacrosSent && !templatesSent) return;
            macroRows ??= [];
            templateRows ??= [];
            foreach (ZabbixHostId hostId in macroRows.Concat(templateRows).Select(HostOf).ToHashSet()) ForgetMacrosOf(hostId);
            foreach (IGrouping<ZabbixHostId, Dictionary<string, JsonElement>> host in macroRows.GroupBy(HostOf))
            {
                HostMacros[host.Key] = Macros(host).ToFrozenDictionary(StringComparer.Ordinal);
                HoldVaultMacros(host.Key, host);
            }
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

        // A macro of type 2 holds a vault path, never the value.
        private void HoldVaultMacros(ZabbixHostId owner, IEnumerable<Dictionary<string, JsonElement>> rows)
        {
            FrozenSet<string> vault = rows.Where(static row => Long(row, "type") == 2).Select(static row => Text(row, "macro") ?? string.Empty).ToFrozenSet(StringComparer.Ordinal);
            if (vault.Count > 0) VaultMacros[owner] = vault;
            else _ = VaultMacros.Remove(owner);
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
            VaultMacros.Remove(hostId);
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
