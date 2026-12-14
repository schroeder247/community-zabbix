// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;

namespace Community.Zabbix.DotNet;

/// <summary>
/// What every key answers from, for one application: its instruments, each with its series in key order, as of
/// <see cref="Collected"/>. Immutable: a read builds one at most once per change, from an attached application's measures or
/// from the agent's own listener, and answers from it.
/// </summary>
internal sealed class ZabbixDotNetSnapshot
{
    private readonly Dictionary<string, ZabbixDotNetInstrumentSnapshot> _byName;

    /// <summary>A snapshot of <paramref name="instruments"/>.</summary>
    /// <param name="collected">When the values were collected; <see langword="null"/> before the first values.</param>
    /// <param name="instruments">The instruments.</param>
    public ZabbixDotNetSnapshot(DateTimeOffset? collected, IEnumerable<ZabbixDotNetInstrumentSnapshot> instruments)
    {
        Collected = collected;
        Instruments = [.. instruments.OrderBy(instrument => instrument.Name, StringComparer.Ordinal)];
        _byName = Instruments.ToDictionary(instrument => instrument.Name, StringComparer.Ordinal);
    }

    /// <summary>A snapshot before the first values.</summary>
    public static ZabbixDotNetSnapshot Empty { get; } = new(null, []);

    /// <summary>When the values were collected, on the agent's clock; <see langword="null"/> before the first values.</summary>
    public DateTimeOffset? Collected { get; }

    /// <summary>The instruments, by name, ordinally.</summary>
    public IReadOnlyList<ZabbixDotNetInstrumentSnapshot> Instruments { get; }

    /// <summary>The instrument of that exact name.</summary>
    /// <param name="name">The instrument's name.</param>
    /// <returns>The instrument, or <see langword="null"/>.</returns>
    public ZabbixDotNetInstrumentSnapshot? Find(string name) => _byName.GetValueOrDefault(name);
}

/// <summary>One instrument of a snapshot.</summary>
/// <param name="Meter">Its meter's name.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">What it measures.</param>
/// <param name="Unit">Its unit, empty when it declares none.</param>
/// <param name="Order">The tags of its key parameters in order, when it has an order (declared, or documented); <see langword="null"/> for its tags sorted.</param>
/// <param name="Series">Its series, in key order.</param>
/// <param name="Possible">The statistics a histogram's source can give: an attached runtime's quantiles, and its count and sum from .NET 8; every one in-process.</param>
/// <param name="Gives">The statistics the agent gives: those possible that the options ask for.</param>
/// <param name="Bounds">A histogram's bucket bounds in-process, the last +Inf left out; <see langword="null"/> without buckets.</param>
internal sealed record ZabbixDotNetInstrumentSnapshot(string Meter, string Name, ZabbixInstrumentKind Kind, string Unit, string[]? Order,
    IReadOnlyList<ZabbixDotNetSeriesSnapshot> Series, ZabbixHistogramStatistics Possible, ZabbixHistogramStatistics Gives, double[]? Bounds)
{
    /// <summary>The series of these key parameters, compared ordinally.</summary>
    /// <param name="parameters">The key's parameters after the instrument.</param>
    /// <returns>The series, or <see langword="null"/>.</returns>
    public ZabbixDotNetSeriesSnapshot? Find(IReadOnlyList<string> parameters)
    {
        foreach (ZabbixDotNetSeriesSnapshot series in Series)
        {
            if (series.Parameters.Length != parameters.Count) continue;
            bool same = true;
            for (int i = 0; i < parameters.Count && same; i++) same = string.Equals(series.Parameters[i], parameters[i], StringComparison.Ordinal);
            if (same) return series;
        }
        return null;
    }

    /// <summary>The tags its keys take, in order: its order, else the first series' tags.</summary>
    public IReadOnlyList<string> TagNames => Order ?? (Series.Count > 0 ? Series[0].Names : []);
}

/// <summary>One series of a snapshot's instrument.</summary>
/// <param name="Names">The tag each parameter is the value of.</param>
/// <param name="Parameters">The key's parameters: the tags' values in the instrument's order, empty for an absent tag.</param>
/// <param name="Value">A counter's, up-down counter's or gauge's value; <see langword="null"/> when it has none this interval.</param>
/// <param name="Statistics">A histogram's statistics; <see langword="null"/> for another kind.</param>
internal sealed record ZabbixDotNetSeriesSnapshot(string[] Names, string[] Parameters, double? Value, ZabbixDotNetStatistics? Statistics);

/// <summary>A histogram series' statistics, each <see langword="null"/> when the source gives none this interval.</summary>
/// <param name="Count">How many measurements: a running total.</param>
/// <param name="Sum">Their sum: a running total.</param>
/// <param name="Minimum">The interval's least measurement.</param>
/// <param name="Maximum">The interval's greatest measurement.</param>
/// <param name="P50">The interval's median.</param>
/// <param name="P95">The interval's 95th percentile.</param>
/// <param name="P99">The interval's 99th percentile.</param>
/// <param name="Buckets">The cumulative bucket counts, the last the +Inf bucket's; <see langword="null"/> without buckets.</param>
internal sealed record ZabbixDotNetStatistics(double? Count, double? Sum, double? Minimum, double? Maximum, double? P50, double? P95, double? P99, IReadOnlyList<long>? Buckets)
{
    /// <summary>The statistic of <paramref name="statistic"/>; buckets are read apart.</summary>
    /// <param name="statistic">One statistic.</param>
    /// <returns>Its value, or <see langword="null"/>.</returns>
    public double? Of(ZabbixHistogramStatistics statistic) => statistic switch
    {
        ZabbixHistogramStatistics.Count => Count,
        ZabbixHistogramStatistics.Sum => Sum,
        ZabbixHistogramStatistics.Minimum => Minimum,
        ZabbixHistogramStatistics.Maximum => Maximum,
        ZabbixHistogramStatistics.Percentile50 => P50,
        ZabbixHistogramStatistics.Percentile95 => P95,
        ZabbixHistogramStatistics.Percentile99 => P99,
        _ => null,
    };
}
