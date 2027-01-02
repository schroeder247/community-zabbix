// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Represents a set of hosts: the server's, <c>zabbix.AllHosts</c>, or a group's, <c>zabbix.HostGroups.ByName("Linux").Hosts</c>.
/// Enumerate it for the hosts (read one page at a time); reach one by its technical name,
/// <c>Hosts.ByName("web-01")</c>, at no cost; ask it and every item beneath answers.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "It is a collection, read from the server as it is enumerated: IAsyncEnumerable<T>, which the rule does not count as one. Azure.ResourceManager names its own this way.")]
public class ZabbixHostCollection : ZabbixResource, IAsyncEnumerable<ZabbixHostResource>
{
    private static readonly ZabbixOutput<ZabbixHost> s_hostFields = [ZabbixHostFields.HostId, ZabbixHostFields.HostName];

    /// <summary>Initializes a collection for mocking; every member of a collection built this way is to be overridden.</summary>
    protected ZabbixHostCollection()
    {
    }

    internal ZabbixHostCollection(ZabbixClient client, ZabbixSelection selection) : base(client, selection)
    {
    }

    /// <summary>
    /// Gets one host of this set, by technical name: <c>Hosts.ByName("web-01")</c>. A group's host is read, changed and deleted only
    /// while it's in the group. No call is made until it's asked.
    /// </summary>
    /// <param name="hostName">The host's technical name.</param>
    /// <returns>The host's resource.</returns>
    /// <exception cref="ArgumentException"><paramref name="hostName"/> is empty.</exception>
    public virtual ZabbixHostResource ByName(string hostName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostName);
        Client.ThrowIfDisposed();
        return new ZabbixHostResource(Client, Selection with { Host = hostName });
    }

    /// <summary>
    /// Gets one host of this set, by id: <c>HostGroups.ByName("Linux").Hosts.ById(10084)</c>, the same resource as by name. A group's host is
    /// read, changed and deleted only while it's in the group. No call is made until it's asked.
    /// </summary>
    /// <param name="hostId">The host's id.</param>
    /// <returns>The host's resource.</returns>
    public virtual ZabbixHostResource ById(ZabbixHostId hostId)
    {
        Client.ThrowIfDisposed();
        return new ZabbixHostResource(Client, Selection with { HostId = hostId });
    }

    /// <inheritdoc/>
    /// <exception cref="ZabbixNotFoundException">The group does not exist.</exception>
    public virtual async IAsyncEnumerator<ZabbixHostResource> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ZabbixHostGroupId>? groups = null;
        if (Selection.HasGroup)
        {
            groups = await GroupIdsAsync(cancellationToken).ConfigureAwait(false);
            if (groups.Count == 0) throw Selection.AbsentGroup();
        }
        ZabbixQuery<ZabbixHost, ZabbixHostWhere, ZabbixHostSort, ZabbixHostGetParameters> hosts = groups is null ? Client.Hosts.AsQuery() : Client.Hosts.Where(h => h.GroupId.In(groups));
        await foreach (ZabbixHost host in hosts.Configure(static q => q.Output = s_hostFields).AsAsyncEnumerable(cancellationToken).ConfigureAwait(false))
        {
            if (host.HostName is { } name) yield return new ZabbixHostResource(Client, Selection with { Host = name, HostId = host.HostId });
        }
    }
}
