// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix;

/// <summary>
/// Represents a Zabbix agent's configuration read from a stream, as <see cref="ZabbixAgentFileConfigurationSource"/> reads a
/// file. A stream has no folder, so its <c>Include</c> lines must name absolute paths.
/// </summary>
/// <remarks><c>AddZabbixAgentStream</c> adds one.</remarks>
public sealed class ZabbixAgentStreamConfigurationSource : StreamConfigurationSource
{
    /// <summary>The rows' name: the agent's name, which its door and <c>AddZabbixAgents</c> register. Required.</summary>
    public string? Name { get; set; }

    /// <summary>Builds the provider that reads the stream.</summary>
    /// <param name="builder">The configuration builder.</param>
    /// <returns>The provider.</returns>
    /// <exception cref="InvalidOperationException"><see cref="Name"/> is unset, or holds the key delimiter <c>:</c>.</exception>
    public override IConfigurationProvider Build(IConfigurationBuilder builder)
    {
        ZabbixAgentFileConfigurationExtensions.ThrowIfInvalid(Name);
        return new ZabbixAgentStreamConfigurationProvider(this);
    }
}
