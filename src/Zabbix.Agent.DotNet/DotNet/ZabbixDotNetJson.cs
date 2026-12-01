// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Globalization;
using System.Runtime;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Community.Zabbix.Hosting;

namespace Community.Zabbix.DotNet;

/// <summary>
/// The JSON of <c>dotnet.app.metrics</c>, <c>dotnet.app.get</c> and <c>dotnet.app.info</c>
/// (docs/adr/0016-dotnet-application-monitoring.md, "The JSON"), written with <see cref="Utf8JsonWriter"/> and the relaxed
/// encoder discovery uses, as Zabbix's agents write text.
/// </summary>
/// <remarks>
/// The metrics' shape is one for every instrument, so a template's JSONPath is learned once:
/// <c>{"collected", "instruments": {name: {"meter", "kind", "unit", "series": [{"tags", "value" | "count", "sum", "min",
/// "max", "p50", "p95", "p99", "buckets"}]}}}</c>. Instrument and tag names hold dots, so a path names them in brackets
/// (<c>$.instruments['dotnet.gc.collections']</c>), which Zabbix 7.0's JSONPath reads, filters included. A value with no
/// measurement this interval is left out, never <c>null</c>: a path that finds nothing fails its step, and "Custom on fail:
/// discard value" keeps the item's last value, where a <c>null</c> would reach a numeric item as text.
/// </remarks>
internal static class ZabbixDotNetJson
{
    private static readonly JsonWriterOptions s_writing = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The JSON of <c>dotnet.app.metrics</c>: each instrument that has a series, by name, its series in key order.</summary>
    /// <param name="snapshot">The application's snapshot, collected.</param>
    /// <returns>The JSON.</returns>
    public static string Metrics(ZabbixDotNetSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Write(writer =>
        {
            writer.WriteStartObject();
            if (snapshot.Collected is { } collected) writer.WriteString("collected", Instant(collected));
            Instruments(writer, snapshot, []);
            writer.WriteEndObject();
        });
    }

    /// <summary>
    /// The JSON of <c>dotnet.app.get</c>: an array of the applications in the order given, each an object of its name,
    /// process id and runtime, when its values were collected, the runtime's limits it reached, and its instruments whose
    /// meter <paramref name="meters"/> names, as <see cref="Metrics"/> writes them: <c>[{"name", "pid", "runtime",
    /// "collected", "limits", "instruments"}]</c>. <c>collected</c> and <c>limits</c> are left out until there's one.
    /// </summary>
    /// <param name="applications">Each application, with its snapshot and its session's report.</param>
    /// <param name="meters">The meters whose instruments are written, as <c>MeterNames</c> names them; empty for every meter.</param>
    /// <returns>The JSON.</returns>
    public static string Applications(IReadOnlyList<(ZabbixDotNetApplication Application, ZabbixDotNetSnapshot Snapshot, ZabbixDotNetSessionReport Report)> applications, IReadOnlyList<string> meters)
    {
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentNullException.ThrowIfNull(meters);
        return Write(writer =>
        {
            writer.WriteStartArray();
            foreach ((ZabbixDotNetApplication application, ZabbixDotNetSnapshot snapshot, ZabbixDotNetSessionReport report) in applications)
            {
                writer.WriteStartObject();
                writer.WriteString("name", application.Name);
                writer.WriteNumber("pid", application.ProcessId);
                writer.WriteString("runtime", application.Info.RuntimeVersion);
                if (snapshot.Collected is { } collected) writer.WriteString("collected", Instant(collected));
                if (report.SeriesLimit || report.HistogramLimit)
                {
                    writer.WriteStartArray("limits");
                    if (report.SeriesLimit) writer.WriteStringValue("timeSeries");
                    if (report.HistogramLimit) writer.WriteStringValue("histograms");
                    writer.WriteEndArray();
                }
                Instruments(writer, snapshot, meters);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    /// <summary>The JSON of <c>dotnet.app.info</c>: the application's facts, its runtime's settings as read, and its session.</summary>
    /// <param name="application">The application.</param>
    /// <param name="settings">The options: the interval, and whether the command line is reported.</param>
    /// <returns>The JSON.</returns>
    public static string Info(ZabbixDotNetApplication application, ZabbixDotNetSettings settings)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(settings);
        ZabbixDotNetSessionReport report = application.Report();
        ZabbixDotNetProcessInfo info = application.Info;
        return Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("name", application.Name);
            writer.WriteNumber("pid", application.ProcessId);
            writer.WriteString("source", application.IsOwn ? "in-process" : "attach");
            if (application.ServiceName is { } service) writer.WriteString("serviceName", service);
            else writer.WriteNull("serviceName");
            writer.WriteString("entryAssembly", info.EntryAssembly);
            writer.WriteString("runtime", info.RuntimeVersion);
            writer.WriteString("os", info.OperatingSystem);
            writer.WriteString("architecture", info.Architecture);
            if (application.StartTime is { } started) writer.WriteString("startTime", Instant(started));
            int? processors = application.IsOwn ? Environment.ProcessorCount : report.ProcessorCount;
            if (processors is { } count) writer.WriteNumber("processorCount", count);
            if (application.IsOwn)
            {
                writer.WriteStartObject("gc");
                writer.WriteBoolean("server", GCSettings.IsServerGC);
                writer.WriteBoolean("concurrent", GCSettings.LatencyMode != GCLatencyMode.Batch);
                writer.WriteString("from", "runtime");
                writer.WriteEndObject();
            }
            else if (report.ServerGc is not null || report.ConcurrentGc is not null)
            {
                writer.WriteStartObject("gc");
                if (report.ServerGc is { } server) writer.WriteBoolean("server", server);
                if (report.ConcurrentGc is { } concurrent) writer.WriteBoolean("concurrent", concurrent);
                writer.WriteString("from", "configuration");
                writer.WriteEndObject();
            }
            writer.WriteStartObject("metrics");
            writer.WriteString("state", State(report.State));
            writer.WriteNumber("interval", (long)settings.Interval.TotalSeconds);
            string? from = application.IsOwn ? "listener" : report.From;
            if (from is not null) writer.WriteString("from", from);
            if (report.OtherInterval is { } other && ZabbixDotNetMeterEvents.Number(other) is { } seconds)
            {
                writer.WritePropertyName("otherInterval");
                WriteNumber(writer, seconds);
            }
            if (report.SeriesLimit || report.HistogramLimit)
            {
                writer.WriteStartArray("limits");
                if (report.SeriesLimit) writer.WriteStringValue("timeSeries");
                if (report.HistogramLimit) writer.WriteStringValue("histograms");
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
            if (settings.IncludeCommandLine) writer.WriteString("commandLine", info.CommandLine);
            writer.WriteEndObject();
        });
    }

    /// <summary>
    /// A value's text, in the JSON and as <c>dotnet.metric</c> answers it: a whole number as one (no exponent below 2^63), any
    /// other as the shortest invariant text that reads back.
    /// </summary>
    /// <param name="value">The value, finite.</param>
    /// <returns>The text; <see langword="null"/> for a value that isn't finite.</returns>
    public static string? Number(double? value)
    {
        if (value is not { } number || !double.IsFinite(number)) return null;
        return IsWhole(number) ? ((long)number).ToString(CultureInfo.InvariantCulture) : number.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>A state's word in <c>metrics.state</c>.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>idle</c>, <c>starting</c>, <c>collecting</c>, <c>shared</c> or <c>reconnecting</c>.</returns>
    public static string State(ZabbixDotNetMetricsState state) => state switch
    {
        ZabbixDotNetMetricsState.Starting => "starting",
        ZabbixDotNetMetricsState.Collecting => "collecting",
        ZabbixDotNetMetricsState.Shared => "shared",
        ZabbixDotNetMetricsState.Reconnecting => "reconnecting",
        _ => "idle",
    };

    // The "instruments" object: each instrument that has a series and whose meter one of the meters names (any, when none does).
    private static void Instruments(Utf8JsonWriter writer, ZabbixDotNetSnapshot snapshot, IReadOnlyList<string> meters)
    {
        writer.WriteStartObject("instruments");
        foreach (ZabbixDotNetInstrumentSnapshot instrument in snapshot.Instruments)
        {
            if (instrument.Series.Count == 0) continue;
            if (meters.Count > 0 && !meters.Any(meter => ZabbixDotNetNaming.MeterMatches(meter, instrument.Meter))) continue;
            writer.WriteStartObject(instrument.Name);
            writer.WriteString("meter", instrument.Meter);
            writer.WriteString("kind", ZabbixMeterNaming.KindName(instrument.Kind));
            writer.WriteString("unit", instrument.Unit);
            writer.WriteStartArray("series");
            foreach (ZabbixDotNetSeriesSnapshot series in instrument.Series) Series(writer, instrument, series);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    private static void Series(Utf8JsonWriter writer, ZabbixDotNetInstrumentSnapshot instrument, ZabbixDotNetSeriesSnapshot series)
    {
        writer.WriteStartObject();
        writer.WriteStartObject("tags");
        for (int i = 0; i < series.Names.Length; i++) writer.WriteString(series.Names[i], series.Parameters[i]);
        writer.WriteEndObject();
        if (series.Statistics is not { } statistics)
        {
            Member(writer, "value", series.Value);
            writer.WriteEndObject();
            return;
        }
        foreach ((ZabbixHistogramStatistics statistic, string suffix) in ZabbixMeterNaming.Statistics)
        {
            if (statistic == ZabbixHistogramStatistics.Buckets || (instrument.Gives & statistic) == 0) continue;
            Member(writer, suffix[1..], statistics.Of(statistic));
        }
        if ((instrument.Gives & ZabbixHistogramStatistics.Buckets) != 0 && statistics.Buckets is { } buckets && instrument.Bounds is { } bounds)
        {
            writer.WriteStartObject("buckets");
            for (int i = 0; i < buckets.Count; i++)
                writer.WriteNumber(ZabbixMeterNaming.Bound(i < bounds.Length ? bounds[i] : double.PositiveInfinity), buckets[i]);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    // A member with a value, left out without one.
    private static void Member(Utf8JsonWriter writer, string name, double? value)
    {
        if (value is not { } number || !double.IsFinite(number)) return;
        writer.WritePropertyName(name);
        WriteNumber(writer, number);
    }

    private static void WriteNumber(Utf8JsonWriter writer, double number)
    {
        if (IsWhole(number)) writer.WriteNumberValue((long)number);
        else writer.WriteNumberValue(number);
    }

    private static bool IsWhole(double number) => Math.Floor(number) == number && Math.Abs(number) < 9.2e18;

    private static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'", CultureInfo.InvariantCulture);

    private static string Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, s_writing)) write(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
