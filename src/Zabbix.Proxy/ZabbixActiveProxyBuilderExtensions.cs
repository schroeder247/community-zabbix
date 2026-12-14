// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Runtime.CompilerServices;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs of an active proxy's builder, the same on the builder <see cref="ZabbixActiveProxy.CreateBuilder"/>
/// returns and on the one <see cref="ZabbixActiveProxyServiceCollectionExtensions.AddZabbixActiveProxy"/> returns. Each verb
/// writes the proxy's named options, which apply in the order of the calls, and returns the builder it was called on. The
/// verbs a passive proxy has too are <see cref="ZabbixProxyBuilderExtensions"/>', and the connection verbs, <c>WithPsk</c>
/// and the rest, <see cref="ZabbixConnectionBuilderExtensions"/>'.
/// </summary>
/// <remarks>
/// The options keep the text that configuration spells, a server as <c>host:port</c>, so <c>Bind</c> can fill them. The
/// verbs take the .NET types and write that text.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixActiveProxyBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixActiveProxyBuilder
    {
        /// <summary>
        /// Sets the server the proxy reports to, in Zabbix's spelling: one server, or the nodes of one HA cluster joined by
        /// <c>;</c>, tried in order. A proxy reports to one server or cluster, as Zabbix's proxy does, so a later call
        /// replaces it.
        /// </summary>
        /// <param name="server">
        /// The server: <c>host</c> or <c>host:port</c>, on port 10051 when it names none, or the nodes of one HA cluster:
        /// <c>"zbx-1;zbx-2"</c>. An IPv6 address with a port is bracketed: <c>[::1]:10051</c>.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="server"/> is empty, isn't a node, names a node twice, or names more than one server (<c>,</c>).</exception>
        /// <exception cref="ArgumentNullException"><paramref name="server"/> is <see langword="null"/>.</exception>
        public TBuilder WithServer(string server)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Server(server, nameof(server));
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.Server = text);
            return builder;
        }

        /// <summary>
        /// Sets the server the proxy reports to: one server, or the nodes of one HA cluster, tried in order. A proxy reports
        /// to one server or cluster, as Zabbix's proxy does, so a later call replaces it.
        /// </summary>
        /// <param name="nodes">The server's nodes, in failover order.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">No node, a node named twice, or a node that isn't a host and port.</exception>
        // An empty call, WithServer(), is the host-name form's: the endpoint form is for what a listener hands out.
        [OverloadResolutionPriority(1)]
        public TBuilder WithServer(params ReadOnlySpan<DnsEndPoint> nodes)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Destination(nodes, nameof(nodes));
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.Server = text);
            return builder;
        }

        /// <summary>
        /// Sets the server the proxy reports to, as <c>WithServer(params ReadOnlySpan&lt;DnsEndPoint&gt;)</c> does. Takes a <see cref="DnsEndPoint"/> or an <see cref="IPEndPoint"/>, such as a
        /// listener's <c>LocalEndPoints[0]</c>, for each node.
        /// </summary>
        /// <param name="nodes">The nodes, in failover order: each a <see cref="DnsEndPoint"/> or an <see cref="IPEndPoint"/>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">No node, a node that is neither a <see cref="DnsEndPoint"/> nor an <see cref="IPEndPoint"/>, a node named twice, or a node on port 0.</exception>
        public TBuilder WithServer(params ReadOnlySpan<EndPoint> nodes)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Destination(nodes, nameof(nodes));
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.Server = text);
            return builder;
        }
    }
}
