// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.Versioning;
using System.Text.Json;
using WmiQueries;

namespace Community.Zabbix.Tests;

/// <summary>
/// The WmiQueries sample (samples/WmiQueries). Its provider on every system, with rows of the test's: the shipped queries
/// load, a key names a query and never carries WQL, WMI's types become JSON's, and a property becomes a macro. WMI itself
/// on Windows, and another machine when the environment names one.
/// </summary>
public sealed class SampleWmiQueriesTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static WmiSettings Shipped { get; } = WmiSettings.Load(Path.Combine(AppContext.BaseDirectory, "queries.json"));

    [Theory]
    [InlineData(null, "127.0.0.1")]
    [InlineData("10.0.0.10", "10.0.0.10")]
    [InlineData("fd00::10", "fd00::10")]
    [InlineData("zbx-server-01", "zbx-server-01")]
    public async Task The_program_s_agent_builds_for_the_server_s_address_or_name_and_for_this_machine_without_one(string? server, string peer)
    {
        // Program.cs's chain, built and never run, so nothing listens: ZABBIX_SERVER is the one peer. WMI is Windows' own, so
        // elsewhere, where the program stops before the chain, a reader of the test's stands in for it.
        Func<WmiQuery, IReadOnlyList<WmiRow>> read = OperatingSystem.IsWindows() ? WmiReader.For(Shipped) : _ => [];
        await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder("iis-01")
            .AllowServer(server)
            .AddItems(new WmiItems(Shipped, read))
            .Build();

        Assert.Equal([peer], agent.Options.AllowedPeers);
    }

    [Fact]
    public void What_the_file_leaves_out_keeps_its_default()
    {
        WmiSettings settings = JsonSerializer.Deserialize("{}", WmiJson.Default.WmiSettings)!;

        Assert.Equal(".", settings.Machine);
        Assert.Equal(TimeSpan.FromSeconds(2), settings.Timeout);
        Assert.Empty(settings.Queries);
    }

    [Fact]
    public void The_sample_s_queries_load_with_their_namespaces()
    {
        Assert.Equal(".", Shipped.Machine);
        Assert.Equal(TimeSpan.FromSeconds(2), Shipped.Timeout);
        Assert.Equal(["dnsRecords", "dnsZones", "iisPools", "os"], Shipped.Queries.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(@"root\cimv2", Shipped.Queries["os"].Namespace);
        Assert.Equal(@"root\MicrosoftDNS", Shipped.Queries["dnsZones"].Namespace);
    }

    [Theory]
    [InlineData("Caption", "{#CAPTION}")]
    [InlineData("CommandLine", "{#COMMANDLINE}")]
    [InlineData("IPAddress", "{#IPADDRESS}")]
    [InlineData("Some-Name", "{#SOME_NAME}")]
    public void A_property_s_macro_is_its_name_in_upper_case(string property, string macro)
        => Assert.Equal(macro, WmiItems.Macro(property));

    [Theory]
    [InlineData("win.wmi.get[nosuch]", "No query is named nosuch. queries.json names dnsRecords, dnsZones, iisPools, os.")]
    [InlineData("win.wmi.discovery[SELECT * FROM Win32_Process]", "No query is named SELECT * FROM Win32_Process. queries.json names dnsRecords, dnsZones, iisPools, os.")]
    [InlineData("win.wmi.get", "The key takes the name of a query in queries.json: win.wmi.get[os].")]
    [InlineData("win.wmi.get[os,extra]", "The key takes the name of a query in queries.json: win.wmi.get[os].")]
    public async Task A_key_names_a_query_and_never_runs_one_of_its_own(string key, string error)
    {
        int reads = 0;
        var items = new WmiItems(Shipped, _ =>
        {
            Interlocked.Increment(ref reads);
            return [];
        });

        ZabbixAgentAnswer answer = await items.GetValueAsync(ZabbixItemKey.Parse(key), Cancel);

        Assert.Equal(error, answer.Error);
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task A_query_s_rows_become_json_of_their_types_and_discovery_rows()
    {
        WmiQuery? asked = null;
        WmiRow[] rows =
        [
            new([new("ProcessId", 4012u), new("CommandLine", "w3wp.exe -ap \"orders\""), new("WorkingSetSize", 104857600UL), new("Running", true)]),
            new([new("ProcessId", 5120u), new("CommandLine", null), new("Load", 0.5d), new("Ports", new ushort[] { 80, 443 })]),
        ];
        var items = new WmiItems(Shipped, query =>
        {
            asked = query;
            return rows;
        });

        ZabbixAgentAnswer json = await items.GetValueAsync(ZabbixItemKey.Parse("win.wmi.get[iisPools]"), Cancel);
        ZabbixAgentAnswer discovery = await items.GetValueAsync(ZabbixItemKey.Parse("win.wmi.discovery[iisPools]"), Cancel);

        Assert.Same(Shipped.Queries["iisPools"], asked);
        using JsonDocument document = JsonDocument.Parse(json.Value!);
        JsonElement[] objects = [.. document.RootElement.EnumerateArray()];
        Assert.Equal((4012u, "w3wp.exe -ap \"orders\"", 104857600UL, true), (objects[0].GetProperty("ProcessId").GetUInt32(),
            objects[0].GetProperty("CommandLine").GetString(), objects[0].GetProperty("WorkingSetSize").GetUInt64(), objects[0].GetProperty("Running").GetBoolean()));
        Assert.Equal((JsonValueKind.Null, 0.5, "[80,443]"), (objects[1].GetProperty("CommandLine").ValueKind, objects[1].GetProperty("Load").GetDouble(),
            objects[1].GetProperty("Ports").GetRawText()));
        IReadOnlyDictionary<string, string>[] parsed = [.. ZabbixDiscovery.Parse(discovery.Value!)];
        Assert.Equal("4012", parsed[0]["{#PROCESSID}"]);
        Assert.Equal("w3wp.exe -ap \"orders\"", parsed[0]["{#COMMANDLINE}"]);
        Assert.Equal("True", parsed[0]["{#RUNNING}"]);
        Assert.Equal(string.Empty, parsed[1]["{#COMMANDLINE}"]);
        Assert.Equal("80,443", parsed[1]["{#PORTS}"]);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Windows_answers_the_os_query_with_one_row()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "WMI is Windows'.");
        var items = new WmiItems(Shipped, WmiReader.For(Shipped));

        ZabbixAgentAnswer json = await items.GetValueAsync(ZabbixItemKey.Parse("win.wmi.get[os]"), Cancel);
        ZabbixAgentAnswer discovery = await items.GetValueAsync(ZabbixItemKey.Parse("win.wmi.discovery[os]"), Cancel);

        using JsonDocument document = JsonDocument.Parse(json.Value!);
        JsonElement os = Assert.Single(document.RootElement.EnumerateArray());
        Assert.StartsWith("Microsoft Windows", os.GetProperty("Caption").GetString(), StringComparison.Ordinal);
        Assert.StartsWith("Microsoft Windows", Assert.Single(ZabbixDiscovery.Parse(discovery.Value!))["{#CAPTION}"], StringComparison.Ordinal);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Another_machine_the_environment_names_answers_the_os_query()
    {
        string? machine = Environment.GetEnvironmentVariable("ZABBIX_TEST_WMI_MACHINE");
        Assert.SkipUnless(OperatingSystem.IsWindows() && machine is { Length: > 0 },
            "Set ZABBIX_TEST_WMI_MACHINE to a machine this account, or ZABBIX_WMI_USER, may query over DCOM, on Windows (docs/TESTING.md).");
        WmiSettings remote = Shipped with { Machine = machine! };

        ZabbixAgentAnswer json = await new WmiItems(remote, WmiReader.For(remote)).GetValueAsync(ZabbixItemKey.Parse("win.wmi.get[os]"), Cancel);

        using JsonDocument document = JsonDocument.Parse(json.Value!);
        Assert.Single(document.RootElement.EnumerateArray());
    }
}
