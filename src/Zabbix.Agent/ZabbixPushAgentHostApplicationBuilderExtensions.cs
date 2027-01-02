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
/// The push agent's door on the host builder: one call that registers a push agent, binds its row of the <c>Zabbix</c>
/// document, applies its connection string, and returns the builder whose verbs follow. It adds no health check, tracing or
/// metrics: the application adds those where it adds its others.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixPushAgentHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers a push agent named <paramref name="name"/>, as <c>Services.AddZabbixPushAgent(name)</c> does, and sets it up
    /// from the host's configuration: first the row <c>Zabbix:PushAgents:{name}</c>, bound and not copied, so a reload reaches
    /// the options monitor; then <c>ConnectionStrings:{name}</c> when the configuration has one, which is its server in
    /// Zabbix's own spelling, <c>host:port</c> with the nodes of a cluster separated by <c>;</c>, and replaces the row's
    /// <c>ServerActive</c>; then the verbs chained on the returned builder. A push agent that ends with no server fails when the
    /// host starts, with a message that names both places. A server the verbs add with <c>AddServerActive</c> is one more destination.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The push agent's name: its row, its connection string, and the key it's registered under.</param>
    /// <returns>The push agent's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="json">
    /// { "ConnectionStrings": { "web-01": "zbx-server-01;zbx-server-02:10051" } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixPushAgent("web-01").AddMeter("Orders");
    /// </code>
    /// </example>
    public static IZabbixPushAgentBuilder AddZabbixPushAgent(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        IZabbixPushAgentBuilder component = builder.Services.AddZabbixPushAgent(name)
            .Bind(builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.PushAgents, name)));
        ZabbixHostBuilderDoor.ApplyConnectionString<ZabbixPushAgentOptions>(builder.Services, builder.Configuration, name, static (options, text) => options.ServerActive = text);
        ZabbixHostBuilderDoor.RequireServer<ZabbixPushAgentOptions>(builder.Services, name, "push agent", ZabbixConfigurationSections.PushAgents, nameof(ZabbixPushAgentOptions.ServerActive),
            static options => !string.IsNullOrWhiteSpace(options.ServerActive));
        return component;
    }

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPushAgentBuilder
    {
        /// <summary>
        /// Binds the agent's options to the section at <paramref name="configurationSectionPath"/> of the host's configuration,
        /// the <c>IConfiguration</c> in the container, in order with the other verbs: the words <c>Bind(section)</c> reads. The
        /// section is bound, not copied, so a reload reaches the options monitor. A builder over a container without an
        /// <c>IConfiguration</c>, such as <c>CreateBuilder</c>'s, takes <c>Bind(section)</c> instead.
        /// </summary>
        /// <param name="configurationSectionPath">The section's path, such as <c>Zabbix:PushAgents:web-01</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configurationSectionPath"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The builder's container has no <c>IConfiguration</c> to read the path from: pass the section, <c>Bind(section)</c>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixPushAgent("web-01").BindConfiguration("Zabbix:PushAgents:web-01");
        /// </code>
        /// </example>
        public TBuilder BindConfiguration(string configurationSectionPath)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configurationSectionPath);
            ZabbixSectionPath.RequireConfiguration(builder.Services, configurationSectionPath);
            builder.Services.AddOptions<ZabbixPushAgentOptions>(builder.Name).BindConfiguration(configurationSectionPath);
            return builder;
        }
    }
}
