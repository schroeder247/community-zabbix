// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Runtime.CompilerServices;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs of a wire client's builder, the same on the builder <see cref="ZabbixWireClient.CreateBuilder"/> returns
/// and on the one <see cref="ZabbixWireClientServiceCollectionExtensions.AddZabbixWireClient(IServiceCollection, string)"/>
/// returns. Each verb writes the client's named options, which apply in the order of the calls, and returns the builder it
/// was called on. The connection verbs, the ones the agents and the proxies have too, are
/// <see cref="ZabbixConnectionBuilderExtensions"/>'.
/// </summary>
/// <remarks>
/// The options keep the text that configuration spells, a server as <c>host:port</c>, so <see cref="Bind"/> can fill them.
/// The verbs take the .NET types and write that text.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixWireClientBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixWireClientBuilder
    {
        /// <summary>
        /// Sets the server or proxy the client talks to, in Zabbix's spelling: one node, or the nodes of one HA cluster joined
        /// by <c>;</c>, tried in order. The client moves to the next node only when it can't connect to one. A client has one
        /// server, so a later call replaces it.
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
            builder.Services.Configure<ZabbixWireClientOptions>(builder.Name, options => options.Server = text);
            return builder;
        }

        /// <summary>
        /// Sets the server or proxy the client talks to: one node, or the nodes of one HA cluster, tried in order. A client has
        /// one server, so a later call replaces it.
        /// </summary>
        /// <param name="nodes">The server's nodes, in failover order: their host names or IP addresses, and their ports.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">No node, a node named twice, or a node that isn't a host and port.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.WithServer(new DnsEndPoint("zbx-1", 10051), new DnsEndPoint("zbx-2", 10051));
        /// </code>
        /// </example>
        // An empty call, WithServer(), is the host-name form's: the endpoint form is for what a listener hands out.
        [OverloadResolutionPriority(1)]
        public TBuilder WithServer(params ReadOnlySpan<DnsEndPoint> nodes)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Destination(nodes, nameof(nodes));
            builder.Services.Configure<ZabbixWireClientOptions>(builder.Name, options => options.Server = text);
            return builder;
        }

        /// <summary>
        /// Sets the server or proxy the client talks to, as <c>WithServer(params ReadOnlySpan&lt;DnsEndPoint&gt;)</c> does. Takes a <see cref="DnsEndPoint"/> or an <see cref="IPEndPoint"/>, such as a
        /// listener's <c>LocalEndPoints[0]</c>, for each node.
        /// </summary>
        /// <param name="nodes">The nodes, in failover order: each a <see cref="DnsEndPoint"/> or an <see cref="IPEndPoint"/>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">No node, a node that is neither a <see cref="DnsEndPoint"/> nor an <see cref="IPEndPoint"/>, a node named twice, or a node on port 0.</exception>
        public TBuilder WithServer(params ReadOnlySpan<EndPoint> nodes)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Destination(nodes, nameof(nodes));
            builder.Services.Configure<ZabbixWireClientOptions>(builder.Name, options => options.Server = text);
            return builder;
        }

        /// <summary>
        /// Sets the API token that the server's requests carry: the ping, the status, the queue, and the tests. A
        /// <c>user.login</c> session's id works too. The token is never logged, and goes unencrypted only to a loopback
        /// server unless <see cref="AllowUnencryptedCredentials"/> is called.
        /// </summary>
        /// <param name="token">An API token, from <em>Users, API tokens</em> in the frontend.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="token"/> is empty, or holds whitespace or a control character.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="token"/> is <see langword="null"/>.</exception>
        public TBuilder WithToken([ZabbixSecret] string token)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(token);
            if (!ZabbixApiTokenCredential.IsWellFormed(token))
                throw new ArgumentException("A token is one word: it holds no whitespace or control character (a token read from a file keeps its line end).", nameof(token));
            builder.Services.Configure<ZabbixWireClientOptions>(builder.Name, options => options.Token = token);
            return builder;
        }

        /// <summary>
        /// Lets the token go over an unencrypted connection to a server that isn't a loopback host, where it crosses the network
        /// in clear with every request that carries it (<see cref="ZabbixWireClientOptions.AllowUnencryptedCredentials"/>).
        /// Without it, such a client refuses its first request to the server, before anything is written.
        /// </summary>
        /// <returns>The builder.</returns>
        public TBuilder AllowUnencryptedCredentials()
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.Configure<ZabbixWireClientOptions>(builder.Name, options => options.AllowUnencryptedCredentials = true);
            return builder;
        }

        /// <summary>Sets how many values one frame carries at most.</summary>
        /// <param name="batchSize">The most values in one frame; <see cref="ZabbixWireClientOptions.DefaultBatchSize"/> unless set.</param>
        /// <returns>The builder.</returns>
        public TBuilder WithBatchSize(int batchSize)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.Configure<ZabbixWireClientOptions>(builder.Name, options => options.BatchSize = batchSize);
            return builder;
        }

        /// <summary>Sets how long an agent may take to answer a read, which the request carries.</summary>
        /// <param name="timeout">Whole seconds, 1 to 600; 3 seconds, Zabbix's default, unless set.</param>
        /// <returns>The builder.</returns>
        public TBuilder WithCheckTimeout(TimeSpan timeout)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.Configure<ZabbixWireClientOptions>(builder.Name, options => options.CheckTimeout = timeout);
            return builder;
        }

        /// <summary>Sets any of the client's options, in order with the other verbs.</summary>
        /// <param name="configure">Sets the options.</param>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.Configure(options => options.MaxBatchBytes = 16 * 1024 * 1024);
        /// </code>
        /// </example>
        public TBuilder Configure(Action<ZabbixWireClientOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure(builder.Name, configure);
            return builder;
        }

        /// <summary>
        /// Binds the client's options to a configuration section, in order with the other verbs: <c>Server</c>,
        /// <c>Token</c>, <c>AllowUnencryptedCredentials</c>, <c>BatchSize</c>, <c>MaxBatchBytes</c>, <c>CheckTimeout</c>, and a
        /// <c>Connection</c> subsection, as <see cref="ZabbixWireClientOptions"/> names them. The section is read when the
        /// client is built.
        /// </summary>
        /// <param name="section">The client's section.</param>
        /// <returns>The builder.</returns>
        public TBuilder Bind(IConfiguration section)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(section);
            builder.Services.AddOptions<ZabbixWireClientOptions>(builder.Name).Bind(section);
            return builder;
        }
    }
}
