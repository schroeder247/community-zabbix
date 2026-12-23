// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Community.Zabbix.Hosting;

namespace Community.Zabbix.DotNet;

/// <summary>
/// The options as the provider read them when it was created: a reload of the configuration doesn't reconfigure the
/// applications already read, as an agent's meter listener reads its options once.
/// </summary>
internal sealed class ZabbixDotNetSettings
{
    /// <summary>The meters every application gets by default, beside the runtime's: ASP.NET Core's hosting and Kestrel, and HttpClient's.</summary>
    public static readonly IReadOnlyList<string> DefaultMeters = ["Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel", "System.Net.Http"];

    /// <summary>The runtime's meter, from .NET 9, and the name of its event counters' source before.</summary>
    public const string RuntimeMeter = "System.Runtime";

    private readonly Dictionary<string, ZabbixInstrumentOptions> _instruments;

    /// <summary>The settings <paramref name="options"/> holds now.</summary>
    /// <param name="options">The validated options.</param>
    public ZabbixDotNetSettings(ZabbixDotNetApplicationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Applications = [.. options.Applications];
        MaxApplications = options.MaxApplications;
        MaxHistograms = options.MaxHistograms;
        MaxTimeSeries = options.MaxTimeSeries;
        IncludeDefaultMeters = options.IncludeDefaultMeters;
        MeterNames = [.. options.MeterNames];
        Interval = options.Meters.Interval;
        MaxSeriesPerInstrument = options.Meters.MaxSeriesPerInstrument;
        HistogramStatistics = options.Meters.HistogramStatistics;
        _instruments = new Dictionary<string, ZabbixInstrumentOptions>(options.Meters.Instruments, StringComparer.OrdinalIgnoreCase);
        IncludeCommandLine = options.IncludeCommandLine;
    }

    /// <summary>The applications the agent answers for: names or patterns; empty for every application.</summary>
    public IReadOnlyList<string> Applications { get; }

    /// <summary>How many applications the agent reads at once, its own process not counted.</summary>
    public int MaxApplications { get; }

    /// <summary>How many histogram series an attached application's runtime tracks for the agent's session.</summary>
    public int MaxHistograms { get; }

    /// <summary>How many series, histograms' included, an attached application's runtime tracks for the agent's session.</summary>
    public int MaxTimeSeries { get; }

    /// <summary>Whether the runtime's meter, ASP.NET Core's and HttpClient's are read.</summary>
    public bool IncludeDefaultMeters { get; }

    /// <summary>The other meters read, by name, ignoring case; a trailing <c>*</c> is a prefix.</summary>
    public IReadOnlyList<string> MeterNames { get; }

    /// <summary>How often a runtime reports, and the agent's own process closes an interval.</summary>
    public TimeSpan Interval { get; }

    /// <summary>The interval in whole seconds, as both of the runtime's interval arguments take it.</summary>
    public string IntervalSeconds => ((long)Interval.TotalSeconds).ToString(CultureInfo.InvariantCulture);

    /// <summary>How many series one instrument may make, unless the instrument says otherwise.</summary>
    public int MaxSeriesPerInstrument { get; }

    /// <summary>The keys a histogram gives, unless the instrument says otherwise.</summary>
    public ZabbixHistogramStatistics HistogramStatistics { get; }

    /// <summary>Whether <c>dotnet.app.info</c> reports a command line.</summary>
    public bool IncludeCommandLine { get; }

    /// <summary>Whether the runtime's own measures are read: by default, or because <see cref="MeterNames"/> names its meter.</summary>
    public bool ReadsRuntime => IncludeDefaultMeters || MeterNames.Any(name => string.Equals(name, RuntimeMeter, StringComparison.OrdinalIgnoreCase));

    /// <summary>The meters an application's own listener, or an attached runtime from .NET 9, reads: the runtime's, the defaults, the others.</summary>
    public IReadOnlyList<string> Meters
    {
        get
        {
            var meters = new List<string>();
            if (ReadsRuntime) meters.Add(RuntimeMeter);
            if (IncludeDefaultMeters) meters.AddRange(DefaultMeters);
            foreach (string name in MeterNames)
                if (!meters.Contains(name, StringComparer.OrdinalIgnoreCase)) meters.Add(name);
            return meters;
        }
    }

    /// <summary>What the options declare for an instrument; <see langword="null"/> when nothing.</summary>
    /// <param name="instrument">The instrument's name.</param>
    /// <returns>Its settings, or <see langword="null"/>.</returns>
    public ZabbixInstrumentOptions? Declared(string instrument) => _instruments.GetValueOrDefault(instrument);

    /// <summary>The order of an instrument's key parameters: declared, else documented, else <see langword="null"/> for its tags sorted.</summary>
    /// <param name="instrument">The instrument's name.</param>
    /// <returns>The order, or <see langword="null"/>.</returns>
    public string[]? OrderOf(string instrument) => ZabbixMeterNaming.OrderOf(instrument, Declared(instrument));

    /// <summary>How many series an instrument may make.</summary>
    /// <param name="instrument">The instrument's name.</param>
    /// <returns>Its limit.</returns>
    public int MaxSeriesOf(string instrument) => Declared(instrument)?.MaxSeries ?? MaxSeriesPerInstrument;

    /// <summary>The keys a histogram gives.</summary>
    /// <param name="instrument">The instrument's name.</param>
    /// <returns>Its statistics.</returns>
    public ZabbixHistogramStatistics StatisticsOf(string instrument) => Declared(instrument)?.HistogramStatistics ?? HistogramStatistics;

    /// <summary>
    /// Meter options for the agent's own listener, a copy of the options' own: its interval, limits, statistics and
    /// instruments, so the listener reads what every attached application is read with.
    /// </summary>
    /// <returns>The options.</returns>
    public ZabbixMeterOptions ListenerOptions()
    {
        var options = new ZabbixMeterOptions { Interval = Interval, MaxSeriesPerInstrument = MaxSeriesPerInstrument, HistogramStatistics = HistogramStatistics };
        foreach ((string name, ZabbixInstrumentOptions declared) in _instruments) options.Instruments[name] = declared;
        return options;
    }
}
