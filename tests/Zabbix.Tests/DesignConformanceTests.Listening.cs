// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix.Tests.Conformance;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// Every builder of something peers connect to says where it listens with Kestrel's verbs, and each call adds one endpoint
/// (ADR 0019 §1). The binding itself is <c>ListenVerbTests</c>'.
/// </summary>
public sealed partial class DesignConformanceTests
{
    // Each builder of something peers connect to, and how to read its listener's options after the verbs.
    private static readonly Dictionary<Type, Func<Func<IZabbixPeersBuilder, IZabbixPeersBuilder>, ZabbixListenerOptions>> PeersBuilders = new()
    {
        [typeof(ZabbixListenerBuilder)] = verbs =>
        {
            ZabbixListenerBuilder builder = ZabbixListener.CreateBuilder().AllowPeer(IPAddress.Loopback);
            verbs(builder);
            using ServiceProvider services = builder.Services.BuildServiceProvider();
            return services.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get(builder.Name);
        },
        [typeof(ZabbixPassiveAgentBuilder)] = verbs =>
        {
            ZabbixPassiveAgentBuilder builder = ZabbixPassiveAgent.CreateBuilder("web-01").AllowPeer(IPAddress.Loopback);
            verbs(builder);
            using ZabbixPassiveAgent agent = builder.Build();
            return agent.Options;
        },
        [typeof(ZabbixActiveProxyBuilder)] = verbs =>
        {
            ZabbixActiveProxyBuilder builder = ZabbixActiveProxy.CreateBuilder("proxy-01").WithServer("zbx-1").AllowPeer(IPAddress.Loopback);
            verbs(builder);
            using ZabbixActiveProxy proxy = builder.Build();
            return proxy.Options.Trapper;
        },
        [typeof(ZabbixPassiveProxyBuilder)] = verbs =>
        {
            ZabbixPassiveProxyBuilder builder = ZabbixPassiveProxy.CreateBuilder("proxy-dmz").WithVersion("7.4").AllowPeer(IPAddress.Loopback);
            verbs(builder);
            using ZabbixPassiveProxy proxy = builder.Build();
            return proxy.Options.Trapper;
        },
    };

    [Fact]
    public void Every_public_builder_of_something_peers_connect_to_is_checked_for_its_listen_verbs()
    {
        Type[] builders = [.. Libraries.PublicTypes
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IZabbixPeersBuilder).IsAssignableFrom(type))
            .OrderBy(type => type.Name, StringComparer.Ordinal)];

        Assert.Equal(PeersBuilders.Keys.OrderBy(type => type.Name, StringComparer.Ordinal), builders);
    }

    [Fact]
    public void Listen_on_every_peers_builder_is_the_component_s_one_endpoint()
    {
        var endPoint = new IPEndPoint(IPAddress.Loopback, 0);
        foreach ((Type type, var read) in PeersBuilders)
        {
            ZabbixListenerOptions options = read(builder => builder.Listen(endPoint));
            Assert.True(options.GetEndPoints().SequenceEqual([endPoint]), type.Name);
        }
    }

    [Fact]
    public void ListenLocalhost_on_every_peers_builder_adds_only_the_two_loopback_addresses()
    {
        foreach ((Type type, var read) in PeersBuilders)
        {
            IReadOnlyList<IPEndPoint> endPoints = read(builder => builder.ListenLocalhost(10070)).GetEndPoints();
            Assert.True(endPoints.Count == 2 && endPoints.All(e => IPAddress.IsLoopback(e.Address) && e.Port == 10070), type.Name);
            Assert.Equal([IPAddress.Loopback, IPAddress.IPv6Loopback], endPoints.Select(e => e.Address));
        }
    }

    [Fact]
    public void ListenLocalhost_on_every_peers_builder_refuses_port_0_as_Kestrel_s_does()
    {
        foreach ((Type type, var read) in PeersBuilders)
            Assert.Equal("port", Assert.Throws<ArgumentOutOfRangeException>(() => read(builder => builder.ListenLocalhost(0))).ParamName);
    }

    [Fact]
    public void Each_listen_call_on_every_peers_builder_adds_an_endpoint_with_its_own_port()
    {
        foreach ((Type type, var read) in PeersBuilders)
        {
            IReadOnlyList<IPEndPoint> endPoints = read(builder => builder.Listen(IPAddress.Loopback, 10071).Listen(IPAddress.Parse("10.0.0.5"), 10072).ListenAnyIP(10073)).GetEndPoints();
            Assert.Equal(["127.0.0.1:10071", "10.0.0.5:10072", "[::]:10073"], endPoints.Select(e => e.ToString()));
        }
    }

    [Fact]
    public void An_address_list_with_no_verb_expands_at_the_one_port_as_Zabbix_s_ListenIP_does()
    {
        var options = new ZabbixListenerOptions { Address = "127.0.0.1, ::1", Port = 10074 };

        Assert.Equal(["127.0.0.1:10074", "[::1]:10074"], options.GetEndPoints().Select(e => e.ToString()));

        options.EndPoints.Add(new IPEndPoint(IPAddress.Loopback, 10075));                       // a verb's endpoint: Address and Port aren't read
        Assert.Equal(["127.0.0.1:10075"], options.GetEndPoints().Select(e => e.ToString()));
    }

    [Fact]
    public void A_listen_verb_on_a_proxy_turns_its_trapper_on()
    {
        using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01").WithServer("zbx-1").AllowPeer(IPAddress.Loopback)
            .Configure(o => o.UseTrapper = false)
            .ListenLocalhost(10076)
            .Build();

        Assert.True(proxy.Options.UseTrapper);
    }
}
