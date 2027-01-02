// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix;

/// <summary>
/// The connector's doors on the host builder, as every component's door on the service collection has one (ADR 0017,
/// section 1): each registers a connector's options and binds its row of the <c>Zabbix</c> document, so a program writes
/// no section path. <c>MapZabbixConnector</c> maps the endpoint over them. A connector has no builder, so each door returns
/// the host's builder.
/// </summary>
public static class ZabbixConnectorHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers the connector's options, as <c>Services.AddZabbixConnector(section)</c> does, bound to the row
    /// <c>Zabbix:Connector</c> of the host's configuration: <c>BearerToken</c>, <c>AllowedPeers</c> and
    /// <c>AllowAnonymous</c>. The row is bound, not copied, so a rotated token reaches the next request without a restart.
    /// A connector connects to no server, so it reads no connection string.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <returns>The host's builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="json">
    /// { "Zabbix": { "Connector": { "AllowedPeers": [ "10.0.0.5" ] } } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixConnector();
    /// // after Build(): app.MapZabbixConnector("/zabbix/events", writer);
    /// </code>
    /// </example>
    public static IHostApplicationBuilder AddZabbixConnector(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddZabbixConnector(builder.Configuration.GetSection(ConfigurationPath.Combine(ZabbixConfigurationSections.Section, ZabbixConfigurationSections.Connector)));
        return builder;
    }

    /// <summary>
    /// Registers the options of the connector named <paramref name="name"/>, as <c>Services.AddZabbixConnector(name, section)</c>
    /// does, bound to the row <c>Zabbix:Connectors:{name}</c> of the host's configuration, for an application that maps more
    /// than one endpoint. The row is bound, not copied, so a rotated token reaches the next request without a restart.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <param name="name">The connector's name: its row, and the name <c>MapZabbixConnector</c> takes.</param>
    /// <returns>The host's builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <example>
    /// <code language="json">
    /// { "Zabbix": { "Connectors": { "events": { "AllowedPeers": [ "10.0.0.0/8" ] } } } }
    /// </code>
    /// <code language="csharp">
    /// builder.AddZabbixConnector("events");
    /// app.MapZabbixConnector&lt;ProblemLog&gt;(
    ///     "/zabbix/events",
    ///     "events",
    ///     (log, batch, ct) =&gt; log.WriteAsync(batch, ct));
    /// </code>
    /// </example>
    public static IHostApplicationBuilder AddZabbixConnector(this IHostApplicationBuilder builder, string name)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);
        builder.Services.AddZabbixConnector(name, builder.Configuration.GetSection(ZabbixHostBuilderDoor.SectionPath(ZabbixConfigurationSections.Connectors, name)));
        return builder;
    }
}
