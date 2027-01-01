// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Numerics;

namespace Community.Zabbix.Hosting;

/// <summary>
/// What an agent keeps of one instrument, by its meter and name: what it measures, the order of its key parameters, its
/// buckets and statistics, its limit, and its series. Every <see cref="Instrument"/> of one meter and one name shares it, since
/// they make one set of keys.
/// </summary>
internal sealed class ZabbixMeterInstrument
{
    private int _warnings;

    /// <summary>An instrument the agent listens to.</summary>
    /// <param name="meter">Its meter's name.</param>
    /// <param name="name">Its name, the base of its keys.</param>
    /// <param name="unit">Its unit, as .NET declares it.</param>
    /// <param name="kind">What it measures.</param>
    /// <param name="observable">Whether a callback reports it.</param>
    /// <param name="order">The order of its key parameters; <see langword="null"/> to sort a measurement's tags by name.</param>
    /// <param name="bounds">A histogram's bucket boundaries; <see langword="null"/> for none.</param>
    /// <param name="statistics">The keys a histogram gives.</param>
    /// <param name="maxSeries">How many series it may make.</param>
    public ZabbixMeterInstrument(string meter, string name, string? unit, ZabbixInstrumentKind kind, bool observable, string[]? order, double[]? bounds,
        ZabbixHistogramStatistics statistics, int maxSeries)
    {
        Meter = meter;
        Name = name;
        Unit = unit ?? string.Empty;
        Kind = kind;
        Observable = observable;
        Order = order;
        Bounds = bounds;
        Statistics = bounds is null ? statistics & ~(ZabbixHistogramStatistics.Percentiles | ZabbixHistogramStatistics.Buckets) : statistics;
        MaxSeries = maxSeries;
        Series = new ConcurrentDictionary<ZabbixSeriesKey, ZabbixMeterSeries>(ZabbixSeriesKeyComparer.Instance);
        Lookup = Series.GetAlternateLookup<ZabbixTagParameters>();
    }

    /// <summary>The meter's name.</summary>
    public string Meter { get; }

    /// <summary>The instrument's name, the base of its keys.</summary>
    public string Name { get; }

    /// <summary>The instrument's unit; empty when it declares none.</summary>
    public string Unit { get; }

    /// <summary>What it measures.</summary>
    public ZabbixInstrumentKind Kind { get; }

    /// <summary>Whether a callback reports it, so its value is what the callback said at the last close.</summary>
    public bool Observable { get; }

    /// <summary>Whether a measurement adds to the series' total: a counter or an up-down counter that isn't observable.</summary>
    public bool Accumulates => !Observable && Kind is ZabbixInstrumentKind.Counter or ZabbixInstrumentKind.UpDownCounter;

    /// <summary>The order of its key parameters; <see langword="null"/> for a measurement's tags sorted by name.</summary>
    public string[]? Order { get; }

    /// <summary>A histogram's bucket boundaries, increasing; <see langword="null"/> when it has no buckets.</summary>
    public double[]? Bounds { get; }

    /// <summary>The keys a histogram gives: without buckets, no percentiles and no bucket keys.</summary>
    public ZabbixHistogramStatistics Statistics { get; }

    /// <summary>How many series it may make.</summary>
    public int MaxSeries { get; }

    /// <summary>Its series, by their parameters, valid or not.</summary>
    public ConcurrentDictionary<ZabbixSeriesKey, ZabbixMeterSeries> Series { get; }

    /// <summary>The series by a measurement's tags, without making their parameters.</summary>
    public ConcurrentDictionary<ZabbixSeriesKey, ZabbixMeterSeries>.AlternateLookup<ZabbixTagParameters> Lookup { get; }

    /// <summary>What a new series is admitted under, so two measurements of one new series make one.</summary>
    public Lock Admitting { get; } = new();

    /// <summary>
    /// How many series it keeps, which the limit counts: valid ones, and ones whose keys can't be item keys, kept so their
    /// measurements are dropped without working out their keys again.
    /// </summary>
    public int SeriesCount { get; set; }

    /// <summary>The sorted names of the first series' tags, for an instrument without an order: another set is warned about.</summary>
    public string? FirstTagSet { get; set; }

    /// <summary>How many <see cref="Instrument"/> objects share it.</summary>
    public int Attached { get; set; }

    /// <summary>The key names it makes: its name, or a histogram's name with each statistic's suffix.</summary>
    public IEnumerable<(string KeyName, int Statistic)> KeyNames => Kind == ZabbixInstrumentKind.Histogram
        ? ZabbixMeterNaming.Statistics.Select((statistic, index) => (Name + statistic.Suffix, index))
        : [(Name, -1)];

    /// <summary>Whether a histogram gives the statistic at <paramref name="index"/> of <see cref="ZabbixMeterNaming.Statistics"/>.</summary>
    /// <param name="index">The statistic's position.</param>
    /// <returns>Whether its key is answered and sent.</returns>
    public bool Gives(int index) => index < 0 || (Statistics & ZabbixMeterNaming.Statistics[index].Statistic) != 0;

    /// <summary>The series a measurement's tags make, when it's known.</summary>
    /// <param name="tags">The measurement's tags.</param>
    /// <returns>The series, or <see langword="null"/> for a new one.</returns>
    public ZabbixMeterSeries? Find(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        => Lookup.TryGetValue(new ZabbixTagParameters(tags, Order), out ZabbixMeterSeries? series) ? series : null;

    /// <summary>Records a measurement into its series, as the instrument's kind says.</summary>
    /// <typeparam name="T">The measurement's type.</typeparam>
    /// <param name="series">The series.</param>
    /// <param name="measurement">The measurement, finite.</param>
    public void Record<T>(ZabbixMeterSeries series, T measurement)
        where T : struct, INumber<T>
    {
        if (Kind == ZabbixInstrumentKind.Histogram) series.Record(double.CreateSaturating(measurement));
        else if (Accumulates) series.Add(decimal.CreateSaturating(measurement));
        else series.Set(decimal.CreateSaturating(measurement));
    }

    /// <summary>
    /// The item keys of a series of these parameters, or <see langword="null"/> when one can't be an item key: a parameter that
    /// needs quotes and ends with a backslash, or a key longer than Zabbix stores.
    /// </summary>
    /// <param name="parameters">The series' parameters.</param>
    /// <returns>The keys.</returns>
    public ZabbixMeterKeys? KeysFor(string[] parameters)
    {
        if (Kind != ZabbixInstrumentKind.Histogram)
            return TryKey(Name, parameters, out ZabbixItemKey key) ? new ZabbixMeterKeys(key, [], []) : null;
        var statistics = new ZabbixItemKey?[ZabbixMeterNaming.Statistics.Length - 1];
        for (int i = 0; i < statistics.Length; i++)
        {
            if (!Gives(i)) continue;
            if (!TryKey(Name + ZabbixMeterNaming.Statistics[i].Suffix, parameters, out ZabbixItemKey key)) return null;
            statistics[i] = key;
        }
        var buckets = new List<ZabbixItemKey>();
        if ((Statistics & ZabbixHistogramStatistics.Buckets) != 0 && Bounds is { } bounds)
        {
            string name = Name + ZabbixMeterNaming.Statistics[^1].Suffix;
            foreach (double bound in bounds.Append(double.PositiveInfinity))
            {
                if (!TryKey(name, [ZabbixMeterNaming.Bound(bound), .. parameters], out ZabbixItemKey key)) return null;
                buckets.Add(key);
            }
        }
        return new ZabbixMeterKeys(default, statistics, [.. buckets]);
    }

    /// <summary>Whether this is the first time the warning <paramref name="warning"/> is due for this instrument.</summary>
    /// <param name="warning">The warning.</param>
    /// <returns>Whether to log it now.</returns>
    public bool WarnOnce(ZabbixMeterWarning warning)
    {
        int bit = 1 << (int)warning;
        int seen = Interlocked.Or(ref _warnings, bit);
        return (seen & bit) == 0;
    }

    private static bool TryKey(string name, ReadOnlySpan<string> parameters, out ZabbixItemKey key)
        => ZabbixItemKey.TryCreate(name, parameters, out key) && key.ToString().Length <= ZabbixMeterNaming.MaxKeyLength;
}

/// <summary>A series' item keys: a counter's or gauge's one key, or a histogram's key per statistic and per bucket.</summary>
/// <param name="Value">A counter's or gauge's key.</param>
/// <param name="Statistics">A histogram's keys, in <see cref="ZabbixMeterNaming.Statistics"/> order, buckets left out; <see langword="null"/> for one it doesn't give.</param>
/// <param name="Buckets">A histogram's bucket keys, in bound order, the last the +Inf bucket's.</param>
internal sealed record ZabbixMeterKeys(ZabbixItemKey Value, ZabbixItemKey?[] Statistics, ZabbixItemKey[] Buckets);

/// <summary>The warnings an agent gives once for each instrument.</summary>
internal enum ZabbixMeterWarning
{
    /// <summary>A key it makes can't be an item key (event 3011).</summary>
    KeyInvalid,

    /// <summary>It reached its series limit (event 3012).</summary>
    SeriesLimit,

    /// <summary>Its measurements carry tags its order doesn't name, or differing sets of tags (event 3013).</summary>
    TagsUnordered,

    /// <summary>Its tags don't make distinct discovery macros (event 3015).</summary>
    MacrosClash,
}
