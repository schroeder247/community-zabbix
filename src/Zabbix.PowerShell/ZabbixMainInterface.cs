// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The interface a generated <c>New-ZbxItem</c> (and a discovery rule, and a prototype of either) polls through when
/// <c>-Interface</c> is not given: the host's main interface of the type the item's type needs, as the frontend picks it
/// for a new item. So <c>Get-ZbxHost -Group x | New-ZbxItem -Type Zabbix …</c> creates the item on every host.
/// </summary>
internal static class ZabbixMainInterface
{
    /// <summary>The error id of a host that has no main interface of the type an item needs.</summary>
    internal const string NotFound = "ZabbixInterfaceNotFound";

    /// <summary>
    /// The interface type an item of <paramref name="type"/> needs, or <see langword="null"/> when it needs none, or may
    /// go without one (simple and external checks, SSH, Telnet and HTTP agent items): Zabbix's own table,
    /// <c>itemTypeInterface()</c> in <c>include/items.inc.php</c>, whose optional entries are not picked for the user.
    /// </summary>
    /// <param name="type">The item's type.</param>
    public static ZabbixInterfaceType? TypeFor(ZabbixItemType type) => type switch
    {
        ZabbixItemType.Zabbix => ZabbixInterfaceType.Agent,
        ZabbixItemType.Snmp or ZabbixItemType.SnmpTrap => ZabbixInterfaceType.Snmp,
        ZabbixItemType.Ipmi => ZabbixInterfaceType.Ipmi,
        ZabbixItemType.Jmx => ZabbixInterfaceType.Jmx,
        _ => null,
    };

    /// <summary>The id of the host's main interface of <paramref name="type"/>, read with one <c>hostinterface.get</c>.</summary>
    /// <param name="client">The connection's client.</param>
    /// <param name="hostId">The host the item is created on.</param>
    /// <param name="type">The interface type the item needs.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    /// <exception cref="ZabbixParameterException">The host has no main interface of that type (<see cref="NotFound"/>).</exception>
    public static async Task<ZabbixHostInterfaceId> FindAsync(ZabbixClient client, ZabbixHostId hostId, ZabbixInterfaceType type, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        IReadOnlyList<ZabbixHostInterface> found = await client.HostInterfaces.ListAsync(new ZabbixHostInterfaceGetParameters
        {
            HostIds = [hostId],
            Filter = new() { Main = [ZabbixInterfacePriority.Primary], Type = [type] },
        }, cancellationToken).ConfigureAwait(false);
        return found.Select(polled => polled.InterfaceId).FirstOrDefault(id => id is not null)
            ?? throw new ZabbixParameterException(NotFound, "Interface", string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"-Interface: host {hostId} has no main {type} interface, which an item of this type is polled through; give -Interface, or add one with New-ZbxHostInterface; nothing was created"));
    }
}
