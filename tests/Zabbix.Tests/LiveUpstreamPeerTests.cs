// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>Independent wire peers from the same Zabbix releases as the three lab servers.</summary>
public sealed class LiveUpstreamPeerTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record PeerImages(string Server, string Agent, string Agent2, string Proxy, string Release);

    private static PeerImages Images(string version)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("ZABBIX_TEST_UPSTREAM_PEERS") == "1",
            "Set ZABBIX_TEST_UPSTREAM_PEERS=1 to run the official clients under local Linux Podman.");
        const string Server = "docker.io/zabbix/zabbix-server-pgsql@sha256:";
        const string Agent = "docker.io/zabbix/zabbix-agent@sha256:";
        const string Agent2 = "docker.io/zabbix/zabbix-agent2@sha256:";
        const string Proxy = "docker.io/zabbix/zabbix-proxy-sqlite3@sha256:";
        return version switch
        {
            "7.0" => new(Server + "5004a38ca81a220ade2eb5d4d658605fd1c45a3594c8381d17387b33d183666f",
                Agent + "11458943d4a39fed0525c60c11e1b1df404f8be850444046e4acb8e7aa72f9a7",
                Agent2 + "fcb0b661d1285f520ac0a53219edbba47ecadbf862bd19155a35b680ccf6b8ba",
                Proxy + "cc5a1d0b559313e4583c8923294942fbe985a73fa6ee9511b9bcbbc3606570ab", "7.0.33"),
            "7.4" => new(Server + "f9be3b3803748a02b812b4bbb3ee81278e1b7b3b2e086868a07cca011788ecbf",
                Agent + "6a5cafb4c0cd7a9b93695b20cb1920bef55f738a811a828d7fec653e92b767dc",
                Agent2 + "e7f6fcf1cc02128c309e72bac00312f05a626a4d625b18a0bc8b45e190403b7f",
                Proxy + "af392ada30d707127fe3c8b9ab75631c258b1d92e83698d55c820a36ff15edb0", "7.4.17"),
            "8.0" => new(Server + "4994e01107ed42986a709a892a2496dbef097147973580a3427a405d092730f4",
                Agent + "ecb894076a32e172a2c1ae69393482a9a1f33b7a0dada032b6197b6fd3d36da5",
                Agent2 + "6764044f7e621a2353d1fc796203224a6f13b16126bb6e0adc2208980bee5489",
                Proxy + "9cf87850130435ec01d892f6e0e32dc41ef128409a101e8ff2849e95585445b9", "8.0.1"),
            _ => throw new ArgumentOutOfRangeException(nameof(version)),
        };
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task Zabbix_get_reads_the_passive_agent_over_both_protocols(string version)
    {
        var images = Images(version);
        _ = LiveMatrix.Require(version);
        await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder("peer")
            .AllowPeer(IPAddress.Loopback)
            .Configure(o => { o.Address = "127.0.0.1"; o.Port = 0; })
            .AddItem("zbxtest.passive", _ => "東京-17")
            .Build();
        await agent.StartAsync(Cancel);
        string port = ((IPEndPoint)agent.Listener!.LocalEndPoints[0]!).Port.ToString(CultureInfo.InvariantCulture);
        foreach (string protocol in new[] { "json", "plaintext" })
        {
            string answer = await PodmanAsync(Cancel, "run", "--rm", "--read-only", "--network=host",
                "--entrypoint=/usr/bin/zabbix_get", images.Server, "-s", "127.0.0.1", "-p", port,
                "--protocol", protocol, "-k", "zbxtest.passive");
            Assert.Equal("東京-17", answer);
        }
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task Both_official_agents_and_zabbix_sender_deliver_through_the_SDK_proxy(string version)
    {
        var images = Images(version);
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "peers");
        (string name, string id) = await LiveProxyTests.ProxyAsync(scope, "proxy", active: true);
        const string Key = "zbxtest.sender";
        var host = await LiveFixtures.HostAsync(scope, "agent2", [(Key, ZabbixItemValueType.Unsigned)],
            r => r with { MonitoredBy = ZabbixMonitoredBy.Proxy, ProxyId = ulong.Parse(id, CultureInfo.InvariantCulture) });
        var classic = await LiveFixtures.HostAsync(scope, "agentd", [],
            r => r with { MonitoredBy = ZabbixMonitoredBy.Proxy, ProxyId = ulong.Parse(id, CultureInfo.InvariantCulture) });
        var classicItem = await LiveFixtures.ItemAsync(scope, classic, "agent.version", ZabbixItemValueType.Character,
            ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        var item = await LiveFixtures.ItemAsync(scope, host, "agent.version", ZabbixItemValueType.Character,
            ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        var probe = await LiveFixtures.ProxyProbeAsync(scope, host);
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveProxy(name)
            .WithServer(new DnsEndPoint(trapper.Host, trapper.Port))
            .Listen(IPAddress.Loopback, 0)
            .AllowPeer(IPAddress.Loopback)
            .Configure(o => { o.ConfigurationInterval = TimeSpan.FromSeconds(1); o.DataInterval = TimeSpan.FromSeconds(1); }));
        try
        {
            var proxy = app.Services.GetRequiredKeyedService<ZabbixActiveProxy>(name);
            await LiveApi.EventuallyAsync(() => Task.FromResult(proxy.Configuration.HostsByName.ContainsKey(host.Host) ? "ready" : null),
                "the proxy to receive the host");
            int port = ((IPEndPoint)proxy.Listener!.LocalEndPoints[0]!).Port;
            using var sender = new ZabbixSender("127.0.0.1", port);
            await LiveFixtures.UntilProxiedValuesAreStoredAsync(scope, host, probe, sender);
            await PodmanAsync(Cancel, "run", "--rm", "--read-only", "--network=host", "--entrypoint=/usr/bin/zabbix_sender",
                images.Server, "-z", "127.0.0.1", "-p", port.ToString(CultureInfo.InvariantCulture), "-s", host.Host, "-k", Key, "-o", "43");
            Assert.Equal("43", Assert.Single(await LiveFixtures.HistoryAsync(scope.Server, host[Key], 1)).Value);

            // No passive listeners or host mounts. Each agent gets its own host and version item.
            await CheckAgentAsync(images.Agent, "zabbix_agentd", "StartAgents=0\n", classic, classicItem);
            await CheckAgentAsync(images.Agent2, "zabbix_agent2", "ControlSocket=/tmp/control.sock\nPluginSocket=/tmp/plugin.sock\n", host, item);

            async Task CheckAgentAsync(string image, string program, string settings, LiveFixtures.LiveHost client, LiveFixtures.LiveItem check)
            {
                string config = FormattableString.Invariant($"Hostname={client.Host}\nServerActive=127.0.0.1:{port}\n") +
                    "LogType=console\nPidFile=/tmp/agent.pid\nBufferSend=1\nRefreshActiveChecks=2\n" + settings;
                await WithPeerAsync(image, program, config, async () =>
                    Assert.Equal(images.Release, (await LiveFixtures.HistoryAsync(scope.Server, check, 1))[0].Value));
            }
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_SDK_agent_and_sender_deliver_through_the_official_SQLite_proxy(string version)
    {
        var images = Images(version);
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "sqlite-proxy");
        (string name, string id) = await LiveProxyTests.ProxyAsync(scope, "proxy", active: true);
        const string Key = "zbxtest.active";
        var host = await LiveFixtures.HostAsync(scope, "sdk", [],
            r => r with { MonitoredBy = ZabbixMonitoredBy.Proxy, ProxyId = ulong.Parse(id, CultureInfo.InvariantCulture) });
        var item = await LiveFixtures.ItemAsync(scope, host, Key, ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        var probe = await LiveFixtures.ProxyProbeAsync(scope, host);

        int port = ProxyPort();
        string config = FormattableString.Invariant($"Hostname={name}\nServer={trapper.Host}:{trapper.Port}\nListenPort={port}\n") +
            "ListenIP=127.0.0.1\nLogType=console\nPidFile=/tmp/proxy.pid\nDBName=/tmp/proxy.db\nProxyConfigFrequency=1\n";
        await WithPeerAsync(images.Proxy, "zabbix_proxy", config, async () =>
        {
            // A detached container can still be initializing its database when Podman returns.
            await LiveApi.EventuallyAsync(async () =>
            {
                using var client = new TcpClient();
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, port, Cancel);
                    return "ready";
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
                {
                    return null;
                }
            }, "the SQLite proxy to start listening");
            using var sender = new ZabbixSender("127.0.0.1", port);
            await LiveFixtures.UntilProxiedValuesAreStoredAsync(scope, host, probe, sender);
            await using var agent = ZabbixActiveAgent.CreateBuilder(host.Host)
                .AddServerActive(new DnsEndPoint("127.0.0.1", port))
                .AddItem(Key, _ => "47")
                .Configure(o => { o.HostName = host.Host; o.RefreshInterval = TimeSpan.FromSeconds(1); o.Send.FlushInterval = TimeSpan.FromSeconds(1); })
                .Build();
            await agent.StartAsync(Cancel);
            Assert.Equal("47", (await LiveFixtures.HistoryAsync(scope.Server, item, 1))[0].Value);
            Assert.Equal(Key, agent.Sessions[0].Assignments[item.ItemId].Key.ToString());
        });
    }

    // src/zabbix_proxy/proxy.c limits ListenPort to 1024..32767. Linux's ephemeral ports can all be above it.
    private static int ProxyPort()
    {
        for (int i = 0; i < 20; i++)
        {
            int port = System.Security.Cryptography.RandomNumberGenerator.GetInt32(20000, 32768);
            using var socket = new TcpListener(IPAddress.Loopback, port);
            try
            {
                socket.Start();
                return port;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                // Another process owns this port.
            }
        }
        throw new InvalidOperationException("No free loopback port found in the Zabbix proxy range.");
    }

    private static async Task WithPeerAsync(string image, string program, string config, Func<Task> verify)
    {
        // Finish obtaining the id even on cancellation, so teardown always knows which container to remove.
        Cancel.ThrowIfCancellationRequested();
        string container = await PodmanAsync(CancellationToken.None, "run", "-d", "--read-only", "--network=host",
            "--entrypoint=/bin/sh", image, "-c", "printf '%s' \"$1\" >/tmp/peer.conf && exec \"$2\" -f -c /tmp/peer.conf",
            "peer", config, "/usr/sbin/" + program);
        try
        {
            await verify();
        }
        finally
        {
            await PodmanAsync(CancellationToken.None, "rm", "-f", "--time=3", container);
        }
    }

    private static async Task<string> PodmanAsync(CancellationToken cancel, params string[] arguments)
    {
        var start = new ProcessStartInfo("podman") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancel);
        Task<string> error = process.StandardError.ReadToEndAsync(cancel);
        await process.WaitForExitAsync(cancel);
        Assert.True(process.ExitCode == 0, await error);
        return (await output).Trim();
    }
}
