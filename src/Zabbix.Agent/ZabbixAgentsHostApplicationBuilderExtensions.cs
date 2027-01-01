// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix;

/// <summary>
/// The agents' document on the host builder: every push agent and active agent the host's configuration declares, each
/// through its own door, so each row's connection string applies too.
/// </summary>
public static class ZabbixAgentsHostApplicationBuilderExtensions
{
    /// <summary>
    /// Registers every push agent of <c>Zabbix:PushAgents</c> and every active agent of <c>Zabbix:ActiveAgents</c> in the
    /// host's configuration, each as <c>AddZabbixPushAgent(name)</c> or <c>AddZabbixActiveAgent(name)</c> on the host builder
    /// registers it. The names are read once, here, so a name a reload adds isn't registered. <c>Zabbix.Proxy</c>'s
    /// <c>AddZabbixProxies</c> registers the push agents too, with what listens.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <returns>The host's builder, so that calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.AddZabbixAgents();
    /// </code>
    /// </example>
    public static IHostApplicationBuilder AddZabbixAgents(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        IConfiguration document = builder.Configuration.GetSection(ZabbixConfigurationSections.Section);
        foreach (IConfigurationSection agent in document.GetSection(ZabbixConfigurationSections.PushAgents).GetChildren())
            builder.AddZabbixPushAgent(agent.Key);
        foreach (IConfigurationSection agent in document.GetSection(ZabbixConfigurationSections.ActiveAgents).GetChildren())
            builder.AddZabbixActiveAgent(agent.Key);

        return builder;
    }
}
