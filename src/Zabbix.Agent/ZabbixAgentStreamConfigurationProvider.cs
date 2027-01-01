// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix;

/// <summary>
/// Reads a Zabbix agent's configuration from a stream into the <c>Zabbix:ActiveAgents</c> and <c>Zabbix:PassiveAgents</c>
/// rows, as <see cref="ZabbixAgentFileConfigurationProvider"/> reads a file. It is read once.
/// </summary>
public sealed class ZabbixAgentStreamConfigurationProvider : StreamConfigurationProvider
{
    private readonly ZabbixAgentStreamConfigurationSource _source;

    /// <summary>Initializes a provider for <paramref name="source"/>.</summary>
    /// <param name="source">The stream and the rows' name.</param>
    public ZabbixAgentStreamConfigurationProvider(ZabbixAgentStreamConfigurationSource source) : base(source) => _source = source;

    /// <summary>Reads the configuration from <paramref name="stream"/>, and the files it includes.</summary>
    /// <param name="stream">The configuration's content.</param>
    /// <exception cref="FormatException">The content holds what Zabbix's agents refuse, or what the SDK's agents can't hold as written.</exception>
    /// <exception cref="InvalidOperationException">The source's <see cref="ZabbixAgentStreamConfigurationSource.Name"/> is unset, or holds the key delimiter <c>:</c>.</exception>
    public override void Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ZabbixAgentFileConfigurationExtensions.ThrowIfInvalid(_source.Name);
        Data = ZabbixAgentFile.Read(stream, null, "stream", _source.Name);
    }
}
