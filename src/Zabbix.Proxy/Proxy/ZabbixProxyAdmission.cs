// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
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
/// <item>the connection must be one the host accepts (<c>zbx_host_check_permissions</c>, <see cref="GetConnectionRefusalReason"/>):
/// of a kind in the host's <c>tls_accept</c>; over a pre-shared key, under the host's own <c>tls_psk_identity</c>; over
/// certificates, with the host's <c>tls_issuer</c> and <c>tls_subject</c> where the server set them. The proxy's
/// listener takes a host's key from the configuration, beside the keys it is given itself.</item>
/// </list>
/// <see cref="GetRefusalReason"/> is the whole rule for one request, which the intake (<see cref="CreateWriter(ChannelWriter{ZabbixValue}, ZabbixProxyTrapRequest, IPAddress, ZabbixConnectionSecurity, Action{ZabbixValue, string})"/>) applies
/// before a trapped value reaches the store. <see cref="Knows"/> is the first rule alone, the store's <c>Admit</c>
/// predicate: the store also takes what the proxy's own checks write (an External check it runs), which no request
/// carries, so it asks for a known, enabled item of a monitored host, of any type, and leaves the type and the peer to the
/// intake.
/// </remarks>
public sealed class ZabbixProxyAdmission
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
            string resolved = config.Hosts.TryGetValue(item.HostId, out ZabbixProxyConfigurationHost? host) ? config.ResolveMacros(written, host) : written;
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
    /// a value from outside has passed the item's type, its <c>trapper_hosts</c> and the host's connection rule at the intake
    /// (<see cref="CreateWriter(ChannelWriter{ZabbixValue}, ZabbixProxyTrapRequest, IPAddress, ZabbixConnectionSecurity, Action{ZabbixValue, string})"/>) first.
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
    /// <param name="security">How the request's connection is protected and who its peer proved to be (<see cref="ZabbixRequest.Security"/>).</param>
    /// <returns>The refusal, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> or <paramref name="security"/> is <see langword="null"/>.</exception>
    public string? GetRefusalReason(ZabbixValue value, ZabbixProxyTrapRequest request, IPAddress? peer, ZabbixConnectionSecurity security)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(security);
        if (!_config.ItemsByKey.TryGetValue((value.HostName, value.Key.ToString()), out ZabbixProxyConfigurationItem? item)) return "no such host and key in the configuration";
        return GetItemRefusalReason(item, request, peer, security);
    }

    /// <summary>The rule for any value of an item.</summary>
    internal string? GetItemRefusalReason(ZabbixProxyConfigurationItem item, ZabbixProxyTrapRequest request, IPAddress? peer, ZabbixConnectionSecurity security)
    {
        ZabbixProxyConfigurationHost host = _config.Hosts[item.HostId];
        if (host.Status != ZabbixHostStatus.Enabled) return "the host is not monitored";
        if (item.Status != ZabbixItemStatus.Active) return "the item is disabled";
        if (request == ZabbixProxyTrapRequest.AgentData)
            return item.Type == ZabbixItemType.ZabbixActive ? GetConnectionRefusalReason(host, security) : string.Create(CultureInfo.InvariantCulture, $"item type \"{(int)item.Type}\" does not take agent data");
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
            ? GetConnectionRefusalReason(host, security)
            : $"the peer {peer} is not one of the item's allowed hosts \"{string.Join(',', item.TrapperHosts)}\"";
    }

    /// <summary>
    /// Whether a host accepts a connection, as <c>zbx_host_check_permissions</c> (<c>zbxdbwrap/proxy.c</c>) decides it for
    /// every value and <c>zbx_dc_check_host_conn_permissions</c> for <c>active checks</c>: the connection's kind must be in
    /// the host's <c>tls_accept</c>; a certificate's issuer and subject must be the host's <c>tls_issuer</c> and
    /// <c>tls_subject</c> where those are set, compared as text, ordinally (upstream's <c>strcmp</c> on the RFC 2253 form);
    /// and a pre-shared key must be the one under the host's <c>tls_psk_identity</c>, compared byte for byte.
    /// </summary>
    /// <param name="host">The host the request is for.</param>
    /// <param name="security">How the request's connection is protected and who its peer proved to be.</param>
    /// <returns>The refusal, in the words upstream logs it for a value, or <see langword="null"/> when the host accepts the connection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> or <paramref name="security"/> is <see langword="null"/>.</exception>
    public static string? GetConnectionRefusalReason(ZabbixProxyConfigurationHost host, ZabbixConnectionSecurity security)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(security);
        return Mismatch(host, security) switch
        {
            ConnectionMismatch.None => null,
            ConnectionMismatch.Kind => NotAllowed(host, security),
            ConnectionMismatch.Issuer => $"host \"{host.HostName}\" certificate issuer does not match",
            ConnectionMismatch.Subject => $"host \"{host.HostName}\" certificate subject does not match",
            _ => $"host \"{host.HostName}\" is using false PSK identity",
        };
    }

    /// <summary>
    /// The same rule in the words upstream answers <c>active checks</c> with (<c>zbx_dc_check_host_conn_permissions</c>
    /// and <c>zbx_tls_validate_attr</c>): <c>host "%s": false PSK identity</c>, and <c>missing PSK</c> for a host that has
    /// no key at all.
    /// </summary>
    internal static string? GetActiveChecksRefusalReason(ZabbixProxyConfigurationHost host, ZabbixConnectionSecurity security)
        => Mismatch(host, security) switch
        {
            ConnectionMismatch.None => null,
            ConnectionMismatch.Kind => NotAllowed(host, security),
            ConnectionMismatch.Issuer => $"host \"{host.HostName}\": certificate issuer does not match",
            ConnectionMismatch.Subject => $"host \"{host.HostName}\": certificate subject does not match",
            _ => host.TlsPskIdentity.Length == 0 ? $"host \"{host.HostName}\": missing PSK" : $"host \"{host.HostName}\": false PSK identity",
        };

    /// <summary>
    /// Why a host the configuration doesn't know may not register over a connection, or <see langword="null"/>: its kind must
    /// be in the server's <c>autoreg_tls_accept</c>, and a pre-shared key must be autoregistration's, never another host's.
    /// </summary>
    internal static string? GetAutoregistrationRefusalReason(string host, ZabbixProxyConfiguration config, ZabbixConnectionSecurity security)
        => (config.AutoregistrationTlsAccept & KindOf(security)) == 0 ? $"host \"{host}\" is not in the configuration, and connection of type \"{ConnectionTypeName(security.Mode)}\" is not allowed for autoregistration"
            : security.Mode == ZabbixTlsConnectMode.Psk && !string.Equals(security.PskIdentity, config.AutoregistrationPskIdentity, StringComparison.Ordinal)
                ? $"host \"{host}\" is not in the configuration, and its PSK is not the one configured for autoregistration"
            : null;

    private enum ConnectionMismatch
    {
        None,
        Kind,
        Issuer,
        Subject,
        PskIdentity,
    }

    private static ConnectionMismatch Mismatch(ZabbixProxyConfigurationHost host, ZabbixConnectionSecurity security)
    {
        if ((host.TlsAccept & KindOf(security)) == 0) return ConnectionMismatch.Kind;
        return security.Mode switch
        {
            ZabbixTlsConnectMode.Certificate when host.TlsIssuer.Length > 0 && !string.Equals(host.TlsIssuer, security.CertificateIssuer, StringComparison.Ordinal) => ConnectionMismatch.Issuer,
            ZabbixTlsConnectMode.Certificate when host.TlsSubject.Length > 0 && !string.Equals(host.TlsSubject, security.CertificateSubject, StringComparison.Ordinal) => ConnectionMismatch.Subject,
            ZabbixTlsConnectMode.Psk when !string.Equals(host.TlsPskIdentity, security.PskIdentity, StringComparison.Ordinal) => ConnectionMismatch.PskIdentity,
            _ => ConnectionMismatch.None,
        };
    }

    private static ZabbixTlsAcceptModes KindOf(ZabbixConnectionSecurity security) => security.Mode switch
    {
        ZabbixTlsConnectMode.Unencrypted => ZabbixTlsAcceptModes.Unencrypted,
        ZabbixTlsConnectMode.Psk => ZabbixTlsAcceptModes.Psk,
        ZabbixTlsConnectMode.Certificate => ZabbixTlsAcceptModes.Certificate,
        _ => ZabbixTlsAcceptModes.None,
    };

    private static string NotAllowed(ZabbixProxyConfigurationHost host, ZabbixConnectionSecurity security)
        => $"connection of type \"{ConnectionTypeName(security.Mode)}\" is not allowed for host \"{host.HostName}\"";

    /// <summary>A connection's kind as upstream's logs and refusals name it (<c>zbx_tcp_connection_type_name</c>).</summary>
    private static string ConnectionTypeName(ZabbixTlsConnectMode mode) => mode switch
    {
        ZabbixTlsConnectMode.Unencrypted => "unencrypted",
        ZabbixTlsConnectMode.Certificate => "TLS with certificate",
        ZabbixTlsConnectMode.Psk => "TLS with PSK",
        _ => "unknown",
    };

    /// <summary>
    /// A writer that admits by this rule for one request, without a refusal callback. For a refused value
    /// <c>TryWrite</c> returns false and <c>WriteAsync</c> fails with <see cref="InvalidOperationException"/>. See
    /// <see cref="CreateWriter(ChannelWriter{ZabbixValue}, ZabbixProxyTrapRequest, IPAddress, ZabbixConnectionSecurity, Action{ZabbixValue, string})"/>.
    /// </summary>
    /// <param name="store">Where admitted values go.</param>
    /// <param name="request">The request the values arrive in.</param>
    /// <param name="peer">The request's peer.</param>
    /// <param name="security">How the request's connection is protected and who its peer proved to be (<see cref="ZabbixRequest.Security"/>).</param>
    /// <returns>The writer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> or <paramref name="security"/> is <see langword="null"/>.</exception>
    public ChannelWriter<ZabbixValue> CreateWriter(ChannelWriter<ZabbixValue> store, ZabbixProxyTrapRequest request, IPAddress? peer, ZabbixConnectionSecurity security)
        => CreateWriter(store, request, peer, security, refused: null);

    /// <summary>
    /// A writer that admits by this rule for one request and passes what it admits to <paramref name="store"/>: the
    /// trapper writes to it, so its <c>processed</c>/<c>failed</c> counts are Zabbix's. The trapper writes through a
    /// <see cref="ChannelWriter{T}"/> and the peer is the request's; the store's <c>Admit</c> predicate sees only the
    /// value, and the proxy's own checks write there too, so it holds only the first rule (<see cref="Knows"/>), never the
    /// item's type, its <c>trapper_hosts</c> or the host's connection rule. A writer per request is the narrowest place the
    /// peer, its connection's security and the request kind exist together. For a refused value <c>TryWrite</c>
    /// returns false and <c>WriteAsync</c> fails with <see cref="InvalidOperationException"/> after reporting
    /// the refusal once. An admitted write follows the supplied writer's capacity and cancellation policy.
    /// </summary>
    /// <param name="store">Where admitted values go.</param>
    /// <param name="request">The request the values arrive in.</param>
    /// <param name="peer">The request's peer.</param>
    /// <param name="security">How the request's connection is protected and who its peer proved to be (<see cref="ZabbixRequest.Security"/>).</param>
    /// <param name="refused">Told of each refusal (to log and count it); none is told when <see langword="null"/>.</param>
    /// <returns>The writer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> or <paramref name="security"/> is <see langword="null"/>.</exception>
    public ChannelWriter<ZabbixValue> CreateWriter(ChannelWriter<ZabbixValue> store, ZabbixProxyTrapRequest request, IPAddress? peer, ZabbixConnectionSecurity security, Action<ZabbixValue, string>? refused)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(security);
        return new Intake(this, store, request, peer, security, refused);
    }

    // ----- trapper_hosts -------------------------------------------------------------------------------------------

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
    private sealed class Intake(ZabbixProxyAdmission rule, ChannelWriter<ZabbixValue> store, ZabbixProxyTrapRequest request, IPAddress? peer, ZabbixConnectionSecurity security,
        Action<ZabbixValue, string>? refused)
        : ChannelWriter<ZabbixValue>, IZabbixDurableWriter<ZabbixValue>
    {
        public override bool TryWrite(ZabbixValue item) => Admitted(item) && store.TryWrite(item);

        // ChannelWriter's default WriteAsync retries TryWrite whenever the store has room. A permanent
        // refusal would keep that loop running even on an empty store. Decide once, then let the store wait.
        public override ValueTask WriteAsync(ZabbixValue item, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled(cancellationToken);
            if (Refusal(item) is { } reason)
                return ValueTask.FromException(new InvalidOperationException($"The proxy refused the value: {reason}."));
            return store.WriteAsync(item, cancellationToken);
        }

        // A value the rule refuses is refused for good; one the store has no room for is not kept, and worth sending again.
        public ValueTask<ZabbixDurableWrite> TryWriteDurablyAsync(ZabbixValue item, CancellationToken cancellationToken)
            => !Admitted(item) ? ValueTask.FromResult(ZabbixDurableWrite.Refused)
            : store is IZabbixDurableWriter<ZabbixValue> durable ? durable.TryWriteDurablyAsync(item, cancellationToken)
            : ValueTask.FromResult(store.TryWrite(item) ? ZabbixDurableWrite.Kept : ZabbixDurableWrite.NotKept);

        private bool Admitted(ZabbixValue item) => Refusal(item) is null;

        private string? Refusal(ZabbixValue item)
        {
            string? reason = rule.GetRefusalReason(item, request, peer, security);
            if (reason is not null) refused?.Invoke(item, reason);
            return reason;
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
