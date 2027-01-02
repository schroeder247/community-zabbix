// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs of an active agent's builder, the same on the builder <see cref="ZabbixActiveAgent.CreateBuilder"/>
/// returns and on the one <see cref="ZabbixActiveAgentServiceCollectionExtensions.AddZabbixActiveAgent"/> returns. Each verb
/// writes the agent's named options, which apply in the order of the calls, and returns the builder it was called on. The
/// item verbs, the ones a passive agent has too, are <see cref="ZabbixItemBuilderExtensions"/>' and
/// <see cref="ZabbixItemsBuilderExtensions"/>'.
/// </summary>
/// <remarks>
/// The options keep the text that configuration spells, a server as <c>host:port</c> and a key rule as Zabbix's
/// <c>DenyKey=&lt;pattern&gt;</c> line, so <see cref="Bind"/> can fill them. The verbs take the .NET types and write that text.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
[SuppressMessage("Naming", "CA1708:Identifiers should differ by more than case",
    Justification = "The compiler names the types it emits for the extension blocks; a caller never names them.")]
public static class ZabbixActiveAgentBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixActiveAgentBuilder
    {
        /// <summary>
        /// Adds a server or proxy whose active checks the agent answers, with its own item list, session and buffer, at one address. Each call adds another server, and each server is sent
        /// everything. For an HA cluster, whose nodes are one server tried in order, call
        /// <c>AddServerActive(cluster =&gt; cluster.AddNode(...).AddNode(...))</c>.
        /// </summary>
        /// <param name="node">
        /// The node: <c>host</c> or <c>host:port</c>, on port 10051 when it names none. An IPv6 address with a port is
        /// bracketed: <c>[::1]:10051</c>. Zabbix's <c>;</c>- and <c>,</c>-joined text is configuration's, never a node's.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="node"/> is empty, names more than one node, or isn't a host and port.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
        public TBuilder AddServerActive(string node)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Node(node, nameof(node));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.ServerActive = ZabbixServerActiveText.Add(options.ServerActive, text));
            return builder;
        }

        /// <summary>Adds a server or proxy whose active checks the agent answers, with its own item list, session and buffer, at one address, as <c>AddServerActive(string)</c> does.</summary>
        /// <param name="node">The node: a <see cref="DnsEndPoint"/>, or an <see cref="IPEndPoint"/> such as a listener's <c>LocalEndPoints[0]</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="node"/> is neither a <see cref="DnsEndPoint"/> nor an <see cref="IPEndPoint"/>, or is on port 0.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
        public TBuilder AddServerActive(EndPoint node)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Node(node, nameof(node));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.ServerActive = ZabbixServerActiveText.Add(options.ServerActive, text));
            return builder;
        }

        /// <summary>
        /// Adds a server or proxy whose active checks the agent answers, with its own item list, session and buffer that is an HA cluster: the nodes <paramref name="cluster"/> adds are one server,
        /// tried in the order they were added. Each call adds another server, and each server is sent everything.
        /// </summary>
        /// <param name="cluster">Adds the cluster's nodes: <c>cluster =&gt; cluster.AddNode("zbx-1").AddNode("zbx-2")</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="cluster"/> adds no node, or adds one twice.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="cluster"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// // two servers
        /// builder
        ///     .AddServerActive(cluster =&gt; cluster.AddNode("zbx-1").AddNode("zbx-2"))
        ///     .AddServerActive("proxy-b");
        /// </code>
        /// </example>
        public TBuilder AddServerActive(Action<ZabbixClusterBuilder> cluster)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(cluster);
            string text = ZabbixClusterBuilder.Build(cluster, nameof(cluster));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.ServerActive = ZabbixServerActiveText.Add(options.ServerActive, text));
            return builder;
        }


        /// <summary>
        /// Keeps the agent's values in plain files beneath <paramref name="directory"/> until the server has them, as Zabbix
        /// agent 2 does with <c>EnablePersistentBuffer</c>: a value is written to disk once it's collected, so a restart loses
        /// none that was. Each destination has a directory of its own, named after the agent. A later <c>Use…Store</c>
        /// replaces it.
        /// </summary>
        /// <param name="directory">The directory that holds the stores' own; made when it isn't there. Several components may share it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or white space.</exception>
        public TBuilder UseFileStore(string directory) => UseStoreIn(builder, directory, ZabbixStoreKind.Durable);

        /// <summary>
        /// Keeps the agent's values in memory, and moves them to files beneath <paramref name="directory"/> when the server is
        /// away for long enough to fill it, and at stop. See <see cref="ZabbixHybridStore{T}"/>. A later <c>Use…Store</c>
        /// replaces it.
        /// </summary>
        /// <param name="directory">The directory that holds the stores' own; made when it isn't there. Several components may share it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or white space.</exception>
        public TBuilder UseHybridStore(string directory) => UseStoreIn(builder, directory, ZabbixStoreKind.Hybrid);

        /// <summary>Uses the in-memory store, which is the default: it replaces a store an earlier <c>Use…Store</c> chose.</summary>
        /// <returns>The builder.</returns>
        public TBuilder UseMemoryStore()
        {
            ArgumentNullException.ThrowIfNull(builder);
            return SetStore(builder, directory: null, ZabbixStoreKind.Memory);
        }

        /// <summary>
        /// Adds a rule that allows the keys <paramref name="key"/> matches, Zabbix's <c>AllowKey</c>, after the rules
        /// already added: the rules are tried in order and the first that matches decides (<see cref="ZabbixKeyRules"/>). A key
        /// no rule matches is allowed already, so an allow rule is the exception to a later deny.
        /// </summary>
        /// <param name="key">
        /// The keys, as Zabbix's pattern: one item key in which <c>*</c> matches any characters, in the name
        /// (<c>agent.*</c>) or in a parameter (<c>vfs.file.contents[/var/log/*]</c>).
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="key"/> is not one item key.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.AllowKey("agent.*").DenyKey("*"); // answers agent.ping and agent.version, and no other key
        /// </code>
        /// </example>
        public TBuilder AllowKey([ZabbixItemKeyData] string key)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(key);
            string rule = ZabbixKeyRules.Line(allow: true, key, nameof(key));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.KeyRules.Add(rule));
            return builder;
        }

        /// <summary>
        /// Adds a rule that allows <paramref name="key"/>, Zabbix's <c>AllowKey</c>, after the rules already added, as
        /// <c>AllowKey(string)</c> does with the key's text. A <c>*</c> parameter matches any:
        /// <c>ZabbixItemKey.Parse("system.run[*]")</c>.
        /// </summary>
        /// <param name="key">The key: one of <see cref="ZabbixItemKeys"/>' (its <c>Key</c>), or one of your own.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="key"/> is the empty <c>default</c> key.</exception>
        public TBuilder AllowKey(ZabbixItemKey key)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string rule = ZabbixKeyRules.Line(allow: true, key.ToString(), nameof(key));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.KeyRules.Add(rule));
            return builder;
        }

        /// <summary>
        /// Adds a rule that denies the keys <paramref name="key"/> matches, Zabbix's <c>DenyKey</c>, after the rules
        /// already added: the rules are tried in order and the first that matches decides (<see cref="ZabbixKeyRules"/>). A
        /// denied key is answered as one nobody answers. The rules are checked whole when the agent is built or started: rules
        /// that allow every key are refused, as Zabbix's agent refuses to start on them.
        /// </summary>
        /// <param name="key">
        /// The keys, as Zabbix's pattern: one item key in which <c>*</c> matches any characters, in the name
        /// (<c>vfs.file.*</c>) or in a parameter (<c>vfs.file.contents[*]</c>).
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="key"/> is not one item key.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.DenyKey("vfs.file.contents[*]").DenyKey("web.*[*]");
        /// </code>
        /// </example>
        public TBuilder DenyKey([ZabbixItemKeyData] string key)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(key);
            string rule = ZabbixKeyRules.Line(allow: false, key, nameof(key));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.KeyRules.Add(rule));
            return builder;
        }

        /// <summary>
        /// Adds a rule that denies <paramref name="key"/>, Zabbix's <c>DenyKey</c>, after the rules already added, as
        /// <c>DenyKey(string)</c> does with the key's text. A <c>*</c> parameter matches any:
        /// <c>ZabbixItemKeys.File.Contents("*").Key</c> denies every file's contents.
        /// </summary>
        /// <param name="key">The key: one of <see cref="ZabbixItemKeys"/>' (its <c>Key</c>), or one of your own.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="key"/> is the empty <c>default</c> key.</exception>
        public TBuilder DenyKey(ZabbixItemKey key)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string rule = ZabbixKeyRules.Line(allow: false, key.ToString(), nameof(key));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.KeyRules.Add(rule));
            return builder;
        }

        /// <summary>
        /// Registers the host by the value of one of the agent's own items when it sets no <c>HostMetadata</c>, Zabbix's
        /// <c>HostMetadataItem</c>: the agent asks the item before each <c>active checks</c> request, and
        /// <c>agent.hostmetadata</c> answers it (<see cref="ZabbixActiveAgentOptions.HostMetadataItem"/>).
        /// </summary>
        /// <param name="key">The item: one of <see cref="ZabbixItemKeys"/>' (its <c>Key</c>), a bundled key such as <c>system.uname</c>, or one the application answers.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="key"/> is the empty <c>default</c> key, or <c>agent.hostmetadata</c>, which answers with this item's value.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.WithHostMetadataItem(ZabbixItemKey.Parse("system.uname"));
        /// </code>
        /// </example>
        public TBuilder WithHostMetadataItem(ZabbixItemKey key)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = key.ToString();
            if (text.Length == 0) throw new ArgumentException("The key is the empty default key.", nameof(key));
            if (key.Name == "agent.hostmetadata") throw new ArgumentException("The key can't be agent.hostmetadata, which answers with the HostMetadataItem's value.", nameof(key));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.HostMetadataItem = text);
            return builder;
        }

        /// <summary>Sets any of the agent's options, in order with the other verbs.</summary>
        /// <param name="configure">Sets the options.</param>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.Configure(options => options.HostMetadata = "Linux web");
        /// </code>
        /// </example>
        public TBuilder Configure(Action<ZabbixActiveAgentOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure(builder.Name, configure);
            return builder;
        }

        /// <summary>
        /// Binds the agent's options to a configuration section, in order with the other verbs: <c>ServerActive</c>,
        /// <c>HostName</c>, <c>HostMetadata</c>, <c>RefreshInterval</c>, the <c>Meters</c> subsection and the rest, as
        /// <see cref="ZabbixActiveAgentOptions"/> names them. The section is read when the agent is built.
        /// </summary>
        /// <param name="section">The agent's section.</param>
        /// <returns>The builder.</returns>
        public TBuilder Bind(IConfiguration section)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(section);
            builder.Services.AddOptions<ZabbixActiveAgentOptions>(builder.Name).Bind(section);
            return builder;
        }
    }

    extension(IZabbixActiveAgentBuilder builder)
    {
        /// <summary>
        /// Adds a provider that the agent's container builds, with constructor injection, and disposes with the agent. Its keys
        /// are answered after the application's own <c>AddItem</c> keys and before the built-in ones. A key name is one
        /// provider's.
        /// </summary>
        /// <typeparam name="TProvider">The provider.</typeparam>
        /// <returns>The builder.</returns>
        public IZabbixActiveAgentBuilder AddItems<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>()
            where TProvider : ZabbixItemProvider
        {
            ArgumentNullException.ThrowIfNull(builder);
            ZabbixItemsBuilderExtensions.AddProvider<TProvider>(builder);
            return builder;
        }
    }

    extension(ZabbixActiveAgentBuilder builder)
    {
        /// <summary>
        /// Adds a provider that the agent's container builds, with constructor injection, and disposes with the agent. Its keys
        /// are answered after the application's own <c>AddItem</c> keys and before the built-in ones. A key name is one
        /// provider's.
        /// </summary>
        /// <typeparam name="TProvider">The provider.</typeparam>
        /// <returns>The builder.</returns>
        public ZabbixActiveAgentBuilder AddItems<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>()
            where TProvider : ZabbixItemProvider
        {
            ArgumentNullException.ThrowIfNull(builder);
            ZabbixItemsBuilderExtensions.AddProvider<TProvider>(builder);
            return builder;
        }
    }

    private static TBuilder UseStoreIn<TBuilder>(TBuilder builder, string directory, ZabbixStoreKind kind)
        where TBuilder : IZabbixActiveAgentBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return SetStore(builder, directory, kind);
    }

    private static TBuilder SetStore<TBuilder>(TBuilder builder, string? directory, ZabbixStoreKind kind)
        where TBuilder : IZabbixActiveAgentBuilder
    {
        builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => (options.StoreDirectory, options.StorageKind) = (directory, kind));
        return builder;
    }
}
