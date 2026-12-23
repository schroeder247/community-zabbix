// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// One row of <c>interface availability</c> (wire tag; despite the name this carries the classic-agent interface's
/// state, not a host — <c>process_interfaces_availability_contents</c>). Upstream's own field is <c>available</c>/
/// <c>error</c> for the agent check alone: there is no <c>errors_from</c>/<c>disable_until</c> on this wire (measured on
/// 7.0.31, 7.4.15 and 8.0.0rc1 — those are DB columns the server derives, never sent).
/// </summary>
public sealed record ZabbixProxyAvailabilityItem
{
    /// <summary>Initializes a row that says whether an interface is available.</summary>
    /// <param name="interfaceId">The interface.</param>
    /// <param name="available">Whether the interface is available, as the API's interfaces say it (<c>ZBX_INTERFACE_AVAILABLE_*</c>); <see langword="null"/> to leave it as the server has it.</param>
    public ZabbixProxyAvailabilityItem(ZabbixHostInterfaceId interfaceId, ZabbixAvailability? available)
        : this(interfaceId, available, error: null)
    {
    }

    /// <summary>Initializes a row with the last poll's error.</summary>
    /// <param name="interfaceId">The interface.</param>
    /// <param name="available">Whether the interface is available, as the API's interfaces say it (<c>ZBX_INTERFACE_AVAILABLE_*</c>); <see langword="null"/> to leave it as the server has it.</param>
    /// <param name="error">The last poll's error, when the interface is not available.</param>
    [JsonConstructor]
    public ZabbixProxyAvailabilityItem(ZabbixHostInterfaceId interfaceId, ZabbixAvailability? available, string? error)
    {
        InterfaceId = interfaceId;
        Available = available;
        Error = error;
    }

    /// <summary>Gets the interface.</summary>
    [JsonPropertyName("interfaceid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixHostInterfaceId>))]
    public ZabbixHostInterfaceId InterfaceId { get; init; }

    /// <summary>Gets whether the interface is available; <see langword="null"/> leaves it as the server has it.</summary>
    [JsonPropertyName("available")]
    public ZabbixAvailability? Available { get; init; }

    /// <summary>Gets the last poll's error, when the interface is not available.</summary>
    [JsonPropertyName("error")]
    public string? Error { get; init; }
}
