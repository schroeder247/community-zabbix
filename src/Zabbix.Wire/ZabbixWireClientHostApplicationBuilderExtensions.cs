// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix;

/// <summary>
/// The wire client's door on the host builder: one call that registers a wire client, binds its row of the <c>Zabbix</c>
/// document, applies its connection string, and returns the builder whose verbs follow. It adds no health check, tracing
/// or metrics: the application adds those where it adds its others.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixWireClientHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers a wire client named <paramref name="name"/>, as <c>Services.AddZabbixWireClient(name)</c> does, and sets it
    /// up from the host's configuration: first the row <c>Zabbix:WireClients:{name}</c>, bound and not copied, so a reload
    /// reaches the options monitor; then <c>ConnectionStrings:{name}</c> when the configuration has one, which is the
    /// client's server in Zabbix's own spelling, <c>host:port</c> with the nodes of a cluster separated by <c>;</c>; then the
    /// verbs chained on the returned builder. A client that ends with no server fails when the host starts, with a message
    /// that names both places.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The client's name: its row, its connection string, and the key it's registered under.</param>
    /// <returns>The client's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="json">
    /// { "ConnectionStrings": { "trapper": "zbx-server-01;zbx-server-02:10051" } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixWireClient("trapper").WithTimeout(TimeSpan.FromSeconds(5));
    /// </code>
    /// </example>
    public static IZabbixWireClientBuilder AddZabbixWireClient(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        IZabbixWireClientBuilder client = builder.Services.AddZabbixWireClient(name)
            .Bind(builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.WireClients, name)));
        ZabbixHostBuilderDoor.ApplyConnectionString<ZabbixWireClientOptions>(builder.Services, builder.Configuration, name, static (options, text) => options.Server = text);
        ZabbixHostBuilderDoor.RequireServer<ZabbixWireClientOptions>(builder.Services, name, "wire client", ZabbixConfigurationSections.WireClients, nameof(ZabbixWireClientOptions.Server),
            static options => !string.IsNullOrWhiteSpace(options.Server));
        return client;
    }

    /// <summary>
    /// Registers a wire client for every row of <c>Zabbix:WireClients</c> in the host's configuration, each as
    /// <see cref="AddZabbixWireClient(IHostApplicationBuilder, string)"/> registers it, so each row's connection string
    /// applies too. The names are read once, here, so a name a reload adds isn't registered.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <returns>The host's builder, so that calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.AddZabbixWireClients();
    /// </code>
    /// </example>
    public static IHostApplicationBuilder AddZabbixWireClients(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        foreach (IConfigurationSection client in builder.Configuration.GetSection(ConfigurationPath.Combine(ZabbixConfigurationSections.Section, ZabbixConfigurationSections.WireClients)).GetChildren())
            builder.AddZabbixWireClient(client.Key);

        return builder;
    }

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixWireClientBuilder
    {
        /// <summary>
        /// Binds the client's options to the section at <paramref name="configurationSectionPath"/> of the host's configuration, the
        /// <c>IConfiguration</c> in the container, in order with the other verbs: the words <c>Bind(section)</c> reads. The
        /// section is bound, not copied, so a reload reaches the options monitor. A builder over a container without an
        /// <c>IConfiguration</c>, such as <see cref="ZabbixWireClient.CreateBuilder"/>'s, takes <c>Bind(section)</c> instead.
        /// </summary>
        /// <param name="configurationSectionPath">The section's path, such as <c>Zabbix:WireClients:trapper</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configurationSectionPath"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The builder's container has no <c>IConfiguration</c> to read the path from: pass the section, <c>Bind(section)</c>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixWireClient("trapper").Bind("Zabbix:WireClients:trapper");
        /// </code>
        /// </example>
        public TBuilder Bind(string configurationSectionPath)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configurationSectionPath);
            ZabbixSectionPath.RequireConfiguration(builder.Services, configurationSectionPath);
            builder.Services.AddOptions<ZabbixWireClientOptions>(builder.Name).BindConfiguration(configurationSectionPath);
            return builder;
        }
    }
}
