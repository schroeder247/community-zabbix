// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// A push agent and a proxy each have one trapper. A push agent's is set from code or from a section: a second
/// <c>WithTrapper</c>, of either form, applies its port and settings after the first's on the same trapper, and what it
/// doesn't name stays as the first set it. A proxy's listens where its <c>Listen</c> verbs say, each call adding an
/// endpoint (ADR 0019 §1), or where its document row's <c>Trapper</c> section says.
/// </summary>
public sealed class WithTrapperTests
{
    private static IConfiguration Section(params (string Key, string Value)[] pairs)
        => new ConfigurationBuilder().AddInMemoryCollection(pairs.Select(pair => KeyValuePair.Create(pair.Key, (string?)pair.Value))).Build();

    [Fact]
    public void A_push_agent_s_trapper_from_a_section_after_one_in_code_sets_the_one_trapper_again()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("relay").AddServerActive("zbx-1")
            .WithTrapper(t => t.AllowPeer(IPAddress.Loopback).Services.Configure<ZabbixListenerOptions>(t.Name, o => o.MaxConcurrentConnections = 5))
            .WithTrapper(Section(("Port", "10075"), ("MaxConcurrentConnections", "40")));
        using ServiceProvider provider = services.BuildValidated();
        ZabbixListenerOptions trapper = provider.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get("relay");

        Assert.Single(provider.GetServices<IHostedService>(), service => service is ZabbixTrapperSource);
        Assert.Equal((10075, 40), (trapper.Port, trapper.MaxConcurrentConnections));
        Assert.Equal(["127.0.0.1"], trapper.AllowedPeers);                                      // the section names no peers
    }

    [Fact]
    public void An_active_proxy_s_listen_calls_add_endpoints_to_its_one_trapper()
    {
        var services = new ServiceCollection();
        services.AddZabbixActiveProxy("proxy-01").WithServer("zbx-1")
            .Listen(IPAddress.Any, 10051).AllowPeer(IPNetwork.Parse("10.0.0.0/8")).Configure(o => o.Trapper.MaxConcurrentConnections = 5)
            .ListenAnyIP(10052).Configure(o => o.Trapper.MaxConcurrentConnections = 50);
        using ServiceProvider provider = services.BuildValidated();
        using ZabbixActiveProxy built = ZabbixActiveProxy.CreateBuilder("proxy-01").WithServer("zbx-1").AllowPeer(IPAddress.Loopback)
            .ListenAnyIP(10051).ListenAnyIP(10052).Build();
        ZabbixListenerOptions trapper = provider.GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01").Options.Trapper;

        Assert.Single(provider.GetServices<IHostedService>());                                   // the proxy, which owns its trapper
        Assert.Equal(["0.0.0.0:10051", "[::]:10052"], trapper.GetEndPoints().Select(e => e.ToString()));
        Assert.Equal(50, trapper.MaxConcurrentConnections);
        Assert.Equal(["10.0.0.0/8"], trapper.AllowedPeers);
        Assert.Equal([10051, 10052], built.Options.Trapper.GetEndPoints().Select(e => e.Port));
    }

    [Fact]
    public void A_passive_proxy_s_trapper_section_binds_through_the_proxy_s_Bind_after_its_verbs()
    {
        var services = new ServiceCollection();
        services.AddZabbixPassiveProxy("proxy-dmz").WithVersion("7.4")
            .AllowPeer(IPAddress.Parse("10.0.0.1")).Configure(o => o.Trapper.MaxConcurrentConnections = 5)
            .Bind(Section(("Trapper:Address", "127.0.0.1, ::1"), ("Trapper:Port", "10061")));
        using ServiceProvider provider = services.BuildValidated();
        ZabbixListenerOptions trapper = provider.GetRequiredKeyedService<ZabbixPassiveProxy>("proxy-dmz").Options.Trapper;

        Assert.Equal(["127.0.0.1:10061", "[::1]:10061"], trapper.GetEndPoints().Select(e => e.ToString()));   // Zabbix's ListenIP list
        Assert.Equal(5, trapper.MaxConcurrentConnections);
        Assert.Equal(["10.0.0.1"], trapper.AllowedPeers);
    }
}
