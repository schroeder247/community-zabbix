// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// One row of <c>host data</c>: whether a host's active agent is available, as the heartbeats it sends the proxy say
/// (<c>zbx_availability_serialize_json_hostdata</c>). The server shows it on the host's <c>active_available</c>. An interface's
/// state is a <see cref="ZabbixProxyAvailabilityItem"/>.
/// </summary>
public sealed record ZabbixProxyHostAvailabilityItem
{
    /// <summary>Initializes a row.</summary>
    /// <param name="hostId">The host.</param>
    /// <param name="activeAvailable">Whether its active agent is available.</param>
    [JsonConstructor]
    public ZabbixProxyHostAvailabilityItem(ZabbixHostId hostId, ZabbixAvailability activeAvailable)
    {
        HostId = hostId;
        ActiveAvailable = activeAvailable;
    }

    /// <summary>Gets the host.</summary>
    [JsonPropertyName("hostid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixHostId>))]
    public ZabbixHostId HostId { get; init; }

    /// <summary>Gets whether its active agent is available: <see cref="ZabbixAvailability.Unknown"/> until it is heard from.</summary>
    [JsonPropertyName("active_status")]
    public ZabbixAvailability ActiveAvailable { get; init; }
}
