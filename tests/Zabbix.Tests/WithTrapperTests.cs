// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix.Listening;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// A push agent and a proxy each have one trapper (ADR 0013's <c>With…</c>: the one value, set again by a later call), from
/// code or from a section: a second <c>WithTrapper</c>, of either form, applies its port and settings after the first's on
/// the same trapper, and what it doesn't name stays as the first set it.
/// </summary>
public sealed class WithTrapperTests
{
    private static IConfiguration Section(params (string Key, string Value)[] pairs)
        => new ConfigurationBuilder().AddInMemoryCollection(pairs.Select(pair => KeyValuePair.Create(pair.Key, (string?)pair.Value))).Build();

    [Fact]
    public void A_push_agent_s_trapper_from_a_section_after_one_in_code_sets_the_one_trapper_again()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("relay").AddServer("zbx-1")
            .WithTrapper(0, o => { o.AllowedPeers.Add("127.0.0.1"); o.MaxConcurrentConnections = 5; })
            .WithTrapper(Section(("Port", "10075"), ("MaxConcurrentConnections", "40")));
        using ServiceProvider provider = services.BuildValidated();
        ZabbixListenerOptions trapper = provider.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get("relay");

        Assert.Single(provider.GetServices<IHostedService>(), service => service is ZabbixTrapperSource);
        Assert.Equal((10075, 40), (trapper.Port, trapper.MaxConcurrentConnections));
        Assert.Equal(["127.0.0.1"], trapper.AllowedPeers);                                      // the section names no peers
    }

    [Fact]
    public void An_active_proxy_s_later_trapper_in_code_sets_its_one_trapper_again()
    {
        var services = new ServiceCollection();
        services.AddZabbixActiveProxy("proxy-01").WithServer("zbx-1")
            .WithTrapper(10051, o => { o.AllowedPeers.Add("10.0.0.0/8"); o.MaxConcurrentConnections = 5; })
            .WithTrapper(10052, o => o.MaxConcurrentConnections = 50);
        using ServiceProvider provider = services.BuildValidated();
        using ZabbixActiveProxy built = ZabbixActiveProxy.CreateBuilder("proxy-01").WithServer("zbx-1").AllowPeer(IPAddress.Loopback)
            .WithTrapper(10051).WithTrapper(10052).Build();
        ZabbixListenerOptions trapper = provider.GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01").Options.Trapper;

        Assert.Single(provider.GetServices<IHostedService>());                                   // the proxy, which owns its trapper
        Assert.Equal((10052, 50), (trapper.Port, trapper.MaxConcurrentConnections));
        Assert.Equal(["10.0.0.0/8"], trapper.AllowedPeers);
        Assert.Equal(10052, built.Options.Trapper.Port);
    }

    [Fact]
    public void A_passive_proxy_s_trapper_from_a_section_after_one_in_code_sets_its_one_trapper_again()
    {
        var services = new ServiceCollection();
        services.AddZabbixPassiveProxy("proxy-dmz").WithVersion("7.4")
            .WithTrapper(10051, o => { o.AllowedPeers.Add("10.0.0.1"); o.MaxConcurrentConnections = 5; })
            .WithTrapper(Section(("Port", "10061")));
        using ServiceProvider provider = services.BuildValidated();
        ZabbixListenerOptions trapper = provider.GetRequiredKeyedService<ZabbixPassiveProxy>("proxy-dmz").Options.Trapper;

        Assert.Equal((10061, 5), (trapper.Port, trapper.MaxConcurrentConnections));
        Assert.Equal(["10.0.0.1"], trapper.AllowedPeers);
    }
}
