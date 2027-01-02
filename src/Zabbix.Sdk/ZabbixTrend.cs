// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>Represents an hour of a numeric item: how many values it collected, and their lowest, average and highest.</summary>
/// <remarks>
/// Zabbix writes one of these for each hour of an item whose type of information is numeric, and keeps them for longer
/// than the values themselves. <see cref="ZabbixResource.EnumerateTrendsAsync(TimeSpan, CancellationToken)"/> reads them.
/// </remarks>
public sealed record ZabbixTrend
{
    /// <summary>Gets the technical name of the item's host.</summary>
    public required string HostName { get; init; }

    /// <summary>Gets the item's key.</summary>
    public required ZabbixItemKey Key { get; init; }

    /// <summary>Gets when the hour starts.</summary>
    public required DateTimeOffset Hour { get; init; }

    /// <summary>Gets how many values the item collected in the hour.</summary>
    public required int Count { get; init; }

    /// <summary>Gets the lowest of the hour's values.</summary>
    public required double Minimum { get; init; }

    /// <summary>Gets the average of the hour's values.</summary>
    public required double Average { get; init; }

    /// <summary>Gets the highest of the hour's values.</summary>
    public required double Maximum { get; init; }
}
