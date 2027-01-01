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
public class ZabbixItemNode : ZabbixItemResource
{
    // Null only in a node built for mocking, whose members are overridden.
    private readonly ZabbixHostNode? _host;

    /// <summary>Initializes an item node for mocking; every member of a node built this way is to be overridden.</summary>
    protected ZabbixItemNode()
    {
    }

    internal ZabbixItemNode(ZabbixClient client, ZabbixSelection selection, ZabbixHostNode host) : base(client, selection)
    {
        Key = selection.Key ?? throw new ArgumentException("An item node is selected by its key.", nameof(selection));
        _host = host;
    }

    /// <summary>The item's host: the node it was reached from.</summary>
    /// <exception cref="InvalidOperationException">The node was built for mocking, and this member isn't overridden.</exception>
    public virtual ZabbixHostNode Host => _host ?? throw new InvalidOperationException("The node was built for mocking, and this member is not overridden.");

    /// <summary>The item's key.</summary>
    public virtual ZabbixItemKey Key { get; }
}
