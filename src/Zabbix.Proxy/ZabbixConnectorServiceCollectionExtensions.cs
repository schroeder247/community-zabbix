// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Connector;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Registers a connector endpoint's options in an application's container: who may post, as named options that a reload
/// reaches. <see cref="ZabbixConnectorEndpointRouteBuilderExtensions"/>' <c>MapZabbixConnector</c> maps the endpoint over
/// them, and reads them for each request, so a rotated bearer token needs no restart.
/// </summary>
/// <remarks>
/// The endpoint fails closed, as every listener does: options that name no bearer token, no peer list and no
/// <see cref="ZabbixConnectorOptions.AllowAnonymous"/> fail validation when the host starts and when the endpoint is mapped.
/// </remarks>
public static class ZabbixConnectorServiceCollectionExtensions
{
    /// <summary>Registers the connector's options, set by <paramref name="configure"/>.</summary>
    /// <param name="services">The container.</param>
    /// <param name="configure">Says who may post.</param>
    /// <returns>The container.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="configure"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.Services
    ///     .AddZabbixConnector(options =&gt;
    ///         options.BearerToken = builder.Configuration["Zabbix:ConnectorToken"]);
    /// </code>
    /// </example>
    public static IServiceCollection AddZabbixConnector(this IServiceCollection services, Action<ZabbixConnectorOptions> configure)
        => services.AddZabbixConnector(Options.DefaultName, configure);

    /// <summary>Registers the connector's options, bound to <paramref name="section"/>: <c>BearerToken</c>, <c>AllowedPeers</c> and <c>AllowAnonymous</c>.</summary>
    /// <param name="services">The container.</param>
    /// <param name="section">The connector's section. A reload of it reaches the next request.</param>
    /// <returns>The container.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="section"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddZabbixConnector(this IServiceCollection services, IConfiguration section)
        => services.AddZabbixConnector(Options.DefaultName, section);

    /// <summary>
    /// Registers the options of the connector named <paramref name="name"/>, set by <paramref name="configure"/>, for an
    /// application that maps more than one endpoint. Registering a name again adds to its options.
    /// </summary>
    /// <param name="services">The container.</param>
    /// <param name="name">The connector's name, which <c>MapZabbixConnector</c> takes.</param>
    /// <param name="configure">Says who may post.</param>
    /// <returns>The container.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/>, <paramref name="name"/> or <paramref name="configure"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddZabbixConnector(this IServiceCollection services, string name, Action<ZabbixConnectorOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        Register(services, name).Configure(configure);
        return services;
    }

    /// <summary>
    /// Registers the options of the connector named <paramref name="name"/>, bound to <paramref name="section"/>, for an
    /// application that maps more than one endpoint. Registering a name again adds to its options.
    /// </summary>
    /// <param name="services">The container.</param>
    /// <param name="name">The connector's name, which <c>MapZabbixConnector</c> takes.</param>
    /// <param name="section">The connector's section. A reload of it reaches the next request.</param>
    /// <returns>The container.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/>, <paramref name="name"/> or <paramref name="section"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddZabbixConnector(this IServiceCollection services, string name, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(section);
        Register(services, name).Bind(section);
        return services;
    }

    private static OptionsBuilder<ZabbixConnectorOptions> Register(IServiceCollection services, string name)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(name);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ZabbixConnectorOptions>, ZabbixConnectorOptionsValidator>());
        services.TryAddKeyedSingleton(name, (provider, _) => new ZabbixConnectorRegistration(provider.GetRequiredService<IOptionsMonitor<ZabbixConnectorOptions>>(), name));
        return services.AddOptions<ZabbixConnectorOptions>(name).ValidateOnStart();
    }
}
