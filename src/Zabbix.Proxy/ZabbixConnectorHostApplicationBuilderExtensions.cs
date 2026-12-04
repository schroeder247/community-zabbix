// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix;

/// <summary>
/// The connector's door on the host builder: one call that registers a connector's options under a name and binds its row
/// of the <c>Zabbix</c> document, as every other component's door does. <c>MapZabbixConnector</c> maps the endpoint over
/// them by the same name.
/// </summary>
public static class ZabbixConnectorHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers the options of the connector named <paramref name="name"/>, as <c>Services.AddZabbixConnector(name, section)</c>
    /// does, bound to the row <c>Zabbix:Connectors:{name}</c> of the host's configuration: <c>BearerToken</c>,
    /// <c>AllowedPeers</c> and <c>AllowAnonymous</c>. The row is bound, not copied, so a rotated token reaches the next request
    /// without a restart. A connector connects to no server, so it reads no connection string.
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
    /// app.MapZabbixConnector&lt;ProblemLog&gt;("/zabbix/events", "events", (log, batch, ct) =&gt; log.WriteAsync(batch, ct));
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
