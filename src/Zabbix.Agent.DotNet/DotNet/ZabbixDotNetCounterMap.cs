// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using Community.Zabbix.Hosting;

namespace Community.Zabbix.DotNet;

/// <summary>
/// The runtime's event counters before .NET 9, as the .NET 9 instruments of the <c>System.Runtime</c> meter that measure the
/// same thing (docs/adr/0016-dotnet-application-monitoring.md, "One name on every runtime"): a template written for the
/// meter's names reads every runtime. Each row names the counter, the instrument, the series' tag, and the conversion; a
/// counter with no such instrument keeps its own name and unit, as a gauge.
/// </summary>
/// <remarks>
/// <para>The kinds and units are the instruments' (Learn, "Runtime metrics"; dotnet/runtime, <c>RuntimeMetrics.cs</c>). A
/// <c>Sum</c> counter (an <c>IncrementingPollingCounter</c>) reports its increment since the last poll, and its value here is
/// the running total of those since the session began; a <c>Mean</c> counter (a <c>PollingCounter</c>) is the value it
/// polled. <c>MB</c> is the runtime's <c>/ 1_000_000</c>, so it multiplies back to bytes; <c>ms</c> divides to seconds.</para>
/// <para>The GC's collections by generation come from the three cumulative counts of one poll: <c>gen0</c> is the
/// collections that reached generation 0 and no higher, as the instrument counts them, the count of generation 0 less that of
/// generation 1.</para>
/// </remarks>
internal static class ZabbixDotNetCounterMap
{
    /// <summary>The counters of the three generations' collections, which map together.</summary>
    public static readonly FrozenSet<string> CollectionCounters = FrozenSet.ToFrozenSet(["gen-0-gc-count", "gen-1-gc-count", "gen-2-gc-count"], StringComparer.Ordinal);

    /// <summary>Every counter with a .NET 9 instrument, but the three collection counts.</summary>
    public static readonly FrozenDictionary<string, ZabbixDotNetCounterRow> Rows = new Dictionary<string, ZabbixDotNetCounterRow>(StringComparer.Ordinal)
    {
        ["working-set"] = new("dotnet.process.memory.working_set", ZabbixInstrumentKind.UpDownCounter, "By", Tag: null, Scale: 1_000_000, Round: true),
        ["gc-committed"] = new("dotnet.gc.last_collection.memory.committed_size", ZabbixInstrumentKind.UpDownCounter, "By", Tag: null, Scale: 1_000_000, Round: true),
        ["gen-0-size"] = new("dotnet.gc.last_collection.heap.size", ZabbixInstrumentKind.UpDownCounter, "By", Tag: "gen0"),
        ["gen-1-size"] = new("dotnet.gc.last_collection.heap.size", ZabbixInstrumentKind.UpDownCounter, "By", Tag: "gen1"),
        ["gen-2-size"] = new("dotnet.gc.last_collection.heap.size", ZabbixInstrumentKind.UpDownCounter, "By", Tag: "gen2"),
        ["loh-size"] = new("dotnet.gc.last_collection.heap.size", ZabbixInstrumentKind.UpDownCounter, "By", Tag: "loh"),
        ["poh-size"] = new("dotnet.gc.last_collection.heap.size", ZabbixInstrumentKind.UpDownCounter, "By", Tag: "poh"),
        ["alloc-rate"] = new("dotnet.gc.heap.total_allocated", ZabbixInstrumentKind.Counter, "By", Tag: null),
        ["total-pause-time-by-gc"] = new("dotnet.gc.pause.time", ZabbixInstrumentKind.Counter, "s", Tag: null, Scale: 0.001),
        ["exception-count"] = new("dotnet.exceptions", ZabbixInstrumentKind.Counter, "{exception}", Tag: string.Empty),
        ["monitor-lock-contention-count"] = new("dotnet.monitor.lock_contentions", ZabbixInstrumentKind.Counter, "{contention}", Tag: null),
        ["threadpool-thread-count"] = new("dotnet.thread_pool.thread.count", ZabbixInstrumentKind.UpDownCounter, "{thread}", Tag: null),
        ["threadpool-queue-length"] = new("dotnet.thread_pool.queue.length", ZabbixInstrumentKind.UpDownCounter, "{work_item}", Tag: null),
        ["threadpool-completed-items-count"] = new("dotnet.thread_pool.work_item.count", ZabbixInstrumentKind.Counter, "{work_item}", Tag: null),
        ["active-timer-count"] = new("dotnet.timer.count", ZabbixInstrumentKind.UpDownCounter, "{timer}", Tag: null),
        ["assembly-count"] = new("dotnet.assembly.count", ZabbixInstrumentKind.UpDownCounter, "{assembly}", Tag: null),
        ["il-bytes-jitted"] = new("dotnet.jit.compiled_il.size", ZabbixInstrumentKind.Counter, "By", Tag: null),
        ["methods-jitted-count"] = new("dotnet.jit.compiled_methods", ZabbixInstrumentKind.Counter, "{method}", Tag: null),
        ["time-in-jit"] = new("dotnet.jit.compilation.time", ZabbixInstrumentKind.Counter, "s", Tag: null, Scale: 0.001),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The instrument of the GC's collections, whose series are the generations.</summary>
    public const string CollectionsInstrument = "dotnet.gc.collections";

    /// <summary>The instrument of the processor count, which the runtime logs once rather than as a counter.</summary>
    public const string ProcessorCountInstrument = "dotnet.process.cpu.count";

    /// <summary>The tag of the GC's generation, on the collections and the heap sizes.</summary>
    public const string GenerationTag = "gc.heap.generation";

    /// <summary>The tag of an exception's type, which a counter can't give: its series is the empty type.</summary>
    public const string ErrorTypeTag = "error.type";
}

/// <summary>One counter's instrument: its name, kind and unit, its series' tag value, and the conversion.</summary>
/// <param name="Instrument">The .NET 9 instrument.</param>
/// <param name="Kind">The instrument's documented kind.</param>
/// <param name="Unit">The instrument's unit (UCUM).</param>
/// <param name="Tag">The series' one tag value (the generation, or the empty error type); <see langword="null"/> for an instrument without tags.</param>
/// <param name="Scale">What the counter's value is multiplied by: 1 000 000 from <c>MB</c>, 0.001 from <c>ms</c>.</param>
/// <param name="Round">Whether the converted value is rounded to a whole number, as bytes are.</param>
internal sealed record ZabbixDotNetCounterRow(string Instrument, ZabbixInstrumentKind Kind, string Unit, string? Tag, double Scale = 1, bool Round = false)
{
    /// <summary>The tag the row's value is under: the generation, or the exception's type.</summary>
    public string? TagName => Tag is null ? null : Instrument == ZabbixDotNetCounterMap.CollectionsInstrument || Instrument == "dotnet.gc.last_collection.heap.size" ? ZabbixDotNetCounterMap.GenerationTag : ZabbixDotNetCounterMap.ErrorTypeTag;

    /// <summary>A counter's value as the instrument reads.</summary>
    /// <param name="value">The counter's value, or its running total.</param>
    /// <returns>The instrument's value.</returns>
    public double Convert(double value)
    {
        double converted = value * Scale;
        return Round ? Math.Round(converted, MidpointRounding.AwayFromZero) : converted;
    }
}
