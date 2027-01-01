// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.DotNet;

/// <summary>
/// Reads an application's session events into the package's own (<see cref="ZabbixDotNetEvent"/>): the runtime's event
/// counters and its one-shot events from the <c>System.Runtime</c> event source, and the metrics event source's payloads by
/// event name and version. Written in the package's own code after dotnet/diagnostics' parsing
/// (<c>src/Microsoft.Diagnostics.Monitoring.EventPipe/Counters/TraceEventExtensions.cs</c>, MIT): the same events, the
/// same payload positions per version, the same session and client checks, and the same invariant number parsing.
/// </summary>
/// <remarks>
/// The metrics event source's payloads, by version (dotnet/runtime, <c>MetricsEventSource.cs</c>): every value event starts
/// with the session id, the meter, its version, the instrument, its unit and the series' tags; a counter adds its rate and,
/// from version 1 (.NET 8), its value; a histogram adds its quantiles and from version 1 its count and sum; version 2 (.NET 9)
/// appends the instrument's id, which the agent doesn't need. A shared session's events reach every tool that shares it, so
/// a value event is kept only for a meter the agent asked for.
/// </remarks>
internal static class ZabbixDotNetMeterEvents
{
    /// <summary>The runtime's event source: its event counters before .NET 9, its one-shot switches and processor count.</summary>
    public const string RuntimeProvider = "System.Runtime";

    /// <summary>The metrics event source, which aggregates a process's meters for out-of-process tools.</summary>
    public const string MetricsProvider = "System.Diagnostics.Metrics";

    /// <summary>The session id every tool sends to share the metrics event source's one aggregation, from .NET 8.</summary>
    public const string SharedSessionId = "SHARED";

    /// <summary>The metrics event source's <c>CollectionStop</c>, which closes an interval: event 3 in every version.</summary>
    public const int CollectionStopId = 3;

    /// <summary>The GC's switch for the server GC.</summary>
    public const string ServerGcSwitch = "System.GC.Server";

    /// <summary>The GC's switch for the concurrent (background) GC.</summary>
    public const string ConcurrentGcSwitch = "System.GC.Concurrent";

    /// <summary>Reads one event of the session; <see langword="null"/> for one the agent doesn't keep.</summary>
    /// <param name="raw">The event.</param>
    /// <param name="session">The agent's session: its ids and the meters it reads.</param>
    /// <returns>The event, or <see langword="null"/>.</returns>
    public static ZabbixDotNetEvent? Read(ZabbixDotNetRawEvent raw, ZabbixDotNetSessionFilter session)
    {
        if (string.Equals(raw.Provider, RuntimeProvider, StringComparison.Ordinal)) return ReadRuntime(raw);
        if (!string.Equals(raw.Provider, MetricsProvider, StringComparison.Ordinal)) return null;
        IReadOnlyList<object?> p = raw.Payload;
        switch (raw.Name)
        {
            case "MultipleSessionsNotSupportedError":
                // The running session's id: when it's another's, the agent's session is the one refused.
                return Text(p, 0) is { } running && !string.Equals(running, session.Session, StringComparison.Ordinal) ? new ZabbixDotNetSessionRefused(false, null, null, null) : null;
            case "MultipleSessionsConfiguredIncorrectlyError":
                // The refused client's id, then the running session's settings beside the refused client's.
                return session.ClientId is { } client && string.Equals(Text(p, 0), client, StringComparison.Ordinal)
                    ? new ZabbixDotNetSessionRefused(true, Interval: Text(p, 5), MaxHistograms: Text(p, 1), MaxTimeSeries: Text(p, 3))
                    : null;
        }
        if (!string.Equals(Text(p, 0), session.Session, StringComparison.Ordinal)) return null;
        // CollectionStop is a Stop event: TraceEvent names it by its task and opcode, so its id names it.
        if (raw.Id == CollectionStopId) return new ZabbixDotNetIntervalClosed();
        switch (raw.Name)
        {
            case "TimeSeriesLimitReached": return new ZabbixDotNetLimitReached(Histograms: false);
            case "HistogramLimitReached": return new ZabbixDotNetLimitReached(Histograms: true);
            case "Error":
            case "ObservableInstrumentCallbackError": return new ZabbixDotNetTargetError(Text(p, 1) ?? string.Empty);
        }
        string? meter = Text(p, 1);
        string? instrument = Text(p, 3);
        if (meter is null || instrument is null || !session.Reads(meter)) return null;
        switch (raw.Name)
        {
            case "BeginInstrumentReporting":
                return new ZabbixDotNetInstrumentBegun(meter, instrument, Text(p, 4) ?? string.Empty, Text(p, 5) ?? string.Empty);
            case "CounterRateValuePublished":
                return new ZabbixDotNetCounterValue(meter, instrument, Text(p, 4) ?? string.Empty, Text(p, 5) ?? string.Empty, Number(Text(p, 6)),
                    raw.Version >= 1 ? Number(Text(p, 7)) : null);
            case "UpDownCounterRateValuePublished":
                // Version 1 added the value; before .NET 8 up-down counters aren't aggregated out of process at all.
                return raw.Version >= 1 ? new ZabbixDotNetUpDownValue(meter, instrument, Text(p, 4) ?? string.Empty, Text(p, 5) ?? string.Empty, Number(Text(p, 7))) : null;
            case "GaugeValuePublished":
                return new ZabbixDotNetGaugeValue(meter, instrument, Text(p, 4) ?? string.Empty, Text(p, 5) ?? string.Empty, Number(Text(p, 6)));
            case "HistogramValuePublished":
                (double? p50, double? p95, double? p99) = Quantiles(Text(p, 6) ?? string.Empty);
                return new ZabbixDotNetHistogramValue(meter, instrument, Text(p, 4) ?? string.Empty, Text(p, 5) ?? string.Empty, p50, p95, p99,
                    raw.Version >= 1 ? Integer(At(p, 7)) : null, raw.Version >= 1 ? Real(At(p, 8)) : null);
            default:
                return null;
        }
    }

    /// <summary>
    /// The runtime's quantiles as the metrics event source writes them, <c>0.5=…;0.95=…;0.99=…</c>; an interval without
    /// measurements writes none.
    /// </summary>
    /// <param name="text">The quantiles' text.</param>
    /// <returns>The median, the 95th and the 99th percentile, each <see langword="null"/> when absent.</returns>
    internal static (double? P50, double? P95, double? P99) Quantiles(string text)
    {
        double? p50 = null, p95 = null, p99 = null;
        foreach (string part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0 || Number(part[..equals]) is not { } quantile || Number(part[(equals + 1)..]) is not { } value) continue;
            if (quantile == 0.5) p50 = value;
            else if (quantile == 0.95) p95 = value;
            else if (quantile == 0.99) p99 = value;
        }
        return (p50, p95, p99);
    }

    /// <summary>A number the runtime wrote in the invariant culture; <see langword="null"/> for empty or non-finite text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The number, or <see langword="null"/>.</returns>
    internal static double? Number(string? text)
        => double.TryParse(text, NumberStyles.Number | NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    // System.Runtime: its event counters' payloads, its AppContext switches (event 1) and its processor count (event 2).
    private static ZabbixDotNetEvent? ReadRuntime(ZabbixDotNetRawEvent raw)
    {
        if (string.Equals(raw.Name, "EventCounters", StringComparison.Ordinal))
            return At(raw.Payload, 0) is IDictionary<string, object?> fields ? Counter(fields) : null;
        if (raw.Id == 1 && Text(raw.Payload, 0) is { } name && (name == ServerGcSwitch || name == ConcurrentGcSwitch) && Integer(At(raw.Payload, 1)) is { } on)
            return new ZabbixDotNetAppContextSwitch(name, on != 0);
        if (raw.Id == 2 && Integer(At(raw.Payload, 0)) is { } count) return new ZabbixDotNetProcessorCount((int)count);
        return null;
    }

    // An event counter's payload: a polling counter's Mean, or an incrementing counter's Increment (CounterType Sum).
    private static ZabbixDotNetCounterSample? Counter(IDictionary<string, object?> fields)
    {
        if (!fields.TryGetValue("Name", out object? name) || name is not string counter || counter.Length == 0) return null;
        string units = fields.TryGetValue("DisplayUnits", out object? display) ? display as string ?? string.Empty : string.Empty;
        bool sum = fields.TryGetValue("CounterType", out object? type) && string.Equals(type as string, "Sum", StringComparison.Ordinal);
        if (!fields.TryGetValue(sum ? "Increment" : "Mean", out object? reading) || Real(reading) is not { } value) return null;
        return new ZabbixDotNetCounterSample(counter, sum, value, units);
    }

    private static object? At(IReadOnlyList<object?> payload, int index) => index < payload.Count ? payload[index] : null;

    private static string? Text(IReadOnlyList<object?> payload, int index) => At(payload, index) as string;

    private static long? Integer(object? value) => value switch
    {
        int number => number,
        long number => number,
        uint number => number,
        short number => number,
        byte number => number,
        _ => null,
    };

    private static double? Real(object? value) => value switch
    {
        double number when double.IsFinite(number) => number,
        float number when float.IsFinite(number) => number,
        int number => number,
        long number => number,
        _ => null,
    };
}

/// <summary>
/// What tells the agent's own events from another tool's in a session: its session id (<c>SHARED</c> from .NET 8, its own
/// before), its client id in a shared session, and the meters it asked for.
/// </summary>
/// <param name="Session">The session id the agent sent.</param>
/// <param name="ClientId">The client id the agent sent to a shared session; <see langword="null"/> before .NET 8.</param>
/// <param name="Meters">The meters the agent reads: names, or prefixes ending with <c>*</c>.</param>
internal sealed record ZabbixDotNetSessionFilter(string Session, string? ClientId, IReadOnlyList<string> Meters)
{
    /// <summary>Whether a value event of <paramref name="meter"/> is one the agent asked for.</summary>
    /// <param name="meter">The meter's name.</param>
    /// <returns>Whether to keep it.</returns>
    public bool Reads(string meter)
    {
        foreach (string spec in Meters)
            if (ZabbixDotNetNaming.MeterMatches(spec, meter)) return true;
        return false;
    }
}
