// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Numerics;
using Community.Zabbix.Diagnostics;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Hosting;

/// <summary>
/// An agent as a metrics listener: Microsoft's metrics rules (<c>AddMeter</c>, <c>EnableMetrics</c>, the <c>Metrics</c>
/// configuration section) decide which instruments reach it, under the agent's name, and it keeps each instrument's series
/// and closes their intervals. A push agent's source closes an interval each time it sends; an active agent's listener closes
/// one on its own timer and answers keys from the last.
/// </summary>
/// <remarks>
/// Microsoft's subscription offers instruments before it calls <see cref="Initialize"/> (its constructor applies the rules),
/// so the listener is ready from construction. An instrument's name is the item key and a measurement's tags are the key's
/// parameters (<see cref="ZabbixMeterNaming"/>); an instrument whose keys another instrument already makes is left out, since
/// a key doesn't carry its meter's name.
/// </remarks>
internal sealed class ZabbixMeterListener : IMetricsListener, IDisposable
{
    private readonly string _name;
    private readonly ZabbixMeterRole _role;
    private readonly ZabbixMeterOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ZabbixAgentTelemetry? _telemetry;
    private readonly Lock _publishing = new();
    private readonly ConcurrentDictionary<(string Meter, string Name), ZabbixMeterInstrument> _instruments = new();
    private readonly ConcurrentDictionary<string, (ZabbixMeterInstrument Instrument, int Statistic)> _claims = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _refused = new(StringComparer.Ordinal);
    private IObservableInstrumentsSource? _source;
    private ITimer? _timer;
    private ZabbixMeterInterval? _latest;
    private long _observeFailures;
    private int _collecting;
    private int _disposed;

    /// <summary>The listener of the agent named <paramref name="name"/>.</summary>
    /// <param name="name">The agent's name, which Microsoft's rules name as the listener.</param>
    /// <param name="role">Whether a push agent's source closes the intervals, or the listener answers keys on its own timer.</param>
    /// <param name="options">The agent's meter options, read now.</param>
    /// <param name="time">The clock intervals close on.</param>
    /// <param name="logger">Where it logs.</param>
    /// <param name="telemetry">Where it counts what it drops; nowhere when <see langword="null"/>.</param>
    public ZabbixMeterListener(string name, ZabbixMeterRole role, ZabbixMeterOptions options, TimeProvider time, ILogger logger, ZabbixAgentTelemetry? telemetry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _name = name;
        _role = role;
        _options = options;
        _time = time;
        _logger = logger;
        _telemetry = telemetry;
    }

    /// <summary>The agent's name: what a metrics rule's listener name matches.</summary>
    public string Name => _name;

    /// <summary>The last interval closed; <see langword="null"/> before the first.</summary>
    internal ZabbixMeterInterval? Latest => Volatile.Read(ref _latest);

    /// <summary>The instruments it listens to.</summary>
    internal ICollection<ZabbixMeterInstrument> Instruments => _instruments.Values;

    /// <summary>
    /// Keeps the source that observes the observable instruments, and for an active agent starts closing an interval every
    /// <see cref="ZabbixMeterOptions.Interval"/>, from now, when Microsoft's subscription starts, until the listener is disposed.
    /// </summary>
    /// <param name="source">What observes this listener's observable instruments.</param>
    public void Initialize(IObservableInstrumentsSource source)
    {
        _source = source;
        // An interval that doesn't validate fails the agent's options when the host starts; the listener doesn't throw first.
        if (_role == ZabbixMeterRole.Answer && _timer is null && _options.Interval > TimeSpan.Zero && _options.Interval <= ZabbixOptionsRanges.Longest)
            _timer = _time.CreateTimer(static state => (state as ZabbixMeterListener)?.Tick(), this, _options.Interval, _options.Interval);
    }

    /// <summary>
    /// Takes an instrument the rules enabled: works out what it measures, its order, buckets and keys, and refuses one whose
    /// name or keys can't be item keys, or whose keys another instrument already makes.
    /// </summary>
    /// <param name="instrument">The instrument.</param>
    /// <param name="userState">Its state, which each measurement brings back.</param>
    /// <returns>Whether the listener takes it.</returns>
    public bool InstrumentPublished(Instrument instrument, out object? userState)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        userState = null;
        if (!TryKind(instrument, out ZabbixInstrumentKind kind, out bool observable)) return false;
        string meter = instrument.Meter.Name;
        lock (_publishing)
        {
            if (_instruments.TryGetValue((meter, instrument.Name), out ZabbixMeterInstrument? shared))
            {
                if (shared.Kind != kind || shared.Observable != observable)
                {
                    AgentLog.MeterKeyTaken(_logger, _name, instrument.Name, meter, shared.Name, shared.Meter);
                    return false;
                }
                shared.Attached++;
                userState = shared;
                AgentLog.MeterInstrumentListened(_logger, _name, instrument.Name, meter);
                return true;
            }

            _options.Instruments.TryGetValue(instrument.Name, out ZabbixInstrumentOptions? declared);
            var state = new ZabbixMeterInstrument(meter, instrument.Name, instrument.Unit, kind, observable,
                ZabbixMeterNaming.OrderOf(instrument.Name, declared),
                kind == ZabbixInstrumentKind.Histogram ? BoundsOf(instrument, declared) : null,
                declared?.HistogramStatistics ?? _options.HistogramStatistics,
                declared?.MaxSeries ?? _options.MaxSeriesPerInstrument);

            if (state.KeyNames.Any(name => !ZabbixItemKey.TryCreate(name.KeyName, [], out _)))
            {
                if (_refused.TryAdd(instrument.Name, 0)) AgentLog.MeterKeyInvalid(_logger, _name, instrument.Name, meter);
                return false;
            }
            foreach ((string keyName, _) in state.KeyNames)
            {
                if (_claims.TryGetValue(keyName, out (ZabbixMeterInstrument Instrument, int Statistic) taken))
                {
                    AgentLog.MeterKeyTaken(_logger, _name, instrument.Name, meter, taken.Instrument.Name, taken.Instrument.Meter);
                    return false;
                }
            }
            foreach ((string keyName, int statistic) in state.KeyNames) _claims[keyName] = (state, statistic);
            state.Attached = 1;
            _instruments[(meter, instrument.Name)] = state;
            userState = state;
            AgentLog.MeterInstrumentListened(_logger, _name, instrument.Name, meter);
            return true;
        }
    }

    /// <summary>Lets go of an instrument whose meter was disposed or whose rule was removed; its keys stop being answered.</summary>
    /// <param name="instrument">The instrument.</param>
    /// <param name="userState">The state <see cref="InstrumentPublished"/> gave it.</param>
    public void MeasurementsCompleted(Instrument instrument, object? userState)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        if (userState is not ZabbixMeterInstrument state) return;
        lock (_publishing)
        {
            if (--state.Attached > 0) return;
            _instruments.TryRemove((state.Meter, state.Name), out _);
            foreach ((string keyName, _) in state.KeyNames)
                if (_claims.TryGetValue(keyName, out (ZabbixMeterInstrument Instrument, int Statistic) claim) && ReferenceEquals(claim.Instrument, state))
                    _claims.TryRemove(keyName, out _);
        }
        AgentLog.MeterInstrumentReleased(_logger, _name, instrument.Name, instrument.Meter.Name);
    }

    /// <summary>The callbacks a measurement of each numeric type reaches.</summary>
    /// <returns>A callback for every type .NET's instruments take.</returns>
    public MeasurementHandlers GetMeasurementHandlers() => new()
    {
        ByteHandler = Handle,
        ShortHandler = Handle,
        IntHandler = Handle,
        LongHandler = Handle,
        FloatHandler = Handle,
        DoubleHandler = Handle,
        DecimalHandler = Handle,
    };

    /// <summary>
    /// Closes an interval: observes the observable instruments, and reads and resets each series' interval into what a push
    /// agent sends or an active agent answers.
    /// </summary>
    /// <param name="now">The close's time.</param>
    /// <returns>The interval closed.</returns>
    internal ZabbixMeterInterval Collect(DateTimeOffset now)
    {
        try
        {
            _source?.RecordObservableInstruments();
        }
        catch (AggregateException failure)
        {
            // The listener observed every instrument and then threw for the callbacks that failed: the others were read.
            if (ZabbixLogSampling.IsPowerOfTen(Interlocked.Increment(ref _observeFailures))) AgentLog.MeterObserveFaulted(_logger, _name, failure);
        }
        var interval = new ZabbixMeterInterval(now);
        foreach (ZabbixMeterInstrument instrument in _instruments.Values)
        {
            foreach (ZabbixMeterSeries series in instrument.Series.Values)
                if (series.IsValid) interval.Add(instrument, series, series.Close(), keepAnswers: _role == ZabbixMeterRole.Answer);
        }
        if (_role == ZabbixMeterRole.Answer) Volatile.Write(ref _latest, interval);
        return interval;
    }

    /// <summary>
    /// Answers an instrument's key from the last interval, after every key the agent's table holds: its value, nothing for a
    /// series with no value this time, or why it isn't supported.
    /// </summary>
    /// <param name="key">The key the server asked for.</param>
    /// <param name="answer">The answer, when the key is an instrument's.</param>
    /// <returns>Whether the key is an instrument's.</returns>
    internal bool TryAnswer(ZabbixItemKey key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ZabbixAgentAnswer? answer)
    {
        if (!_claims.TryGetValue(key.Name, out (ZabbixMeterInstrument Instrument, int Statistic) claim))
        {
            ZabbixMeterInstrument? histogram = _instruments.Values.FirstOrDefault(instrument => instrument.Kind == ZabbixInstrumentKind.Histogram && string.Equals(instrument.Name, key.Name, StringComparison.Ordinal));
            answer = histogram is null ? null : ZabbixAgentAnswer.NotSupported(key, $"{key.Name} is a histogram: ask for its statistics, {key.Name}.count, .sum, .min, .max, .p50, .p95 or .p99, or its buckets, {key.Name}.bucket[le].");
            return answer is not null;
        }
        (ZabbixMeterInstrument instrument, int statistic) = claim;
        if (!instrument.Gives(statistic))
        {
            answer = ZabbixAgentAnswer.NotSupported(key, $"The agent doesn't give {key.Name}: the histogram's statistics (Meters.HistogramStatistics) leave it out.");
            return true;
        }
        bool bucket = statistic == ZabbixMeterNaming.Statistics.Length - 1;
        IReadOnlyList<string> parameters = key.Parameters;
        double bound = 0;
        if (bucket && (parameters.Count == 0 || !ZabbixMeterNaming.TryReadBound(parameters[0], out bound)))
        {
            answer = ZabbixAgentAnswer.NotSupported(key, $"{key.Name} takes a bucket's upper bound first: a number, or +Inf.");
            return true;
        }
        var series = new ZabbixSeriesKey([.. bucket ? parameters.Skip(1) : parameters]);
        if (Latest is not { } latest || !latest.Series.TryGetValue(instrument, out Dictionary<ZabbixSeriesKey, ZabbixSeriesValues>? values))
        {
            answer = ZabbixAgentAnswer.Supported(key, null);                                 // no interval has closed since it appeared
            return true;
        }
        if (!values.TryGetValue(series, out ZabbixSeriesValues? found))
        {
            // A series that appeared since the last close has no value yet; one the instrument never made isn't supported.
            answer = instrument.Series.TryGetValue(series, out ZabbixMeterSeries? young) && young.IsValid
                ? ZabbixAgentAnswer.Supported(key, null)
                : ZabbixAgentAnswer.NotSupported(key, Unknown(instrument, bucket));
            return true;
        }
        string? value = statistic < 0 ? found.Value : bucket ? BucketValue(instrument, found, bound) : found.Statistics[statistic];
        answer = bucket && value is null
            ? ZabbixAgentAnswer.NotSupported(key, $"The histogram {instrument.Name} has no bucket with that upper bound.")
            : ZabbixAgentAnswer.Supported(key, value);
        return true;
    }

    /// <summary>
    /// Answers <c>dotnet.meter.discovery[&lt;meter&gt;,&lt;instrument&gt;,&lt;rows&gt;]</c>: a row per series, or per series and bucket,
    /// of the instruments the parameters name; nothing for one with no series yet; not supported for a meter or an instrument
    /// the agent doesn't listen to.
    /// </summary>
    /// <param name="key">The key the server asked for.</param>
    /// <returns>The answer.</returns>
    internal ZabbixAgentAnswer Discover(ZabbixItemKey key)
    {
        string meter = key.Parameters.Count > 0 ? key[0] : string.Empty;
        string instrument = key.Parameters.Count > 1 ? key[1] : string.Empty;
        string rows = key.Parameters.Count > 2 && key[2].Length > 0 ? key[2] : "series";
        bool buckets = string.Equals(rows, "buckets", StringComparison.OrdinalIgnoreCase);
        if (!buckets && !string.Equals(rows, "series", StringComparison.OrdinalIgnoreCase))
            return ZabbixAgentAnswer.NotSupported(key, "The third parameter is series or buckets.");
        if (key.Parameters.Count > 3) return ZabbixAgentAnswer.NotSupported(key, "The key takes at most three parameters: a meter, an instrument, and series or buckets.");

        List<ZabbixMeterInstrument> named = [.. _instruments.Values
            .Where(candidate => meter.Length == 0 || string.Equals(candidate.Meter, meter, StringComparison.OrdinalIgnoreCase))
            .Where(candidate => instrument.Length == 0 || string.Equals(candidate.Name, instrument, StringComparison.OrdinalIgnoreCase))
            .OrderBy(candidate => candidate.Name, StringComparer.Ordinal)];
        if (named.Count == 0)
        {
            return ZabbixAgentAnswer.NotSupported(key, instrument.Length == 0
                ? $"The agent listens to no meter {meter}."
                : $"The agent listens to no instrument {instrument}{(meter.Length == 0 ? string.Empty : $" of meter {meter}")}.");
        }
        if (buckets)
        {
            named = [.. named.Where(candidate => candidate.Kind == ZabbixInstrumentKind.Histogram && (candidate.Statistics & ZabbixHistogramStatistics.Buckets) != 0)];
            if (named.Count == 0) return ZabbixAgentAnswer.NotSupported(key, "No instrument these parameters name gives bucket keys (Meters.HistogramStatistics).");
        }
        List<(string Macro, string? Value)[]> found = Rows(named, buckets);
        return found.Count == 0 ? ZabbixAgentAnswer.Supported(key, null) : ZabbixAgentAnswer.Supported(key, ZabbixDiscovery.Create(found, row => row).ToString());
    }

    /// <summary>
    /// The discovery values a push agent sends for each meter, each instrument, and each histogram's buckets that have series
    /// now, with the keys a trapper discovery rule takes.
    /// </summary>
    /// <returns>Each key and its JSON.</returns>
    internal IEnumerable<(ZabbixItemKey Key, string Json)> DiscoveryValues()
    {
        List<ZabbixMeterInstrument> instruments = [.. _instruments.Values.Where(instrument => !instrument.Series.IsEmpty).OrderBy(instrument => instrument.Meter, StringComparer.Ordinal).ThenBy(instrument => instrument.Name, StringComparer.Ordinal)];
        foreach (IGrouping<string, ZabbixMeterInstrument> meter in instruments.GroupBy(instrument => instrument.Meter, StringComparer.Ordinal))
        {
            if (Value([meter.Key], [.. meter], buckets: false) is { } all) yield return all;
            foreach (ZabbixMeterInstrument instrument in meter)
            {
                if (Value([meter.Key, instrument.Name], [instrument], buckets: false) is { } one) yield return one;
                if (instrument.Kind == ZabbixInstrumentKind.Histogram && (instrument.Statistics & ZabbixHistogramStatistics.Buckets) != 0
                    && Value([meter.Key, instrument.Name, "buckets"], [instrument], buckets: true) is { } bucketRows) yield return bucketRows;
            }
        }
    }

    /// <summary>Stops the interval timer. Microsoft's subscription stops sending measurements when its container is disposed.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _timer?.Dispose();
    }

    private (ZabbixItemKey Key, string Json)? Value(string[] parameters, List<ZabbixMeterInstrument> instruments, bool buckets)
    {
        List<(string Macro, string? Value)[]> rows = Rows(instruments, buckets);
        if (rows.Count == 0 || !ZabbixItemKey.TryCreate(ZabbixMeterNaming.DiscoveryKeyName, parameters, out ZabbixItemKey key)) return null;
        return (key, ZabbixDiscovery.Create(rows, row => row).ToString());
    }

    // A row per valid series, in order of parameters; an instrument whose tags don't make distinct macros is left out.
    private List<(string Macro, string? Value)[]> Rows(List<ZabbixMeterInstrument> instruments, bool buckets)
    {
        var rows = new List<(string Macro, string? Value)[]>();
        foreach (ZabbixMeterInstrument instrument in instruments)
        {
            List<ZabbixMeterSeries> series = [.. instrument.Series.Values.Where(candidate => candidate.IsValid).OrderBy(candidate => candidate.Key.Parameters, ParametersComparer.Instance)];
            var made = new List<(string Macro, string? Value)[]>();
            bool clash = false;
            foreach (ZabbixMeterSeries one in series)
            {
                if (RowOf(instrument, one) is not { } row) { clash = true; break; }
                if (!buckets)
                {
                    made.Add(row);
                    continue;
                }
                foreach (double bound in (instrument.Bounds ?? []).Append(double.PositiveInfinity))
                    made.Add([.. row, ("{#LE}", ZabbixMeterNaming.Bound(bound))]);
            }
            if (clash)
            {
                if (instrument.WarnOnce(ZabbixMeterWarning.MacrosClash)) AgentLog.MeterMacrosClash(_logger, _name, instrument.Name, instrument.Meter);
                continue;
            }
            rows.AddRange(made);
        }
        return rows;
    }

    // The row's own macros, then a macro per tag; null when a tag's macro is empty, repeats one, or is one of the row's own.
    private static (string Macro, string? Value)[]? RowOf(ZabbixMeterInstrument instrument, ZabbixMeterSeries series)
    {
        var row = new List<(string Macro, string? Value)>(series.Names.Length + 4)
        {
            ("{#METER}", instrument.Meter),
            ("{#INSTRUMENT}", instrument.Name),
            ("{#KIND}", ZabbixMeterNaming.KindName(instrument.Kind)),
            ("{#UNIT}", instrument.Unit),
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < series.Names.Length; i++)
        {
            string? macro = ZabbixMeterNaming.Macro(series.Names[i]);
            if (macro is null || ZabbixMeterNaming.RowMacros.Contains(macro) || !seen.Add(macro)) return null;
            row.Add((macro, series.Key.Parameters[i]));
        }
        return [.. row];
    }

    private static string Unknown(ZabbixMeterInstrument instrument, bool bucket)
    {
        string[]? names = instrument.Order ?? instrument.Series.Values.FirstOrDefault()?.Names;
        string takes = names is null || names.Length == 0 ? "no parameters" : $"{names.Length} parameter(s): {string.Join(", ", names)}";
        return $"The instrument {instrument.Name} has no series with these parameters; its keys take {(bucket ? "the bound, then " : string.Empty)}{takes}.";
    }

    private static string? BucketValue(ZabbixMeterInstrument instrument, ZabbixSeriesValues values, double bound)
    {
        if (values.Buckets is not { } cumulative || instrument.Bounds is not { } bounds) return null;
        int index = double.IsPositiveInfinity(bound) ? bounds.Length : Array.IndexOf(bounds, bound);
        return index < 0 || index >= cumulative.Count ? null : cumulative[index].ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // The interval timer's tick: an active agent's interval closes whether or not a check is due. A close that runs past the
    // next tick (an observable callback that blocks) isn't joined by another, so callbacks never run at once and an older
    // interval never replaces a newer one; the next tick after it closes the longer interval.
    private void Tick()
    {
        if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _collecting, 1) != 0) return;
        try
        {
            Collect(_time.GetUtcNow());
        }
        finally
        {
            Volatile.Write(ref _collecting, 0);
        }
    }

    private void Handle<T>(Instrument instrument, T measurement, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
        where T : struct, INumber<T>
    {
        if (state is not ZabbixMeterInstrument meter || !T.IsFinite(measurement)) return;
        ZabbixMeterSeries? series = meter.Find(tags) ?? Admit(meter, tags);
        if (series is null) return;
        if (!series.IsValid)
        {
            _telemetry?.MeterDropped(_name, ZabbixAgentTelemetry.MeterInvalidKey);
            return;
        }
        meter.Record(series, measurement);
    }

    // A new series: admitted under the instrument's lock unless it would pass the limit. What it logs and counts happens after
    // the lock, since an agent may listen to its own meter, and counting a drop then reaches this listener again.
    private ZabbixMeterSeries? Admit(ZabbixMeterInstrument instrument, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        ZabbixMeterSeries? series;
        bool limited = false;
        bool unordered = false;
        lock (instrument.Admitting)
        {
            series = instrument.Find(tags);
            if (series is null)
            {
                if (instrument.SeriesCount >= instrument.MaxSeries)
                {
                    limited = true;
                }
                else
                {
                    ZabbixSeriesKey key = ZabbixSeriesKey.From(new ZabbixTagParameters(tags, instrument.Order), out string[] names, out bool outside);
                    if (instrument.Order is null)
                    {
                        string set = string.Join('\0', names);
                        instrument.FirstTagSet ??= set;
                        unordered = !string.Equals(instrument.FirstTagSet, set, StringComparison.Ordinal);
                    }
                    else
                    {
                        unordered = outside;
                    }
                    series = new ZabbixMeterSeries(instrument, key, names, instrument.KeysFor(key.Parameters));
                    instrument.Series.TryAdd(key, series);
                    instrument.SeriesCount++;
                }
            }
        }
        if (limited)
        {
            if (instrument.WarnOnce(ZabbixMeterWarning.SeriesLimit)) AgentLog.MeterSeriesLimitReached(_logger, _name, instrument.Name, instrument.Meter, instrument.MaxSeries);
            _telemetry?.MeterDropped(_name, ZabbixAgentTelemetry.MeterSeriesLimit);
            return null;
        }
        if (unordered && instrument.WarnOnce(ZabbixMeterWarning.TagsUnordered)) AgentLog.MeterTagsUnordered(_logger, _name, instrument.Name, instrument.Meter);
        if (series is { IsValid: false } && instrument.WarnOnce(ZabbixMeterWarning.KeyInvalid)) AgentLog.MeterKeyInvalid(_logger, _name, instrument.Name, instrument.Meter);
        return series;
    }

    // What an instrument measures, from its closed type: no reflection, so it holds under trimming and Native AOT.
    private static bool TryKind(Instrument instrument, out ZabbixInstrumentKind kind, out bool observable)
        => TryKind<byte>(instrument, out kind, out observable) || TryKind<short>(instrument, out kind, out observable)
            || TryKind<int>(instrument, out kind, out observable) || TryKind<long>(instrument, out kind, out observable)
            || TryKind<float>(instrument, out kind, out observable) || TryKind<double>(instrument, out kind, out observable)
            || TryKind<decimal>(instrument, out kind, out observable);

    private static bool TryKind<T>(Instrument instrument, out ZabbixInstrumentKind kind, out bool observable)
        where T : struct
    {
        (bool known, kind, observable) = instrument switch
        {
            Counter<T> => (true, ZabbixInstrumentKind.Counter, false),
            UpDownCounter<T> => (true, ZabbixInstrumentKind.UpDownCounter, false),
            Gauge<T> => (true, ZabbixInstrumentKind.Gauge, false),
            Histogram<T> => (true, ZabbixInstrumentKind.Histogram, false),
            ObservableCounter<T> => (true, ZabbixInstrumentKind.Counter, true),
            ObservableUpDownCounter<T> => (true, ZabbixInstrumentKind.UpDownCounter, true),
            ObservableGauge<T> => (true, ZabbixInstrumentKind.Gauge, true),
            _ => (false, default, false),
        };
        return known;
    }

    // A histogram's buckets: the declared boundaries, else the advised ones, else OpenTelemetry's defaults. Advice of no
    // boundaries means no buckets: the histogram then gives its count, sum, least and greatest only.
    private static double[]? BoundsOf(Instrument instrument, ZabbixInstrumentOptions? declared)
    {
        if (declared is { BucketBoundaries.Count: > 0 }) return [.. declared.BucketBoundaries];
        IReadOnlyList<double>? advised = AdviceOf<byte>(instrument) ?? AdviceOf<short>(instrument) ?? AdviceOf<int>(instrument) ?? AdviceOf<long>(instrument)
            ?? AdviceOf<float>(instrument) ?? AdviceOf<double>(instrument) ?? AdviceOf<decimal>(instrument);
        if (advised is null) return [.. DefaultBounds];
        return advised.Count == 0 ? null : [.. advised];
    }

    private static IReadOnlyList<double>? AdviceOf<T>(Instrument instrument)
        where T : struct, INumber<T>
        => instrument is Instrument<T> { Advice.HistogramBucketBoundaries: { } boundaries } ? [.. boundaries.Select(static bound => double.CreateSaturating(bound))] : null;

    /// <summary>
    /// OpenTelemetry's default boundaries for an explicit bucket histogram, which apply when an instrument advises none. They
    /// are made for milliseconds, so a histogram in seconds without advice gets coarse percentiles.
    /// </summary>
    internal static IReadOnlyList<double> DefaultBounds { get; } = [0, 5, 10, 25, 50, 75, 100, 250, 500, 750, 1000, 2500, 5000, 7500, 10000];

    /// <summary>Orders parameter lists ordinally, element by element, so discovery rows come in a stable order.</summary>
    private sealed class ParametersComparer : IComparer<string[]>
    {
        public static ParametersComparer Instance { get; } = new();

        public int Compare(string[]? x, string[]? y)
        {
            if (x is null || y is null) return x is null ? (y is null ? 0 : -1) : 1;
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                int order = string.CompareOrdinal(x[i], y[i]);
                if (order != 0) return order;
            }
            return x.Length.CompareTo(y.Length);
        }
    }
}

/// <summary>Who closes a listener's intervals.</summary>
internal enum ZabbixMeterRole
{
    /// <summary>A push agent's source, each time it sends.</summary>
    Push,

    /// <summary>The listener itself, on a timer, for an active agent that answers keys from the last interval.</summary>
    Answer,
}

/// <summary>The key a listener is registered under: its agent's name and role.</summary>
/// <param name="Agent">The agent's name.</param>
/// <param name="Role">Who closes its intervals.</param>
internal sealed record ZabbixMetersKey(string Agent, ZabbixMeterRole Role);

/// <summary>One closed interval: what a push agent sends, and for an active agent every series' values, by instrument.</summary>
internal sealed class ZabbixMeterInterval
{
    /// <summary>An interval closed at <paramref name="at"/>.</summary>
    /// <param name="at">The close's time.</param>
    public ZabbixMeterInterval(DateTimeOffset at) => At = at;

    /// <summary>The close's time.</summary>
    public DateTimeOffset At { get; }

    /// <summary>What a push agent sends this interval: each key and its value.</summary>
    public List<(ZabbixItemKey Key, string Value)> Sends { get; } = [];

    /// <summary>Every series' values, by instrument, for an active agent's answers.</summary>
    public Dictionary<ZabbixMeterInstrument, Dictionary<ZabbixSeriesKey, ZabbixSeriesValues>> Series { get; } = [];

    /// <summary>Adds a series' values at the close.</summary>
    /// <param name="instrument">Its instrument.</param>
    /// <param name="series">The series.</param>
    /// <param name="values">Its values.</param>
    /// <param name="keepAnswers">Whether to keep them for answers, an active agent's; a push agent keeps only what it sends.</param>
    public void Add(ZabbixMeterInstrument instrument, ZabbixMeterSeries series, ZabbixSeriesValues values, bool keepAnswers)
    {
        if (keepAnswers)
        {
            if (!Series.TryGetValue(instrument, out Dictionary<ZabbixSeriesKey, ZabbixSeriesValues>? map))
                Series[instrument] = map = new Dictionary<ZabbixSeriesKey, ZabbixSeriesValues>(ZabbixSeriesKeyComparer.Instance);
            map[series.Key] = values;
            return;
        }
        if (!values.Send || series.Keys is not { } keys) return;
        if (instrument.Kind != ZabbixInstrumentKind.Histogram)
        {
            if (values.Value is { } value) Sends.Add((keys.Value, value));
            return;
        }
        for (int i = 0; i < keys.Statistics.Length; i++)
            if (keys.Statistics[i] is { } key && i < values.Statistics.Count && values.Statistics[i] is { } statistic) Sends.Add((key, statistic));
        if (values.Buckets is { } buckets)
            for (int i = 0; i < keys.Buckets.Length && i < buckets.Count; i++)
                Sends.Add((keys.Buckets[i], buckets[i].ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }
}
