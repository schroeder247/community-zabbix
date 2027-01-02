// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public partial class ZabbixHostGroupClient
{
    /// <summary>Sets the client the resources read through.</summary>
    internal ZabbixClient? Owner { get; set; }

    /// <summary>
    /// Gets one host group, by name: <c>zabbix.HostGroups.ByName("Linux")</c>, which reads, changes and deletes the group and reaches
    /// its hosts, <c>zabbix.HostGroups.ByName("Linux").Hosts.ByName("web-01")</c>. No call is made until it's asked.
    /// </summary>
    /// <param name="name">The group's name.</param>
    /// <returns>The group's resource, the one its id reaches too.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    public virtual ZabbixHostGroupResource ByName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new ZabbixHostGroupResource(Root, new ZabbixSelection(Group: name));
    }

    /// <summary>Gets one host group, by its id: <c>zabbix.HostGroups.ById(5)</c>. No call is made until it's asked.</summary>
    /// <param name="id">The group's id.</param>
    /// <returns>The group's resource, the one its name reaches too.</returns>
    public virtual ZabbixHostGroupResource ById(ZabbixHostGroupId id) => new(Root, new ZabbixSelection(GroupId: id));

    // The client the resources read through, which a client built for mocking hasn't got.
    private ZabbixClient Root
    {
        get
        {
            ZabbixClient owner = Owner ?? throw new InvalidOperationException("The client was built for mocking, and this member is not overridden.");
            owner.ThrowIfDisposed();
            return owner;
        }
    }
}
