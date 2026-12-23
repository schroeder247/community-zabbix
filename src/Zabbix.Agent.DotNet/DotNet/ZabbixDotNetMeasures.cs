// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;

namespace Community.Zabbix.DotNet;

/// <summary>
/// What the agent keeps of one attached application's session: each instrument its metrics event source reports, with its
/// series by key parameters, the runtime's event counters, and the GC switches and processor count the runtime logs once. The
/// session's thread applies each event under this object's lock; a read builds an immutable snapshot at most once per change,
/// under the same lock, and every key answers from it.
/// </summary>
/// <remarks>
/// <para>Values over time (docs/adr/0016-dotnet-application-monitoring.md, "What an attached application gives"): a
/// counter's value is the runtime's from .NET 8, and before it the running total of the increases the runtime reports, from
/// the session's start; an up-down counter's and a gauge's value is the last reported, a gauge's none when an interval
/// reported nothing; a histogram's quantiles are the last interval's, and from .NET 8 its count and sum are running totals of
/// the intervals' counts and sums. An event counter's increments add up to a running total and its polled values replace
/// one another; the mapping to the .NET 9 instruments runs when a snapshot is built.</para>
/// <para>A series' key parameters follow the instrument's order (declared, documented, or its tags sorted), an absent tag an
/// empty parameter; a series beyond the instrument's limit, or whose parameters can't make a key, is left out, each with one
/// warning per instrument. Two meters with an instrument of one name make the same keys: the second is left out.</para>
/// <para>The application at the port's other end chooses every name and tag the session reports, and a genuine runtime reports
/// every instrument its meters publish whatever its own limits, so the session's state has limits of its own: at most
/// <c>MaxTimeSeries</c> series across its instruments, as the runtime counts them, and as many instruments, since one without a
/// series holds state too; at most <see cref="MaxCounters"/> event counters; and at most <see cref="MaxRefused"/> refused tags
/// remembered. Past a limit, what's new is dropped, with one warning per session.</para>
/// </remarks>
internal sealed class ZabbixDotNetMeasures
{
    /// <summary>
    /// The most event counters a session keeps: the runtime's event source publishes 27 (<c>RuntimeEventSource.cs</c>), and
    /// the rest of the limit is room for a later runtime's.
    /// </summary>
    internal const int MaxCounters = 64;

    /// <summary>The most refused tags a session remembers, across its instruments, so that a refused series costs one lookup.</summary>
    internal const int MaxRefused = 1000;

    private readonly Lock _gate = new();
    private readonly string _application;
    private readonly ZabbixDotNetSettings _settings;
    private readonly TimeProvider _time;
    private readonly int _runtimeMajor;
    private readonly bool _countersExpected;
    private readonly Dictionary<string, InstrumentState> _instruments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CounterState> _counters = new(StringComparer.Ordinal);
    private readonly double[] _collections = new double[3];
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private (double Gen0, double Gen1, double Gen2)? _collected;
    private int _generationsSeen;
    private bool _metricsExpected;
    private bool _intervalSeen;
    private bool _counterSeen;
    private int _series;
    private int _refused;
    private DateTimeOffset? _at;
    private long _version;
    private (long Version, ZabbixDotNetSnapshot Snapshot)? _snapshot;

    /// <summary>The measures of one session with an application.</summary>
    /// <param name="application">The application's name, which its keys carry.</param>
    /// <param name="settings">The options.</param>
    /// <param name="time">The agent's clock, which stamps the values.</param>
    /// <param name="plan">The session's plan: which sources report, and the runtime's version.</param>
    public ZabbixDotNetMeasures(string application, ZabbixDotNetSettings settings, TimeProvider time, ZabbixDotNetSessionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _application = application;
        _settings = settings;
        _time = time;
        _runtimeMajor = plan.RuntimeMajor;
        _countersExpected = plan.Counters;
        _metricsExpected = plan.Metrics;
    }

    /// <summary>The processor count the runtime logged; <see langword="null"/> before it did (or before .NET 7, which doesn't).</summary>
    public int? ProcessorCount { get; private set; }

    /// <summary>The configured server GC switch; <see langword="null"/> when the configuration doesn't set it.</summary>
    public bool? ServerGc { get; private set; }

    /// <summary>The configured concurrent GC switch; <see langword="null"/> when the configuration doesn't set it.</summary>
    public bool? ConcurrentGc { get; private set; }

    /// <summary>
    /// The metrics event source won't report to the agent: another tool holds it. The values are complete with the runtime's
    /// counters alone from then on.
    /// </summary>
    public void MetricsRefused()
    {
        lock (_gate)
        {
            _metricsExpected = false;
            _version++;
        }
    }

    /// <summary>Applies one event of the session.</summary>
    /// <param name="value">The event.</param>
    /// <returns>
    /// The warnings it raised, each an instrument's first of its kind or the session's first past one of its limits: logged by
    /// the caller, after the lock.
    /// </returns>
    public ZabbixDotNetWarning[] Apply(ZabbixDotNetEvent value)
    {
        List<ZabbixDotNetWarning>? warnings = null;
        lock (_gate)
        {
            switch (value)
            {
                case ZabbixDotNetCounterSample sample:
                    Count(sample, ref warnings);
                    break;
                case ZabbixDotNetIntervalClosed:
                    _intervalSeen = true;
                    break;
                case ZabbixDotNetProcessorCount count:
                    ProcessorCount = count.Count;
                    break;
                case ZabbixDotNetAppContextSwitch flag when flag.Name == ZabbixDotNetMeterEvents.ServerGcSwitch:
                    ServerGc = flag.Value;
                    break;
                case ZabbixDotNetAppContextSwitch flag when flag.Name == ZabbixDotNetMeterEvents.ConcurrentGcSwitch:
                    ConcurrentGc = flag.Value;
                    break;
                case ZabbixDotNetInstrumentBegun begun:
                    InstrumentOf(begun.Meter, begun.Instrument, KindOf(begun.Type), begun.Unit, ref warnings);
                    break;
                case ZabbixDotNetCounterValue counter:
                    if (SeriesOf(counter.Meter, counter.Instrument, ZabbixInstrumentKind.Counter, counter.Unit, counter.Tags, ref warnings) is { } total)
                    {
                        // From .NET 8 the runtime's value; before, the running total of the increases (none on an observable's first reading).
                        if (counter.Value is { } runtime) total.Value = runtime;
                        else if (counter.Increase is { } increase) total.Value = (total.Value ?? 0) + increase;
                    }
                    break;
                case ZabbixDotNetUpDownValue upDown:
                    if (SeriesOf(upDown.Meter, upDown.Instrument, ZabbixInstrumentKind.UpDownCounter, upDown.Unit, upDown.Tags, ref warnings) is { } level) level.Value = upDown.Value;
                    break;
                case ZabbixDotNetGaugeValue gauge:
                    if (SeriesOf(gauge.Meter, gauge.Instrument, ZabbixInstrumentKind.Gauge, gauge.Unit, gauge.Tags, ref warnings) is { } last) last.Value = gauge.Value;
                    break;
                case ZabbixDotNetHistogramValue histogram:
                    if (SeriesOf(histogram.Meter, histogram.Instrument, ZabbixInstrumentKind.Histogram, histogram.Unit, histogram.Tags, ref warnings) is { } spread)
                    {
                        (spread.P50, spread.P95, spread.P99) = (histogram.P50, histogram.P95, histogram.P99);
                        if (histogram.Count is { } count) spread.Count = (spread.Count ?? 0) + count;
                        if (histogram.Sum is { } sum) spread.Sum = (spread.Sum ?? 0) + sum;
                    }
                    break;
                default:
                    return [];
            }
            _at = _time.GetUtcNow();
            _version++;
        }
        return warnings is null ? [] : [.. warnings];
    }

    /// <summary>
    /// The application's measures now: nothing before the first values the plan expects (the first interval's close, and the
    /// first counters before .NET 9), then every instrument, the mapped event counters for each name the meters don't report.
    /// </summary>
    /// <returns>The snapshot.</returns>
    public ZabbixDotNetSnapshot Snapshot()
    {
        lock (_gate)
        {
            if (_snapshot is { } cached && cached.Version == _version) return cached.Snapshot;
            bool ready = (!_metricsExpected || _intervalSeen) && (!_countersExpected || _counterSeen) && (_metricsExpected || _countersExpected || _at is not null);
            ZabbixDotNetSnapshot built = ready ? Build() : ZabbixDotNetSnapshot.Empty;
            _snapshot = (_version, built);
            return built;
        }
    }

    /// <summary>Whether the warning <paramref name="kind"/> is due for <paramref name="instrument"/> for the first time.</summary>
    /// <param name="kind">The warning.</param>
    /// <param name="instrument">The instrument.</param>
    /// <returns>Whether to log it.</returns>
    public bool WarnOnce(ZabbixDotNetWarningKind kind, string instrument)
    {
        lock (_gate) return _warned.Add($"{kind}:{instrument}");
    }

    private ZabbixDotNetSnapshot Build()
    {
        var instruments = new List<ZabbixDotNetInstrumentSnapshot>();
        foreach (InstrumentState state in _instruments.Values)
            instruments.Add(state.Snapshot(Possible(state.Kind)));
        foreach (ZabbixDotNetInstrumentSnapshot mapped in Mapped())
            if (!_instruments.ContainsKey(mapped.Name)) instruments.Add(mapped);              // the meter's events win over its counters
        return new ZabbixDotNetSnapshot(_at, instruments);
    }

    // What an attached runtime's histograms give: its interval quantiles, and from .NET 8 the count and sum.
    private ZabbixHistogramStatistics Possible(ZabbixInstrumentKind kind)
        => kind != ZabbixInstrumentKind.Histogram ? 0 : ZabbixHistogramStatistics.Percentiles | (_runtimeMajor >= 8 ? ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Sum : 0);

    private void Count(ZabbixDotNetCounterSample sample, ref List<ZabbixDotNetWarning>? warnings)
    {
        _counterSeen = true;
        if (!_counters.TryGetValue(sample.Name, out CounterState? counter))
        {
            if (_counters.Count >= MaxCounters)
            {
                LimitReached(ZabbixDotNetWarningKind.CounterLimit, sample.Name, ZabbixDotNetSettings.RuntimeMeter, MaxCounters, ref warnings);
                return;
            }
            _counters[sample.Name] = counter = new CounterState(sample.IsIncrement, sample.Units);
        }
        if (sample.IsIncrement) counter.Value += sample.Value;
        else counter.Value = sample.Value;
        int generation = sample.Name switch { "gen-0-gc-count" => 0, "gen-1-gc-count" => 1, "gen-2-gc-count" => 2, _ => -1 };
        if (generation < 0 || !sample.IsIncrement) return;
        // The three counts of one poll arrive together: a snapshot uses the totals of the last poll that brought all three.
        _collections[generation] += sample.Value;
        _generationsSeen |= 1 << generation;
        if (_generationsSeen != 0b111) return;
        _collected = (_collections[0], _collections[1], _collections[2]);
        _generationsSeen = 0;
    }

    // The runtime's event counters as the .NET 9 instruments, and the ones with no instrument under their own names.
    private IEnumerable<ZabbixDotNetInstrumentSnapshot> Mapped()
    {
        if (_collected is { } gc)
        {
            yield return Instrument(ZabbixDotNetCounterMap.CollectionsInstrument, ZabbixInstrumentKind.Counter, "{collection}",
            [
                (Tagged(ZabbixDotNetCounterMap.GenerationTag, "gen0"), Math.Max(0, gc.Gen0 - gc.Gen1)),
                (Tagged(ZabbixDotNetCounterMap.GenerationTag, "gen1"), Math.Max(0, gc.Gen1 - gc.Gen2)),
                (Tagged(ZabbixDotNetCounterMap.GenerationTag, "gen2"), gc.Gen2),
            ]);
        }
        if (ProcessorCount is { } processors)
            yield return Instrument(ZabbixDotNetCounterMap.ProcessorCountInstrument, ZabbixInstrumentKind.UpDownCounter, "{cpu}", [([], processors)]);
        foreach (IGrouping<string, (ZabbixDotNetCounterRow Row, CounterState Counter)> rows in _counters
            .Where(counter => ZabbixDotNetCounterMap.Rows.ContainsKey(counter.Key))
            .Select(counter => (Row: ZabbixDotNetCounterMap.Rows[counter.Key], Counter: counter.Value))
            .GroupBy(entry => entry.Row.Instrument, StringComparer.Ordinal))
        {
            ZabbixDotNetCounterRow first = rows.First().Row;
            yield return Instrument(rows.Key, first.Kind, first.Unit,
                [.. rows.Select(entry => (entry.Row.TagName is { } tag ? Tagged(tag, entry.Row.Tag ?? string.Empty) : [], entry.Row.Convert(entry.Counter.Value)))]);
        }
        foreach ((string name, CounterState counter) in _counters)
        {
            if (ZabbixDotNetCounterMap.Rows.ContainsKey(name) || ZabbixDotNetCounterMap.CollectionCounters.Contains(name)) continue;
            yield return Instrument(name, counter.IsIncrement ? ZabbixInstrumentKind.Counter : ZabbixInstrumentKind.Gauge, counter.Units, [([], counter.Value)]);
        }
    }

    private static KeyValuePair<string, string>[] Tagged(string name, string value) => [new(name, value)];

    // A mapped instrument of the runtime's meter: a series per tag value, its parameters in the instrument's order.
    private ZabbixDotNetInstrumentSnapshot Instrument(string name, ZabbixInstrumentKind kind, string unit, (KeyValuePair<string, string>[] Tags, double Value)[] values)
    {
        string[]? order = _settings.OrderOf(name);
        var series = new List<ZabbixDotNetSeriesSnapshot>();
        foreach ((KeyValuePair<string, string>[] tags, double value) in values)
        {
            (string[] names, string[] parameters) = Parameters(order, tags);
            if (ZabbixDotNetKeys.Fits(_application, name, parameters)) series.Add(new ZabbixDotNetSeriesSnapshot(names, parameters, value, null));
        }
        series.Sort(static (x, y) => ZabbixMeterNaming.CompareParameters(x.Parameters, y.Parameters));
        return new ZabbixDotNetInstrumentSnapshot(ZabbixDotNetSettings.RuntimeMeter, name, kind, unit, order, series, 0, 0, null);
    }

    private static ZabbixInstrumentKind? KindOf(string type) => type switch
    {
        _ when type.StartsWith("Counter`", StringComparison.Ordinal) || type.StartsWith("ObservableCounter`", StringComparison.Ordinal) => ZabbixInstrumentKind.Counter,
        _ when type.StartsWith("UpDownCounter`", StringComparison.Ordinal) || type.StartsWith("ObservableUpDownCounter`", StringComparison.Ordinal) => ZabbixInstrumentKind.UpDownCounter,
        _ when type.StartsWith("Gauge`", StringComparison.Ordinal) || type.StartsWith("ObservableGauge`", StringComparison.Ordinal) => ZabbixInstrumentKind.Gauge,
        _ when type.StartsWith("Histogram`", StringComparison.Ordinal) => ZabbixInstrumentKind.Histogram,
        _ => null,
    };

    // The instrument of that name, made at its first event; null when another meter's instrument holds the name, or the
    // session holds as many instruments as series.
    private InstrumentState? InstrumentOf(string meter, string name, ZabbixInstrumentKind? kind, string unit, ref List<ZabbixDotNetWarning>? warnings)
    {
        if (_instruments.TryGetValue(name, out InstrumentState? state))
        {
            if (!string.Equals(state.Meter, meter, StringComparison.Ordinal))
            {
                // Once per instrument, whichever meter: the meters' names are the peer's, and each would be remembered.
                if (_warned.Add($"{ZabbixDotNetWarningKind.KeyTaken}:{name}"))
                    (warnings ??= []).Add(new ZabbixDotNetWarning(ZabbixDotNetWarningKind.KeyTaken, name, meter, state.Name, state.Meter, 0));
                return null;
            }
            if (kind is { } known && !state.KindKnown) (state.Kind, state.KindKnown) = (known, true);
            if (unit.Length > 0) state.Unit = unit;
            return state;
        }
        if (_instruments.Count >= _settings.MaxTimeSeries)
        {
            LimitReached(ZabbixDotNetWarningKind.InstrumentLimit, name, meter, _settings.MaxTimeSeries, ref warnings);
            return null;
        }
        state = new InstrumentState(meter, name, kind ?? ZabbixInstrumentKind.Gauge, kind is not null, unit, _settings.OrderOf(name), _settings.MaxSeriesOf(name), _settings.StatisticsOf(name));
        _instruments[name] = state;
        return state;
    }

    // A tag refused, remembered while the session remembers fewer than MaxRefused.
    private void Refuse(InstrumentState instrument, string tags)
    {
        if (_refused < MaxRefused && instrument.Refused.Add(tags)) _refused++;
    }

    // A limit of the session's, warned of once a session.
    private void LimitReached(ZabbixDotNetWarningKind kind, string instrument, string meter, int limit, ref List<ZabbixDotNetWarning>? warnings)
    {
        if (_warned.Add(kind.ToString())) (warnings ??= []).Add(new ZabbixDotNetWarning(kind, instrument, meter, null, null, limit));
    }

    // The series a value event's tags make, made at its first value unless the instrument's limit, the session's or the key's
    // rules refuse it.
    private SeriesState? SeriesOf(string meter, string name, ZabbixInstrumentKind kind, string unit, string tags, ref List<ZabbixDotNetWarning>? warnings)
    {
        if (InstrumentOf(meter, name, kind, unit, ref warnings) is not { } instrument) return null;
        if (instrument.Series.TryGetValue(tags, out SeriesState? series)) return series;
        if (instrument.Refused.Contains(tags)) return null;
        KeyValuePair<string, string>[]? parsed = ZabbixDotNetTagText.Parse(tags, instrument.Known);
        (string[] Names, string[] Parameters)? key = parsed is null ? null : Parameters(instrument.Order, parsed);
        if (key is null || !ZabbixDotNetKeys.Fits(_application, name, key.Value.Parameters))
        {
            Refuse(instrument, tags);
            if (_warned.Add($"{ZabbixDotNetWarningKind.KeyInvalid}:{name}")) (warnings ??= []).Add(new ZabbixDotNetWarning(ZabbixDotNetWarningKind.KeyInvalid, name, meter, null, null, 0));
            return null;
        }
        if (instrument.Series.Count >= instrument.MaxSeries)
        {
            Refuse(instrument, tags);
            if (_warned.Add($"{ZabbixDotNetWarningKind.SeriesLimit}:{name}")) (warnings ??= []).Add(new ZabbixDotNetWarning(ZabbixDotNetWarningKind.SeriesLimit, name, meter, null, null, instrument.MaxSeries));
            return null;
        }
        if (_series >= _settings.MaxTimeSeries)
        {
            Refuse(instrument, tags);
            LimitReached(ZabbixDotNetWarningKind.SessionSeriesLimit, name, meter, _settings.MaxTimeSeries, ref warnings);
            return null;
        }
        series = new SeriesState(key.Value.Names, key.Value.Parameters);
        instrument.Series[tags] = series;
        _series++;
        return series;
    }

    // The key parameters of a series' tags: each tag of the order (empty when absent), then the others by name; every tag by
    // name without an order. The runtime sorts the tags it writes, so the others are in order already.
    private static (string[] Names, string[] Parameters) Parameters(string[]? order, KeyValuePair<string, string>[] tags)
    {
        if (order is null) return ([.. tags.Select(tag => tag.Key)], [.. tags.Select(tag => tag.Value)]);
        var names = new List<string>(order);
        var parameters = new List<string>(order.Select(name => ValueOf(tags, name)));
        foreach (KeyValuePair<string, string> tag in tags)
        {
            if (Array.IndexOf(order, tag.Key) >= 0) continue;
            names.Add(tag.Key);
            parameters.Add(tag.Value);
        }
        return ([.. names], [.. parameters]);
    }

    private static string ValueOf(KeyValuePair<string, string>[] tags, string name)
    {
        foreach (KeyValuePair<string, string> tag in tags)
            if (string.Equals(tag.Key, name, StringComparison.Ordinal)) return tag.Value;
        return string.Empty;
    }

    /// <summary>An instrument's state: what it measures, its order, limit and statistics, and its series by their tags' text.</summary>
    private sealed class InstrumentState(string meter, string name, ZabbixInstrumentKind kind, bool kindKnown, string unit, string[]? order, int maxSeries, ZabbixHistogramStatistics statistics)
    {
        public string Meter { get; } = meter;

        public string Name { get; } = name;

        public ZabbixInstrumentKind Kind { get; set; } = kind;

        public bool KindKnown { get; set; } = kindKnown;

        public string Unit { get; set; } = unit;

        public string[]? Order { get; } = order;

        public IReadOnlySet<string>? Known { get; } = order is null ? null : new HashSet<string>(order, StringComparer.Ordinal);

        public int MaxSeries { get; } = maxSeries;

        public ZabbixHistogramStatistics Statistics { get; } = statistics;

        public Dictionary<string, SeriesState> Series { get; } = new(StringComparer.Ordinal);

        // Tags already refused, so a refused series costs one lookup; bounded across the session (MaxRefused), as tags without
        // bound would grow it.
        public HashSet<string> Refused { get; } = new(StringComparer.Ordinal);

        public ZabbixDotNetInstrumentSnapshot Snapshot(ZabbixHistogramStatistics possible)
        {
            bool histogram = Kind == ZabbixInstrumentKind.Histogram;
            List<ZabbixDotNetSeriesSnapshot> series = [.. Series.Values.Select(one => histogram
                ? new ZabbixDotNetSeriesSnapshot(one.Names, one.Parameters, null, new ZabbixDotNetStatistics(one.Count, one.Sum, null, null, one.P50, one.P95, one.P99, null))
                : new ZabbixDotNetSeriesSnapshot(one.Names, one.Parameters, one.Value, null))];
            series.Sort(static (x, y) => ZabbixMeterNaming.CompareParameters(x.Parameters, y.Parameters));
            return new ZabbixDotNetInstrumentSnapshot(Meter, Name, Kind, Unit, Order, series, possible, Statistics & possible, null);
        }
    }

    /// <summary>A series' state: its key, and its value or a histogram's statistics.</summary>
    private sealed class SeriesState(string[] names, string[] parameters)
    {
        public string[] Names { get; } = names;

        public string[] Parameters { get; } = parameters;

        public double? Value { get; set; }

        public double? Count { get; set; }

        public double? Sum { get; set; }

        public double? P50 { get; set; }

        public double? P95 { get; set; }

        public double? P99 { get; set; }
    }

    /// <summary>An event counter's state: an incrementing counter's running total, or a polling counter's last value.</summary>
    private sealed class CounterState(bool isIncrement, string units)
    {
        public bool IsIncrement { get; } = isIncrement;

        public string Units { get; } = units;

        public double Value { get; set; }
    }
}

/// <summary>The warnings an application's measures give once per instrument, or for a limit of the session's, once per session.</summary>
internal enum ZabbixDotNetWarningKind
{
    /// <summary>A series' parameters can't make a key (event 8200).</summary>
    KeyInvalid,

    /// <summary>An instrument reached its series limit (event 8201).</summary>
    SeriesLimit,

    /// <summary>Another meter's instrument makes the same keys (event 8202).</summary>
    KeyTaken,

    /// <summary>An instrument's tags don't make distinct discovery macros (event 8203).</summary>
    MacrosClash,

    /// <summary>The session made <c>MaxTimeSeries</c> series, across its instruments (event 8205).</summary>
    SessionSeriesLimit,

    /// <summary>The session holds <c>MaxTimeSeries</c> instruments (event 8205).</summary>
    InstrumentLimit,

    /// <summary>The session holds <see cref="ZabbixDotNetMeasures.MaxCounters"/> event counters (event 8205).</summary>
    CounterLimit,
}

/// <summary>A warning a measure raised, for its caller to log after the lock.</summary>
/// <param name="Kind">Which warning.</param>
/// <param name="Instrument">The instrument's name.</param>
/// <param name="Meter">Its meter's name.</param>
/// <param name="Other">The instrument that holds the keys, for <see cref="ZabbixDotNetWarningKind.KeyTaken"/>.</param>
/// <param name="OtherMeter">That instrument's meter.</param>
/// <param name="Limit">The limit, for <see cref="ZabbixDotNetWarningKind.SeriesLimit"/> and the session's limits.</param>
internal sealed record ZabbixDotNetWarning(ZabbixDotNetWarningKind Kind, string Instrument, string Meter, string? Other, string? OtherMeter, int Limit);
