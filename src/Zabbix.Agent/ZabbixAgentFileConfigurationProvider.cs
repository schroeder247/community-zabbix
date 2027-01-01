// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix;

/// <summary>
/// Reads a Zabbix agent's configuration file into the <c>Zabbix:ActiveAgents</c> and <c>Zabbix:PassiveAgents</c> rows, as
/// Zabbix's agents read it: comments, <c>Include</c>, and the errors they report.
/// </summary>
/// <remarks>
/// A file that Zabbix's agent refuses fails to load with an <see cref="InvalidDataException"/> whose inner
/// <see cref="FormatException"/> carries the agent's own message, such as <c>unknown parameter "hostname" in config file
/// "/etc/zabbix/zabbix_agentd.conf", line 12</c>. With reload on change, a change to the file, not to a file it includes, reads
/// the file and its includes again.
/// </remarks>
public sealed class ZabbixAgentFileConfigurationProvider : FileConfigurationProvider
{
    private readonly ZabbixAgentFileConfigurationSource _source;

    /// <summary>Initializes a provider for <paramref name="source"/>.</summary>
    /// <param name="source">The file and the rows' name.</param>
    public ZabbixAgentFileConfigurationProvider(ZabbixAgentFileConfigurationSource source) : base(source) => _source = source;

    /// <summary>Reads the file from <paramref name="stream"/>, and the files it includes from their folders.</summary>
    /// <param name="stream">The file's content.</param>
    /// <exception cref="FormatException">The file holds what Zabbix's agents refuse, or what the SDK's agents can't hold as written.</exception>
    /// <exception cref="InvalidOperationException">The source's <see cref="ZabbixAgentFileConfigurationSource.Name"/> is unset, or holds the key delimiter <c>:</c>.</exception>
    public override void Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ZabbixAgentFileConfigurationExtensions.ThrowIfInvalid(_source.Name);

        // A relative Include starts from the file's folder, which a physical provider gives.
        string? location = _source.FileProvider?.GetFileInfo(_source.Path ?? string.Empty).PhysicalPath;
        Data = ZabbixAgentFile.Read(stream, location, _source.Path ?? "stream", _source.Name);
    }
}
