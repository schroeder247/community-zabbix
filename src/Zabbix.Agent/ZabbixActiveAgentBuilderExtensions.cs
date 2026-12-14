// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Runtime.CompilerServices;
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
        /// Adds a destination, a server or proxy whose active checks the agent answers, in Zabbix's spelling. Each call adds
        /// one destination, with its own item list, session, buffer and heartbeat. The nodes of one HA cluster are one
        /// destination, joined by <c>;</c>: <c>"zbx-1;zbx-2"</c>.
        /// </summary>
        /// <param name="server">
        /// The destination: <c>host</c> or <c>host:port</c>, on port 10051 when it names none, or the nodes of one HA cluster,
        /// tried in order. An IPv6 address with a port is bracketed: <c>[::1]:10051</c>.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="server"/> is empty, isn't a node, names a node twice, or names more than one destination (<c>,</c>).</exception>
        /// <exception cref="ArgumentNullException"><paramref name="server"/> is <see langword="null"/>.</exception>
        public TBuilder AddServer(string server)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string destination = ZabbixServerActiveText.Destination(server, nameof(server));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.ServerActive = ZabbixServerActiveText.Add(options.ServerActive, destination));
            return builder;
        }

        /// <summary>
        /// Adds a destination whose active checks the agent answers: one server or proxy, or the nodes of one HA cluster, tried
        /// in order. Each call adds one destination, with its own item list, session, buffer and heartbeat.
        /// </summary>
        /// <param name="nodes">The destination's nodes, in failover order.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">No node, a node named twice, or a node that isn't a host and port.</exception>
        // An empty call, AddServer(), is the host-name form's: the endpoint form is for what a listener hands out.
        [OverloadResolutionPriority(1)]
        public TBuilder AddServer(params ReadOnlySpan<DnsEndPoint> nodes)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string destination = ZabbixServerActiveText.Destination(nodes, nameof(nodes));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.ServerActive = ZabbixServerActiveText.Add(options.ServerActive, destination));
            return builder;
        }

        /// <summary>
        /// Adds a destination whose active checks the agent answers, as <c>AddServer(params ReadOnlySpan&lt;DnsEndPoint&gt;)</c> does. Takes a <see cref="DnsEndPoint"/> or an <see cref="IPEndPoint"/>, such as a
        /// listener's <c>LocalEndPoints[0]</c>, for each node.
        /// </summary>
        /// <param name="nodes">The nodes, in failover order: each a <see cref="DnsEndPoint"/> or an <see cref="IPEndPoint"/>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">No node, a node that is neither a <see cref="DnsEndPoint"/> nor an <see cref="IPEndPoint"/>, a node named twice, or a node on port 0.</exception>
        public TBuilder AddServer(params ReadOnlySpan<EndPoint> nodes)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string text = ZabbixServerActiveText.Destination(nodes, nameof(nodes));
            builder.Services.Configure<ZabbixActiveAgentOptions>(builder.Name, options => options.ServerActive = ZabbixServerActiveText.Add(options.ServerActive, text));
            return builder;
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
        /// builder.AllowKey("agent.*").DenyKey("*");                 // answers agent.ping and agent.version, and no other key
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
}
