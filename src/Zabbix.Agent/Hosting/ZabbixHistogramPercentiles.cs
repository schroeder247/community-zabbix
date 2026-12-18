// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.Hosting;

/// <summary>
/// A percentile interpolated from a histogram's buckets, the way Zabbix's <c>histogram_quantile</c> computes one for
/// <c>bucket_percentile</c>, so a template that computes its own percentile from <c>.bucket</c> keys and the agent's
/// <c>.p95</c> agree. Written here from the description of the method, not from Zabbix's code; Zabbix's own test cases for the
/// function hold it (<c>tests/libs/zbxeval/zbx_eval_execute.yaml</c>, ported as data in the tests).
/// </summary>
internal static class ZabbixHistogramPercentiles
{
    /// <summary>
    /// The quantile <paramref name="quantile"/> of a histogram given as buckets: each an upper bound and how many measurements
    /// were at most that bound, the last bound positive infinity. The buckets may come in any order, a bound may repeat (its
    /// counts add up), and a count below an earlier bound's is raised to it. Within the bucket the rank falls in, the answer
    /// is interpolated linearly from the bucket's lower bound (the previous bound, or 0 for the first) to its upper bound. A
    /// rank in the last bucket answers the highest finite bound, and a first bound at or below 0 answers itself.
    /// </summary>
    /// <param name="buckets">The upper bounds and cumulative counts.</param>
    /// <param name="quantile">The quantile, from 0 to 1: 0.95 for the 95th percentile.</param>
    /// <returns>
    /// The quantile, or <see langword="null"/> when there are no measurements, fewer than two distinct bounds, or no positive
    /// infinity among them (Zabbix answers −1 for no measurements, and refuses the others).
    /// </returns>
    public static double? Interpolate(IEnumerable<(double Upper, double Count)> buckets, double quantile)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        // Sorted by bound, a repeated bound's counts added together.
        List<(double Upper, double Count)> sorted = [.. buckets
            .GroupBy(bucket => bucket.Upper)
            .Select(group => (Upper: group.Key, Count: group.Sum(bucket => bucket.Count)))
            .OrderBy(bucket => bucket.Upper)];
        if (sorted.Count < 2 || !double.IsPositiveInfinity(sorted[^1].Upper)) return null;

        // Counts never fall as the bound rises: one below an earlier bucket's is raised to it.
        double highest = sorted[0].Count;
        for (int i = 1; i < sorted.Count; i++)
        {
            highest = Math.Max(highest, sorted[i].Count);
            sorted[i] = (sorted[i].Upper, highest);
        }

        double total = sorted[^1].Count;
        if (total <= 0) return null;
        double rank = quantile * total;

        int bucket = 0;
        while (bucket < sorted.Count - 1 && sorted[bucket].Count < rank) bucket++;
        if (bucket == sorted.Count - 1) return sorted[^2].Upper;                     // the rank is in the last bucket
        if (bucket == 0 && sorted[0].Upper <= 0) return sorted[0].Upper;

        double start = bucket == 0 ? 0 : sorted[bucket - 1].Upper;
        double below = bucket == 0 ? 0 : sorted[bucket - 1].Count;
        double end = sorted[bucket].Upper;
        double inBucket = sorted[bucket].Count - below;
        if (inBucket <= 0) return null;                                              // a quantile of 0 over an empty first bucket
        return start + ((end - start) * ((rank - below) / inBucket));
    }
}
