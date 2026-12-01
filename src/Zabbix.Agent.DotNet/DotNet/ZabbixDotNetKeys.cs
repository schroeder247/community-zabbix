// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Community.Zabbix.Hosting;
using Community.Zabbix.Items;

namespace Community.Zabbix.DotNet;

/// <summary>
/// The seven keys' answers, the same for an attached application and the agent's own process
/// (docs/adr/0016-dotnet-application-monitoring.md, "The keys"). A state that passes answers no value, so Zabbix keeps its item
/// supported; one that lasts, an application unknown or exited, an instrument it doesn't publish, a statistic its source
/// can't give, isn't supported, with the reason. <c>dotnet.app.running</c> is the exception: it answers <c>0</c> for an
/// application that exited or that the agent knows none of, as <c>proc.num</c> answers for a process, so a template reads
/// the disappearance from a value rather than from another key's error.
/// </summary>
/// <param name="registry">The applications.</param>
internal sealed class ZabbixDotNetKeys(ZabbixDotNetApplicationRegistry registry)
{
    /// <summary>A row per application: <c>{#DOTNET.APP}</c>, <c>{#DOTNET.PID}</c>, <c>{#DOTNET.RUNTIME}</c>.</summary>
    public const string Discovery = "dotnet.app.discovery";

    /// <summary>Every measure of an application, as JSON.</summary>
    public const string Metrics = "dotnet.app.metrics";

    /// <summary>An application's facts and session, as JSON.</summary>
    public const string Info = "dotnet.app.info";

    /// <summary>Whether an application of that name runs on the host: <c>1</c>, else <c>0</c>.</summary>
    public const string Running = "dotnet.app.running";

    /// <summary>The applications whose names match, each with its identity and its instruments of the named meters, as a JSON array.</summary>
    public const string Get = "dotnet.app.get";

    /// <summary>One measure of an application.</summary>
    public const string Metric = "dotnet.metric";

    /// <summary>A row per series of an application's instruments.</summary>
    public const string MetricDiscovery = "dotnet.metric.discovery";

    /// <summary>The most names an unknown name's answer lists.</summary>
    internal const int MaxNamesListed = 20;

    /// <summary>The most patterns of <c>dotnet.app.get</c> kept built: a server sends one or two per template on the host.</summary>
    internal const int MaxPatterns = 32;

    // What a key with a suffix and a bucket bound adds to the parameters checked; a key is at most 2048 characters.
    private const int KeySlack = 32;

    // dotnet.app.get's patterns by their text, built once: the key is asked every interval with the same few.
    private readonly ConcurrentDictionary<string, Regex> _patterns = new(StringComparer.Ordinal);

    /// <summary>Answers one of the six keys.</summary>
    /// <param name="key">The key.</param>
    /// <param name="cancellationToken">The check's deadline.</param>
    /// <returns>The answer.</returns>
    public async ValueTask<ZabbixAgentAnswer> AnswerAsync(ZabbixItemKey key, CancellationToken cancellationToken)
    {
        if (key.Name == Discovery) return await DiscoverAsync(key, cancellationToken).ConfigureAwait(false);
        if (key.Name == Running) return await RunningAsync(key, cancellationToken).ConfigureAwait(false);
        if (key.Name == Get) return await GetAsync(key, cancellationToken).ConfigureAwait(false);
        string name = key.Parameters.Count > 0 ? key[0] : string.Empty;
        ZabbixDotNetLookup found = await registry.FindAsync(name, cancellationToken).ConfigureAwait(false);
        if (found.Application is not { } application) return Absent(key, name, found);
        registry.Touch(application);
        return key.Name switch
        {
            Info => ZabbixAgentAnswer.Supported(key, ZabbixDotNetJson.Info(application, registry.Settings)),
            Metrics => MetricsOf(key, application),
            Metric => MetricOf(key, application),
            MetricDiscovery => DiscoverSeries(key, application),
            _ => ZabbixAgentAnswer.NotSupported(key, "This agent does not answer the key."),
        };
    }

    /// <summary>
    /// Whether a series of an application's instrument makes a key: <c>dotnet.metric[app,instrument,tag…]</c> with room for a
    /// statistic's suffix and a bucket's bound, within the 2048 characters Zabbix stores, each parameter one a key can hold.
    /// </summary>
    /// <param name="application">The application's name.</param>
    /// <param name="instrument">The instrument's name.</param>
    /// <param name="parameters">The series' parameters.</param>
    /// <returns>Whether the series makes a key.</returns>
    public static bool Fits(string application, string instrument, IReadOnlyList<string> parameters)
    {
        string[] all = [application, instrument, .. parameters];
        return ZabbixItemKey.TryCreate(Metric, all, out ZabbixItemKey key) && key.ToString().Length + KeySlack <= ZabbixMeterNaming.MaxKeyLength;
    }

    /// <summary>Orders parameter lists ordinally, element by element, the shorter first on a tie, as discovery rows are ordered.</summary>
    /// <param name="x">One list.</param>
    /// <param name="y">The other.</param>
    /// <returns>Their order.</returns>
    public static int CompareParameters(string[] x, string[] y)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            int order = string.CompareOrdinal(x[i], y[i]);
            if (order != 0) return order;
        }
        return x.Length.CompareTo(y.Length);
    }

    private async Task<ZabbixAgentAnswer> DiscoverAsync(ZabbixItemKey key, CancellationToken cancellationToken)
    {
        if (key.Parameters.Count > 0) return ZabbixAgentAnswer.NotSupported(key, "dotnet.app.discovery takes no parameters.");
        ZabbixDotNetDiscovery discovery = await registry.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        if (discovery.Failure is { } failure) return ZabbixAgentAnswer.NotSupported(key, failure);
        if (discovery.Applications is not { } applications) return ZabbixAgentAnswer.Supported(key, null);
        return ZabbixAgentAnswer.Supported(key, ZabbixDiscovery.Create(applications, static application => new (string, string?)[]
        {
            ("{#DOTNET.APP}", application.Name),
            ("{#DOTNET.PID}", application.ProcessId.ToString(CultureInfo.InvariantCulture)),
            ("{#DOTNET.RUNTIME}", application.Info.RuntimeVersion),
        }).ToString());
    }

    // 1 while an application of that name runs, read or not; 0 once it has exited or when no scan finds one; no value while
    // the scan goes on. No session starts: whether an application runs is no measure, and asking it costs the application
    // nothing.
    private async Task<ZabbixAgentAnswer> RunningAsync(ZabbixItemKey key, CancellationToken cancellationToken)
    {
        if (key.Parameters.Count != 1) return ZabbixAgentAnswer.NotSupported(key, "dotnet.app.running takes one parameter, the application: dotnet.app.running[<application>].");
        bool? running = await registry.IsRunningAsync(key[0], cancellationToken).ConfigureAwait(false);
        return ZabbixAgentAnswer.Supported(key, running switch { true => "1", false => "0", null => null });
    }

    // dotnet.app.get[<applications>,<excluded applications>,<meter>,…]: the applications dotnet.app.discovery would list whose
    // names match the first pattern and not the second (an empty one: every application, none left out), ordered by name, each
    // with its instruments of the named meters (every meter when none is named). The meters only filter what the options already
    // collect: naming one enables nothing, so a server can't widen what the agent reads from other processes. Each application
    // listed is named, so its session starts and stays, as any key's naming does; its first poll has no values yet.
    private async Task<ZabbixAgentAnswer> GetAsync(ZabbixItemKey key, CancellationToken cancellationToken)
    {
        string[] meters = [.. key.Parameters.Skip(2).Where(meter => meter.Length > 0)];
        if (meters.FirstOrDefault(meter => meter.AsSpan(0, meter.Length - 1).Contains('*')) is { } odd)
            return ZabbixAgentAnswer.NotSupported(key, $"The meter '{odd}' holds a '*' before its end; a prefix ends with its one '*'.");
        Regex? included, excluded;
        try
        {
            included = Pattern(key, 0);
            excluded = Pattern(key, 1);
        }
        catch (ZabbixItemException invalid)
        {
            return ZabbixAgentAnswer.NotSupported(key, invalid.Message);
        }
        ZabbixDotNetDiscovery listed = await registry.ListAsync(cancellationToken).ConfigureAwait(false);
        if (listed.Failure is { } failure) return ZabbixAgentAnswer.NotSupported(key, failure);
        if (listed.Applications is not { } applications) return ZabbixAgentAnswer.Supported(key, null);
        var chosen = new List<(ZabbixDotNetApplication, ZabbixDotNetSnapshot, ZabbixDotNetSessionReport)>(applications.Count);
        foreach (ZabbixDotNetApplication application in applications)
        {
            try
            {
                if (included?.IsMatch(application.Name) == false || excluded?.IsMatch(application.Name) == true) continue;
            }
            catch (RegexMatchTimeoutException timeout)
            {
                return ZabbixAgentAnswer.NotSupported(key, string.Create(CultureInfo.InvariantCulture,
                    $"The pattern '{timeout.Pattern}' took more than {timeout.MatchTimeout.TotalSeconds} s to match the application name '{application.Name}'."));
            }
            registry.Touch(application);
            chosen.Add((application, application.Read().Snapshot, application.Report()));
        }
        return ZabbixAgentAnswer.Supported(key, ZabbixDotNetJson.Applications(chosen, meters));
    }

    // The parameter at index as a pattern, built once per text and kept, a few at most: matched in the invariant culture,
    // giving up after a second, as the agent's other keys' patterns are; none for an empty parameter.
    private Regex? Pattern(ZabbixItemKey key, int index)
    {
        string text = ZabbixItemSet.Parameter(key, index);
        if (text.Length == 0) return null;
        if (_patterns.TryGetValue(text, out Regex? built)) return built;
        built = ZabbixItemSet.Expression(text, index);
        if (_patterns.Count >= MaxPatterns) _patterns.Clear();
        return _patterns.GetOrAdd(text, built);
    }

    // A name that finds no application the agent reads: exited, past the limit, still being looked for, or unknown.
    private ZabbixAgentAnswer Absent(ZabbixItemKey key, string name, ZabbixDotNetLookup found)
    {
        if (found.Exited is { } exited)
            return ZabbixAgentAnswer.NotSupported(key, string.Create(CultureInfo.InvariantCulture, $"{name} (process {exited.ProcessId}) exited at {exited.At.UtcDateTime:yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'}."));
        if (found.Limit is { } limit)
            return ZabbixAgentAnswer.NotSupported(key, string.Create(CultureInfo.InvariantCulture, $"{name} is past the {limit} applications the agent reads at once (MaxApplications), so the agent doesn't read it."));
        if (found.Pending) return ZabbixAgentAnswer.Supported(key, null);
        IReadOnlyList<string> names = found.Names ?? [];
        string seen = names.Count == 0 ? "none" : string.Join(", ", names.Take(MaxNamesListed)) + (names.Count > MaxNamesListed ? ", …" : string.Empty);
        return name.Length == 0
            ? ZabbixAgentAnswer.NotSupported(key, $"The agent's own process, {registry.Own.Name}, isn't among the applications it answers for (Applications); it sees: {seen}.")
            : ZabbixAgentAnswer.NotSupported(key, $"No .NET application {name} on this host; the agent sees: {seen}.");
    }

    private static ZabbixAgentAnswer MetricsOf(ZabbixItemKey key, ZabbixDotNetApplication application)
    {
        if (key.Parameters.Count > 1) return ZabbixAgentAnswer.NotSupported(key, "dotnet.app.metrics takes one parameter, the application.");
        (ZabbixDotNetSnapshot snapshot, _) = application.Read();
        return ZabbixAgentAnswer.Supported(key, snapshot.Collected is null ? null : ZabbixDotNetJson.Metrics(snapshot));
    }

    private static ZabbixAgentAnswer MetricOf(ZabbixItemKey key, ZabbixDotNetApplication application)
    {
        string instrument = key.Parameters.Count > 1 ? key[1] : string.Empty;
        if (instrument.Length == 0) return ZabbixAgentAnswer.NotSupported(key, "dotnet.metric takes the instrument second: dotnet.metric[<application>,<instrument>,<tag>…].");
        (ZabbixDotNetSnapshot snapshot, _) = application.Read();
        if (snapshot.Collected is null) return ZabbixAgentAnswer.Supported(key, null);
        IReadOnlyList<string> parameters = [.. key.Parameters.Skip(2)];
        if (snapshot.Find(instrument) is { } exact)
        {
            if (exact.Kind == ZabbixInstrumentKind.Histogram)
                return ZabbixAgentAnswer.NotSupported(key, $"{instrument} is a histogram: ask for its statistics, {instrument}{Listed(exact)}.");
            return exact.Find(parameters) is { } series
                ? ZabbixAgentAnswer.Supported(key, ZabbixDotNetJson.Number(series.Value))
                : ZabbixAgentAnswer.NotSupported(key, Unknown(exact, bucket: false));
        }
        foreach ((ZabbixHistogramStatistics statistic, string suffix) in ZabbixMeterNaming.Statistics)
        {
            if (!instrument.EndsWith(suffix, StringComparison.Ordinal) || snapshot.Find(instrument[..^suffix.Length]) is not { Kind: ZabbixInstrumentKind.Histogram } histogram) continue;
            return Statistic(key, application, histogram, statistic, parameters);
        }
        return ZabbixAgentAnswer.NotSupported(key, $"{application.Name} publishes no instrument {instrument} (its meter may not be collected: MeterNames).");
    }

    private static ZabbixAgentAnswer Statistic(ZabbixItemKey key, ZabbixDotNetApplication application, ZabbixDotNetInstrumentSnapshot histogram, ZabbixHistogramStatistics statistic, IReadOnlyList<string> parameters)
    {
        if ((histogram.Possible & statistic) == 0)
        {
            return ZabbixAgentAnswer.NotSupported(key, application.IsOwn
                ? $"The histogram {histogram.Name} has no buckets, so it gives no {Word(statistic)}."
                : $"An attached application's runtime gives no {Word(statistic)}: {histogram.Name} gives {histogram.Name}{Listed(histogram)}.");
        }
        if ((histogram.Gives & statistic) == 0)
            return ZabbixAgentAnswer.NotSupported(key, $"The agent doesn't give {Word(statistic)} of {histogram.Name}: the histogram's statistics (Meters.HistogramStatistics) leave it out.");
        if (statistic != ZabbixHistogramStatistics.Buckets)
        {
            return histogram.Find(parameters) is { } series
                ? ZabbixAgentAnswer.Supported(key, ZabbixDotNetJson.Number(series.Statistics?.Of(statistic)))
                : ZabbixAgentAnswer.NotSupported(key, Unknown(histogram, bucket: false));
        }
        if (parameters.Count == 0 || !ZabbixMeterNaming.TryReadBound(parameters[0], out double bound))
            return ZabbixAgentAnswer.NotSupported(key, $"{histogram.Name}.bucket takes a bucket's upper bound first: a number, or +Inf.");
        if (histogram.Find([.. parameters.Skip(1)]) is not { } bucketed) return ZabbixAgentAnswer.NotSupported(key, Unknown(histogram, bucket: true));
        double[] bounds = histogram.Bounds ?? [];
        int index = double.IsPositiveInfinity(bound) ? bounds.Length : Array.IndexOf(bounds, bound);
        if (index < 0) return ZabbixAgentAnswer.NotSupported(key, $"The histogram {histogram.Name} has no bucket with that upper bound.");
        IReadOnlyList<long>? counts = bucketed.Statistics?.Buckets;
        return ZabbixAgentAnswer.Supported(key, counts is null || index >= counts.Count ? null : counts[index].ToString(CultureInfo.InvariantCulture));
    }

    private ZabbixAgentAnswer DiscoverSeries(ZabbixItemKey key, ZabbixDotNetApplication application)
    {
        if (key.Parameters.Count > 3) return ZabbixAgentAnswer.NotSupported(key, "dotnet.metric.discovery takes at most three parameters: an application, an instrument, and series or buckets.");
        string instrument = key.Parameters.Count > 1 ? key[1] : string.Empty;
        string rows = key.Parameters.Count > 2 && key[2].Length > 0 ? key[2] : "series";
        bool buckets = string.Equals(rows, "buckets", StringComparison.OrdinalIgnoreCase);
        if (!buckets && !string.Equals(rows, "series", StringComparison.OrdinalIgnoreCase)) return ZabbixAgentAnswer.NotSupported(key, "The third parameter is series or buckets.");
        if (buckets && !application.IsOwn) return ZabbixAgentAnswer.NotSupported(key, "An attached application's runtime gives no buckets: dotnet.metric.discovery takes series for it.");
        (ZabbixDotNetSnapshot snapshot, _) = application.Read();
        if (snapshot.Collected is null) return ZabbixAgentAnswer.Supported(key, null);
        List<ZabbixDotNetInstrumentSnapshot> named;
        if (instrument.Length == 0)
        {
            named = [.. snapshot.Instruments];
        }
        else if (snapshot.Find(instrument) is { } one)
        {
            named = [one];
        }
        else
        {
            return ZabbixAgentAnswer.NotSupported(key, $"{application.Name} publishes no instrument {instrument} (its meter may not be collected: MeterNames).");
        }
        if (buckets)
        {
            named = [.. named.Where(candidate => candidate.Kind == ZabbixInstrumentKind.Histogram && (candidate.Gives & ZabbixHistogramStatistics.Buckets) != 0 && candidate.Bounds is not null)];
            if (named.Count == 0) return ZabbixAgentAnswer.NotSupported(key, "No instrument these parameters name gives bucket keys (Meters.HistogramStatistics).");
        }
        var found = new List<(string Macro, string? Value)[]>();
        foreach (ZabbixDotNetInstrumentSnapshot candidate in named)
        {
            List<(string Macro, string? Value)[]>? made = Rows(candidate, buckets);
            if (made is null)
            {
                registry.MacrosClash(application, candidate.Name);
                continue;
            }
            found.AddRange(made);
        }
        return found.Count == 0 ? ZabbixAgentAnswer.Supported(key, null) : ZabbixAgentAnswer.Supported(key, ZabbixDiscovery.Create(found, row => row).ToString());
    }

    // An instrument's rows: its own macros, then a macro per tag; null when its tags don't make distinct macros.
    private static List<(string Macro, string? Value)[]>? Rows(ZabbixDotNetInstrumentSnapshot instrument, bool buckets)
    {
        var rows = new List<(string Macro, string? Value)[]>();
        foreach (ZabbixDotNetSeriesSnapshot series in instrument.Series)
        {
            var row = new List<(string Macro, string? Value)>(series.Names.Length + 5)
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
                row.Add((macro, series.Parameters[i]));
            }
            if (!buckets)
            {
                rows.Add([.. row]);
                continue;
            }
            foreach (double bound in (instrument.Bounds ?? []).Append(double.PositiveInfinity))
                rows.Add([.. row, ("{#LE}", ZabbixMeterNaming.Bound(bound))]);
        }
        return rows;
    }

    // The statistics a histogram's keys give, as suffixes after its name: ".p50, .p95 or .p99".
    private static string Listed(ZabbixDotNetInstrumentSnapshot histogram)
    {
        List<string> suffixes = [.. ZabbixMeterNaming.Statistics.Where(entry => entry.Statistic != ZabbixHistogramStatistics.Buckets && (histogram.Gives & entry.Statistic) != 0).Select(entry => entry.Suffix)];
        if ((histogram.Gives & ZabbixHistogramStatistics.Buckets) != 0) suffixes.Add(".bucket[le]");
        return suffixes.Count switch
        {
            0 => " (none: Meters.HistogramStatistics leaves every one out)",
            1 => suffixes[0],
            _ => string.Join(", ", suffixes.Take(suffixes.Count - 1)) + " or " + suffixes[^1],
        };
    }

    private static string Word(ZabbixHistogramStatistics statistic) => statistic switch
    {
        ZabbixHistogramStatistics.Count => "count",
        ZabbixHistogramStatistics.Sum => "sum",
        ZabbixHistogramStatistics.Minimum => "minimum",
        ZabbixHistogramStatistics.Maximum => "maximum",
        ZabbixHistogramStatistics.Percentile50 => "median",
        ZabbixHistogramStatistics.Percentile95 => "95th percentile",
        ZabbixHistogramStatistics.Percentile99 => "99th percentile",
        _ => "buckets",
    };

    private static string Unknown(ZabbixDotNetInstrumentSnapshot instrument, bool bucket)
    {
        IReadOnlyList<string> names = instrument.TagNames;
        string takes = names.Count == 0 ? "no parameters" : string.Create(CultureInfo.InvariantCulture, $"{names.Count} parameter(s): {string.Join(", ", names)}");
        return $"The instrument {instrument.Name} has no series with these parameters; its keys take {(bucket ? "the bound, then " : string.Empty)}{takes}.";
    }
}
