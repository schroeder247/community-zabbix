// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix;

/// <summary>
/// Represents a Zabbix agent's configuration file, <c>zabbix_agentd.conf</c> or <c>zabbix_agent2.conf</c>, as a source of the
/// configuration document: the parameters the SDK's agents have an equivalent for, written into the
/// <c>Zabbix:ActiveAgents:{Name}</c> and <c>Zabbix:PassiveAgents:{Name}</c> rows.
/// </summary>
/// <remarks>
/// <c>AddZabbixAgentFile</c> adds one. docs/guides/configuration.md lists the parameters read and those passed over.
/// </remarks>
public sealed class ZabbixAgentFileConfigurationSource : FileConfigurationSource
{
    /// <summary>The rows' name: the agent's name, which its door and <c>AddZabbixAgents</c> register. Required.</summary>
    public string? Name { get; set; }

    /// <summary>Builds the provider that reads the file.</summary>
    /// <param name="builder">The configuration builder, whose file provider is used when <see cref="FileConfigurationSource.FileProvider"/> is unset.</param>
    /// <returns>The provider.</returns>
    /// <exception cref="InvalidOperationException"><see cref="Name"/> is unset, or holds the key delimiter <c>:</c>.</exception>
    public override IConfigurationProvider Build(IConfigurationBuilder builder)
    {
        ZabbixAgentFileConfigurationExtensions.ThrowIfInvalid(Name);
        EnsureDefaults(builder);
        return new ZabbixAgentFileConfigurationProvider(this);
    }
}
