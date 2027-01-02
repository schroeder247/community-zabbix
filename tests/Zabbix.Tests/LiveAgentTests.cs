// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

// src/libs/zbxavailability/avail_manager.c:52-108,286-326,532-558 (7.0, 7.4, 8.0).
// A proxy's host data commit clears the server's pending direct heartbeat updates too.
// Later heartbeats refresh the timestamp without queuing another write until the state changes.
// Keep callers that wait for active_available apart from every proxy in the live suite.
[CollectionDefinition(nameof(LiveAvailability), DisableParallelization = true)]
public sealed class LiveAvailability;

/// <summary>
/// The SDK's agents against every live server: an active agent session (items assigned by the server, collected on their
/// delay, uploaded as <c>agent data</c>, heartbeats making the host's active checks available), the same over a
/// pre-shared key set through the API, and the passive agent polled by the server itself across the pod boundary.
/// </summary>
[Collection(nameof(LiveAvailability))]
public sealed class LiveAgentTests
{
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_active_agent_session_delivers_its_items_and_its_heartbeat_makes_the_host_available(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "agent");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "agent", []);
        LiveFixtures.LiveItem answered = await LiveFixtures.ItemAsync(scope, host, "zbxtest.answer", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        LiveFixtures.LiveItem ping = await LiveFixtures.ItemAsync(scope, host, "agent.ping", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);

        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("zbx")
            .AddServerActive(new DnsEndPoint(trapper.Host, trapper.Port))
            .AddItem("zbxtest.answer", _ => "42")
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.RefreshInterval = TimeSpan.FromSeconds(2);                               // the host reaches the cache within a refresh or two
                o.HeartbeatInterval = TimeSpan.FromSeconds(2);
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            }));
        try
        {
            IReadOnlyList<ZabbixHistoryRecord> values = await LiveFixtures.HistoryAsync(scope.Server, answered, 1);
            IReadOnlyList<ZabbixHistoryRecord> pings = await LiveFixtures.HistoryAsync(scope.Server, ping, 1);
            string available = await ActiveAvailableAsync(scope, host, "1");

            Assert.Equal("42", values[0].Value);
            Assert.Equal("1", pings[0].Value);
            Assert.Equal("1", available);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    /// <summary>
    /// The way in for a host that runs Zabbix's agent today: the active agent is configured by a <c>zabbix_agentd.conf</c> alone,
    /// with no verb and no item of its own, and the server's <c>agent.ping</c> reaches history and its heartbeats make the
    /// host's active checks available.
    /// </summary>
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_active_agent_configured_only_by_a_zabbix_agentd_conf_registers_and_delivers(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "agent-file");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "agent-file", []);
        LiveFixtures.LiveItem ping = await LiveFixtures.ItemAsync(scope, host, "agent.ping", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        DirectoryInfo folder = Directory.CreateTempSubdirectory("zbx-live-agent-file-");
        string path = Path.Combine(folder.FullName, "zabbix_agentd.conf");
        await File.WriteAllTextAsync(path, $"""
            # The agent's settings, as Zabbix's own agent on this host would read them.
            ServerActive={trapper.Host}:{trapper.Port}
            Hostname={host.Host}
            RefreshActiveChecks=2
            HeartbeatFrequency=2
            BufferSend=1
            Timeout=5
            """, TestContext.Current.CancellationToken);

        IHost app = await LiveHosting.StartFromBuilderAsync(builder =>
        {
            builder.Configuration.AddZabbixAgentFile(path, "zbx");
            builder.AddZabbixAgents();
        });
        try
        {
            IReadOnlyList<ZabbixHistoryRecord> pings = await LiveFixtures.HistoryAsync(scope.Server, ping, 1);
            string available = await ActiveAvailableAsync(scope, host, "1");

            Assert.Equal("1", pings[0].Value);
            Assert.Equal("1", available);
        }
        finally
        {
            await app.ShutdownAsync();
            folder.Delete(recursive: true);
        }
    }

    // src/libs/zbxavailability/avail_manager.c:52-108,408-409,532-558 (7.0, 7.4, 8.0): the server
    // expires an active host after twice its heartbeat interval, then flushes the status separately.
    // History can keep growing throughout. A delivered value alone cannot prove a heartbeat arrived.
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_active_agent_recovers_availability_after_only_its_heartbeats_are_lost(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "agent-heartbeat");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "agent-heartbeat", []);
        LiveFixtures.LiveItem ping = await LiveFixtures.ItemAsync(scope, host, "agent.ping", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        bool withhold = false;
        await using var relay = new LiveRelay(trapper, payload =>
            Volatile.Read(ref withhold) && payload.Contains("\"active check heartbeat\"", StringComparison.Ordinal)
                ? LiveRelayAction.CutBefore : LiveRelayAction.Forward);
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("zbx")
            .AddServerActive(new DnsEndPoint(relay.Node.Host, relay.Node.Port))
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.RefreshInterval = TimeSpan.FromSeconds(2);
                o.HeartbeatInterval = TimeSpan.FromSeconds(2);
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            }));
        try
        {
            await ActiveAvailableAsync(scope, host, "1");
            Volatile.Write(ref withhold, true);
            await ActiveAvailableAsync(scope, host, "2");
            Assert.True(relay.Dropped > 0);
            IReadOnlyList<ZabbixHistoryRecord> before = await LiveFixtures.HistoryAsync(scope.Server, ping, 1);
            IReadOnlyList<ZabbixHistoryRecord> during = await LiveFixtures.HistoryAsync(scope.Server, ping, before.Count + 1);
            Assert.Equal("1", during[^1].Value);
            Volatile.Write(ref withhold, false);
            await ActiveAvailableAsync(scope, host, "1");
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    /// <summary>
    /// <c>HostMetadataItem</c> from Zabbix's agent file: an agent the server doesn't know registers by the value of its own item,
    /// and the server's autoregistration action that matches on that metadata creates the host.
    /// </summary>
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_agent_file_s_host_metadata_item_is_what_the_server_s_autoregistration_matches(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "agent-metadata");
        var groups = await scope.Server.HostGroups.CreateAsync([new ZabbixHostGroupCreateRequest { Name = scope.Name("metadata-group") }], TestContext.Current.CancellationToken);
        scope.Delete("hostgroup", groups);
        string registered = scope.Name("registered");
        scope.Defer(async () =>
        {
            JsonElement hosts = await scope.Server.RpcAsync("host.get", new { filter = new { host = new[] { registered } }, output = new[] { "hostid" } });
            if (hosts.GetArrayLength() > 0) await scope.Server.RpcAsync("host.delete", hosts.EnumerateArray().Select(h => h.GetProperty("hostid").GetString()).ToArray());
        });
        JsonElement action = await scope.Server.RpcAsync("action.create", new
        {
            name = scope.Name("metadata-action"),
            eventsource = 2,
            filter = new { evaltype = 0, conditions = new[] { new { conditiontype = 24, @operator = 2, value = scope.Run } } },
            operations = new object[] { new { operationtype = 2 }, new { operationtype = 4, opgroup = new[] { new { groupid = groups[0] } } } },
        });
        scope.Delete("action", action.Id("actionids"));
        // The server runs the action only once its configuration cache holds it: a trapper item created after the action is
        // the observable, as in the proxy's autoregistration test.
        LiveFixtures.LiveHost cached = await LiveFixtures.HostAsync(scope, "metadata-probe", [("zbxtest.probe", ZabbixItemValueType.Unsigned)]);
        using (var direct = new ZabbixSender([trapper]))
            await LiveFixtures.SendWhenKnownAsync(direct, [new ZabbixValue(cached.Host, "zbxtest.probe", "1", DateTimeOffset.UtcNow)]);
        DirectoryInfo folder = Directory.CreateTempSubdirectory("zbx-live-agent-metadata-");
        string path = Path.Combine(folder.FullName, "zabbix_agentd.conf");
        await File.WriteAllTextAsync(path, $"""
            ServerActive={trapper.Host}:{trapper.Port}
            Hostname={registered}
            HostMetadataItem=zbxtest.role
            RefreshActiveChecks=2
            """, TestContext.Current.CancellationToken);

        IHost app = await LiveHosting.StartFromBuilderAsync(builder =>
        {
            builder.Configuration.AddZabbixAgentFile(path, "zbx");
            builder.AddZabbixAgents();
            builder.AddZabbixActiveAgent("zbx").AddItem("zbxtest.role", _ => "role " + scope.Run);
        });
        try
        {
            JsonElement host = await LiveApi.EventuallyAsync<JsonElement?>(async () =>
            {
                JsonElement rows = await scope.Server.RpcAsync("host.get", new { filter = new { host = new[] { registered } }, output = new[] { "hostid" }, selectHostGroups = new[] { "groupid" } });
                return rows.GetArrayLength() > 0 ? rows[0] : null;
            }, $"the autoregistration action to create {registered}") ?? default;

            Assert.Contains(groups[0].ToString(System.Globalization.CultureInfo.InvariantCulture), host.GetProperty("hostgroups").EnumerateArray().Select(g => g.GetProperty("groupid").GetString()));
        }
        finally
        {
            await app.ShutdownAsync();
            folder.Delete(recursive: true);
        }
    }

    /// <summary>
    /// The killed upload, for the agent: the relay forwards the first <c>agent data</c> that carries values, the server
    /// stores them, and the agent's connection is cut before the reply. The agent must re-send that batch with the same
    /// <c>session</c> and ids, and the server must drop what it already has (<c>active.c</c>: a row whose id is not above
    /// the session's <c>last_id</c> is skipped). What history holds is then one run of the counter, no value twice, none lost.
    /// </summary>
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_agent_upload_cut_after_the_server_stored_it_is_re_sent_with_its_ids_and_not_duplicated(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "agent-cut");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "agent-cut", []);
        LiveFixtures.LiveItem counter = await LiveFixtures.ItemAsync(scope, host, "zbxtest.seq", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        int cuts = 0, collected = 0;
        // Heartbeats and active-check requests pass; the first agent data (sent only when it carries values) is cut after the server.
        await using var relay = new LiveRelay(trapper, payload => payload.Contains("\"agent data\"", StringComparison.Ordinal) && Interlocked.Exchange(ref cuts, 1) == 0);

        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("zbx")
            .AddServerActive(new DnsEndPoint(relay.Node.Host, relay.Node.Port))
            .AddItem("zbxtest.seq", _ => Interlocked.Increment(ref collected).ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.RefreshInterval = TimeSpan.FromSeconds(2);
                o.HeartbeatInterval = TimeSpan.FromSeconds(2);
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
            }));
        try
        {
            await LiveApi.EventuallyAsync(() => Task.FromResult(relay.Dropped > 0 ? "cut" : null), "the relay to cut the first agent data");
            int cutAt = Volatile.Read(ref collected);
            IReadOnlyList<ZabbixHistoryRecord> stored = await LiveApi.EventuallyAsync(async () =>
            {
                IReadOnlyList<ZabbixHistoryRecord> rows = await LiveFixtures.HistoryAsync(scope.Server, counter, 1);
                return rows.Any(r => int.Parse(r.Value!, System.Globalization.CultureInfo.InvariantCulture) > cutAt + 2) ? rows : null;
            }, "values collected after the cut in history.get");

            int[] values = [.. stored.Select(r => int.Parse(r.Value!, System.Globalization.CultureInfo.InvariantCulture))];
            Assert.Equal(Enumerable.Range(values[0], values.Length), values);                   // no value twice, none lost, in order
            Assert.Equal(1, relay.Dropped);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_active_agent_delivers_over_a_pre_shared_key_the_host_was_given_through_the_api(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "agent-psk");
        string identity = scope.Name("identity");
        string psk = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "agent-psk", [],
            r => r with { TlsAccept = ZabbixTlsAcceptModes.Psk, TlsConnect = ZabbixTlsConnectMode.Psk, TlsPskIdentity = identity, TlsPsk = psk });
        LiveFixtures.LiveItem answered = await LiveFixtures.ItemAsync(scope, host, "zbxtest.answer", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);

        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("zbx")
            .AddServerActive(new DnsEndPoint(trapper.Host, trapper.Port))
            .AddItem("zbxtest.answer", _ => "43")
            .Configure(o =>
            {
                o.HostName = host.Host;
                o.RefreshInterval = TimeSpan.FromSeconds(2);
                o.HeartbeatInterval = TimeSpan.Zero;
                o.Send.FlushInterval = TimeSpan.FromSeconds(1);
                o.Connection.Tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Psk, PskIdentity = identity, Psk = psk };
            }));
        try
        {
            Assert.Equal("43", (await LiveFixtures.HistoryAsync(scope.Server, answered, 1))[0].Value);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task The_server_polls_the_passive_agent_across_the_pod_boundary(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "passive-agent");
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixPassiveAgent("zbx")
            .Configure(o =>
            {
                o.Address = LiveHosting.ListenAddress;
                o.Port = 0;
            })
            .AllowPeer(IPNetwork.Parse("0.0.0.0/0"))                                       // the pod's address as this host sees it varies by network mode
            .AllowPeer(IPNetwork.Parse("::/0"))
            .AddItem("zbxtest.passive", _ => "17"));
        try
        {
            ZabbixListener listener = app.Services.GetRequiredKeyedService<ZabbixPassiveAgent>("zbx").Listener!;
            int port = ((IPEndPoint)listener.LocalEndPoints[0]!).Port;
            LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "passive-agent", [], r => r with
            {
                Interfaces = [new ZabbixHostInterfaceRequest { Type = ZabbixInterfaceType.Agent, Main = ZabbixInterfacePriority.Primary, UseIP = ZabbixHostInterfaceUseIP.Dns, IP = "", Dns = LiveMatrix.HostFromServer, Port = port }],
            });
            JsonElement interfaces = await scope.Server.RpcAsync("hostinterface.get", new { hostids = new[] { host.HostId }, output = new[] { "interfaceid" } });
            string interfaceId = interfaces[0].GetProperty("interfaceid").GetString()!;
            LiveFixtures.LiveItem polled = await LiveFixtures.ItemAsync(scope, host, "zbxtest.passive", ZabbixItemValueType.Unsigned, ZabbixItemType.Zabbix, $$""","delay":"1s","interfaceid":"{{interfaceId}}" """);

            IReadOnlyList<ZabbixHistoryRecord> values = await LiveFixtures.HistoryAsync(scope.Server, polled, 1);

            Assert.Equal("17", values[0].Value);
            // The availability manager marks the interface after the poll, asynchronously: wait for it, do not read once.
            await LiveApi.EventuallyAsync(async () =>
            {
                JsonElement available = await scope.Server.RpcAsync("hostinterface.get", new { interfaceids = new[] { interfaceId }, output = new[] { "available" } });
                return available[0].GetProperty("available").GetString() == "1" ? "available" : null;
            }, "the agent interface to be available");
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    // host.active_available: 0 unknown, 1 available, 2 not available (7.0+, driven by the agent's active checks and heartbeats).
    private static async Task<string> ActiveAvailableAsync(LiveScope scope, LiveFixtures.LiveHost host, string expected)
    {
        int polls = 0;
        string? last = null;
        try
        {
            return await LiveApi.EventuallyAsync(async () =>
            {
                JsonElement rows = await scope.Server.RpcAsync("host.get", new { hostids = new[] { host.HostId }, output = new[] { "active_available" } });
                string? state = rows[0].GetProperty("active_available").GetString();
                polls++;
                if (last != state)
                    TestContext.Current.TestOutputHelper?.WriteLine($"host {host.Host} poll {polls} active_available = {state}");
                last = state;
                return state == expected ? state : null;
            }, $"host {host.Host} active_available = {expected}");
        }
        finally
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"host {host.Host} after {polls} polls, last active_available = {last ?? "unknown"}, expected {expected}");
        }
    }
}
