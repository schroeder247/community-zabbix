// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Globalization;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.DotNet;

/// <summary>
/// The agent's own process as an application, read in-process: a plain <see cref="MeterListener"/> takes each instrument whose
/// meter is in the meter list an attached application gets (its name ignoring case, a trailing <c>*</c> a prefix, as the
/// runtime's metrics event source matches), and hands it to a <see cref="ZabbixMeterListener"/> that closes an interval every
/// <c>Meters.Interval</c>, so the process gives 0015's statistics, the least, the greatest and the buckets included (Learn,
/// "Collect metrics": a custom collection tool with <c>MeterListener</c>).
/// </summary>
/// <remarks>
/// Microsoft's metrics rules aren't used: a rule matches a global meter or one of the container's own <c>IMeterFactory</c>
/// only (<c>ListenerSubscription.RuleMatches</c>), while an attached application's event source sees every meter of the
/// process, and the plain listener sees what it would, in any agent. The agent's own <c>AddMeter</c> listener is separate.
/// </remarks>
internal sealed class ZabbixDotNetInProcessSource : IDisposable
{
    private readonly ZabbixMeterListener _listener;
    private readonly MeterListener _meters;
    private readonly IReadOnlyList<string> _meterSpecs;
    private readonly Lock _gate = new();
    private (ZabbixMeterInterval? Interval, string Name, ZabbixDotNetSnapshot Snapshot)? _cached;
    private bool _disposed;

    /// <summary>Starts listening to the process's meters.</summary>
    /// <param name="agent">The agent's name, for its listener's events.</param>
    /// <param name="settings">The options.</param>
    /// <param name="time">The clock the listener closes intervals on.</param>
    /// <param name="logger">Where the listener logs.</param>
    public ZabbixDotNetInProcessSource(string agent, ZabbixDotNetSettings settings, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _meterSpecs = settings.Meters;
        _listener = new ZabbixMeterListener(agent, ZabbixMeterRole.Answer, settings.ListenerOptions(), time, logger, telemetry: null);
        _meters = new MeterListener
        {
            InstrumentPublished = Published,
            MeasurementsCompleted = (instrument, state) => _listener.MeasurementsCompleted(instrument, state),
        };
        MeasurementHandlers handlers = _listener.GetMeasurementHandlers();
        if (handlers.ByteHandler is { } bytes) _meters.SetMeasurementEventCallback(bytes);
        if (handlers.ShortHandler is { } shorts) _meters.SetMeasurementEventCallback(shorts);
        if (handlers.IntHandler is { } ints) _meters.SetMeasurementEventCallback(ints);
        if (handlers.LongHandler is { } longs) _meters.SetMeasurementEventCallback(longs);
        if (handlers.FloatHandler is { } floats) _meters.SetMeasurementEventCallback(floats);
        if (handlers.DoubleHandler is { } doubles) _meters.SetMeasurementEventCallback(doubles);
        if (handlers.DecimalHandler is { } decimals) _meters.SetMeasurementEventCallback(decimals);
        _listener.Initialize(new Observer(_meters));
        _meters.Start();
    }

    /// <summary>
    /// The process's instruments and their series as of the last closed interval: values once an interval has closed, none
    /// before. Built once per interval.
    /// </summary>
    /// <param name="application">The process's application name, which its keys carry.</param>
    /// <returns>The snapshot.</returns>
    public ZabbixDotNetSnapshot Snapshot(string application)
    {
        ZabbixMeterInterval? latest = _listener.Latest;
        lock (_gate)
        {
            if (_cached is { } cached && ReferenceEquals(cached.Interval, latest) && cached.Name == application) return cached.Snapshot;
            ZabbixDotNetSnapshot built = Build(application, latest);
            _cached = (latest, application, built);
            return built;
        }
    }

    /// <summary>Stops listening: the interval timer and the meter listener.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true)) return;
        _meters.Dispose();
        _listener.Dispose();
    }

    private void Published(Instrument instrument, MeterListener listener)
    {
        if (!_meterSpecs.Any(spec => ZabbixDotNetNaming.MeterMatches(spec, instrument.Meter.Name))) return;
        if (_listener.InstrumentPublished(instrument, out object? state)) listener.EnableMeasurementEvents(instrument, state);
    }

    private ZabbixDotNetSnapshot Build(string application, ZabbixMeterInterval? latest)
    {
        var instruments = new List<ZabbixDotNetInstrumentSnapshot>();
        foreach (ZabbixMeterInstrument instrument in _listener.Instruments)
        {
            Dictionary<ZabbixSeriesKey, ZabbixSeriesValues>? values = latest?.Series.GetValueOrDefault(instrument);
            bool histogram = instrument.Kind == ZabbixInstrumentKind.Histogram;
            var series = new List<ZabbixDotNetSeriesSnapshot>();
            foreach (ZabbixMeterSeries one in instrument.Series.Values)
            {
                if (!one.IsValid || !ZabbixDotNetKeys.Fits(application, instrument.Name, one.Key.Parameters)) continue;
                ZabbixSeriesValues? closed = values?.GetValueOrDefault(one.Key);
                series.Add(histogram
                    ? new ZabbixDotNetSeriesSnapshot(one.Names, one.Key.Parameters, null, StatisticsOf(closed))
                    : new ZabbixDotNetSeriesSnapshot(one.Names, one.Key.Parameters, Number(closed?.Value), null));
            }
            series.Sort(static (x, y) => ZabbixMeterNaming.CompareParameters(x.Parameters, y.Parameters));
            // The listener's percentiles are interpolated within the buckets: a histogram without buckets gives neither.
            ZabbixHistogramStatistics possible = histogram ? ZabbixHistogramStatistics.Summary | (instrument.Bounds is null ? 0 : ZabbixHistogramStatistics.Percentiles | ZabbixHistogramStatistics.Buckets) : 0;
            instruments.Add(new ZabbixDotNetInstrumentSnapshot(instrument.Meter, instrument.Name, instrument.Kind, instrument.Unit, instrument.Order, series,
                possible, histogram ? instrument.Statistics & possible : 0, instrument.Bounds));
        }
        return new ZabbixDotNetSnapshot(latest?.At, instruments);
    }

    // The interval's statistics as the listener closed them, each read at its place in ZabbixMeterNaming.Statistics, then the buckets.
    private static ZabbixDotNetStatistics? StatisticsOf(ZabbixSeriesValues? closed)
    {
        if (closed is null) return null;
        IReadOnlyList<string?> s = closed.Statistics;
        return new ZabbixDotNetStatistics(At(s, ZabbixHistogramStatistics.Count), At(s, ZabbixHistogramStatistics.Sum), At(s, ZabbixHistogramStatistics.Minimum),
            At(s, ZabbixHistogramStatistics.Maximum), At(s, ZabbixHistogramStatistics.Percentile50), At(s, ZabbixHistogramStatistics.Percentile95),
            At(s, ZabbixHistogramStatistics.Percentile99), closed.Buckets);
    }

    private static double? At(IReadOnlyList<string?> statistics, ZabbixHistogramStatistics statistic)
        => ZabbixMeterNaming.IndexOf(statistic) is var index and >= 0 && index < statistics.Count ? Number(statistics[index]) : null;

    private static double? Number(string? text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    /// <summary>What observes the listener's observable instruments when it closes an interval: the meter listener.</summary>
    private sealed class Observer(MeterListener meters) : IObservableInstrumentsSource
    {
        public void RecordObservableInstruments() => meters.RecordObservableInstruments();
    }
}
