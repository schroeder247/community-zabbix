// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// The client's door on the host builder: one call that registers a client, binds its row of the <c>Zabbix</c> document,
/// applies its connection string, and returns the builder whose verbs follow. It adds no health check, tracing or metrics:
/// the application adds those where it adds its others.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixClientHostApplicationBuilderExtensions
{
    // The keys of a client's connection string, beside a bare absolute URL.
    private const string EndpointKey = "Endpoint";
    private const string ApiTokenKey = "ApiToken";
    private const string UserNameKey = "UserName";
    private const string PasswordKey = "Password";

    // The unnamed client's connection string: ConnectionStrings:Zabbix.
    private const string UnnamedConnectionString = "Zabbix";

    /// <summary>
    /// Registers the unnamed client, injected as plain <see cref="ZabbixClient"/>, as <c>Services.AddZabbixClient()</c> does,
    /// and sets it up from the host's configuration: first the row <c>Zabbix:Client</c>, bound and not copied; then
    /// <c>ConnectionStrings:Zabbix</c> when the configuration has one, either an absolute URL or
    /// <c>Endpoint=…;ApiToken=…</c> (or <c>UserName=…;Password=…</c> in place of the token); then the verbs chained on the
    /// returned builder. A client that ends with no endpoint fails when the host starts, with a message that names both
    /// places. For several servers, <see cref="AddZabbixClient(IHostApplicationBuilder, string)"/> registers each under its
    /// name, which is its key: unlike an Aspire integration's <c>Add…Client(name)</c>, a named client is keyed.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <returns>The client's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="json">
    /// { "ConnectionStrings": { "Zabbix": "Endpoint=https://zabbix.example/;ApiToken=..." } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixClient();
    /// // later: a constructor parameter of type ZabbixClient
    /// </code>
    /// </example>
    public static IZabbixClientBuilder AddZabbixClient(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        IZabbixClientBuilder client = builder.Services.AddZabbixClient()
            .Bind(builder.Configuration.GetSection(ConfigurationPath.Combine(ZabbixConfigurationSections.Section, ZabbixConfigurationSections.Client)));
        ZabbixHostBuilderDoor.ApplyConnectionString<ZabbixClientOptions>(builder.Services, builder.Configuration, Options.DefaultName, UnnamedConnectionString,
            static (options, text) => Apply(options, text, UnnamedConnectionString));
        ZabbixHostBuilderDoor.RequireServer<ZabbixClientOptions>(builder.Services, Options.DefaultName, static options => options.Endpoint is not null,
            $"The unnamed client has no server: neither {ConfigurationPath.Combine(ZabbixConfigurationSections.Section, ZabbixConfigurationSections.Client, EndpointKey)} nor "
            + $"{ZabbixHostBuilderDoor.ConnectionStringPath(UnnamedConnectionString)} sets one, and no verb did.");
        return client;
    }

    /// <summary>
    /// Registers a client named <paramref name="name"/>, as <c>Services.AddZabbixClient(name)</c> does, and sets it up from
    /// the host's configuration: first the row <c>Zabbix:Clients:{name}</c>, bound and not copied, so a reload reaches the
    /// options monitor; then <c>ConnectionStrings:{name}</c> when the configuration has one, either an absolute URL or
    /// <c>Endpoint=…;ApiToken=…</c> (or <c>UserName=…;Password=…</c> in place of the token); then the verbs chained on the
    /// returned builder. A client that ends with no endpoint fails when the host starts, with a message that names both
    /// places. The name is the client's key: it is injected as <c>[FromKeyedServices("prod")] ZabbixClient</c>, and
    /// <see cref="AddZabbixClient(IHostApplicationBuilder)"/> registers the unnamed client, injected as the plain type.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The client's name: its row, its connection string, and the key it's registered under.</param>
    /// <returns>The client's builder, whose verbs apply after the configuration.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="json">
    /// { "ConnectionStrings": { "prod": "Endpoint=https://zabbix.example/;ApiToken=..." } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixClient("prod")
    ///     .WithTimeout(ZabbixApiMethod.ConfigurationImport, TimeSpan.FromMinutes(5));
    /// </code>
    /// </example>
    public static IZabbixClientBuilder AddZabbixClient(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        IZabbixClientBuilder client = builder.Services.AddZabbixClient(name)
            .Bind(builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.Clients, name)));
        ZabbixHostBuilderDoor.ApplyConnectionString<ZabbixClientOptions>(builder.Services, builder.Configuration, name, (options, text) => Apply(options, text, name));
        ZabbixHostBuilderDoor.RequireServer<ZabbixClientOptions>(builder.Services, name, "client", ZabbixConfigurationSections.Clients, EndpointKey, static options => options.Endpoint is not null);
        return client;
    }

    /// <summary>
    /// Registers a client for every row of <c>Zabbix:Clients</c> in the host's configuration, each as
    /// <see cref="AddZabbixClient(IHostApplicationBuilder, string)"/> registers it, so each row's connection string applies
    /// too, and the unnamed client as <see cref="AddZabbixClient(IHostApplicationBuilder)"/> does when the configuration
    /// has a <c>Zabbix:Client</c> row. The names are read once, here, so a name a reload adds isn't registered.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <returns>The host's builder, so that calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.AddZabbixClients();
    /// </code>
    /// </example>
    public static IHostApplicationBuilder AddZabbixClients(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        foreach (IConfigurationSection server in builder.Configuration.GetSection(ConfigurationPath.Combine(ZabbixConfigurationSections.Section, ZabbixConfigurationSections.Clients)).GetChildren())
            builder.AddZabbixClient(server.Key);
        if (builder.Configuration.GetSection(ConfigurationPath.Combine(ZabbixConfigurationSections.Section, ZabbixConfigurationSections.Client)).Exists())
            builder.AddZabbixClient();

        return builder;
    }

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixClientBuilder
    {
        /// <summary>
        /// Binds the client's options to the section at <paramref name="configurationSectionPath"/> of the host's configuration, the
        /// <c>IConfiguration</c> in the container, in order with the other verbs: the words <c>Bind(section)</c> reads, and the
        /// section's <c>Resilience</c> subsection. The section is bound, not copied, so a reload reaches the options monitor.
        /// A builder over a container without an <c>IConfiguration</c>, such as <see cref="ZabbixClient.CreateBuilder"/>'s,
        /// takes <c>Bind(section)</c> instead.
        /// </summary>
        /// <param name="configurationSectionPath">The section's path, such as <c>Zabbix:Clients:prod</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configurationSectionPath"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The builder's container has no <c>IConfiguration</c> to read the path from: pass the section, <c>Bind(section)</c>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixClient("prod").BindConfiguration("Zabbix:Clients:prod");
        /// </code>
        /// </example>
        public TBuilder BindConfiguration(string configurationSectionPath)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configurationSectionPath);
            ZabbixSectionPath.RequireConfiguration(builder.Services, configurationSectionPath);
            builder.Services.AddOptions<ZabbixClientOptions>(builder.Name).BindConfiguration(configurationSectionPath);
            builder.Services.AddOptions<HttpStandardResilienceOptions>(ZabbixHttp.GetResilienceName(builder.Name)).BindConfiguration(ConfigurationPath.Combine(configurationSectionPath, "Resilience"));
            return builder;
        }
    }

    // A bare absolute http or https URL is the endpoint; anything else is read as Endpoint=…;ApiToken=… or
    // Endpoint=…;UserName=…;Password=…, the keys in any case.
    private static void Apply(ZabbixClientOptions options, string text, string name)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out Uri? url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
        {
            options.Endpoint = url;
            return;
        }

        var pairs = new DbConnectionStringBuilder();
        try
        {
            pairs.ConnectionString = text;
        }
        catch (ArgumentException)
        {
            throw Malformed(name);
        }

        foreach (string key in pairs.Keys)
        {
            string value = Convert.ToString(pairs[key], System.Globalization.CultureInfo.InvariantCulture) ?? "";
            if (string.Equals(key, EndpointKey, StringComparison.OrdinalIgnoreCase))
                options.Endpoint = Uri.TryCreate(value, UriKind.Absolute, out Uri? endpoint) ? endpoint : throw Malformed(name);
            else if (string.Equals(key, ApiTokenKey, StringComparison.OrdinalIgnoreCase))
                options.ApiToken = value;
            else if (string.Equals(key, UserNameKey, StringComparison.OrdinalIgnoreCase))
                options.UserName = value;
            else if (string.Equals(key, PasswordKey, StringComparison.OrdinalIgnoreCase))
                options.Password = value;
            else
                throw Malformed(name);
        }
    }

    // The text itself is never in the message: it may hold a token.
    private static InvalidOperationException Malformed(string name)
        => new($"{ZabbixHostBuilderDoor.ConnectionStringPath(name)} is neither an absolute URL nor '{EndpointKey}=…;{ApiTokenKey}=…' (or '{UserNameKey}=…;{PasswordKey}=…') with an absolute endpoint.");
}
