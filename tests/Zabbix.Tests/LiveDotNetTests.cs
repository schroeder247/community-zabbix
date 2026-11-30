// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Community.Zabbix.DotNet;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix.Tests;

/// <summary>
/// The JSON of <c>dotnet.app.metrics</c> against every live server, as a template reads it: an active agent answers a
/// discovery rule on <c>dotnet.app.discovery</c> for its own process, and dependent item prototypes of
/// <c>dotnet.app.metrics[{#DOTNET.APP}]</c> take their values with the JSONPaths a template uses: bracketed instrument and tag
/// names, <c>@.tags[…]</c> filters, a filter on a substituted macro inside double quotes, <c>sum()</c> and <c>first()</c>, and
/// a path that finds nothing discarded by "Custom on fail", which leaves its item supported.
/// </summary>
public sealed class LiveDotNetTests
{
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_template_s_dependent_items_read_the_agent_s_own_metrics_with_their_JSONPaths(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "dotnet-apps");
        string meterName = scope.Name("meter");
        string application = ZabbixDotNetApplicationItems.OwnProcess("zbx", NullLogger.Instance).Name;
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "dotnet-apps", []);
        ulong rule = (await scope.Server.RpcJsonAsync("discoveryrule.create", string.Create(CultureInfo.InvariantCulture,
            $$"""{"hostid":"{{host.HostId}}","name":"{{scope.Name("rule")}}","key_":"dotnet.app.discovery","type":{{(int)ZabbixItemType.ZabbixActive}},"delay":"1s"}"""))).IdOf("itemids");
        ulong master = (await scope.Server.RpcJsonAsync("itemprototype.create", string.Create(CultureInfo.InvariantCulture,
            $$"""{"hostid":"{{host.HostId}}","ruleid":"{{rule}}","name":"{#DOTNET.APP}: metrics","key_":"dotnet.app.metrics[{#DOTNET.APP}]","type":{{(int)ZabbixItemType.ZabbixActive}},"value_type":{{(int)ZabbixItemValueType.Text}},"delay":"1s"}"""))).IdOf("itemids");
        await DependentAsync(scope, host, rule, master, "zbxtest.dotnet.ws", ZabbixItemValueType.Unsigned, "$.instruments['dotnet.process.memory.working_set'].series[0].value");
        await DependentAsync(scope, host, rule, master, "zbxtest.dotnet.gen0", ZabbixItemValueType.Unsigned,
            """$.instruments['dotnet.gc.collections'].series[?(@.tags['gc.heap.generation'] == "gen0")].value.first()""");
        await DependentAsync(scope, host, rule, master, "zbxtest.dotnet.gcs", ZabbixItemValueType.Float, "$.instruments['dotnet.gc.collections'].series[*].value.sum()");
        await DependentAsync(scope, host, rule, master, "zbxtest.dotnet.sold", ZabbixItemValueType.Unsigned,
            """$.instruments['zbxtest.dotnet.sold'].series[?(@.tags['colour'] == "dark,blue" && @.tags['app'] == "{#DOTNET.APP}")].value.first()""");
        await DependentAsync(scope, host, rule, master, "zbxtest.dotnet.none", ZabbixItemValueType.Float, "$.instruments['zbxtest.dotnet.none'].series[0].value");

        // An observable counter: the agent starts listening to its own process when the metrics are first asked for, and a
        // callback says its total whenever an interval closes, so no measurement falls before the listener.
        using Meter meter = new(meterName);
        meter.CreateObservableCounter("zbxtest.dotnet.sold",
            () => new Measurement<long>(3, new KeyValuePair<string, object?>("colour", "dark,blue"), new KeyValuePair<string, object?>("app", application)));
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("zbx")
            .AddServer(new DnsEndPoint(trapper.Host, trapper.Port))
            .AddDotNetApplications(application)
            .ConfigureDotNetApplications(dotnet =>
            {
                dotnet.MeterNames.Add(meterName);
                dotnet.Meters.Interval = TimeSpan.FromSeconds(1);
            })
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.RefreshInterval = TimeSpan.FromSeconds(2);
                o.HeartbeatInterval = TimeSpan.Zero;
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            }));
        try
        {
            IReadOnlyList<ZabbixHistoryRecord> workingSet = await LiveFixtures.HistoryAsync(scope.Server, await DiscoveredAsync(scope, host, "zbxtest.dotnet.ws", ZabbixItemValueType.Unsigned), 1);
            IReadOnlyList<ZabbixHistoryRecord> gen0 = await LiveFixtures.HistoryAsync(scope.Server, await DiscoveredAsync(scope, host, "zbxtest.dotnet.gen0", ZabbixItemValueType.Unsigned), 1);
            IReadOnlyList<ZabbixHistoryRecord> collections = await LiveFixtures.HistoryAsync(scope.Server, await DiscoveredAsync(scope, host, "zbxtest.dotnet.gcs", ZabbixItemValueType.Float), 1);
            LiveFixtures.LiveItem soldItem = await DiscoveredAsync(scope, host, "zbxtest.dotnet.sold", ZabbixItemValueType.Unsigned);
            IReadOnlyList<ZabbixHistoryRecord> soldValues = await LiveFixtures.HistoryAsync(scope.Server, soldItem, 2);
            LiveFixtures.LiveItem none = await DiscoveredAsync(scope, host, "zbxtest.dotnet.none", ZabbixItemValueType.Float);
            JsonElement noneState = (await scope.Server.RpcAsync("item.get", new { itemids = new[] { none.ItemId }, output = new[] { "state", "error" } }))[0];
            IReadOnlyList<ZabbixHistoryRecord> noneValues = await scope.Server.History.GetAsync(new ZabbixHistoryGetParameters { ValueType = none.Type, ItemIds = [none.ItemId] }, TestContext.Current.CancellationToken);

            Assert.True(long.Parse(workingSet[0].Value!, CultureInfo.InvariantCulture) > 1_000_000);
            Assert.True(long.Parse(gen0[0].Value!, CultureInfo.InvariantCulture) >= 0);
            Assert.True(double.Parse(collections[0].Value!, CultureInfo.InvariantCulture) >= 0);
            Assert.Equal("3", soldValues[^1].Value);
            Assert.Equal(("0", ""), (noneState.GetProperty("state").GetString(), noneState.GetProperty("error").GetString()));   // discarded: supported, no value
            Assert.Empty(noneValues);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    // A dependent item prototype of the metrics, its value taken by a JSONPath; a path that finds nothing discards the value.
    private static async Task DependentAsync(LiveScope scope, LiveFixtures.LiveHost host, ulong rule, ulong master, string key, ZabbixItemValueType type, string path)
    {
        string json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["hostid"] = host.HostId.ToString(CultureInfo.InvariantCulture),
            ["ruleid"] = rule.ToString(CultureInfo.InvariantCulture),
            ["name"] = "{#DOTNET.APP}: " + key,
            ["key_"] = key + "[{#DOTNET.APP}]",
            ["type"] = (int)ZabbixItemType.Dependent,
            ["master_itemid"] = master.ToString(CultureInfo.InvariantCulture),
            ["value_type"] = (int)type,
            ["preprocessing"] = new[] { new Dictionary<string, object> { ["type"] = 12, ["params"] = path, ["error_handler"] = 1, ["error_handler_params"] = "" } },
        });
        await scope.Server.RpcJsonAsync("itemprototype.create", json);
    }

    // The item the rule discovered from a prototype of this key, once the server created it.
    private static async Task<LiveFixtures.LiveItem> DiscoveredAsync(LiveScope scope, LiveFixtures.LiveHost host, string key, ZabbixItemValueType type)
    {
        JsonElement found = (await LiveApi.EventuallyAsync(async () =>
        {
            JsonElement rows = await scope.Server.RpcAsync("item.get", new { hostids = new[] { host.HostId }, filter = new { flags = 4 }, search = new { key_ = key + "[" }, output = new[] { "itemid", "key_" } });
            return rows.GetArrayLength() > 0 ? new[] { rows[0] } : null;
        }, $"the discovery rule to create the item of {key}"))[0];
        return new LiveFixtures.LiveItem(found.GetProperty("key_").GetString()!, type, ulong.Parse(found.GetProperty("itemid").GetString()!, CultureInfo.InvariantCulture));
    }
}
