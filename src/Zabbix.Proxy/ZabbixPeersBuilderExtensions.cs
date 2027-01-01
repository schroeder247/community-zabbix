// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Community.Zabbix.Listening;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs that say where a listener listens and who may connect to it, the same on every builder of something
/// peers connect to (<see cref="IZabbixPeersBuilder"/>): a listener's, a passive agent's, and a proxy's, whose listener is
/// its trapper. Each verb writes the listener's options, in order with the builder's other verbs, and returns the builder
/// it was called on.
/// </summary>
/// <remarks>
/// The options keep the text that configuration spells, Zabbix's <c>Server=</c> line for who may connect and a key as hex
/// digits, so a configuration section can fill them. The verbs take the .NET types and write that text, each peer as its
/// <see cref="ZabbixPeer"/> spells it. The <c>Listen</c> verbs are Kestrel's: each call adds one endpoint, with its own
/// port, to <see cref="ZabbixListenerOptions.EndPoints"/>.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixPeersBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPeersBuilder
    {
        /// <summary>
        /// Listens on <paramref name="endPoint"/>, as Kestrel's <c>Listen</c> does: each call adds an endpoint, a socket of
        /// its own. A proxy's trapper is turned on.
        /// </summary>
        /// <param name="endPoint">The address and port; port <c>0</c> lets the platform pick one.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="endPoint"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Listen(new IPEndPoint(IPAddress.Parse("10.0.0.5"), 10051));
        /// </code>
        /// </example>
        public TBuilder Listen(IPEndPoint endPoint)
        {
            ArgumentNullException.ThrowIfNull(endPoint);
            return builder.AddEndPoints(new IPEndPoint(endPoint.Address, endPoint.Port));
        }

        /// <summary>
        /// Listens on <paramref name="address"/> at <paramref name="port"/>, as Kestrel's <c>Listen</c> does: each call adds
        /// an endpoint, a socket of its own. A proxy's trapper is turned on.
        /// </summary>
        /// <param name="address">The address: <see cref="IPAddress.Any"/> for every IPv4 interface alone.</param>
        /// <param name="port">The port; <c>0</c> lets the platform pick one.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="address"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> isn't 0 to 65535.</exception>
        public TBuilder Listen(IPAddress address, int port)
        {
            ArgumentNullException.ThrowIfNull(address);
            CheckPort(port);
            return builder.AddEndPoints(new IPEndPoint(address, port));
        }

        /// <summary>
        /// Listens on the loopback addresses at <paramref name="port"/>, <c>127.0.0.1</c> and <c>::1</c>, as Kestrel's
        /// <c>ListenLocalhost</c> does. A host without IPv6 binds <c>127.0.0.1</c> alone. A proxy's trapper is turned on.
        /// </summary>
        /// <param name="port">The port, 1 to 65535: the two addresses share it, so the platform can't pick one.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> isn't 1 to 65535.</exception>
        public TBuilder ListenLocalhost(int port)
        {
            ArgumentOutOfRangeException.ThrowIfZero(port);
            CheckPort(port);
            return builder.AddEndPoints(new IPEndPoint(IPAddress.Loopback, port), new IPEndPoint(IPAddress.IPv6Loopback, port));
        }

        /// <summary>
        /// Listens on every interface at <paramref name="port"/>, as Kestrel's <c>ListenAnyIP</c> does: one socket at
        /// <c>[::]</c> that takes IPv4 and IPv6 peers, or at <c>0.0.0.0</c> on a host without IPv6. A proxy's trapper is
        /// turned on.
        /// </summary>
        /// <param name="port">The port; <c>0</c> lets the platform pick one.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> isn't 0 to 65535.</exception>
        public TBuilder ListenAnyIP(int port)
        {
            CheckPort(port);
            return builder.AddEndPoints(new IPEndPoint(IPAddress.IPv6Any, port));
        }

        /// <summary>
        /// Lets the addresses of <paramref name="network"/> connect, as a CIDR block on Zabbix's <c>Server=</c> line does. A
        /// <see langword="default"/> network is every IPv4 address, <c>0.0.0.0/0</c>, as .NET reads it.
        /// </summary>
        /// <param name="network">The network: <c>IPNetwork.Parse("10.0.0.0/8")</c>.</param>
        /// <returns>The builder.</returns>
        public TBuilder AllowPeer(IPNetwork network) => builder.AllowPeerText(ZabbixPeer.FromIPNetwork(network).ToString());

        /// <summary>Lets <paramref name="address"/> connect, as an address on Zabbix's <c>Server=</c> line does.</summary>
        /// <param name="address">The peer's address. An IPv4 address also matches its IPv4-mapped IPv6 form.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="address"/> is <see langword="null"/>.</exception>
        public TBuilder AllowPeer(IPAddress address)
        {
            ArgumentNullException.ThrowIfNull(address);
            return builder.AllowPeerText(ZabbixPeer.FromIPAddress(address).ToString());
        }

        /// <summary>
        /// Lets the addresses <paramref name="hostName"/> resolves to connect, as a DNS name on Zabbix's <c>Server=</c> line
        /// does. The name is resolved at each connection, and one that doesn't resolve matches nothing.
        /// </summary>
        /// <param name="hostName">The peer's DNS name: <c>monitor.example</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="hostName"/> isn't a DNS name: pass an <see cref="IPAddress"/> or an <see cref="IPNetwork"/> for an address.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="hostName"/> is <see langword="null"/>.</exception>
        public TBuilder AllowPeer(string hostName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hostName);
            if (!ZabbixPeer.TryParse(hostName, out ZabbixPeer peer) || peer.HostName is not { } name)
                throw new ArgumentException($"\"{hostName}\" isn't a DNS name: pass an IPAddress or an IPNetwork for an address.", nameof(hostName));
            return builder.AllowPeerText(name);
        }

        /// <summary>
        /// Lets a peer that presents <paramref name="identity"/> connect over TLS with <paramref name="key"/>, as an entry of the
        /// listener's <see cref="ZabbixListenerOptions.AllowedPsks"/>: a trapper takes each sending host by its own identity.
        /// A listener that accepted only unencrypted connections, as it does unless set, then accepts pre-shared-key ones
        /// only; one that accepted more kinds keeps them. A later call for the same identity replaces its key.
        /// </summary>
        /// <param name="identity">The identity the peer presents (its <c>TLSPSKIdentity</c>).</param>
        /// <param name="key">
        /// The key, 16 to 256 bytes: what the peer's <c>TLSPSKFile</c> holds as hex digits. The options keep it as that text.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="identity"/> is empty, or <paramref name="key"/> isn't 16 to 256 bytes.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="identity"/> is <see langword="null"/>.</exception>
        public TBuilder AllowPsk(string identity, [ZabbixSecret] ReadOnlySpan<byte> key)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrEmpty(identity);
            string hex = ZabbixListenerTls.Hex(key, nameof(key));
            builder.ConfigureListener(options =>
            {
                options.AllowedPsks[identity] = hex;
                ZabbixListenerTls.Accept(options, ZabbixTlsAcceptModes.Psk);
            });
            return builder;
        }

        // Endpoints the listener binds; on a proxy, the trapper the endpoints belong to opens.
        private TBuilder AddEndPoints(params IPEndPoint[] endPoints)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureListener(options =>
            {
                foreach (IPEndPoint endPoint in endPoints) options.EndPoints.Add(endPoint);
            });
            if (builder is IZabbixProxyBuilder proxy) proxy.Services.Configure<ZabbixProxyOptions>(proxy.Name, options => options.UseTrapper = true);
            return builder;
        }

        // One entry of the Server= line the options keep.
        private TBuilder AllowPeerText(string peer)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureListener(options => options.AllowedPeers.Add(peer));
            return builder;
        }
    }

    // A port as a socket takes it; every verb's parameter is named port.
    private static void CheckPort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
    }
}
