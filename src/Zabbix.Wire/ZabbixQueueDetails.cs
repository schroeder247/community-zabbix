// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>The queue in detail: the most overdue items first, and how many are overdue in all.</summary>
public sealed record ZabbixQueueDetails
{
    /// <summary>Initializes the queue's details.</summary>
    /// <param name="items">Up to the limit asked for, most overdue first.</param>
    /// <param name="total">How many items are overdue.</param>
    public ZabbixQueueDetails(IReadOnlyList<ZabbixQueuedItem> items, long total)
    {
        Items = items;
        Total = total;
    }

    /// <summary>Gets the overdue items, up to the limit asked for, most overdue first.</summary>
    public IReadOnlyList<ZabbixQueuedItem> Items { get; init; }

    /// <summary>Gets how many items are overdue.</summary>
    public long Total { get; init; }

    /// <summary>Whether <paramref name="other"/> lists the same items in the same order, and the same total.</summary>
    /// <param name="other">The other queue.</param>
    /// <returns><see langword="true"/> when the totals and every item are equal; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixQueueDetails? other) => other is not null && Total == other.Total && ZabbixValueEquality.ListEqual(Items, other.Items);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Total);
        ZabbixValueEquality.AddList(ref hash, Items);
        return hash.ToHashCode();
    }
}
