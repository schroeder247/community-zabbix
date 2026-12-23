// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Connector;

/// <summary>A host as a connector line names it.</summary>
public sealed record ZabbixConnectorHost
{
    /// <summary>Initializes a host.</summary>
    /// <param name="hostName">The host's technical name.</param>
    /// <param name="name">The host's visible name.</param>
    public ZabbixConnectorHost(string? hostName, string? name)
    {
        HostName = hostName;
        Name = name;
    }

    /// <summary>Gets the host's technical name.</summary>
    [JsonPropertyName("host")]
    public string? HostName { get; init; }

    /// <summary>Gets the host's visible name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}
