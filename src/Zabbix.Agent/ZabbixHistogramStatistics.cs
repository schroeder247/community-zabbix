// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>
/// Specifies the keys a histogram gives an agent's server, each its instrument's name with a suffix: <c>.count</c>, <c>.sum</c>,
/// <c>.min</c>, <c>.max</c>, <c>.p50</c>, <c>.p95</c>, <c>.p99</c> and <c>.bucket</c>.
/// </summary>
/// <remarks>
/// A count, a sum and the buckets are running totals, as a counter's value is; the least, the greatest and the percentiles
/// are the last interval's (<see cref="ZabbixMeterOptions.Interval"/>). A histogram whose instrument advises no buckets gives
/// no percentiles and no bucket keys.
/// </remarks>
[Flags]
public enum ZabbixHistogramStatistics
{
    /// <summary>No key.</summary>
    None = 0,

    /// <summary><c>{name}.count</c>: how many measurements the instrument has recorded, a running total.</summary>
    Count = 1,

    /// <summary><c>{name}.sum</c>: the sum of those measurements, a running total.</summary>
    Sum = 2,

    /// <summary><c>{name}.min</c>: the least measurement of the last interval.</summary>
    Minimum = 4,

    /// <summary><c>{name}.max</c>: the greatest measurement of the last interval.</summary>
    Maximum = 8,

    /// <summary><c>{name}.p50</c>: the last interval's median, interpolated from its buckets.</summary>
    Percentile50 = 16,

    /// <summary><c>{name}.p95</c>: the last interval's 95th percentile, interpolated from its buckets.</summary>
    Percentile95 = 32,

    /// <summary><c>{name}.p99</c>: the last interval's 99th percentile, interpolated from its buckets.</summary>
    Percentile99 = 64,

    /// <summary>
    /// <c>{name}.bucket[le,…]</c>: how many measurements were at most each bucket's upper bound, running totals, for a template
    /// that computes its own percentiles with <c>bucket_percentile</c>. The bound is the key's first parameter.
    /// </summary>
    Buckets = 128,

    /// <summary><see cref="Count"/>, <see cref="Sum"/>, <see cref="Minimum"/> and <see cref="Maximum"/>.</summary>
    Summary = Count | Sum | Minimum | Maximum,

    /// <summary><see cref="Percentile50"/>, <see cref="Percentile95"/> and <see cref="Percentile99"/>.</summary>
    Percentiles = Percentile50 | Percentile95 | Percentile99,
}
