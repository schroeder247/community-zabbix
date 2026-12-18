// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Community.Zabbix.Storage;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Proxy;

/// <summary>
/// Decides which trapped values a proxy takes, by the proxy's own <c>sender_item_validator</c> and
/// <c>agent_item_validator</c> rules (<c>zbxdbwrap/proxy.c</c>); built for each configuration revision, its DNS names
/// looked up again at each configuration pull.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>the host and the key must name an item of the configuration, the key compared <b>literally</b>
/// (<c>zbx_dc_config_history_recv_get_items_by_keys</c>); the host must be monitored and the item enabled;</item>
/// <item><c>sender data</c> is taken by a <b>trapper</b> item (type 2), or an HTTP agent item (19) with
/// <c>allow_traps</c>; <c>agent data</c> by a Zabbix agent (active) item (7);</item>
/// <item>a trap's peer must be in the item's <c>trapper_hosts</c>, user macros resolved (host, then its templates, then
/// global — 8.0 items default to <c>{$TRAPPER.ALLOWED_HOSTS}</c>, <c>127.0.0.1,::1</c>): IPs, CIDR blocks and DNS names,
/// an IPv4-mapped peer matching its IPv4 form. An empty list admits everyone on a 7.x protocol and no one from 8.0
/// (by the protocol version the server announced). A proxy looks a name up when it takes a configuration and again at each
/// pull, and a lookup that fails keeps the addresses the last one found, so a DNS outage doesn't refuse a sender until the
/// configuration next changes.</item>
/// </list>
/// <see cref="GetRefusalReason"/> is the whole rule for one request, which the intake (<see cref="CreateWriter(ChannelWriter{ZabbixValue}, ZabbixProxyTrapRequest, IPAddress, Action{ZabbixValue, string})"/>) applies
/// before a trapped value reaches the store. <see cref="Knows"/> is the first rule alone, the store's <c>Admit</c>
/// predicate: the store also takes what the proxy's own checks write (an External check it runs), which no request
/// carries, so it asks for a known, enabled item of a monitored host, of any type, and leaves the type and the peer to the
/// intake. Not modelled: the host's <c>tls_accept</c> against the connection's security (<c>zbx_host_check_permissions</c>) —
/// the listener does not hand a handler the connection's TLS state — and macros other than user macros,
/// <c>{HOST.HOST}</c> and <c>{HOST.NAME}</c>.
/// </remarks>
public sealed partial class ZabbixProxyAdmission
{
    private readonly ZabbixProxyConfiguration _config;
    private readonly FrozenDictionary<ZabbixItemId, PeerList> _peers;              // by item id, trap items only
    private readonly FrozenDictionary<string, IPNetwork[]> _names;          // each name in the lists, as the last lookup that worked found it

    private ZabbixProxyAdmission(ZabbixProxyConfiguration config, ZabbixComponentVersion protocol, FrozenDictionary<ZabbixItemId, PeerList> peers, FrozenDictionary<string, IPNetwork[]> names)
    {
        _config = config;
        ProtocolVersion = protocol;
        _peers = peers;
        _names = names;
    }

    /// <summary>Nothing is admitted: no configuration yet.</summary>
    public static ZabbixProxyAdmission Empty { get; } = new(ZabbixProxyConfiguration.Empty, ZabbixProxyProtocol.Default, FrozenDictionary<ZabbixItemId, PeerList>.Empty, FrozenDictionary<string, IPNetwork[]>.Empty);

    /// <summary>The configuration the rule was built from.</summary>
    public ZabbixProxyConfiguration Configuration => _config;

    /// <summary>Gets the protocol version whose rules apply.</summary>
    public Version Protocol => ProtocolVersion.ToVersion();

    /// <summary>The protocol version whose rules apply, as the protocol compares it.</summary>
    internal ZabbixComponentVersion ProtocolVersion { get; }

    /// <summary>
    /// Builds the rule for a configuration, resolving DNS names through the system's resolver
    /// (<see cref="Dns.GetHostAddressesAsync(string, CancellationToken)"/>).
    /// </summary>
    /// <param name="config">The proxy's configuration, whose trap items' <c>trapper_hosts</c> the rule resolves.</param>
    /// <param name="protocol">The protocol version the proxy speaks.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The rule.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="config"/> or <paramref name="protocol"/> is <see langword="null"/>.</exception>
    public static ValueTask<ZabbixProxyAdmission> CreateAsync(ZabbixProxyConfiguration config, Version protocol, CancellationToken cancellationToken = default)
        => CreateAsync(config, protocol, resolve: null, cancellationToken);

    /// <summary>
    /// Builds the rule for a configuration: resolves every trap item's <c>trapper_hosts</c> (macros, then DNS names)
    /// now, so a trap costs a lookup and a prefix compare.
    /// </summary>
    /// <param name="config">The proxy's configuration, whose trap items' <c>trapper_hosts</c> the rule resolves.</param>
    /// <param name="protocol">The protocol version the proxy speaks.</param>
    /// <param name="resolve">DNS; <see cref="Dns.GetHostAddressesAsync(string, CancellationToken)"/> when <see langword="null"/>. A lookup
    /// that throws <see cref="SocketException"/> finds no one.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The rule.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="config"/> or <paramref name="protocol"/> is <see langword="null"/>.</exception>
    public static ValueTask<ZabbixProxyAdmission> CreateAsync(ZabbixProxyConfiguration config, Version protocol, ZabbixPeerResolverCallback? resolve, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(protocol);
        return BuildCoreAsync(config, ZabbixComponentVersion.FromVersion(protocol), resolve, FrozenDictionary<string, IPNetwork[]>.Empty, cancellationToken);
    }

    /// <summary>Builds the rule for a configuration, for the protocol version as the protocol compares it.</summary>
    /// <param name="config">The proxy's configuration, whose trap items' <c>trapper_hosts</c> the rule resolves.</param>
    /// <param name="protocol">The protocol version the proxy speaks.</param>
    /// <param name="resolve">DNS; the system's when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The rule.</returns>
    internal static ValueTask<ZabbixProxyAdmission> CreateAsync(ZabbixProxyConfiguration config, ZabbixComponentVersion protocol, ZabbixPeerResolverCallback? resolve, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        return BuildCoreAsync(config, protocol, resolve, FrozenDictionary<string, IPNetwork[]>.Empty, cancellationToken);
    }

    /// <summary>
    /// The rule after this one, at a configuration pull: for <paramref name="config"/> when the server handed over another
    /// configuration or the protocol changed, and otherwise this rule with its names looked up again. Either way a lookup
    /// that fails keeps the addresses this rule holds for the name, so a name looked up while DNS was down isn't held for
    /// as long as the configuration stays the same.
    /// </summary>
    /// <param name="config">The configuration pulled: the one this rule holds when nothing changed.</param>
    /// <param name="protocol">The protocol version the proxy speaks now.</param>
    /// <param name="resolve">DNS; the system's when <see langword="null"/>.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The rule: this one when nothing changed and it names no one by name.</returns>
    internal async ValueTask<ZabbixProxyAdmission> NextAsync(ZabbixProxyConfiguration config, ZabbixComponentVersion protocol, ZabbixPeerResolverCallback? resolve, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(config, _config) || protocol != ProtocolVersion) return await BuildCoreAsync(config, protocol, resolve, _names, cancellationToken).ConfigureAwait(false);
        if (_names.Count == 0) return this;
        return new ZabbixProxyAdmission(_config, ProtocolVersion, _peers, await LookUpAsync(_names.Keys, resolve, _names, cancellationToken).ConfigureAwait(false));
    }

    private static async ValueTask<ZabbixProxyAdmission> BuildCoreAsync(ZabbixProxyConfiguration config, ZabbixComponentVersion protocol, ZabbixPeerResolverCallback? resolve,
        FrozenDictionary<string, IPNetwork[]> last, CancellationToken cancellationToken)
    {
        bool strict = ZabbixProxyProtocol.DeniesEmptyTrapperHosts(protocol);
        var byText = new Dictionary<string, PeerList>(StringComparer.Ordinal);
        var peers = new Dictionary<ZabbixItemId, PeerList>();
        foreach (ZabbixProxyConfigurationItem item in config.Items.Values)
        {
            if (item.Type is not (ZabbixItemType.Trapper or ZabbixItemType.HttpAgent)) continue;
            if (item.TrapperHosts.Count == 0 && !strict)
            {
                peers[item.ItemId] = PeerList.Everyone;
                continue;
            }
            string written = string.Join(',', item.TrapperHosts);
            string resolved = config.Hosts.TryGetValue(item.HostId, out ZabbixProxyConfigurationHost? host) ? ResolveMacros(written, host, config) : written;
            if (!byText.TryGetValue(resolved, out PeerList? list))
            {
                list = PeerList.Parse(resolved);
                byText[resolved] = list;
            }
            peers[item.ItemId] = list;
        }
        FrozenDictionary<string, IPNetwork[]> names = await LookUpAsync(byText.Values.SelectMany(static list => list.Names), resolve, last, cancellationToken).ConfigureAwait(false);
        return new ZabbixProxyAdmission(config, protocol, peers.ToFrozenDictionary(), names);
    }

    // Each name looked up now. A lookup that fails (the resolver's SocketException: no answer, no such name) keeps the
    // addresses the last one that worked found; a name never found admits no one, as upstream's getaddrinfo that fails.
    // A name the resolver refuses outright (ArgumentException: longer than 255 characters, as a macro that held a list
    // resolves to) is one that finds no one: it never ends the configuration loop that looks it up.
    private static async ValueTask<FrozenDictionary<string, IPNetwork[]>> LookUpAsync(IEnumerable<string> names, ZabbixPeerResolverCallback? resolve, FrozenDictionary<string, IPNetwork[]> last,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, IPNetwork[]>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (found.ContainsKey(name)) continue;
            try
            {
                IReadOnlyList<IPAddress> addresses;
                if (resolve is null) addresses = await Dns.GetHostAddressesAsync(name, cancellationToken).ConfigureAwait(false);
                else addresses = await resolve(name, cancellationToken).ConfigureAwait(false);
                found[name] = [.. addresses.Select(PeerList.Single)];
            }
            catch (SocketException)
            {
                found[name] = last.GetValueOrDefault(name) ?? [];
            }
            catch (ArgumentException)
            {
                found[name] = [];
            }
        }
        return found.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// What the store takes, its <c>Admit</c> predicate: the host and key name an enabled item of a monitored host, of any
    /// type. The proxy's own checks write their values straight to the store, an External check's as much as a trap item's;
    /// a value from outside has passed the item's type and <c>trapper_hosts</c> at the intake (<see cref="CreateWriter(ChannelWriter{ZabbixValue}, ZabbixProxyTrapRequest, IPAddress, Action{ZabbixValue, string})"/>) first.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>Whether the configuration has an enabled item of a monitored host for it.</returns>
    public bool Knows(ZabbixValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _config.ItemsByKey.TryGetValue((value.HostName, value.Key.ToString()), out ZabbixProxyConfigurationItem? item)
               && item.Status == ZabbixItemStatus.Active && _config.Hosts[item.HostId].Status == ZabbixHostStatus.Enabled;
    }

    /// <summary>The whole rule for one value of one request: why it is refused, or <see langword="null"/> when it is admitted.</summary>
    /// <param name="value">The value.</param>
    /// <param name="request">The request that carried it.</param>
    /// <param name="peer">Who sent it.</param>
    /// <returns>The refusal, or <see langword="null"/>.</returns>
    public string? GetRefusalReason(ZabbixValue value, ZabbixProxyTrapRequest request, IPAddress? peer)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!_config.ItemsByKey.TryGetValue((value.HostName, value.Key.ToString()), out ZabbixProxyConfigurationItem? item)) return "no such host and key in the configuration";
        if (_config.Hosts[item.HostId].Status != ZabbixHostStatus.Enabled) return "the host is not monitored";
        if (item.Status != ZabbixItemStatus.Active) return "the item is disabled";
        if (request == ZabbixProxyTrapRequest.AgentData)
            return item.Type == ZabbixItemType.ZabbixActive ? null : string.Create(CultureInfo.InvariantCulture, $"item type \"{(int)item.Type}\" does not take agent data");
        switch (item.Type)
        {
            case ZabbixItemType.HttpAgent when !item.AllowTraps:
                return "trapping is not enabled";
            case ZabbixItemType.HttpAgent:
            case ZabbixItemType.Trapper:
                break;
            default:
                return string.Create(CultureInfo.InvariantCulture, $"item type \"{(int)item.Type}\" cannot be used with traps");
        }
        return _peers.TryGetValue(item.ItemId, out PeerList? allowed) && allowed.Contains(peer, _names)
            ? null
            : $"the peer {peer} is not one of the item's allowed hosts \"{string.Join(',', item.TrapperHosts)}\"";
    }

    /// <summary>
    /// A writer that admits by this rule for one request, telling no one of a refusal; see
    /// <see cref="CreateWriter(ChannelWriter{ZabbixValue}, ZabbixProxyTrapRequest, IPAddress, Action{ZabbixValue, string})"/>.
    /// </summary>
    /// <param name="store">Where admitted values go.</param>
    /// <param name="request">The request the values arrive in.</param>
    /// <param name="peer">The request's peer.</param>
    /// <returns>The writer.</returns>
    public ChannelWriter<ZabbixValue> CreateWriter(ChannelWriter<ZabbixValue> store, ZabbixProxyTrapRequest request, IPAddress? peer) => CreateWriter(store, request, peer, refused: null);

    /// <summary>
    /// A writer that admits by this rule for one request and passes what it admits to <paramref name="store"/>: the
    /// trapper writes to it, so its <c>processed</c>/<c>failed</c> counts are Zabbix's. The trapper writes through a
    /// <see cref="ChannelWriter{T}"/> and the peer is the request's; the store's <c>Admit</c> predicate sees only the
    /// value, and the proxy's own checks write there too, so it holds only the first rule (<see cref="Knows"/>), never the
    /// item's type or <c>trapper_hosts</c>. A writer per request is the narrowest place the peer and the request kind exist
    /// together.
    /// </summary>
    /// <param name="store">Where admitted values go.</param>
    /// <param name="request">The request the values arrive in.</param>
    /// <param name="peer">The request's peer.</param>
    /// <param name="refused">Told of each refusal (to log and count it); none is told when <see langword="null"/>.</param>
    /// <returns>The writer.</returns>
    public ChannelWriter<ZabbixValue> CreateWriter(ChannelWriter<ZabbixValue> store, ZabbixProxyTrapRequest request, IPAddress? peer, Action<ZabbixValue, string>? refused)
    {
        ArgumentNullException.ThrowIfNull(store);
        return new Intake(this, store, request, peer, refused);
    }

    // ----- trapper_hosts -------------------------------------------------------------------------------------------

    [GeneratedRegex(@"\{\$[A-Z0-9_.]+(?::(?:""(?:[^""\\]|\\.)*""|[^}]*))?\}|\{HOST\.(?:HOST|NAME)\}", RegexOptions.CultureInvariant)]
    private static partial Regex MacroPattern();

    /// <summary>Resolves user macros (host, its templates breadth-first, global; a context macro falls back to its base) and <c>{HOST.HOST}</c>/<c>{HOST.NAME}</c>. An unknown macro stays as written, which matches no peer.</summary>
    internal static string ResolveMacros(string text, ZabbixProxyConfigurationHost host, ZabbixProxyConfiguration config)
        => MacroPattern().Replace(text, match => match.Value switch
        {
            "{HOST.HOST}" => host.HostName,
            "{HOST.NAME}" => host.Name,
            _ => UserMacro(match.Value, host.HostId, config) ?? match.Value,
        });

    private static string? UserMacro(string macro, ZabbixHostId hostId, ZabbixProxyConfiguration config)
    {
        int colon = macro.IndexOf(':', StringComparison.Ordinal);
        string? plain = colon < 0 ? null : string.Concat(macro.AsSpan(0, colon), "}");
        foreach (string name in plain is null ? [macro] : new[] { macro, plain })
        {
            var seen = new HashSet<ZabbixHostId>();
            var queue = new Queue<ZabbixHostId>([hostId]);
            while (queue.TryDequeue(out ZabbixHostId id))
            {
                if (!seen.Add(id)) continue;
                if (config.HostMacros.TryGetValue(id, out IReadOnlyDictionary<string, string>? macros) && macros.TryGetValue(name, out string? value)) return value;
                if (config.Templates.TryGetValue(id, out ImmutableArray<ZabbixHostId> templates)) foreach (ZabbixHostId template in templates) queue.Enqueue(template);
            }
            if (config.GlobalMacros.TryGetValue(name, out string? global)) return global;
        }
        return null;
    }

    /// <summary>
    /// An item's allowed peers, as <c>zbx_tcp_check_allowed_peers_info</c> reads them: comma-separated, each an address, a
    /// CIDR block or a DNS name (looked up by the rule, <see cref="LookUpAsync"/>). An empty list admits no one. Parsed here
    /// rather than by <see cref="IPNetwork.Parse(string)"/> alone, which throws on a bare address and a name.
    /// </summary>
    private sealed class PeerList
    {
        private readonly IPNetwork[] _networks;
        private readonly bool _everyone;

        private PeerList(IPNetwork[] networks, string[] names, bool everyone)
        {
            _networks = networks;
            Names = names;
            _everyone = everyone;
        }

        public static PeerList Everyone { get; } = new([], [], everyone: true);

        /// <summary>The list's DNS names, which the rule looks up.</summary>
        public string[] Names { get; }

        // Each entry of the resolved text: an address or a block as itself, anything else a name; an entry a macro left as
        // it was finds no one.
        public static PeerList Parse(string text)
        {
            var networks = new List<IPNetwork>();
            var names = new List<string>();
            foreach (ZabbixPeer entry in ZabbixPeer.FromReply(text))
            {
                if (entry.Network is { } block) networks.Add(Normalise(block));
                else if (entry.ToString() is { Length: > 0 } name) names.Add(name);
            }
            return new PeerList([.. networks], [.. names], everyone: false);
        }

        // Whether the peer is in the list: its addresses and blocks, then its names as the rule last found them.
        public bool Contains(IPAddress? peer, FrozenDictionary<string, IPNetwork[]> found)
        {
            if (_everyone) return true;
            if (peer is null) return false;
            IPAddress address = peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4() : peer;
            foreach (IPNetwork network in _networks)
                if (network.Contains(address)) return true;
            foreach (string name in Names)
                if (found.TryGetValue(name, out IPNetwork[]? hosts))
                    foreach (IPNetwork host in hosts)
                        if (host.Contains(address)) return true;
            return false;
        }

        public static IPNetwork Single(IPAddress address)
        {
            IPAddress plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
            return new IPNetwork(plain, plain.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);
        }

        private static IPNetwork Normalise(IPNetwork block)
            => block.BaseAddress.IsIPv4MappedToIPv6 ? new IPNetwork(block.BaseAddress.MapToIPv4(), Math.Max(0, block.PrefixLength - 96)) : block;
    }

    // The per-request writer: the rule at the door, then the store.
    private sealed class Intake(ZabbixProxyAdmission rule, ChannelWriter<ZabbixValue> store, ZabbixProxyTrapRequest request, IPAddress? peer, Action<ZabbixValue, string>? refused)
        : ChannelWriter<ZabbixValue>, IZabbixDurableWriter<ZabbixValue>
    {
        public override bool TryWrite(ZabbixValue item) => Admitted(item) && store.TryWrite(item);

        public ValueTask<bool> TryWriteDurablyAsync(ZabbixValue item, CancellationToken cancellationToken)
            => !Admitted(item) ? ValueTask.FromResult(false)
            : store is IZabbixDurableWriter<ZabbixValue> durable ? durable.TryWriteDurablyAsync(item, cancellationToken)
            : ValueTask.FromResult(store.TryWrite(item));

        private bool Admitted(ZabbixValue item)
        {
            if (rule.GetRefusalReason(item, request, peer) is not { } reason) return true;
            refused?.Invoke(item, reason);
            return false;
        }

        public override ValueTask<bool> WaitToWriteAsync(CancellationToken cancellationToken = default) => store.WaitToWriteAsync(cancellationToken);

        public override bool TryComplete(Exception? error = null) => false;               // the request does not own the store
    }
}

/// <summary>
/// Logging a refused trap as Zabbix does: a warning naming the item, the host, the peer and the rule; but once per host,
/// key and reason an hour (<see cref="ZabbixProxyTelemetry.RefusedValues"/>), so a sender that repeats a wrong key every
/// second is said once and counted every time.
/// </summary>
internal static class ZabbixProxyAdmissionLogging
{
    public static Action<ZabbixValue, string> Refused(ILogger logger, string proxy, IPAddress? peer, ZabbixProxyTelemetry telemetry)
        => (value, reason) =>
        {
            telemetry.Values(proxy, ZabbixProxyTelemetry.Refused, 1);
            if (!logger.IsEnabled(LogLevel.Warning)) return;
            string key = value.Key.ToString();
            if (telemetry.RefusedValues.ShouldLog((value.HostName, key, reason))) ProxyLog.ProxyValueRefused(logger, proxy, value.HostName, key, peer?.ToString() ?? Listening.ListenerLog.UnknownPeer, reason);
        };
}
