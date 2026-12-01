// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Runtime.Versioning;
using System.Text.Json;
using PerfCounters;

namespace Community.Zabbix.Tests;

/// <summary>
/// The PerfCounters sample (samples/PerfCounters) on Windows' own counters. Its types can't be made elsewhere, and the
/// build's platform analyzer holds its program's check, so it has no test on the other systems.
/// </summary>
public sealed class SamplePerfCountersTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Windows_discovers_the_processors_and_answers_every_counter_of_each()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Performance counters are Windows'.");
        var items = new CounterItems(TimeProvider.System);

        ZabbixAgentAnswer discovery = await items.GetValueAsync(ZabbixItemKey.Parse("win.perf.discovery[Processor]"), Cancel);
        // The category's first read takes its second sample a second later, for the rates.
        ZabbixAgentAnswer counters = await items.GetValueAsync(ZabbixItemKey.Parse("win.perf.get[Processor]"), Cancel);
        ZabbixAgentAnswer missing = await items.GetValueAsync(ZabbixItemKey.Parse("win.perf.get[zbx-no-such-category]"), Cancel);

        Assert.Contains(ZabbixDiscovery.Parse(discovery.Value!), row => row["{#INSTANCE}"] == "_Total");
        using JsonDocument document = JsonDocument.Parse(counters.Value!);
        Assert.True(document.RootElement.GetProperty("_Total").GetProperty("% Processor Time").GetDouble() >= 0);
        Assert.Equal("No performance counter category is named zbx-no-such-category.", missing.Error);
    }
}
