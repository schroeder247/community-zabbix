// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix;

/// <summary>
/// Which items a resource is about, in the API's own words: a group by its name or id, a host by its technical name or id, a key —
/// each narrowing what the level above selected. This <i>is</i> the <c>item.get</c> query; there is nothing to resolve first.
/// </summary>
/// <param name="Group">Only hosts in the group of this name.</param>
/// <param name="Host">Only the host of this technical name.</param>
/// <param name="Key">Only this item.</param>
/// <param name="GroupId">Only hosts in the group of this id.</param>
/// <param name="HostId">Only the host of this id.</param>
/// <param name="ItemId">Only the item with this id.</param>
internal sealed record ZabbixSelection(string? Group = null, string? Host = null, ZabbixItemKey? Key = null, ZabbixHostGroupId? GroupId = null, ZabbixHostId? HostId = null, ZabbixItemId? ItemId = null)
{
    private static readonly ZabbixOutput<ZabbixItem> s_itemFields =
    [
        ZabbixItemFields.ItemId, ZabbixItemFields.HostId, ZabbixItemFields.Key, ZabbixItemFields.Name, ZabbixItemFields.Delay, ZabbixItemFields.ValueType,
        ZabbixItemFields.LastValue, ZabbixItemFields.LastClock, ZabbixItemFields.LastClockNanoseconds,
    ];

    private static readonly ZabbixOutput<ZabbixHost> s_hostFields = [ZabbixHostFields.HostId, ZabbixHostFields.HostName];

    /// <summary>Whether this selection is about one host.</summary>
    public bool HasHost => Host is not null || HostId is not null;

    /// <summary>Whether this selection is about one group's hosts.</summary>
    public bool HasGroup => Group is not null || GroupId is not null;

    /// <summary>The host as a message names it: <c>'web-01'</c>, or <c>with the id 10084</c>.</summary>
    public string HostText => Host is { } name ? $"'{name}'" : string.Create(CultureInfo.InvariantCulture, $"with the id {HostId}");

    /// <summary>The group as a message names it: <c>'Linux servers'</c>, or <c>with the id 5</c>.</summary>
    public string GroupText => Group is { } name ? $"'{name}'" : string.Create(CultureInfo.InvariantCulture, $"with the id {GroupId}");

    /// <summary>The selection's host is absent: by its technical name, or by its id.</summary>
    /// <returns>The exception that says so.</returns>
    public ZabbixNotFoundException AbsentHost() => Host is { } name ? ZabbixNotFoundException.ForName("host", name) : ZabbixNotFoundException.ForId("host", HostId.GetValueOrDefault().Value);

    /// <summary>The selection's group is absent: by its name, or by its id.</summary>
    /// <returns>The exception that says so.</returns>
    public ZabbixNotFoundException AbsentGroup() => Group is { } name ? ZabbixNotFoundException.ForName("hostgroup", name) : ZabbixNotFoundException.ForId("hostgroup", GroupId.GetValueOrDefault().Value);

    /// <summary>The selection's host is not in its group, which exists: the host is in other groups, or absent.</summary>
    /// <returns>The exception that says so, naming the host and the group.</returns>
    public ZabbixNotFoundException HostNotInGroup() => ZabbixNotFoundException.NotInGroup(HostText, GroupText, Host, HostId?.Value);

    /// <summary>Asks for what a value is read from: an item's fields with its latest value, and its host by id and name.</summary>
    /// <param name="parameters">The query's parameters.</param>
    public static void ItemFields(ZabbixItemGetParameters parameters) => (parameters.Output, parameters.SelectHosts) = (s_itemFields, s_hostFields);

    /// <summary>The items this selection's key might be, however the server's item writes its parameters: every key of that name on the host.</summary>
    /// <param name="client">The client to read through.</param>
    public ZabbixQuery<ZabbixItem, ZabbixItemWhere, ZabbixItemSort, ZabbixItemGetParameters> SameNamedItems(ZabbixClient client)
        => Key is { } key ? (this with { Key = null }).Items(client).Where(i => i.Key.StartsWith(key.Name + "[")) : Items(client);

    /// <summary>
    /// The items this selection is about: hosts' items only (<c>templated: false</c>), since <c>item.get</c> answers
    /// templates' items too unless told not to, and a scope is a set of hosts.
    /// </summary>
    /// <param name="client">The client to read through.</param>
    public ZabbixQuery<ZabbixItem, ZabbixItemWhere, ZabbixItemSort, ZabbixItemGetParameters> Items(ZabbixClient client)
    {
        ZabbixQuery<ZabbixItem, ZabbixItemWhere, ZabbixItemSort, ZabbixItemGetParameters> items = client.Items.Where(i => !i.Templated).OrderBy(i => i.ItemId);
        if (ItemId is { } itemId) items = items.Where(i => i.ItemId == itemId);
        if (Host is { } host) items = items.Where(i => i.HostName == host);
        if (HostId is { } hostId) items = items.Where(i => i.HostId == hostId);
        if (Group is { } group) items = items.Where(i => i.Group == group);
        if (GroupId is { } groupId) items = items.Where(i => i.GroupId == groupId);
        if (Key is { } key) items = items.Where(i => i.Key == key);
        return items;
    }

    /// <summary>
    /// This selection's host, by its technical name or its id, and only in its group when it has one: the ids a group
    /// reached by name was read for (<c>host.get</c> takes a group's ids, never its name), or the id a group was reached by.
    /// At most two are read, so that a second one shows.
    /// </summary>
    /// <param name="client">The client to read through.</param>
    /// <param name="groupIds">The ids of the selection's group, read for its name; <see langword="null"/> when there is no group to read.</param>
    public ZabbixQuery<ZabbixHost, ZabbixHostWhere, ZabbixHostSort, ZabbixHostGetParameters> Hosts(ZabbixClient client, IReadOnlyList<ZabbixHostGroupId>? groupIds)
    {
        ZabbixQuery<ZabbixHost, ZabbixHostWhere, ZabbixHostSort, ZabbixHostGetParameters> hosts = client.Hosts.Take(2);
        if (HostId is { } hostId) hosts = hosts.Where(h => h.HostId == hostId);
        if (Host is { } host) hosts = hosts.Where(h => h.HostName == host);
        if (groupIds is not null) hosts = hosts.Where(h => h.GroupId.In(groupIds));
        else if (GroupId is { } groupId) hosts = hosts.Where(h => h.GroupId == groupId);
        return hosts;
    }

    /// <summary>This selection's group, by its name or its id. At most two are read, so that a second one shows.</summary>
    /// <param name="client">The client to read through.</param>
    public ZabbixQuery<ZabbixHostGroup, ZabbixHostGroupWhere, ZabbixHostGroupSort, ZabbixHostGroupGetParameters> Groups(ZabbixClient client)
    {
        ZabbixQuery<ZabbixHostGroup, ZabbixHostGroupWhere, ZabbixHostGroupSort, ZabbixHostGroupGetParameters> groups = client.HostGroups.Take(2);
        if (GroupId is { } groupId) groups = groups.Where(g => g.GroupId == groupId);
        if (Group is { } group) groups = groups.Where(g => g.Name == group);
        return groups;
    }

    /// <summary>The depth this selection is, for telemetry: <c>server</c>, <c>group</c>, <c>host</c> or <c>item</c>.</summary>
    public string Scope => Key is not null || ItemId is not null ? "item" : HasHost ? "host" : HasGroup ? "group" : "server";
}
