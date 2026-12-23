// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Represents how an agent turns instruments into item values: how often it reads them, how many series an instrument may
/// make, what a histogram gives, and the tags and buckets of named instruments. An agent's options hold one as <c>Meters</c>,
/// which <c>ConfigureMeters</c> sets and a file's <c>Meters</c> section binds; the options of the .NET applications on the
/// agent's host (<c>Community.Zabbix.Agent.DotNet</c>) hold another, which <c>ConfigureDotNetApplications</c> sets.
/// </summary>
/// <remarks>
/// Which meters and instruments reach the agent is not here. For the agent's own listener, Microsoft's metrics rules decide
/// it, through <c>AddMeter</c>, <c>EnableMetrics</c> and <c>DisableMetrics</c>, and a host's <c>Metrics</c> configuration
/// section, each naming the agent as its listener. For the .NET applications on the agent's host, the meters their options
/// name decide it: the default ones and <c>MeterNames</c>.
/// </remarks>
public sealed class ZabbixMeterOptions : IValidatableObject
{
    /// <summary>
    /// Gets or sets how often the agent reads its instruments and closes an interval: it observes the observable instruments,
    /// takes each histogram's interval statistics, and a push agent sends. 30 seconds by default; the .NET applications'
    /// options start at 10 seconds, the pace their runtimes report at.
    /// </summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets how many series, each a list of key parameters, one instrument may make: 100 by default. A measurement whose
    /// tags would make another is dropped, and the agent warns once for each instrument. A series whose parameters can't make
    /// an item key counts too, so tags that never make a key can't grow what the agent keeps.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int MaxSeriesPerInstrument { get; set; } = 100;

    /// <summary>
    /// Gets or sets the keys a histogram gives: <see cref="ZabbixHistogramStatistics.Summary"/> and
    /// <see cref="ZabbixHistogramStatistics.Percentiles"/> by default. Add <see cref="ZabbixHistogramStatistics.Buckets"/> for
    /// the cumulative bucket keys <c>bucket_percentile</c> reads.
    /// </summary>
    public ZabbixHistogramStatistics HistogramStatistics { get; set; } = ZabbixHistogramStatistics.Summary | ZabbixHistogramStatistics.Percentiles;

    /// <summary>Gets the settings of named instruments, by instrument name, ignoring case as Microsoft's rules do.</summary>
    public IDictionary<string, ZabbixInstrumentOptions> Instruments { get; } = new Dictionary<string, ZabbixInstrumentOptions>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether an <c>AddMeter</c> call named a meter, so a push agent needs a host to report for; code only.</summary>
    internal bool Added { get; set; }

    IEnumerable<ValidationResult> IValidatableObject.Validate(ValidationContext validationContext)
    {
        if (ZabbixOptionsRanges.Duration(Interval, nameof(Interval)) is { } interval) yield return interval;
        foreach ((string name, ZabbixInstrumentOptions instrument) in Instruments)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                yield return new ValidationResult("Instruments names an instrument with an empty name.", [nameof(Instruments)]);
                continue;
            }
            if (instrument is null)
            {
                yield return new ValidationResult($"Instruments[{name}] has no settings.", [nameof(Instruments)]);
                continue;
            }
            if (instrument.Tags.Any(string.IsNullOrEmpty))
                yield return new ValidationResult($"Instruments[{name}].Tags names an empty tag.", [nameof(Instruments)]);
            if (instrument.Tags.Distinct(StringComparer.Ordinal).Count() != instrument.Tags.Count)
                yield return new ValidationResult($"Instruments[{name}].Tags names a tag twice.", [nameof(Instruments)]);
            if (!Increasing(instrument.BucketBoundaries))
                yield return new ValidationResult($"Instruments[{name}].BucketBoundaries must be finite and strictly increasing.", [nameof(Instruments)]);
            if (instrument.MaxSeries is < 1)
                yield return new ValidationResult($"Instruments[{name}].MaxSeries must be at least 1; it is {instrument.MaxSeries}.", [nameof(Instruments)]);
        }
    }

    private static bool Increasing(IList<double> boundaries)
    {
        for (int i = 0; i < boundaries.Count; i++)
            if (!double.IsFinite(boundaries[i]) || (i > 0 && boundaries[i] <= boundaries[i - 1])) return false;
        return true;
    }
}

/// <summary>
/// The generated validator for <see cref="ZabbixMeterOptions"/>, named by the agents' <c>[ValidateObjectMembers]</c> so the
/// options generator does not synthesize a copy for each of them: the ranges, then the options' own rules.
/// </summary>
[OptionsValidator]
internal sealed partial class ZabbixMeterOptionsValidator : IValidateOptions<ZabbixMeterOptions>
{
}
