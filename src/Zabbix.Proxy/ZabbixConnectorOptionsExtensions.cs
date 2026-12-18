// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs that say who may post to a connector endpoint, as a listener's builder says who may connect
/// (<see cref="ZabbixPeersBuilderExtensions"/>): <c>services.AddZabbixConnector(options =&gt; options.AllowPeer(IPNetwork.Parse("10.0.0.0/8")))</c>.
/// Each verb adds to <see cref="ZabbixConnectorOptions.AllowedPeers"/> the text a listener's verb writes, and returns the
/// options it was called on.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixConnectorOptionsExtensions
{
    extension(ZabbixConnectorOptions options)
    {
        /// <summary>
        /// Lets the addresses of <paramref name="network"/> post. A <see langword="default"/> network is every IPv4 address,
        /// <c>0.0.0.0/0</c>, as .NET reads it.
        /// </summary>
        /// <param name="network">The network: <c>IPNetwork.Parse("10.0.0.0/8")</c>.</param>
        /// <returns>The options.</returns>
        /// <exception cref="ArgumentNullException">The options are <see langword="null"/>.</exception>
        public ZabbixConnectorOptions AllowPeer(IPNetwork network) => options.AllowPeerText(ZabbixPeer.FromIPNetwork(network).ToString());

        /// <summary>Lets <paramref name="address"/> post.</summary>
        /// <param name="address">The peer's address. An IPv4 address also matches its IPv4-mapped IPv6 form.</param>
        /// <returns>The options.</returns>
        /// <exception cref="ArgumentNullException">The options or <paramref name="address"/> are <see langword="null"/>.</exception>
        public ZabbixConnectorOptions AllowPeer(IPAddress address)
        {
            ArgumentNullException.ThrowIfNull(address);
            return options.AllowPeerText(ZabbixPeer.FromIPAddress(address).ToString());
        }

        /// <summary>
        /// Lets the addresses <paramref name="hostName"/> resolves to post. The name is resolved at each request, and one that
        /// doesn't resolve matches nothing.
        /// </summary>
        /// <param name="hostName">The peer's DNS name: <c>monitor.example</c>.</param>
        /// <returns>The options.</returns>
        /// <exception cref="ArgumentException"><paramref name="hostName"/> isn't a DNS name: pass an <see cref="IPAddress"/> or an <see cref="IPNetwork"/> for an address.</exception>
        /// <exception cref="ArgumentNullException">The options or <paramref name="hostName"/> are <see langword="null"/>.</exception>
        public ZabbixConnectorOptions AllowPeer(string hostName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(hostName);
            if (!ZabbixPeer.TryParse(hostName, out ZabbixPeer peer) || peer.HostName is not { } name)
                throw new ArgumentException($"\"{hostName}\" isn't a DNS name: pass an IPAddress or an IPNetwork for an address.", nameof(hostName));
            return options.AllowPeerText(name);
        }

        private ZabbixConnectorOptions AllowPeerText(string peer)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.AllowedPeers.Add(peer);
            return options;
        }
    }
}
