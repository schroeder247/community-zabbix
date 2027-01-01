// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// The file and the hybrid store against every live server: the server goes away (a relay cuts every connection to it), the
/// component stops with values it couldn't deliver, and the next one delivers them all, once and in order. A restarted
/// component is a new session to the server, so its <c>last_id</c> can't hide a value sent under a stale id.
/// </summary>
public sealed class LiveStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"zbx-live-store-{Guid.NewGuid():N}");
    private volatile bool _away;

    public static TheoryData<string, bool> Stores => new([.. LiveMatrix.Versions.SelectMany(version => new[] { (version.Data, false), (version.Data, true) })]);

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private LiveRelay Relay(ZabbixServerNode trapper) => new(trapper, _ => _away ? LiveRelayAction.CutBefore : LiveRelayAction.Forward);

    [Theory, MemberData(nameof(Stores))]
    public async Task A_proxy_s_values_outlive_an_outage_and_a_restart(string version, bool hybrid)
    {
        const int count = 2000;
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "store");
        string proxyName = scope.Name("proxy");
        JsonElement created = await scope.Server.RpcAsync("proxy.create", new { name = proxyName, operating_mode = 0 });
        scope.Delete("proxy", created.Id("proxyids"));
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "stored", [("zbxtest.trap", ZabbixItemValueType.Unsigned)], r => r with { MonitoredBy = ZabbixMonitoredBy.Proxy, ProxyId = created.IdOf("proxyids") });
        LiveFixtures.LiveItem probe = await LiveFixtures.ProxyProbeAsync(scope, host);
        await using LiveRelay relay = Relay(trapper);

        // 128 KiB of memory, so the hybrid store is on disk well before the last value.
        async Task<(IHost App, ZabbixActiveProxy Proxy)> StartAsync()
        {
            IHost app = await LiveHosting.StartAsync(services =>
            {
                IZabbixActiveProxyBuilder builder = services.AddZabbixActiveProxy(proxyName)
                    .WithServer(new DnsEndPoint(relay.Node.Host, relay.Node.Port))
                    .Listen(IPAddress.Loopback, 0)
                    .AllowPeer(IPAddress.Loopback)
                    .Configure(o => { o.ConfigurationInterval = TimeSpan.FromSeconds(1); o.DrainTimeout = TimeSpan.FromSeconds(1); o.MemoryBufferSize = 128 * 1024; });
                _ = hybrid ? builder.UseHybridStore(_directory) : builder.UseFileStore(_directory);
            });
            return (app, app.Services.GetRequiredKeyedService<ZabbixActiveProxy>(proxyName));
        }

        (IHost first, ZabbixActiveProxy proxy) = await StartAsync();
        long second = DateTimeOffset.UtcNow.AddSeconds(-30).ToUnixTimeSeconds();
        try
        {
            await LiveApi.EventuallyAsync(() => Task.FromResult(proxy.Configuration.HostsByName.ContainsKey(host.Host) ? "configured" : null), $"the proxy's configuration to hold {host.Host}");
            using var sender = new ZabbixSender("127.0.0.1", ((IPEndPoint)proxy.Listener!.LocalEndPoints[0]!).Port);
            await LiveFixtures.UntilProxiedValuesAreStoredAsync(scope, host, probe, sender);
            _away = true;
            ZabbixSenderResponse taken = await sender.SendAsync([.. Enumerable.Range(1, count).Select(i => new ZabbixValue(host.Host, "zbxtest.trap", i.ToString(CultureInfo.InvariantCulture), new ZabbixClock(second, i)))], TestContext.Current.CancellationToken);
            Assert.Equal((count, 0), (taken.Processed, taken.Failed));
            await LiveApi.EventuallyAsync(() => Task.FromResult(relay.Dropped > 0 ? "away" : null), "an upload to find the server away");
        }
        finally
        {
            await first.ShutdownAsync();
        }

        (IHost next, _) = await StartAsync();
        try
        {
            _away = false;
            IReadOnlyList<ZabbixHistoryRecord> stored = await LiveFixtures.HistoryAsync(scope.Server, host["zbxtest.trap"], count);

            Assert.Equal(Enumerable.Range(1, count).Select(i => i.ToString(CultureInfo.InvariantCulture)), stored.Select(row => row.Value));
        }
        finally
        {
            await next.ShutdownAsync();
        }
    }

    [Theory, MemberData(nameof(Stores))]
    public async Task An_active_agent_s_values_outlive_an_outage_and_a_restart(string version, bool hybrid)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "store-agent");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "agent", []);
        LiveFixtures.LiveItem item = await LiveFixtures.ItemAsync(scope, host, "zbxtest.count", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        await using LiveRelay relay = Relay(trapper);
        int answered = 0;                                                                    // both processes' checks count on

        Task<IHost> StartAsync() => LiveHosting.StartAsync(services =>
        {
            IZabbixActiveAgentBuilder builder = services.AddZabbixActiveAgent(host.Host)
                .AddServerActive(new DnsEndPoint(relay.Node.Host, relay.Node.Port))
                .AddItem("zbxtest.count", _ => Interlocked.Increment(ref answered))
                .Configure(o => { o.RefreshInterval = TimeSpan.FromSeconds(1); o.HeartbeatInterval = TimeSpan.Zero; o.Send.FlushInterval = TimeSpan.FromMilliseconds(500); o.Send.DrainTimeout = TimeSpan.FromSeconds(1); });
            _ = hybrid ? builder.UseHybridStore(_directory) : builder.UseFileStore(_directory);
        });

        int collected;
        IHost first = await StartAsync();
        try
        {
            await LiveFixtures.HistoryAsync(scope.Server, item, 1);
            _away = true;
            int before = Volatile.Read(ref answered);
            await LiveApi.EventuallyAsync(() => Task.FromResult(Volatile.Read(ref answered) >= before + 5 ? "collected" : null), "five checks while the server is away");
            collected = Volatile.Read(ref answered) - 1;                                     // the last one's value may not be stored yet
        }
        finally
        {
            await first.ShutdownAsync();
        }

        int restarted = Volatile.Read(ref answered);
        IHost next = await StartAsync();
        try
        {
            _away = false;
            IReadOnlyList<ZabbixHistoryRecord> stored = await LiveApi.EventuallyAsync(async () =>
            {
                IReadOnlyList<ZabbixHistoryRecord> rows = await LiveFixtures.HistoryAsync(scope.Server, item, 1);
                return rows.Any(row => int.Parse(row.Value!, CultureInfo.InvariantCulture) > restarted) ? rows : null;
            }, "a value of the restarted agent in history.get");

            int[] values = [.. stored.Select(row => int.Parse(row.Value!, CultureInfo.InvariantCulture))];
            Assert.Equal(values.Distinct().Order(), values);                                 // each once, in the order they were collected
            Assert.Equal(Enumerable.Range(values[0], collected - values[0] + 1), values.Where(value => value <= collected));
        }
        finally
        {
            await next.ShutdownAsync();
        }
    }
}
