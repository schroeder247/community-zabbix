// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.Hosting;

/// <summary>
/// One series of an instrument, the measurements of one parameter list: a running total or a last value, or a histogram's
/// running count, sum and buckets beside the open interval's buckets, least and greatest. Measurements arrive on any thread,
/// and an interval's close reads and resets the interval's part under the series' own lock.
/// </summary>
internal sealed class ZabbixMeterSeries
{
    private readonly Lock _gate = new();
    private readonly ZabbixMeterInstrument _instrument;
    private readonly long[]? _totals;
    private readonly long[]? _interval;
    private decimal _value;
    private bool _fresh;
    private long _count;
    private double _sum;
    private long _intervalCount;
    private double _least;
    private double _greatest;

    /// <summary>A series of <paramref name="instrument"/>.</summary>
    /// <param name="instrument">Its instrument.</param>
    /// <param name="key">Its parameters.</param>
    /// <param name="names">The tag each parameter is the value of.</param>
    /// <param name="keys">Its item keys, or <see langword="null"/> when one can't be an item key: the series is then left out.</param>
    public ZabbixMeterSeries(ZabbixMeterInstrument instrument, ZabbixSeriesKey key, string[] names, ZabbixMeterKeys? keys)
    {
        _instrument = instrument;
        Key = key;
        Names = names;
        Keys = keys;
        if (instrument.Bounds is { } bounds)
        {
            _totals = new long[bounds.Length + 1];
            _interval = new long[bounds.Length + 1];
        }
    }

    /// <summary>The series' parameters.</summary>
    public ZabbixSeriesKey Key { get; }

    /// <summary>The tag each parameter is the value of.</summary>
    public string[] Names { get; }

    /// <summary>The series' item keys; <see langword="null"/> when one can't be an item key.</summary>
    public ZabbixMeterKeys? Keys { get; }

    /// <summary>Whether every key of the series is an item key, so the series is sent and answered.</summary>
    public bool IsValid => Keys is not null;

    /// <summary>Adds a counter's increase to its running total; a total past what a decimal holds stays at its greatest or least.</summary>
    /// <param name="delta">The increase, or a decrease for an up-down counter.</param>
    public void Add(decimal delta)
    {
        lock (_gate)
        {
            // The handler runs inside the application's Add: an overflow must never be thrown there.
            try { _value += delta; }
            catch (OverflowException) { _value = delta > 0 ? decimal.MaxValue : decimal.MinValue; }
            _fresh = true;
        }
    }

    /// <summary>Keeps a gauge's or an observable instrument's value.</summary>
    /// <param name="value">The value.</param>
    public void Set(decimal value)
    {
        lock (_gate)
        {
            _value = value;
            _fresh = true;
        }
    }

    /// <summary>Records a histogram's measurement into its running totals and the open interval.</summary>
    /// <param name="value">The measurement.</param>
    public void Record(double value)
    {
        int bucket = _instrument.Bounds is { } bounds ? BucketOf(bounds, value) : -1;
        lock (_gate)
        {
            _count++;
            _sum += value;
            if (bucket >= 0 && _totals is not null && _interval is not null)
            {
                _totals[bucket]++;
                _interval[bucket]++;
            }
            if (_intervalCount == 0 || value < _least) _least = value;
            if (_intervalCount == 0 || value > _greatest) _greatest = value;
            _intervalCount++;
        }
    }

    /// <summary>Closes the interval: what the series is worth now, and the interval's part reset.</summary>
    /// <returns>The series' values at the close.</returns>
    public ZabbixSeriesValues Close()
    {
        lock (_gate)
        {
            if (_instrument.Kind != ZabbixInstrumentKind.Histogram)
            {
                bool fresh = _fresh;
                _fresh = false;
                string text = _value.ToString(CultureInfo.InvariantCulture);
                // A counter's total stands; a gauge keeps its last value; an observable instrument is what its callback said
                // this time, and nothing when it didn't report the series.
                return _instrument.Observable
                    ? new ZabbixSeriesValues(fresh ? text : null, Send: fresh)
                    : new ZabbixSeriesValues(text, Send: _instrument.Accumulates || fresh);
            }

            var statistics = new string?[ZabbixMeterNaming.Statistics.Length - 1];
            statistics[0] = _count.ToString(CultureInfo.InvariantCulture);
            statistics[1] = Number(_sum);
            long[]? cumulative = null;
            if (_totals is not null && _instrument.Bounds is { } bounds)
            {
                cumulative = Cumulate(_totals);
                if (_intervalCount > 0 && _interval is not null)
                {
                    long[] interval = Cumulate(_interval);
                    statistics[4] = Percentile(bounds, interval, 0.50);
                    statistics[5] = Percentile(bounds, interval, 0.95);
                    statistics[6] = Percentile(bounds, interval, 0.99);
                }
                if (_interval is not null) Array.Clear(_interval);
            }
            if (_intervalCount > 0)
            {
                statistics[2] = Number(_least);
                statistics[3] = Number(_greatest);
            }
            _intervalCount = 0;
            return new ZabbixSeriesValues(null, Send: true) { Statistics = statistics, Buckets = cumulative };
        }
    }

    // The percentile, clamped to the interval's least and greatest measurement: the interpolation can land beyond what was
    // measured, in a sparse top bucket or at the highest bound when the rank is in the last bucket.
    private string? Percentile(double[] bounds, long[] cumulative, double quantile)
    {
        IEnumerable<(double Upper, double Count)> buckets = Enumerable.Range(0, cumulative.Length)
            .Select(i => (i < bounds.Length ? bounds[i] : double.PositiveInfinity, (double)cumulative[i]));
        double? percentile = ZabbixHistogramPercentiles.Interpolate(buckets, quantile);
        return percentile is { } value ? Number(Math.Clamp(value, _least, _greatest)) : null;
    }

    private static long[] Cumulate(long[] counts)
    {
        var cumulative = new long[counts.Length];
        long running = 0;
        for (int i = 0; i < counts.Length; i++) cumulative[i] = running += counts[i];
        return cumulative;
    }

    // The bucket a measurement falls in: the first whose upper bound it doesn't exceed, else the last, unbounded one.
    private static int BucketOf(double[] bounds, double value)
    {
        int index = Array.BinarySearch(bounds, value);
        return index >= 0 ? index : ~index;
    }

    private static string? Number(double value) => double.IsFinite(value) ? value.ToString("R", CultureInfo.InvariantCulture) : null;
}

/// <summary>
/// A series' values at an interval's close: a counter's or gauge's <see cref="Value"/>, or a histogram's
/// <see cref="Statistics"/> (in <see cref="ZabbixMeterNaming.Statistics"/> order, buckets left out) and cumulative
/// <see cref="Buckets"/>; <see langword="null"/> for one that has no value this time.
/// </summary>
/// <param name="Value">A counter's or gauge's value.</param>
/// <param name="Send">Whether a push agent sends the values this interval.</param>
internal sealed record ZabbixSeriesValues(string? Value, bool Send)
{
    /// <summary>A histogram's count, sum, least, greatest, p50, p95 and p99.</summary>
    public IReadOnlyList<string?> Statistics { get; init; } = [];

    /// <summary>A histogram's cumulative bucket counts, the last the +Inf bucket's.</summary>
    public IReadOnlyList<long>? Buckets { get; init; }
}
