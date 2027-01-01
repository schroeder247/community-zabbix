// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Proxy;

namespace Community.Zabbix;

/// <summary>
/// One <c>proxy data</c> page to send: the four typed lists (history, discovery, auto-registration, interface
/// availability) plus task results, each <see langword="null"/> or empty when this page carries none of that kind.
/// </summary>
public sealed record ZabbixProxyDataPage
{
    /// <summary>Initializes an empty page, whose lists an initializer sets: <c>new ZabbixProxyDataPage { History = history }</c>.</summary>
    public ZabbixProxyDataPage()
        : this(history: null, discovery: null, autoregistration: null, availability: null, tasks: null)
    {
    }

    /// <summary>Initializes a page of values.</summary>
    /// <param name="history">Values, by item id, with the store's sequence as their id.</param>
    public ZabbixProxyDataPage(IReadOnlyList<ZabbixProxyHistoryItem>? history)
        : this(history, discovery: null, autoregistration: null, availability: null, tasks: null)
    {
    }

    /// <summary>Initializes a page of each kind.</summary>
    /// <param name="history">Values, by item id, with the store's sequence as their id.</param>
    /// <param name="discovery">Discovery check results.</param>
    /// <param name="autoregistration">Unknown active-agent hosts offered for registration.</param>
    /// <param name="availability">Interface availability changes.</param>
    /// <param name="tasks">Task results, for a task the server hands back on <see cref="ZabbixProxyResponse.Tasks"/>.</param>
    public ZabbixProxyDataPage(
        IReadOnlyList<ZabbixProxyHistoryItem>? history,
        IReadOnlyList<ZabbixProxyDiscoveryItem>? discovery,
        IReadOnlyList<ZabbixProxyAutoregistrationItem>? autoregistration,
        IReadOnlyList<ZabbixProxyAvailabilityItem>? availability,
        IReadOnlyList<ZabbixProxyTaskResult>? tasks)
    {
        History = history;
        Discovery = discovery;
        Autoregistration = autoregistration;
        Availability = availability;
        Tasks = tasks;
    }

    /// <summary>An empty page: the probe a held proxy sends.</summary>
    public static ZabbixProxyDataPage Empty { get; } = new();

    /// <summary>Gets the values, by item id, with the store's sequence as their id.</summary>
    public IReadOnlyList<ZabbixProxyHistoryItem>? History { get; init; }

    /// <summary>Gets the discovery check results.</summary>
    public IReadOnlyList<ZabbixProxyDiscoveryItem>? Discovery { get; init; }

    /// <summary>Gets the unknown active-agent hosts offered for registration.</summary>
    public IReadOnlyList<ZabbixProxyAutoregistrationItem>? Autoregistration { get; init; }

    /// <summary>Gets the interface availability changes.</summary>
    public IReadOnlyList<ZabbixProxyAvailabilityItem>? Availability { get; init; }

    /// <summary>Gets the task results, for a task the server hands back on <see cref="ZabbixProxyResponse.Tasks"/>.</summary>
    public IReadOnlyList<ZabbixProxyTaskResult>? Tasks { get; init; }

    /// <summary>Gets whether hosts' active agents are available: the <c>host data</c> rows.</summary>
    public IReadOnlyList<ZabbixProxyHostAvailabilityItem>? HostAvailability { get; init; }

    /// <summary>Whether every list is empty or absent.</summary>
    public bool IsEmpty => Count(History) == 0 && Count(Discovery) == 0 && Count(Autoregistration) == 0 && Count(Availability) == 0 && Count(Tasks) == 0
        && Count(HostAvailability) == 0;

    /// <summary>Whether <paramref name="other"/> carries the same lists, element by element in order.</summary>
    /// <param name="other">The other page.</param>
    /// <returns><see langword="true"/> when the two pages are equal.</returns>
    public bool Equals(ZabbixProxyDataPage? other)
        => other is not null && ZabbixValueEquality.ListEqual(History, other.History) && ZabbixValueEquality.ListEqual(Discovery, other.Discovery)
            && ZabbixValueEquality.ListEqual(Autoregistration, other.Autoregistration) && ZabbixValueEquality.ListEqual(Availability, other.Availability)
            && ZabbixValueEquality.ListEqual(Tasks, other.Tasks) && ZabbixValueEquality.ListEqual(HostAvailability, other.HostAvailability);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        ZabbixValueEquality.AddList(ref hash, History);
        ZabbixValueEquality.AddList(ref hash, Discovery);
        ZabbixValueEquality.AddList(ref hash, Autoregistration);
        ZabbixValueEquality.AddList(ref hash, Availability);
        ZabbixValueEquality.AddList(ref hash, Tasks);
        ZabbixValueEquality.AddList(ref hash, HostAvailability);
        return hash.ToHashCode();
    }

    private static int Count<T>(IReadOnlyList<T>? list) => list?.Count ?? 0;
}
