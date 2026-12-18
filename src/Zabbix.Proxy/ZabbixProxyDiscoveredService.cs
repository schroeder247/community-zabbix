// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>
/// Represents one service network discovery found on an address: a check of a discovery rule and what it saw.
/// </summary>
public sealed record ZabbixProxyDiscoveredService
{
    /// <summary>Initializes a service whose check returned nothing.</summary>
    /// <param name="networkDiscoveryCheckId">The check within the rule (<c>dcheckid</c>); not 0, because <c>dcheck</c> 0 is the row that closes a host.</param>
    /// <param name="port">The port checked.</param>
    /// <param name="isUp">Whether the service answered (<c>DOBJECT_STATUS_UP</c>) or not (<c>DOBJECT_STATUS_DOWN</c>).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="networkDiscoveryCheckId"/> is 0.</exception>
    public ZabbixProxyDiscoveredService(ZabbixNetworkDiscoveryCheckId networkDiscoveryCheckId, int port, bool isUp)
        : this(networkDiscoveryCheckId, port, isUp, value: null)
    {
    }

    /// <summary>Initializes a service with what its check returned.</summary>
    /// <param name="networkDiscoveryCheckId">The check within the rule (<c>dcheckid</c>); not 0, because <c>dcheck</c> 0 is the row that closes a host.</param>
    /// <param name="port">The port checked.</param>
    /// <param name="isUp">Whether the service answered (<c>DOBJECT_STATUS_UP</c>) or not (<c>DOBJECT_STATUS_DOWN</c>).</param>
    /// <param name="value">What the check returned (an agent key's value, an SNMP OID's); <see langword="null"/> when nothing.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="networkDiscoveryCheckId"/> is 0.</exception>
    public ZabbixProxyDiscoveredService(ZabbixNetworkDiscoveryCheckId networkDiscoveryCheckId, int port, bool isUp, string? value)
    {
        NetworkDiscoveryCheckId = networkDiscoveryCheckId != 0 ? networkDiscoveryCheckId : throw new ArgumentOutOfRangeException(nameof(networkDiscoveryCheckId), networkDiscoveryCheckId, "A check id is not 0: dcheck 0 is the row that closes a host.");
        Port = port;
        IsUp = isUp;
        Value = value;
    }

    /// <summary>Gets the check within the rule; positive.</summary>
    public ZabbixNetworkDiscoveryCheckId NetworkDiscoveryCheckId { get; init; }

    /// <summary>Gets the port checked.</summary>
    public int Port { get; init; }

    /// <summary>Gets whether the service answered.</summary>
    public bool IsUp { get; init; }

    /// <summary>Gets what the check returned; <see langword="null"/> when nothing.</summary>
    public string? Value { get; init; }
}
