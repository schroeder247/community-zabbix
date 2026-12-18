// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// What every package's door on the host builder shares (docs/adr/0017-host-entry-points.md, section 1): where it looks
/// for a component's section and its connection string, the connection string applied after the section and before the
/// verbs, and the check that fails at start, naming both places, when neither they nor a verb gave the component a server.
/// </summary>
internal static class ZabbixHostBuilderDoor
{
    /// <summary>The key of the configuration's connection strings, as <c>GetConnectionString</c> reads them.</summary>
    internal const string ConnectionStrings = "ConnectionStrings";

    /// <summary>The path of a component's row in the document: <c>Zabbix:{map}:{name}</c>.</summary>
    /// <param name="map">The document's map, one of <see cref="ZabbixConfigurationSections"/>' keys.</param>
    /// <param name="name">The component's name.</param>
    internal static string SectionPath(string map, string name) => ConfigurationPath.Combine(ZabbixConfigurationSections.Section, map, name);

    /// <summary>The path of a component's connection string: <c>ConnectionStrings:{name}</c>.</summary>
    /// <param name="name">The component's name.</param>
    internal static string ConnectionStringPath(string name) => ConfigurationPath.Combine(ConnectionStrings, name);

    /// <summary>
    /// Applies <c>ConnectionStrings:{name}</c> to the named options when the configuration has one. It is registered after
    /// the section's binding and before any verb, and read each time the options are built, so a reload reaches it.
    /// </summary>
    /// <typeparam name="TOptions">The component's options.</typeparam>
    /// <param name="services">The container.</param>
    /// <param name="configuration">The host's configuration.</param>
    /// <param name="name">The component's name.</param>
    /// <param name="apply">Sets the options from the connection string's text.</param>
    internal static void ApplyConnectionString<TOptions>(IServiceCollection services, IConfiguration configuration, string name, Action<TOptions, string> apply)
        where TOptions : class
        => ApplyConnectionString(services, configuration, name, name, apply);

    /// <summary>
    /// Applies <c>ConnectionStrings:{connectionName}</c> to the options named <paramref name="name"/>: for an unnamed
    /// component, whose options have the default name and whose connection string has a name of its own.
    /// </summary>
    /// <typeparam name="TOptions">The component's options.</typeparam>
    /// <param name="services">The container.</param>
    /// <param name="configuration">The host's configuration.</param>
    /// <param name="name">The options' name.</param>
    /// <param name="connectionName">The connection string's name.</param>
    /// <param name="apply">Sets the options from the connection string's text.</param>
    internal static void ApplyConnectionString<TOptions>(IServiceCollection services, IConfiguration configuration, string name, string connectionName, Action<TOptions, string> apply)
        where TOptions : class
        => services.Configure<TOptions>(name, options =>
        {
            if (configuration.GetConnectionString(connectionName) is { Length: > 0 } text) apply(options, text.Trim());
        });

    /// <summary>
    /// Fails the named options at start when they end with no server, naming the section's key and the connection string,
    /// the two places the door looked. Registered once per name, however often the door is called.
    /// </summary>
    /// <typeparam name="TOptions">The component's options.</typeparam>
    /// <param name="services">The container.</param>
    /// <param name="name">The component's name.</param>
    /// <param name="component">What the component is, in words: "client", "push agent".</param>
    /// <param name="map">The document's map the door bound.</param>
    /// <param name="key">The key in the component's row that names its server.</param>
    /// <param name="hasServer">Whether the options name a server.</param>
    internal static void RequireServer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TOptions>(IServiceCollection services, string name, string component, string map, string key, Func<TOptions, bool> hasServer)
        where TOptions : class
        => RequireServer(services, name, hasServer, $"The {component} '{name}' has no server: neither {ConfigurationPath.Combine(SectionPath(map, name), key)} nor "
            + $"{ConnectionStringPath(name)} sets one, and no verb did.");

    /// <summary>
    /// Fails the named options at start when they end with no server, with <paramref name="message"/>, which names the
    /// places the door looked. Registered once per name, however often the door is called.
    /// </summary>
    /// <typeparam name="TOptions">The component's options.</typeparam>
    /// <param name="services">The container.</param>
    /// <param name="name">The options' name.</param>
    /// <param name="hasServer">Whether the options name a server.</param>
    /// <param name="message">The failure, naming where the server could have come from.</param>
    internal static void RequireServer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TOptions>(IServiceCollection services, string name, Func<TOptions, bool> hasServer, string message)
        where TOptions : class
    {
        services.AddOptions<TOptions>(name).ValidateOnStart();
        if (services.Any(descriptor => descriptor.ServiceType == typeof(IValidateOptions<TOptions>) && descriptor.ImplementationInstance is ServerRequired<TOptions> required && required.Name == name))
            return;

        services.AddSingleton<IValidateOptions<TOptions>>(new ServerRequired<TOptions>(name, hasServer, message));
    }

    // One instance per name, so the door's second call for a name can see that the first registered it.
    private sealed class ServerRequired<TOptions>(string name, Func<TOptions, bool> hasServer, string message) : IValidateOptions<TOptions>
        where TOptions : class
    {
        public string Name => name;

        public ValidateOptionsResult Validate(string? optionsName, TOptions options)
            => optionsName != name ? ValidateOptionsResult.Skip
                : hasServer(options) ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(message);
    }
}
