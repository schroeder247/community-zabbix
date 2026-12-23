// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.Versioning;
using System.Text.Json;
using PerfCounters;

namespace Community.Zabbix.Tests;

/// <summary>
/// The PerfCounters sample (samples/PerfCounters): its program's agent on every system, and Windows' own counters. Its
/// counters can't be made elsewhere, and the build's platform analyzer holds its program's check, so off Windows the agent
/// is built without them.
/// </summary>
public sealed class SamplePerfCountersTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, "127.0.0.1")]
    [InlineData("10.0.0.10", "10.0.0.10")]
    [InlineData("fd00::10", "fd00::10")]
    [InlineData("zbx-server-01", "zbx-server-01")]
    public async Task The_program_s_agent_builds_for_the_server_s_address_or_name_and_for_this_machine_without_one(string? server, string peer)
    {
        // Program.cs's chain, built and never run, so nothing listens: ZABBIX_SERVER is the one peer. Off Windows, where the
        // program stops before the chain, it has no counters.
        ZabbixPassiveAgentBuilder builder = ZabbixPassiveAgent.CreateBuilder("perf-01").AllowServer(server);
        if (OperatingSystem.IsWindows()) builder.AddItems(new CounterItems(TimeProvider.System));
        await using ZabbixPassiveAgent agent = builder.Build();

        Assert.Equal([peer], agent.Options.AllowedPeers);
    }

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
