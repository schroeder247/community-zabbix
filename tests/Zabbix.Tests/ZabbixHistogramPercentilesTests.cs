// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Community.Zabbix.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// The percentile a histogram's buckets give, interpolated as Zabbix's <c>histogram_quantile</c> interpolates for
/// <c>bucket_percentile</c>, so the agent's <c>.p95</c> and a template's calculated item agree. Zabbix's own cases are ported
/// here as data, their inputs and expected answers only: <c>tests/libs/zbxeval/zbx_eval_execute.yaml</c>, lines 2280 to 2351,
/// at tag 7.0.32 (Zabbix answers −1 where the agent answers no value).
/// </summary>
public sealed class ZabbixHistogramPercentilesTests
{
    private static (double Upper, double Count)[] Buckets(params (double Upper, double Count)[] buckets) => buckets;

    private const double Inf = double.PositiveInfinity;

    /// <summary>
    /// Zabbix's cases: the quantile, the buckets as <c>bound:count</c> pairs, the counts cumulative, in the order the case lists
    /// them, and its answer (empty for none).
    /// </summary>
    [Theory]
    [InlineData(0.8, "0.1:1 0.2:2 +Inf:3", "0.2")]                                        // the rank is in +Inf: the highest finite bound
    [InlineData(0.8, "0.2:10 0.4:20 1.0:60 1.2:70 +Inf:80", "1.08")]
    [InlineData(0.8, "+Inf:80 1.2:70 0.4:20 1.0:60 0.2:10", "1.08")]                     // in any order
    [InlineData(0.8, "0.2:10 0.4:20 1.0:25 1.0:35 1.2:70 +Inf:80", "1.08")]              // a repeated bound's counts add up
    [InlineData(0.8, "0.1:1 0.2:2 +Inf:0", "0.16000000000000003")]                       // a count below an earlier one is raised to it
    [InlineData(0.8, "0.1:0 0.2:0 +Inf:0", "")]                                          // no measurements: Zabbix's -1
    public void Zabbix_s_own_cases_give_zabbix_s_answers(double quantile, string buckets, string expected)
    {
        (double, double)[] read = [.. buckets.Split(' ').Select(pair => pair.Split(':')).Select(pair => (ZabbixMeterNaming.TryReadBound(pair[0], out double bound) ? bound : double.NaN, double.Parse(pair[1], CultureInfo.InvariantCulture)))];

        double? answer = ZabbixHistogramPercentiles.Interpolate(read, quantile);

        Assert.Equal(expected, answer?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty);
    }

    [Fact]
    public void The_worked_example_interpolates_within_the_bucket_the_rank_falls_in()
    {
        double[] bounds = [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10];
        long[] cumulative = [1, 2, 4, 5, 6, 7, 8, 9, 9, 9, 10, 10, 10, 10, 10];
        (double, double)[] buckets = [.. bounds.Append(Inf).Select((bound, i) => (bound, (double)cumulative[i]))];

        Assert.Equal(0.05, ZabbixHistogramPercentiles.Interpolate(buckets, 0.50));
        Assert.Equal(1.75, ZabbixHistogramPercentiles.Interpolate(buckets, 0.95));
        Assert.Equal(2.35, ZabbixHistogramPercentiles.Interpolate(buckets, 0.99)!.Value, 12);
    }

    [Fact]
    public void A_rank_in_the_first_bucket_starts_from_zero_unless_the_first_bound_is_at_or_below_it()
    {
        Assert.Equal(5, ZabbixHistogramPercentiles.Interpolate(Buckets((10, 4), (Inf, 4)), 0.5));
        Assert.Equal(-1, ZabbixHistogramPercentiles.Interpolate(Buckets((-1, 4), (10, 8), (Inf, 8)), 0.25));
        Assert.Equal(0, ZabbixHistogramPercentiles.Interpolate(Buckets((0, 4), (10, 8), (Inf, 8)), 0.25));
    }

    [Fact]
    public void Fewer_than_two_bounds_or_no_plus_inf_or_an_empty_first_bucket_at_zero_rank_give_no_value()
    {
        Assert.Null(ZabbixHistogramPercentiles.Interpolate(Buckets((Inf, 3)), 0.5));
        Assert.Null(ZabbixHistogramPercentiles.Interpolate(Buckets((1, 1), (2, 3)), 0.5));
        Assert.Null(ZabbixHistogramPercentiles.Interpolate(Buckets((1, 0), (Inf, 3)), 0));
        Assert.Throws<ArgumentNullException>(() => ZabbixHistogramPercentiles.Interpolate(null!, 0.5));
    }
}
