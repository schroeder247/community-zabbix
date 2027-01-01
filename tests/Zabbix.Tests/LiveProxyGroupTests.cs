// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// Two SDK proxies in one proxy group, on every live server: the server spreads the hosts, each proxy sends another's agents
/// to it, and the hosts of a proxy that goes away move to the one that stays, whose agents follow without a setting changed.
/// </summary>
public sealed class LiveProxyGroupTests
{
    private const int Hosts = 6;

    // The server takes a proxy as offline after failover_delay (10 s at least), and moves its hosts after that.
    private static readonly TimeSpan Failover = TimeSpan.FromSeconds(120);

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task Agents_reach_every_host_through_a_group_of_two_proxies_and_through_the_one_left(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "group");
        JsonElement created = await scope.Server.RpcAsync("proxygroup.create", new { name = scope.Name("group"), failover_delay = "10s", min_online = "1" });
        string groupId = created.Id("proxy_groupids");
        scope.Delete("proxygroup", groupId);
        var proxies = new List<(string Name, string Id, int Port, IHost App)>();
        var agents = new List<IHost>();
        try
        {
            foreach (string which in new[] { "a", "b" })
            {
                int port = FreePort();
                string name = scope.Name("proxy-" + which);
                string id = (await scope.Server.RpcAsync("proxy.create", new { name, operating_mode = 0, proxy_groupid = groupId, local_address = "127.0.0.1", local_port = port.ToString(CultureInfo.InvariantCulture) })).Id("proxyids");
                scope.Delete("proxy", id);
                proxies.Add((name, id, port, await LiveHosting.StartAsync(services => services.AddZabbixActiveProxy(name)
                    .WithServer(new DnsEndPoint(trapper.Host, trapper.Port))
                    .Listen(IPAddress.Loopback, port)
                    .AllowPeer(IPAddress.Loopback)
                    .Configure(o => { o.ConfigurationInterval = TimeSpan.FromSeconds(1); o.DataInterval = TimeSpan.FromSeconds(1); }))));
            }
            var hosts = new List<LiveFixtures.LiveItem>();
            for (int i = 0; i < Hosts; i++)
            {
                string what = "host-" + i.ToString(CultureInfo.InvariantCulture);
                LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, what, []);
                await scope.Server.RpcAsync("host.update", new { hostid = host.HostId.ToString(CultureInfo.InvariantCulture), monitored_by = 2, proxy_groupid = groupId });
                hosts.Add(await LiveFixtures.ItemAsync(scope, host, "zbxtest.proxy", ZabbixItemValueType.Text, ZabbixItemType.ZabbixActive, ""","delay":"1s" """));
                // Every agent asks the first proxy first: the group must send those of the second on.
                agents.Add(await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("grouped")
                    .AddServerActive(cluster => cluster.AddNode(new DnsEndPoint("127.0.0.1", proxies[0].Port)).AddNode(new DnsEndPoint("127.0.0.1", proxies[1].Port)))
                    .AddItem("zbxtest.proxy", _ => "1")
                    .Configure(o => { o.HostName = host.Host; o.RefreshInterval = TimeSpan.FromSeconds(1); o.HeartbeatInterval = TimeSpan.Zero; o.Send.FlushInterval = TimeSpan.FromSeconds(1); })));
            }

            string[] assigned = await LiveApi.EventuallyAsync(async () =>
            {
                string[] now = await AssignedAsync(scope, groupId);
                return now.Length == Hosts && now.Distinct().Count() == 2 ? now : null;
            }, "the server to spread the hosts over both proxies", Failover);
            foreach (LiveFixtures.LiveItem item in hosts) await LiveFixtures.HistoryAsync(scope.Server, item, 3, Failover);
            Assert.All(proxies, proxy => Assert.Contains(proxy.Id, assigned));
            Assert.All(proxies, proxy => Assert.True(proxy.App.Services.GetRequiredKeyedService<ZabbixActiveProxy>(proxy.Name).Status.DeliveredCount > 0, $"{proxy.Name} delivered nothing"));

            await proxies[0].App.ShutdownAsync();
            await LiveApi.EventuallyAsync(async () => (await AssignedAsync(scope, groupId)).All(id => id == proxies[1].Id) ? "moved" : null, "the hosts of the stopped proxy to move to the other", Failover);
            long moved = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (LiveFixtures.LiveItem item in hosts)
            {
                await LiveApi.EventuallyAsync(async () =>
                {
                    JsonElement rows = await scope.Server.RpcAsync("history.get", new { itemids = new[] { item.ItemId.ToString(CultureInfo.InvariantCulture) }, history = 4, time_from = moved + 1, limit = 1 });
                    return rows.GetArrayLength() > 0 ? "stored" : null;
                }, "a value through the proxy that stayed", Failover);
            }
        }
        finally
        {
            foreach (IHost agent in agents) await agent.ShutdownAsync();
            foreach ((_, _, _, IHost app) in proxies) await app.ShutdownAsync();
        }
    }

    // The proxy's row names its port before the proxy binds it.
    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static async Task<string[]> AssignedAsync(LiveScope scope, string groupId)
    {
        JsonElement rows = await scope.Server.RpcAsync("host.get", new { proxy_groupids = new[] { groupId }, output = new[] { "assigned_proxyid" } });
        return [.. rows.EnumerateArray().Select(row => row.GetProperty("assigned_proxyid").GetString()!).Where(id => id != "0")];
    }
}
