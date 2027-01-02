// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix;

/// <summary>
/// The passive agent's door on the host builder: one call that registers a passive agent, binds its row of the <c>Zabbix</c>
/// document, and returns the builder whose verbs follow. It adds no health check, tracing or
/// metrics: the application adds those where it adds its others.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixPassiveAgentHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers a passive agent named <paramref name="name"/>, as <c>Services.AddZabbixPassiveAgent(name)</c> does, and sets it up
    /// from the host's configuration: first the row <c>Zabbix:PassiveAgents:{name}</c>, bound and not copied, so a reload reaches
    /// the options monitor; then the verbs chained on the returned builder. A passive agent listens and connects to no server, so it reads
    /// no connection string.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The passive agent's name: its row, and the key it's registered under.</param>
    /// <returns>The passive agent's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="json">
    /// { "Zabbix": { "PassiveAgents": { "probe-01": { "AllowedPeers": [ "10.0.0.0/8" ] } } } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixPassiveAgent("probe-01")
    ///     .AddItem(new ZabbixItemKey&lt;string&gt;("app.version"), () =&gt; "2.4.1");
    /// </code>
    /// </example>
    public static IZabbixPassiveAgentBuilder AddZabbixPassiveAgent(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        IZabbixPassiveAgentBuilder component = builder.Services.AddZabbixPassiveAgent(name)
            .Bind(builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.PassiveAgents, name)));
        return component;
    }

    /// <summary>
    /// Registers a passive agent for every row of <c>Zabbix:PassiveAgents</c> in the host's configuration, each as
    /// <see cref="AddZabbixPassiveAgent(IHostApplicationBuilder, string)"/> registers it. Beside <c>Zabbix.Agent</c>'s
    /// <c>AddZabbixAgents</c>, which starts the agents of the active rows, it starts the agents of the passive ones, so a
    /// configuration that declares no passive agent, such as an agent's file without <c>Server</c>, starts none. The names are
    /// read once, here, so a name a reload adds isn't registered. <c>AddZabbixProxies</c> calls it.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <returns>The host's builder, so that calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.Configuration.AddZabbixAgentFile("/etc/zabbix/zabbix_agentd.conf", "web-01");
    /// builder.AddZabbixAgents();        // the active agent, when the file sets ServerActive
    /// builder.AddZabbixPassiveAgents(); // the passive agent, when it sets Server
    /// </code>
    /// </example>
    public static IHostApplicationBuilder AddZabbixPassiveAgents(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        foreach (IConfigurationSection agent in builder.Configuration.GetSection(ConfigurationPath.Combine(ZabbixConfigurationSections.Section, ZabbixConfigurationSections.PassiveAgents)).GetChildren())
            builder.AddZabbixPassiveAgent(agent.Key);

        return builder;
    }

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPassiveAgentBuilder
    {
        /// <summary>
        /// Binds the agent's options to the section at <paramref name="configurationSectionPath"/> of the host's configuration,
        /// the <c>IConfiguration</c> in the container, in order with the other verbs: the words <c>Bind(section)</c> reads. The
        /// section is bound, not copied, so a reload reaches the options monitor. A builder over a container without an
        /// <c>IConfiguration</c>, such as <c>CreateBuilder</c>'s, takes <c>Bind(section)</c> instead.
        /// </summary>
        /// <param name="configurationSectionPath">The section's path, such as <c>Zabbix:PassiveAgents:probe-01</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configurationSectionPath"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The builder's container has no <c>IConfiguration</c> to read the path from: pass the section, <c>Bind(section)</c>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixPassiveAgent("probe-01")
        ///     .BindConfiguration("Zabbix:PassiveAgents:probe-01");
        /// </code>
        /// </example>
        public TBuilder BindConfiguration(string configurationSectionPath)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configurationSectionPath);
            ZabbixSectionPath.RequireConfiguration(builder.Services, configurationSectionPath);
            builder.Services.AddOptions<ZabbixPassiveAgentOptions>(builder.Name).BindConfiguration(configurationSectionPath);
            return builder;
        }
    }
}
