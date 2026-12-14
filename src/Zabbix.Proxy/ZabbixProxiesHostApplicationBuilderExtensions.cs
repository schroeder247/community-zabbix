// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix;

/// <summary>
/// The wider document on the host builder: the push agents with their trappers, the passive agents and the proxies the
/// host's configuration declares, each through its own door, so each row's connection string applies too.
/// </summary>
public static class ZabbixProxiesHostApplicationBuilderExtensions
{
    // The key of a proxy row that says which class it is: Zabbix's ProxyMode, as the document-wide root reads it.
    private const string ModeKey = "Mode";

    /// <summary>
    /// Registers every push agent of <c>Zabbix:PushAgents</c>, with its <c>Trapper</c> when the row has one, every passive agent
    /// of <c>Zabbix:PassiveAgents</c>, and every proxy of <c>Zabbix:Proxies</c>, active or passive by the row's <c>Mode</c>
    /// (<c>Active</c> by default), each as its door on the host builder registers it. The names are read once, here, so a name
    /// a reload adds isn't registered. The active agents are <c>Zabbix.Agent</c>'s <c>AddZabbixAgents</c>, and no root
    /// registers a listener, whose answer is set in code.
    /// </summary>
    /// <param name="builder">The host's builder.</param>
    /// <returns>The host's builder, so that calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.AddZabbixProxies();
    /// </code>
    /// </example>
    public static IHostApplicationBuilder AddZabbixProxies(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        IConfiguration document = builder.Configuration.GetSection(ZabbixConfigurationSections.Section);
        foreach (IConfigurationSection agent in document.GetSection(ZabbixConfigurationSections.PushAgents).GetChildren())
        {
            IZabbixPushAgentBuilder pushAgent = builder.AddZabbixPushAgent(agent.Key);
            IConfigurationSection trapper = agent.GetSection(ZabbixConfigurationSections.Trapper);
            if (trapper.Exists()) pushAgent.WithTrapper(trapper);
        }

        foreach (IConfigurationSection agent in document.GetSection(ZabbixConfigurationSections.PassiveAgents).GetChildren())
            builder.AddZabbixPassiveAgent(agent.Key);

        foreach (IConfigurationSection proxy in document.GetSection(ZabbixConfigurationSections.Proxies).GetChildren())
        {
            ZabbixProxyOperatingMode mode = proxy.GetValue<ZabbixProxyOperatingMode?>(ModeKey) ?? ZabbixProxyOperatingMode.Active;
            if (mode == ZabbixProxyOperatingMode.Active) builder.AddZabbixActiveProxy(proxy.Key);
            else builder.AddZabbixPassiveProxy(proxy.Key);
        }

        return builder;
    }
}
