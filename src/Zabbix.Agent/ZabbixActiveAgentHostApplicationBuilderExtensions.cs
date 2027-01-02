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
/// The active agent's door on the host builder: one call that registers an active agent, binds its row of the <c>Zabbix</c>
/// document, applies its connection string, and returns the builder whose verbs follow. It adds no health check, tracing or
/// metrics: the application adds those where it adds its others.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixActiveAgentHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers an active agent named <paramref name="name"/>, as <c>Services.AddZabbixActiveAgent(name)</c> does, and sets it up
    /// from the host's configuration: first the row <c>Zabbix:ActiveAgents:{name}</c>, bound and not copied, so a reload reaches
    /// the options monitor; then <c>ConnectionStrings:{name}</c> when the configuration has one, which is its server in
    /// Zabbix's own spelling, <c>host:port</c> with the nodes of a cluster separated by <c>;</c>, and replaces the row's
    /// <c>ServerActive</c>; then the verbs chained on the returned builder. An active agent that ends with no server fails when the
    /// host starts, with a message that names both places. A server the verbs add with <c>AddServerActive</c> is one more destination.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The active agent's name: its row, its connection string, and the key it's registered under.</param>
    /// <returns>The active agent's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="json">
    /// { "Zabbix": { "ActiveAgents": { "web-01": { "ServerActive": "zbx-server-01" } } } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixActiveAgent("web-01")
    ///     .AddItem(new ZabbixItemKey&lt;string&gt;("app.version"), () =&gt; "2.4.1");
    /// </code>
    /// </example>
    public static IZabbixActiveAgentBuilder AddZabbixActiveAgent(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        IZabbixActiveAgentBuilder component = builder.Services.AddZabbixActiveAgent(name)
            .Bind(builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.ActiveAgents, name)));
        ZabbixHostBuilderDoor.ApplyConnectionString<ZabbixActiveAgentOptions>(builder.Services, builder.Configuration, name, static (options, text) => options.ServerActive = text);
        ZabbixHostBuilderDoor.RequireServer<ZabbixActiveAgentOptions>(builder.Services, name, "active agent", ZabbixConfigurationSections.ActiveAgents, nameof(ZabbixActiveAgentOptions.ServerActive),
            static options => !string.IsNullOrWhiteSpace(options.ServerActive));
        return component;
    }

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixActiveAgentBuilder
    {
        /// <summary>
        /// Binds the agent's options to the section at <paramref name="configurationSectionPath"/> of the host's configuration,
        /// the <c>IConfiguration</c> in the container, in order with the other verbs: the words <c>Bind(section)</c> reads. The
        /// section is bound, not copied, so a reload reaches the options monitor. A builder over a container without an
        /// <c>IConfiguration</c>, such as <c>CreateBuilder</c>'s, takes <c>Bind(section)</c> instead.
        /// </summary>
        /// <param name="configurationSectionPath">The section's path, such as <c>Zabbix:ActiveAgents:web-01</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configurationSectionPath"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The builder's container has no <c>IConfiguration</c> to read the path from: pass the section, <c>Bind(section)</c>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixActiveAgent("web-01").BindConfiguration("Zabbix:ActiveAgents:web-01");
        /// </code>
        /// </example>
        public TBuilder BindConfiguration(string configurationSectionPath)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configurationSectionPath);
            ZabbixSectionPath.RequireConfiguration(builder.Services, configurationSectionPath);
            builder.Services.AddOptions<ZabbixActiveAgentOptions>(builder.Name).BindConfiguration(configurationSectionPath);
            return builder;
        }
    }
}
