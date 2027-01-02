// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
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
        /// Adds a node to the one server the proxy reports to: a server's own address, or one node of its HA cluster. Each call adds
        /// the next node, and the nodes are tried in the order they were added, as Zabbix's <c>Server</c> key lists them. The first call
        /// replaces a server that configuration set. A proxy reports to one server, as Zabbix's proxy does.
        /// </summary>
        /// <param name="node">
        /// The node: <c>host</c> or <c>host:port</c>, on port 10051 when it names none. An IPv6 address with a port is
        /// bracketed: <c>[::1]:10051</c>. Zabbix's <c>;</c>- and <c>,</c>-joined text is configuration's, never a node's.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="node"/> is empty, names more than one node, or isn't a host and port.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// // one HA cluster: tried in this order
        /// builder.WithServer("zbx-server-01").WithServer("zbx-server-02");
        /// </code>
        /// </example>
        public TBuilder WithServer(string node)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Node(node, nameof(node));
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options =>
            {
                options.Server = ZabbixServerActiveText.AddNode(options.Server, options.ServerFromVerb, text);
                options.ServerFromVerb = true;
            });
            return builder;
        }

        /// <summary>
        /// Adds a node to the one server the proxy reports to, as <c>WithServer(string)</c> does: each call adds the next node, tried in
        /// the order they were added.
        /// </summary>
        /// <param name="node">The node: a <see cref="DnsEndPoint"/>, or an <see cref="IPEndPoint"/> such as a listener's <c>LocalEndPoints[0]</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="node"/> is neither a <see cref="DnsEndPoint"/> nor an <see cref="IPEndPoint"/>, or is on port 0.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
        public TBuilder WithServer(EndPoint node)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Node(node, nameof(node));
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options =>
            {
                options.Server = ZabbixServerActiveText.AddNode(options.Server, options.ServerFromVerb, text);
                options.ServerFromVerb = true;
            });
            return builder;
        }



    }
}
