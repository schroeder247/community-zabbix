// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

namespace Community.Zabbix;

/// <summary>
/// Adds a Zabbix agent's configuration file, <c>zabbix_agentd.conf</c> or <c>zabbix_agent2.conf</c>, to a configuration
/// builder, as <c>AddIniFile</c> adds an INI file: the agent's server, host name, timeouts, buffer, key rules and TLS
/// parameters become the <c>Zabbix:ActiveAgents:{name}</c> and <c>Zabbix:PassiveAgents:{name}</c> rows the agents' doors bind.
/// </summary>
/// <remarks>
/// The active row is written when the file sets <c>ServerActive</c>, and the passive row when it sets <c>Server</c> and doesn't
/// set <c>StartAgents=0</c>, as Zabbix's agent runs active checks and listens. docs/guides/configuration.md lists the
/// parameters read and those passed over. A source added later overrides the file's keys, as with any configuration source.
/// </remarks>
/// <example>
/// <code language="csharp">
/// HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
/// builder.Configuration.AddZabbixAgentFile("/etc/zabbix/zabbix_agentd.conf", "web-01");
/// builder.AddZabbixAgents();
/// </code>
/// </example>
public static class ZabbixAgentFileConfigurationExtensions
{
    /// <summary>Adds the Zabbix agent configuration file at <paramref name="path"/>, which must exist.</summary>
    /// <param name="builder">The configuration builder.</param>
    /// <param name="path">The file's path, relative to the builder's base path or absolute.</param>
    /// <param name="name">The rows' name: the agent's name, which its door registers.</param>
    /// <returns><paramref name="builder"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> or <paramref name="name"/> is empty, or <paramref name="name"/> holds <c>:</c>.</exception>
    public static IConfigurationBuilder AddZabbixAgentFile(this IConfigurationBuilder builder, string path, string name)
        => AddZabbixAgentFile(builder, provider: null, path, name, optional: false, reloadOnChange: false);

    /// <summary>Adds the Zabbix agent configuration file at <paramref name="path"/>.</summary>
    /// <param name="builder">The configuration builder.</param>
    /// <param name="path">The file's path, relative to the builder's base path or absolute.</param>
    /// <param name="name">The rows' name: the agent's name, which its door registers.</param>
    /// <param name="optional">Whether a missing file is no error: it then adds no key.</param>
    /// <returns><paramref name="builder"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> or <paramref name="name"/> is empty, or <paramref name="name"/> holds <c>:</c>.</exception>
    public static IConfigurationBuilder AddZabbixAgentFile(this IConfigurationBuilder builder, string path, string name, bool optional)
        => AddZabbixAgentFile(builder, provider: null, path, name, optional, reloadOnChange: false);

    /// <summary>Adds the Zabbix agent configuration file at <paramref name="path"/>.</summary>
    /// <param name="builder">The configuration builder.</param>
    /// <param name="path">The file's path, relative to the builder's base path or absolute.</param>
    /// <param name="name">The rows' name: the agent's name, which its door registers.</param>
    /// <param name="optional">Whether a missing file is no error: it then adds no key.</param>
    /// <param name="reloadOnChange">Whether a change to the file reads it, and the files it includes, again.</param>
    /// <returns><paramref name="builder"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> or <paramref name="name"/> is empty, or <paramref name="name"/> holds <c>:</c>.</exception>
    public static IConfigurationBuilder AddZabbixAgentFile(this IConfigurationBuilder builder, string path, string name, bool optional, bool reloadOnChange)
        => AddZabbixAgentFile(builder, provider: null, path, name, optional, reloadOnChange);

    /// <summary>Adds the Zabbix agent configuration file at <paramref name="path"/> of <paramref name="provider"/>.</summary>
    /// <param name="builder">The configuration builder.</param>
    /// <param name="provider">The file provider that gives the file; <see langword="null"/> for one over the file's folder.</param>
    /// <param name="path">The file's path, relative to the provider's root or the builder's base path, or absolute.</param>
    /// <param name="name">The rows' name: the agent's name, which its door registers.</param>
    /// <param name="optional">Whether a missing file is no error: it then adds no key.</param>
    /// <param name="reloadOnChange">Whether a change to the file reads it, and the files it includes, again.</param>
    /// <returns><paramref name="builder"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> or <paramref name="name"/> is empty, or <paramref name="name"/> holds <c>:</c>.</exception>
    public static IConfigurationBuilder AddZabbixAgentFile(this IConfigurationBuilder builder, IFileProvider? provider, string path, string name, bool optional, bool reloadOnChange)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ThrowIfInvalidArgument(name);

        return builder.AddZabbixAgentFile(source =>
        {
            source.FileProvider = provider;
            source.Path = path;
            source.Name = name;
            source.Optional = optional;
            source.ReloadOnChange = reloadOnChange;
            source.ResolveFileProvider();
        });
    }

    /// <summary>Adds a Zabbix agent configuration file that <paramref name="configureSource"/> sets up.</summary>
    /// <param name="builder">The configuration builder.</param>
    /// <param name="configureSource">Sets the source's path, its <see cref="ZabbixAgentFileConfigurationSource.Name"/>, and the rest.</param>
    /// <returns><paramref name="builder"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public static IConfigurationBuilder AddZabbixAgentFile(this IConfigurationBuilder builder, Action<ZabbixAgentFileConfigurationSource>? configureSource)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Add(configureSource);
    }

    /// <summary>Adds a Zabbix agent's configuration read from <paramref name="stream"/>, whose <c>Include</c> lines name absolute paths.</summary>
    /// <param name="builder">The configuration builder.</param>
    /// <param name="stream">The configuration's content, read once when the configuration is built.</param>
    /// <param name="name">The rows' name: the agent's name, which its door registers.</param>
    /// <returns><paramref name="builder"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or holds <c>:</c>.</exception>
    public static IConfigurationBuilder AddZabbixAgentStream(this IConfigurationBuilder builder, Stream stream, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(stream);
        ThrowIfInvalidArgument(name);

        return builder.Add<ZabbixAgentStreamConfigurationSource>(source =>
        {
            source.Stream = stream;
            source.Name = name;
        });
    }

    // A row's name is one segment of a configuration key.
    private static void ThrowIfInvalidArgument(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name.Contains(ConfigurationPath.KeyDelimiter, StringComparison.Ordinal))
            throw new ArgumentException($"The name \"{name}\" holds the configuration key delimiter \"{ConfigurationPath.KeyDelimiter}\"; a row's name is one segment of a key.", nameof(name));
    }

    // The same rule for a source set up by hand, which is the caller's state rather than an argument.
    internal static void ThrowIfInvalid([NotNull] string? name)
    {
        if (string.IsNullOrEmpty(name))
            throw new InvalidOperationException("Set the source's Name: the agent's name, which its rows are written under.");
        if (name.Contains(ConfigurationPath.KeyDelimiter, StringComparison.Ordinal))
            throw new InvalidOperationException($"The source's Name \"{name}\" holds the configuration key delimiter \"{ConfigurationPath.KeyDelimiter}\"; a row's name is one segment of a key.");
    }
}
