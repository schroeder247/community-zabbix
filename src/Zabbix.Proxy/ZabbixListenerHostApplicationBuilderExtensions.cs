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
/// The listener's door on the host builder: one call that registers a listener, binds its row of the <c>Zabbix</c>
/// document, and returns the builder whose verbs follow. It adds no health check, tracing or
/// metrics: the application adds those where it adds its others.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixListenerHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers a listener named <paramref name="name"/>, as <c>Services.AddZabbixListener(name)</c> does, and sets it up
    /// from the host's configuration: first the row <c>Zabbix:Listeners:{name}</c>, bound and not copied, so a reload reaches
    /// the options monitor; then the verbs chained on the returned builder. A listener listens and connects to no server, so it reads
    /// no connection string. Its <c>OnRequest</c> says what answers a request; you must set it.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The listener's name: its row, and the key it's registered under.</param>
    /// <returns>The listener's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="json">
    /// { "Zabbix": { "Listeners": { "intake": { "Port": 10051, "AllowedPeers": [ "10.0.0.0/8" ] } } } }
    /// </code>
    /// <code language="csharp">
    /// Channel&lt;ZabbixValue&gt; values = Channel.CreateBounded&lt;ZabbixValue&gt;(10_000);
    /// builder.AddZabbixListener("intake").OnRequest(new ZabbixTrapper(values.Writer).Handler);
    /// </code>
    /// </example>
    public static IZabbixListenerBuilder AddZabbixListener(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        IZabbixListenerBuilder component = builder.Services.AddZabbixListener(name)
            .Bind(builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.Listeners, name)));
        return component;
    }

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixListenerBuilder
    {
        /// <summary>
        /// Binds the listener's options to the section at <paramref name="configurationSectionPath"/> of the host's configuration,
        /// the <c>IConfiguration</c> in the container, in order with the other verbs: the words <c>Bind(section)</c> reads. The
        /// section is bound, not copied, so a reload reaches the options monitor. A builder over a container without an
        /// <c>IConfiguration</c>, such as <c>CreateBuilder</c>'s, takes <c>Bind(section)</c> instead.
        /// </summary>
        /// <param name="configurationSectionPath">The section's path, such as <c>Zabbix:Listeners:intake</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configurationSectionPath"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The builder's container has no <c>IConfiguration</c> to read the path from: pass the section, <c>Bind(section)</c>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixListener("intake").BindConfiguration("Zabbix:Listeners:intake");
        /// </code>
        /// </example>
        public TBuilder BindConfiguration(string configurationSectionPath)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configurationSectionPath);
            ZabbixSectionPath.RequireConfiguration(builder.Services, configurationSectionPath);
            builder.Services.AddOptions<ZabbixListenerOptions>(builder.Name).BindConfiguration(configurationSectionPath);
            return builder;
        }
    }
}
