// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// An application's meter against every live server: an active agent answers its instruments' keys and a discovery rule of
/// type Zabbix agent (active) on <c>dotnet.meter.discovery</c>, and a push agent sends the same to trapper items and a trapper
/// discovery rule. The discovered item's key takes a tag value that needs quotes and a missing tag's empty value, so the
/// test holds Zabbix's substitution of the macros, its quoting, and the agent's reading of the key to each other.
/// </summary>
public sealed class LiveMeterTests
{
    private static readonly double[] Bounds = [0.1, 0.5, 1];

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_active_agent_answers_its_instruments_and_a_discovery_rule_finds_their_series(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "meters-active");
        string meterName = scope.Name("meter");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "meters-active", []);
        LiveFixtures.LiveItem count = await LiveFixtures.ItemAsync(scope, host, "zbxtest.latency.count", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        LiveFixtures.LiveItem p95 = await LiveFixtures.ItemAsync(scope, host, "zbxtest.latency.p95", ZabbixItemValueType.Float, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        await DiscoveryAsync(scope, host, meterName, ZabbixItemType.ZabbixActive);

        using Meter meter = new(meterName);
        using Recording recording = Record(meter);
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("zbx")
            .AddServerActive(new DnsEndPoint(trapper.Host, trapper.Port))
            .AddMeter(meterName)
            .ConfigureMeters(meters =>
            {
                meters.Interval = TimeSpan.FromSeconds(1);
                meters.HistogramStatistics = ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Percentile95;
                meters.Instruments["zbxtest.sold"] = new ZabbixInstrumentOptions { Tags = { "colour", "status" } };
            })
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.RefreshInterval = TimeSpan.FromSeconds(2);                               // the discovered item reaches the agent within a refresh or two
                o.HeartbeatInterval = TimeSpan.Zero;
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            }));
        try
        {
            recording.Sell();
            IReadOnlyList<ZabbixHistoryRecord> counted = await LiveFixtures.HistoryAsync(scope.Server, count, 1);
            IReadOnlyList<ZabbixHistoryRecord> percentile = await LiveFixtures.HistoryAsync(scope.Server, p95, 1);
            (LiveFixtures.LiveItem discovered, string key) = await DiscoveredAsync(scope, host);
            IReadOnlyList<ZabbixHistoryRecord> sold = await LiveFixtures.HistoryAsync(scope.Server, discovered, 1);

            Assert.True(long.Parse(counted[0].Value!, CultureInfo.InvariantCulture) >= 1);
            Assert.Equal(0.3, double.Parse(percentile[0].Value!, CultureInfo.InvariantCulture));   // every measurement is 0.3: the clamp holds it there
            Assert.Equal("zbxtest.sold[\"dark,blue\",]", key);
            Assert.Equal("3", sold[0].Value);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_push_agent_sends_its_instruments_and_their_discovery_to_trapper_items(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "meters-push");
        string meterName = scope.Name("meter");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "meters-push", [("zbxtest.latency.count", ZabbixItemValueType.Unsigned), ("zbxtest.latency.p95", ZabbixItemValueType.Float)]);
        await DiscoveryAsync(scope, host, meterName, ZabbixItemType.Trapper);
        // The discovery rows go when they change and then hourly: the rule has to be in the configuration cache first.
        LiveFixtures.LiveItem probe = await LiveFixtures.ProxyProbeAsync(scope, host);
        using (var sender = new ZabbixSender([trapper]))
            await LiveFixtures.SendWhenKnownAsync(sender, [new ZabbixValue(host.Host, probe.Key, "1", DateTimeOffset.UtcNow)]);

        using Meter meter = new(meterName);
        using Recording recording = Record(meter);
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixPushAgent("zbx")
            .AddServerActive(new DnsEndPoint(trapper.Host, trapper.Port))
            .AddMeter(meterName)
            .ConfigureMeters(meters =>
            {
                meters.Interval = TimeSpan.FromSeconds(1);
                meters.HistogramStatistics = ZabbixHistogramStatistics.Count | ZabbixHistogramStatistics.Percentile95;
                meters.Instruments["zbxtest.sold"] = new ZabbixInstrumentOptions { Tags = { "colour", "status" } };
            })
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            }));
        try
        {
            recording.Sell();
            IReadOnlyList<ZabbixHistoryRecord> counted = await LiveFixtures.HistoryAsync(scope.Server, host["zbxtest.latency.count"], 1);
            IReadOnlyList<ZabbixHistoryRecord> percentile = await LiveFixtures.HistoryAsync(scope.Server, host["zbxtest.latency.p95"], 1);
            (LiveFixtures.LiveItem discovered, string key) = await DiscoveredAsync(scope, host);
            IReadOnlyList<ZabbixHistoryRecord> sold = await LiveFixtures.HistoryAsync(scope.Server, discovered, 1);

            Assert.True(long.Parse(counted[0].Value!, CultureInfo.InvariantCulture) >= 1);
            Assert.Equal(0.3, double.Parse(percentile[0].Value!, CultureInfo.InvariantCulture));
            Assert.Equal("zbxtest.sold[\"dark,blue\",]", key);
            Assert.Equal("3", sold[0].Value);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    /// <summary>
    /// The agent's <c>.p95</c> and Zabbix's <c>bucket_percentile</c> over the agent's <c>.bucket</c> keys interpolate alike: over
    /// the same measurements they land in the same bucket. The agent's is held to the greatest measurement and Zabbix's isn't,
    /// so the bucket is what they share.
    /// </summary>
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task Bucket_percentile_over_the_bucket_keys_lands_in_the_bucket_of_the_agent_s_percentile(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "meters-buckets");
        string meterName = scope.Name("meter");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "meters-buckets",
        [
            ("zbxtest.spread.p95", ZabbixItemValueType.Float), ("zbxtest.spread.bucket[0.1]", ZabbixItemValueType.Unsigned), ("zbxtest.spread.bucket[0.5]", ZabbixItemValueType.Unsigned),
            ("zbxtest.spread.bucket[1]", ZabbixItemValueType.Unsigned), ("zbxtest.spread.bucket[+Inf]", ZabbixItemValueType.Unsigned),
        ]);
        LiveFixtures.LiveItem computed = await LiveFixtures.ItemAsync(scope, host, "zbxtest.spread.computed", ZabbixItemValueType.Float, ZabbixItemType.Calculated,
            ""","delay":"1s","params":"bucket_percentile(//zbxtest.spread.bucket[*],1m,95)" """);
        LiveFixtures.LiveItem probe = await LiveFixtures.ProxyProbeAsync(scope, host);
        using (var sender = new ZabbixSender([trapper]))
            await LiveFixtures.SendWhenKnownAsync(sender, [new ZabbixValue(host.Host, probe.Key, "1", DateTimeOffset.UtcNow)]);

        using Meter meter = new(meterName);
        Histogram<double> spread = meter.CreateHistogram("zbxtest.spread", "s", null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = Bounds });
        double[] cycle = [0.05, 0.3, 0.7];
        int recorded = 0;
        using ITimer recording = TimeProvider.System.CreateTimer(_ => spread.Record(cycle[Interlocked.Increment(ref recorded) % cycle.Length]), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(100));
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixPushAgent("zbx")
            .AddServerActive(new DnsEndPoint(trapper.Host, trapper.Port))
            .AddMeter(meterName)
            .ConfigureMeters(meters =>
            {
                meters.Interval = TimeSpan.FromSeconds(1);
                meters.HistogramStatistics = ZabbixHistogramStatistics.Percentile95 | ZabbixHistogramStatistics.Buckets;
            })
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            }));
        try
        {
            IReadOnlyList<ZabbixHistoryRecord> agent = await LiveFixtures.HistoryAsync(scope.Server, host["zbxtest.spread.p95"], 1);
            IReadOnlyList<ZabbixHistoryRecord> zabbix = await LiveFixtures.HistoryAsync(scope.Server, computed, 1);

            // A third of the measurements in each of (0, 0.1], (0.1, 0.5] and (0.5, 1]: the 95th percentile is in (0.5, 1].
            Assert.InRange(double.Parse(agent[^1].Value!, CultureInfo.InvariantCulture), 0.5, 1);
            Assert.InRange(double.Parse(zabbix[^1].Value!, CultureInfo.InvariantCulture), 0.5, 1);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    // The instruments: a histogram that records 0.3 every 100 ms, so every interval has measurements and its statistics a
    // value, and a counter whose one series has a tag value that needs quotes and no status tag.
    private static Recording Record(Meter meter)
    {
        Histogram<double> latency = meter.CreateHistogram("zbxtest.latency", "s", null, null, new InstrumentAdvice<double> { HistogramBucketBoundaries = Bounds });
        return new Recording(meter.CreateCounter<long>("zbxtest.sold"), TimeProvider.System.CreateTimer(_ => latency.Record(0.3), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(100)));
    }

    private sealed class Recording(Counter<long> sold, ITimer timer) : IDisposable
    {
        // A measurement reaches a listener that has subscribed: this runs once the host has started the agent's.
        public void Sell() => sold.Add(3, new KeyValuePair<string, object?>("colour", "dark,blue"));

        public void Dispose() => timer.Dispose();
    }

    // A discovery rule on the counter's series and a prototype whose key takes both tags as its parameters.
    private static async Task DiscoveryAsync(LiveScope scope, LiveFixtures.LiveHost host, string meterName, ZabbixItemType type)
    {
        string allowed = type == ZabbixItemType.Trapper ? ""","trapper_hosts":"0.0.0.0/0,::/0" """ : ""","delay":"1s" """;
        JsonElement rule = await scope.Server.RpcJsonAsync("discoveryrule.create", string.Create(CultureInfo.InvariantCulture,
            $$"""{"hostid":"{{host.HostId}}","name":"{{scope.Name("rule")}}","key_":"dotnet.meter.discovery[{{meterName}},zbxtest.sold]","type":{{(int)type}}{{allowed}}}"""));
        ulong ruleId = rule.IdOf("itemids");
        await scope.Server.RpcJsonAsync("itemprototype.create", string.Create(CultureInfo.InvariantCulture,
            $$"""{"hostid":"{{host.HostId}}","ruleid":"{{ruleId}}","name":"Sold {#COLOUR} {#STATUS}","key_":"zbxtest.sold[{#COLOUR},{#STATUS}]","type":{{(int)type}},"value_type":{{(int)ZabbixItemValueType.Unsigned}}{{allowed}}}"""));
    }

    // The item the rule discovered, once the server created it: its id and the key Zabbix made from the prototype.
    private static async Task<(LiveFixtures.LiveItem Item, string Key)> DiscoveredAsync(LiveScope scope, LiveFixtures.LiveHost host)
    {
        JsonElement found = (await LiveApi.EventuallyAsync(async () =>
        {
            JsonElement rows = await scope.Server.RpcAsync("item.get", new { hostids = new[] { host.HostId }, filter = new { flags = 4 }, output = new[] { "itemid", "key_" } });
            return rows.GetArrayLength() > 0 ? new[] { rows[0] } : null;
        }, "the discovery rule to create the prototype's item"))[0];
        string key = found.GetProperty("key_").GetString()!;
        return (new LiveFixtures.LiveItem(key, ZabbixItemValueType.Unsigned, ulong.Parse(found.GetProperty("itemid").GetString()!, CultureInfo.InvariantCulture)), key);
    }
}
