// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.DotNet;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The runtime's event counters before .NET 9 as the .NET 9 instruments (docs/adr/0016-dotnet-application-monitoring.md, "One
/// name on every runtime"): each counter's instrument, kind, unit, series and conversion, the GC's collections by generation
/// from one poll's three counts, increments summed whatever the cadence, and the counters with no instrument under their own
/// names; the meter's own instruments win over the counters.
/// </summary>
public sealed class DotNetCounterMapTests
{
    public static TheoryData<string, bool, double, string, string, string, string?, double> Rows => new()
    {
        { "working-set", false, 85.1968, "dotnet.process.memory.working_set", "updowncounter", "By", null, 85_196_800 },
        { "gc-committed", false, 12, "dotnet.gc.last_collection.memory.committed_size", "updowncounter", "By", null, 12_000_000 },
        { "gen-0-size", false, 1024, "dotnet.gc.last_collection.heap.size", "updowncounter", "By", "gen0", 1024 },
        { "gen-1-size", false, 2048, "dotnet.gc.last_collection.heap.size", "updowncounter", "By", "gen1", 2048 },
        { "gen-2-size", false, 4096, "dotnet.gc.last_collection.heap.size", "updowncounter", "By", "gen2", 4096 },
        { "loh-size", false, 8192, "dotnet.gc.last_collection.heap.size", "updowncounter", "By", "loh", 8192 },
        { "poh-size", false, 16, "dotnet.gc.last_collection.heap.size", "updowncounter", "By", "poh", 16 },
        { "alloc-rate", true, 4096, "dotnet.gc.heap.total_allocated", "counter", "By", null, 4096 },
        { "total-pause-time-by-gc", true, 250, "dotnet.gc.pause.time", "counter", "s", null, 0.25 },
        { "exception-count", true, 3, "dotnet.exceptions", "counter", "{exception}", "", 3 },
        { "monitor-lock-contention-count", true, 7, "dotnet.monitor.lock_contentions", "counter", "{contention}", null, 7 },
        { "threadpool-thread-count", false, 9, "dotnet.thread_pool.thread.count", "updowncounter", "{thread}", null, 9 },
        { "threadpool-queue-length", false, 2, "dotnet.thread_pool.queue.length", "updowncounter", "{work_item}", null, 2 },
        { "threadpool-completed-items-count", true, 40, "dotnet.thread_pool.work_item.count", "counter", "{work_item}", null, 40 },
        { "active-timer-count", false, 5, "dotnet.timer.count", "updowncounter", "{timer}", null, 5 },
        { "assembly-count", false, 61, "dotnet.assembly.count", "updowncounter", "{assembly}", null, 61 },
        { "il-bytes-jitted", false, 409600, "dotnet.jit.compiled_il.size", "counter", "By", null, 409600 },
        { "methods-jitted-count", false, 3000, "dotnet.jit.compiled_methods", "counter", "{method}", null, 3000 },
        { "time-in-jit", true, 1500, "dotnet.jit.compilation.time", "counter", "s", null, 1.5 },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void Each_counter_becomes_the_dotnet_9_instrument_that_measures_the_same(string counter, bool increment, double value, string instrument, string kind, string unit, string? tag, double expected)
    {
        ZabbixDotNetSnapshot snapshot = Counted(new ZabbixDotNetCounterSample(counter, increment, value, "x"));

        ZabbixDotNetInstrumentSnapshot mapped = snapshot.Find(instrument)!;
        Assert.Equal(("System.Runtime", kind, unit), (mapped.Meter, ZabbixMeterNaming.KindName(mapped.Kind), mapped.Unit));
        ZabbixDotNetSeriesSnapshot series = Assert.Single(mapped.Series);
        Assert.Equal(expected, series.Value);
        Assert.Equal(tag is null ? [] : [tag], series.Parameters);
        Assert.Null(snapshot.Find(counter));
    }

    [Fact]
    public void The_collections_by_generation_are_the_differences_of_one_poll_s_three_counts()
    {
        ZabbixDotNetSnapshot snapshot = Counted(Gc(10, 3, 1), Gc(5, 1, 0), [new ZabbixDotNetCounterSample("gen-0-gc-count", true, 100, "")]);

        ZabbixDotNetInstrumentSnapshot collections = snapshot.Find("dotnet.gc.collections")!;
        Assert.Equal(("counter", "{collection}"), (ZabbixMeterNaming.KindName(collections.Kind), collections.Unit));
        // gen0: (15 - 4), gen1: (4 - 1), gen2: 1; the last poll brought gen 0 alone, so the totals stay those of the one before.
        Assert.Equal([("gen0", 11.0), ("gen1", 3.0), ("gen2", 1.0)], collections.Series.Select(series => (series.Parameters[0], series.Value ?? -1)));
    }

    [Fact]
    public void Increments_add_up_whatever_the_cadence_and_a_polled_value_replaces_the_last()
    {
        ZabbixDotNetSnapshot snapshot = Counted(
            new ZabbixDotNetCounterSample("exception-count", true, 2, ""), new ZabbixDotNetCounterSample("exception-count", true, 0, ""),
            new ZabbixDotNetCounterSample("exception-count", true, 5, ""), new ZabbixDotNetCounterSample("threadpool-queue-length", false, 9, ""),
            new ZabbixDotNetCounterSample("threadpool-queue-length", false, 1, ""));

        Assert.Equal(7, snapshot.Find("dotnet.exceptions")!.Series[0].Value);
        Assert.Equal(1, snapshot.Find("dotnet.thread_pool.queue.length")!.Series[0].Value);
    }

    [Fact]
    public void A_counter_with_no_dotnet_9_instrument_keeps_its_own_name_and_unit()
    {
        ZabbixDotNetSnapshot snapshot = Counted(new ZabbixDotNetCounterSample("cpu-usage", false, 3.2, "%"), new ZabbixDotNetCounterSample("gen-0-gc-budget", false, 12, "MB"),
            new ZabbixDotNetCounterSample("time-in-gc", false, 1.5, "%"), new ZabbixDotNetCounterSample("future-sum", true, 4, ""));

        Assert.Equal(("gauge", "%", 3.2), Own(snapshot, "cpu-usage"));
        Assert.Equal(("gauge", "MB", 12.0), Own(snapshot, "gen-0-gc-budget"));
        Assert.Equal(("gauge", "%", 1.5), Own(snapshot, "time-in-gc"));
        Assert.Equal(("counter", "", 4.0), Own(snapshot, "future-sum"));
        Assert.Null(snapshot.Find("dotnet.process.cpu.time"));
    }

    [Fact]
    public void The_processor_count_the_runtime_logs_is_the_processor_instrument()
    {
        ZabbixDotNetSnapshot snapshot = Counted(new ZabbixDotNetProcessorCount(4));

        ZabbixDotNetInstrumentSnapshot cpus = snapshot.Find("dotnet.process.cpu.count")!;
        Assert.Equal(("updowncounter", "{cpu}", 4.0), (ZabbixMeterNaming.KindName(cpus.Kind), cpus.Unit, cpus.Series[0].Value ?? -1));
    }

    [Fact]
    public void The_meter_s_own_instrument_wins_over_the_counter_that_maps_to_it()
    {
        ZabbixDotNetSnapshot snapshot = Counted(new ZabbixDotNetCounterSample("threadpool-thread-count", false, 9, ""),
            new ZabbixDotNetCounterValue("System.Runtime", "dotnet.thread_pool.thread.count", "{thread}", "", 0, 11));

        ZabbixDotNetInstrumentSnapshot threads = snapshot.Find("dotnet.thread_pool.thread.count")!;
        Assert.Equal(("counter", 11.0), (ZabbixMeterNaming.KindName(threads.Kind), threads.Series[0].Value ?? -1));
    }

    [Fact]
    public void A_declared_order_places_a_mapped_series_tag_where_it_declares()
    {
        ZabbixDotNetSettings settings = DotNetTesting.Settings(options => options.Meters.Instruments["dotnet.gc.last_collection.heap.size"] = new ZabbixInstrumentOptions { Tags = { "pool", "gc.heap.generation" } });
        var measures = new ZabbixDotNetMeasures("app", settings, new FakeTimeProvider(), ZabbixDotNetSessionPlan.For(8, settings, false));

        measures.Apply(new ZabbixDotNetIntervalClosed());
        measures.Apply(new ZabbixDotNetCounterSample("loh-size", false, 64, "B"));

        Assert.Equal(["", "loh"], Assert.Single(measures.Snapshot().Find("dotnet.gc.last_collection.heap.size")!.Series).Parameters);
    }

    private static ZabbixDotNetSnapshot Counted(params ZabbixDotNetEvent[] events) => Counted([.. events], [], []);

    private static ZabbixDotNetSnapshot Counted(ZabbixDotNetEvent[] first, ZabbixDotNetEvent[] second, ZabbixDotNetEvent[] third)
    {
        ZabbixDotNetSettings settings = DotNetTesting.Settings();
        var measures = new ZabbixDotNetMeasures("app", settings, new FakeTimeProvider(), ZabbixDotNetSessionPlan.For(8, settings, false));
        measures.Apply(new ZabbixDotNetIntervalClosed());
        foreach (ZabbixDotNetEvent value in first.Concat(second).Concat(third)) measures.Apply(value);
        if (!first.Concat(second).Concat(third).OfType<ZabbixDotNetCounterSample>().Any()) measures.Apply(new ZabbixDotNetCounterSample("cpu-usage", false, 0, "%"));
        return measures.Snapshot();
    }

    private static ZabbixDotNetEvent[] Gc(double gen0, double gen1, double gen2) =>
    [
        new ZabbixDotNetCounterSample("gen-0-gc-count", true, gen0, ""), new ZabbixDotNetCounterSample("gen-1-gc-count", true, gen1, ""),
        new ZabbixDotNetCounterSample("gen-2-gc-count", true, gen2, ""),
    ];

    private static (string Kind, string Unit, double Value) Own(ZabbixDotNetSnapshot snapshot, string name)
    {
        ZabbixDotNetInstrumentSnapshot instrument = snapshot.Find(name)!;
        return (ZabbixMeterNaming.KindName(instrument.Kind), instrument.Unit, instrument.Series[0].Value ?? -1);
    }
}
