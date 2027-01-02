// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Represents the leaf of the tree: one item on one host, <c>host.Items.ByKey("system.uptime")</c>. Its definition is the schema;
/// its latest value and history are the function's slice at this host and key.
/// </summary>
public class ZabbixHostItemResource : ZabbixItemResource
{
    // Null only in a resource built for mocking, whose members are overridden.
    private readonly ZabbixHostResource? _host;

    /// <summary>Initializes an item resource for mocking; every member of a resource built this way is to be overridden.</summary>
    protected ZabbixHostItemResource()
    {
    }

    internal ZabbixHostItemResource(ZabbixClient client, ZabbixSelection selection, ZabbixHostResource host) : base(client, selection)
    {
        Key = selection.Key ?? throw new ArgumentException("An item resource is selected by its key.", nameof(selection));
        _host = host;
    }

    /// <summary>The item's host: the resource it was reached from.</summary>
    /// <exception cref="InvalidOperationException">The resource was built for mocking, and this member isn't overridden.</exception>
    public virtual ZabbixHostResource Host => _host ?? throw new InvalidOperationException("The resource was built for mocking, and this member is not overridden.");

    /// <summary>The item's key.</summary>
    public virtual ZabbixItemKey Key { get; }
}
