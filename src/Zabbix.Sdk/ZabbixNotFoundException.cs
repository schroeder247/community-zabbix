// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Community.Zabbix.Diagnostics;

namespace Community.Zabbix;

/// <summary>
/// The exception that is thrown when a host, a group or another object, by its name or id, or an item key, does not exist on
/// the server, when a host is not in the host group a resource reached it through, or when an item has no value in its history.
/// Absence is answered one way across the tree: the first read of a resource whose host, group or item does not exist throws
/// this (a <see cref="KeyNotFoundException"/>, so a <c>catch</c> on the BCL type still sees it), and every <c>Get…Async</c>
/// that finds nothing throws it where its <c>Find…Async</c> returns <see langword="null"/>. A caller that would rather test
/// first calls <see cref="ZabbixResource.ExistsAsync"/> (Tester-Doer). A host that exists and has no items is not absent: it
/// answers with nothing.
/// </summary>
public sealed class ZabbixNotFoundException : KeyNotFoundException, IZabbixErrorTyped
{
    /// <summary>An absence with no detail.</summary>
    public ZabbixNotFoundException()
    {
    }

    /// <summary>An absence with a message.</summary>
    /// <param name="message">The message.</param>
    public ZabbixNotFoundException(string? message) : base(message)
    {
    }

    /// <summary>An absence caused by another failure.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public ZabbixNotFoundException(string? message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>
    /// The server has no <paramref name="objectType"/> named <paramref name="name"/>. A factory, not a constructor: an
    /// exception's constructors take its message first, and here the first text is the object's type.
    /// </summary>
    /// <param name="objectType">The API object, in the API's word (<c>host</c>, <c>hostgroup</c>).</param>
    /// <param name="name">The name that was asked for.</param>
    /// <returns>The exception, with <see cref="ObjectType"/> and <see cref="Name"/> set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="objectType"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    public static ZabbixNotFoundException ForName(string objectType, string name)
    {
        ArgumentNullException.ThrowIfNull(objectType);
        ArgumentNullException.ThrowIfNull(name);
        return new($"The Zabbix server has no {objectType} named '{name}'.", objectType, name, null);
    }

    /// <summary>The server has no <paramref name="objectType"/> with the id <paramref name="id"/>.</summary>
    /// <param name="objectType">The API object, in the API's word (<c>host</c>, <c>hostgroup</c>).</param>
    /// <param name="id">The id that was asked for.</param>
    /// <returns>The exception, with <see cref="ObjectType"/> and <see cref="Id"/> set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="objectType"/> is <see langword="null"/>.</exception>
    public static ZabbixNotFoundException ForId(string objectType, ulong id)
    {
        ArgumentNullException.ThrowIfNull(objectType);
        return new(string.Create(CultureInfo.InvariantCulture, $"The Zabbix server has no {objectType} with the id {id}."), objectType, null, id);
    }

    private ZabbixNotFoundException(string message, string objectType, string? name, ulong? id)
        : base(message)
    {
        ObjectType = objectType;
        Name = name;
        Id = id;
    }

    /// <summary>An item key the host does not have.</summary>
    /// <param name="host">The host, as it was asked for: its technical name, or its id.</param>
    /// <param name="key">The key that was asked for.</param>
    internal static ZabbixNotFoundException NoItem(string host, ZabbixItemKey key)
        => new($"The Zabbix host {host} has no item with a key named '{key.Name}'.", "item", key.ToString(), null);

    /// <summary>An item whose history holds no value: it has never collected, or the housekeeper removed what it did.</summary>
    /// <param name="host">The host, as it was asked for: its technical name, or its id.</param>
    /// <param name="key">The item's key.</param>
    internal static ZabbixNotFoundException NoValue(string host, ZabbixItemKey key)
        => new($"The item with a key named '{key.Name}' on the Zabbix host {host} has no value in its history.", "item", key.ToString(), null);   // the key's name: its parameters may hold a secret, as NoItem's

    internal static ZabbixNotFoundException NoValue(ZabbixItemId id)
        => new($"The Zabbix item with id {id} has no value in history.", "item", null, id.Value);

    /// <summary>A host that is not in the host group a resource reached it through: it is in other groups, or absent.</summary>
    /// <param name="host">The host, as it was asked for: its technical name, or its id.</param>
    /// <param name="group">The group, as it was asked for: its name, or its id.</param>
    /// <param name="hostName">The host's technical name, when it was asked for by it.</param>
    /// <param name="hostId">The host's id, kept when the host was asked for by its id alone.</param>
    internal static ZabbixNotFoundException NotInGroup(string host, string group, string? hostName, ulong? hostId)
        => new($"The Zabbix host {host} is not in the host group {group}.", "host", hostName, hostName is null ? hostId : null);

    /// <summary>
    /// The API object that is absent: <c>host</c>, <c>hostgroup</c>, the object of an API client's resource, or <c>item</c>
    /// (then <see cref="Name"/> is the key).
    /// </summary>
    public string? ObjectType { get; }

    /// <summary>The name that was asked for, when the object was asked for by its name.</summary>
    public string? Name { get; }

    /// <summary>The id that was asked for, when the object was asked for by its id.</summary>
    public ulong? Id { get; }

    string IZabbixErrorTyped.ErrorType => "not_found";
}
