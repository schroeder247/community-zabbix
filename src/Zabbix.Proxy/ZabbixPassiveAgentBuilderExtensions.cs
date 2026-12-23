// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs of a passive agent's builder, the same on the builder <see cref="ZabbixPassiveAgent.CreateBuilder"/>
/// returns and on the one <see cref="ZabbixPassiveAgentServiceCollectionExtensions.AddZabbixPassiveAgent"/> returns. Each verb
/// writes the agent's named options, which apply in the order of the calls, and returns the builder it was called on. The
/// item verbs, the ones an active agent has too, are <see cref="ZabbixItemBuilderExtensions"/>' and
/// <see cref="ZabbixItemsBuilderExtensions"/>', and the verbs that say who may poll it, the ones a proxy has too,
/// <see cref="ZabbixListenerBuilderExtensions"/>'.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
[SuppressMessage("Naming", "CA1708:Identifiers should differ by more than case",
    Justification = "The compiler names the types it emits for the extension blocks; a caller never names them.")]
public static class ZabbixPassiveAgentBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPassiveAgentBuilder
    {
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
            builder.Services.Configure<ZabbixPassiveAgentOptions>(builder.Name, options => options.KeyRules.Add(rule));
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
            builder.Services.Configure<ZabbixPassiveAgentOptions>(builder.Name, options => options.KeyRules.Add(rule));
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
            builder.Services.Configure<ZabbixPassiveAgentOptions>(builder.Name, options => options.KeyRules.Add(rule));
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
            builder.Services.Configure<ZabbixPassiveAgentOptions>(builder.Name, options => options.KeyRules.Add(rule));
            return builder;
        }

        /// <summary>Sets any of the agent's options, in order with the other verbs.</summary>
        /// <param name="configure">Sets the options.</param>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.Configure(options => options.Port = 10070);
        /// </code>
        /// </example>
        public TBuilder Configure(Action<ZabbixPassiveAgentOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure(builder.Name, configure);
            return builder;
        }

        /// <summary>
        /// Binds the agent's options to a configuration section, in order with the other verbs: <c>HostName</c>,
        /// <c>AllowedPeers</c>, <c>Address</c>, <c>Port</c>, <c>CheckTimeout</c> and the rest, as
        /// <see cref="ZabbixPassiveAgentOptions"/> names them. The section is read when the agent is built.
        /// </summary>
        /// <param name="section">The agent's section.</param>
        /// <returns>The builder.</returns>
        public TBuilder Bind(IConfiguration section)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(section);
            builder.Services.AddOptions<ZabbixPassiveAgentOptions>(builder.Name).Bind(section);
            return builder;
        }
    }

    extension(IZabbixPassiveAgentBuilder builder)
    {
        /// <summary>
        /// Adds a provider that the agent's container builds, with constructor injection, and disposes with the agent. Its keys
        /// are answered after the application's own <c>AddItem</c> keys and before the built-in ones. A key name is one
        /// provider's.
        /// </summary>
        /// <typeparam name="TProvider">The provider.</typeparam>
        /// <returns>The builder.</returns>
        public IZabbixPassiveAgentBuilder AddItems<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>()
            where TProvider : ZabbixItemProvider
        {
            ArgumentNullException.ThrowIfNull(builder);
            ZabbixItemsBuilderExtensions.AddProvider<TProvider>(builder);
            return builder;
        }
    }

    extension(ZabbixPassiveAgentBuilder builder)
    {
        /// <summary>
        /// Adds a provider that the agent's container builds, with constructor injection, and disposes with the agent. Its keys
        /// are answered after the application's own <c>AddItem</c> keys and before the built-in ones. A key name is one
        /// provider's.
        /// </summary>
        /// <typeparam name="TProvider">The provider.</typeparam>
        /// <returns>The builder.</returns>
        public ZabbixPassiveAgentBuilder AddItems<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>()
            where TProvider : ZabbixItemProvider
        {
            ArgumentNullException.ThrowIfNull(builder);
            ZabbixItemsBuilderExtensions.AddProvider<TProvider>(builder);
            return builder;
        }
    }
}
