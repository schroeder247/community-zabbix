// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;

namespace Community.Zabbix;

/// <summary>
/// Represents the settings of one instrument an agent sends or answers: the order of its tags in a key's parameters, a
/// histogram's buckets and keys, and how many series it may make. <see cref="ZabbixMeterOptions.Instruments"/> holds them by the
/// instrument's name.
/// </summary>
/// <example>
/// <code language="csharp">
/// builder.ConfigureMeters(meters =&gt; meters.Instruments["orders.placed"] = new()
/// {
///     Tags = { "region", "status" }
/// });
/// </code>
/// </example>
public sealed class ZabbixInstrumentOptions
{
    /// <summary>
    /// Gets the instrument's tags, in the order of a key's parameters. A tag a measurement doesn't carry is an empty parameter,
    /// so it never shifts the others, and tags the list doesn't name follow it, sorted by name. Empty: the order the SDK
    /// carries for Microsoft's instruments, or else the names of the tags a measurement carries, sorted.
    /// </summary>
    public IList<string> Tags { get; } = [];

    /// <summary>
    /// Gets a histogram's bucket boundaries, in increasing order, in place of those its instrument advises. Empty: the
    /// boundaries the instrument advises, or else OpenTelemetry's default boundaries.
    /// </summary>
    public IList<double> BucketBoundaries { get; } = [];

    /// <summary>Gets or sets the keys this histogram gives, in place of the agent's <see cref="ZabbixMeterOptions.HistogramStatistics"/>.</summary>
    public ZabbixHistogramStatistics? HistogramStatistics { get; set; }

    /// <summary>Gets or sets how many series this instrument may make, in place of the agent's <see cref="ZabbixMeterOptions.MaxSeriesPerInstrument"/>.</summary>
    [Range(1, int.MaxValue)]
    public int? MaxSeries { get; set; }
}
