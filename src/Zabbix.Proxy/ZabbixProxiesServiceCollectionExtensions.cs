// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Binds the wider document: the agents, plus what only a consumer hosting a listener can build. <c>Zabbix.Proxy</c> carries Kestrel's connection layer and, with it, passive
/// agents, proxies (either mode) and the trapper — <c>Zabbix.Sdk</c> and <c>Zabbix.Agent</c> cannot reference this project without a cycle
/// (see <see cref="ZabbixConfigurationSections"/>'s remarks), so the sections that need it are bound here instead, in the same
/// document, under the same <see cref="ZabbixConfigurationSections.Section"/>.
/// </summary>
public static class ZabbixProxiesServiceCollectionExtensions
{
    // The key of a proxy row that says which class it is: Zabbix's ProxyMode.
    private const string ModeKey = "Mode";

    /// <summary>
    /// Registers every agent, agent-nested trapper, passive agent and proxy <paramref name="configuration"/> declares, by name,
    /// bound to its own subsection. A proxy row is wired to
    /// <see cref="ZabbixActiveProxyServiceCollectionExtensions.AddZabbixActiveProxy"/> or
    /// <see cref="ZabbixPassiveProxyServiceCollectionExtensions.AddZabbixPassiveProxy"/> by its own <c>Mode</c> key,
    /// <c>Active</c> (the default) or <c>Passive</c>, as Zabbix's <c>ProxyMode</c> chooses: one row serves both verbs, so a
    /// document never says which verb, only which mode, exactly as the proxy's own configuration file would.
    /// </summary>
    /// <param name="services">The container.</param>
    /// <param name="configuration">
    /// The <c>Zabbix</c> section, or the host's whole configuration (<c>builder.Configuration</c>): a configuration that
    /// holds none of the document's maps but a <see cref="ZabbixConfigurationSections.Section"/> is read from that section, as the
    /// other roots read it.
    /// </param>
    /// <remarks>
    /// The active agents' section is bound by <see cref="ZabbixAgentsServiceCollectionExtensions.AddZabbixAgents"/> only: a
    /// host of both calls both roots.
    /// </remarks>
    public static IServiceCollection AddZabbixProxies(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        IConfiguration document = ZabbixAgentsServiceCollectionExtensions.DocumentOf(configuration);
        services.AddZabbixAgentSection(document);

        foreach (IConfigurationSection agent in document.GetSection(ZabbixConfigurationSections.PushAgents).GetChildren())
        {
            IConfigurationSection trapper = agent.GetSection(ZabbixConfigurationSections.Trapper);
            if (trapper.Exists()) services.AddZabbixPushAgent(agent.Key).WithTrapper(trapper);
        }

        foreach (IConfigurationSection agent in document.GetSection(ZabbixConfigurationSections.PassiveAgents).GetChildren())
            services.AddZabbixPassiveAgent(agent.Key).Bind(agent);

        foreach (IConfigurationSection proxy in document.GetSection(ZabbixConfigurationSections.Proxies).GetChildren())
        {
            // The row's mode chooses the class, and the class is the role, so it's no option of the proxy's: the key is read
            // here, as the API's operating mode (0 or Active, 1 or Passive), and the options binder passes over it.
            ZabbixProxyOperatingMode mode = proxy.GetValue<ZabbixProxyOperatingMode?>(ModeKey) ?? ZabbixProxyOperatingMode.Active;
            if (mode == ZabbixProxyOperatingMode.Active) services.AddZabbixActiveProxy(proxy.Key).Bind(proxy);
            else services.AddZabbixPassiveProxy(proxy.Key).Bind(proxy);
        }

        return services;
    }
}
