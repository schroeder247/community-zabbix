// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix;

/// <summary>
/// The proxies' doors on the host builder: one call that registers an active or a passive proxy, binds its row of the
/// <c>Zabbix</c> document, applies an active proxy's connection string, and returns the builder whose verbs follow. They
/// add no health check, tracing or metrics: the application adds those where it adds its others.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixProxyHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers an active proxy named <paramref name="name"/>, as <c>Services.AddZabbixActiveProxy(name)</c> does, and sets
    /// it up from the host's configuration: first the row <c>Zabbix:Proxies:{name}</c>, bound and not copied, so a reload
    /// reaches the options monitor; then <c>ConnectionStrings:{name}</c> when the configuration has one, which is its server
    /// in Zabbix's own spelling, <c>host:port</c> with the nodes of a cluster separated by <c>;</c>, and replaces the row's
    /// <c>Server</c>; then the verbs chained on the returned builder. An active proxy that ends with no server fails when the
    /// host starts, with a message that names both places.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The proxy's name: its row, its connection string, and the key it's registered under.</param>
    /// <returns>The proxy's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="json">
    /// { "ConnectionStrings": { "proxy-01": "zbx-server-01" } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixActiveProxy("proxy-01")
    ///     .ListenAnyIP(10051)
    ///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"));
    /// </code>
    /// </example>
    public static IZabbixActiveProxyBuilder AddZabbixActiveProxy(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        IZabbixActiveProxyBuilder proxy = builder.Services.AddZabbixActiveProxy(name)
            .Bind(builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.Proxies, name)));
        ZabbixHostBuilderDoor.ApplyConnectionString<ZabbixProxyOptions>(builder.Services, builder.Configuration, name, static (options, text) => options.Server = text);
        ZabbixHostBuilderDoor.RequireServer<ZabbixProxyOptions>(builder.Services, name, "active proxy", ZabbixConfigurationSections.Proxies, nameof(ZabbixProxyOptions.Server),
            static options => !string.IsNullOrWhiteSpace(options.Server));
        return proxy;
    }

    /// <summary>
    /// Registers a passive proxy named <paramref name="name"/>, as <c>Services.AddZabbixPassiveProxy(name)</c> does, and sets
    /// it up from the host's configuration: first the row <c>Zabbix:Proxies:{name}</c>, bound and not copied, so a reload
    /// reaches the options monitor; then the verbs chained on the returned builder. A passive proxy is polled by its server
    /// and connects to none, so it reads no connection string.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The proxy's name: its row, and the key it's registered under.</param>
    /// <returns>The proxy's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.AddZabbixPassiveProxy("proxy-01").AllowPeer(IPNetwork.Parse("10.0.0.0/8"));
    /// </code>
    /// </example>
    public static IZabbixPassiveProxyBuilder AddZabbixPassiveProxy(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        return builder.Services.AddZabbixPassiveProxy(name)
            .Bind(builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.Proxies, name)));
    }

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixProxyBuilder
    {
        /// <summary>
        /// Binds the proxy's options to the section at <paramref name="configurationSectionPath"/> of the host's configuration, the
        /// <c>IConfiguration</c> in the container, in order with the other verbs: the words <c>Bind(section)</c> reads. The
        /// section is bound, not copied, so a reload reaches the options monitor. A builder over a container without an
        /// <c>IConfiguration</c>, such as <c>CreateBuilder</c>'s, takes <c>Bind(section)</c> instead.
        /// </summary>
        /// <param name="configurationSectionPath">The section's path, such as <c>Zabbix:Proxies:proxy-01</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configurationSectionPath"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The builder's container has no <c>IConfiguration</c> to read the path from: pass the section, <c>Bind(section)</c>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixActiveProxy("proxy-01").BindConfiguration("Zabbix:Proxies:proxy-01");
        /// </code>
        /// </example>
        public TBuilder BindConfiguration(string configurationSectionPath)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configurationSectionPath);
            ZabbixSectionPath.RequireConfiguration(builder.Services, configurationSectionPath);
            builder.Services.AddOptions<ZabbixProxyOptions>(builder.Name).BindConfiguration(configurationSectionPath);
            return builder;
        }
    }
}
