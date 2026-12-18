// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// A server verb takes what a listener hands out, an <see cref="IPEndPoint"/>, as well as a <see cref="DnsEndPoint"/>, and
/// refuses another kind of endpoint at the call.
/// </summary>
public sealed class ServerEndPointTests
{
    private static TOptions Options<TOptions>(IServiceCollection services, string name)
        where TOptions : class
    {
        using ServiceProvider provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptionsMonitor<TOptions>>().Get(name);
    }

    [Fact]
    public void Every_server_verb_takes_an_IPEndPoint_as_its_address_and_port()
    {
        EndPoint bound = new IPEndPoint(IPAddress.Loopback, 20051);
        EndPoint v6 = new IPEndPoint(IPAddress.IPv6Loopback, 20052);

        Assert.Equal("127.0.0.1:20051", Options<ZabbixPushAgentOptions>(new ServiceCollection().AddZabbixPushAgent("web-01").AddServerActive(bound).Services, "web-01").ServerActive);
        Assert.Equal("127.0.0.1:20051;[::1]:20052", Options<ZabbixActiveAgentOptions>(new ServiceCollection().AddZabbixActiveAgent("web-01").AddServerActive(cluster => cluster.AddNode(bound).AddNode(v6)).Services, "web-01").ServerActive);
        Assert.Equal("127.0.0.1:20051", Options<ZabbixProxyOptions>(new ServiceCollection().AddZabbixActiveProxy("proxy-01").WithServer(bound).Services, "proxy-01").Server);
        Assert.Equal("[::1]:20052", Options<ZabbixWireClientOptions>(new ServiceCollection().AddZabbixWireClient("trapper").WithServer(v6).Services, "trapper").Server);
    }

    [Fact]
    public void A_DnsEndPoint_still_binds_to_its_own_overload_and_mixes_with_an_IPEndPoint()
    {
        IServiceCollection services = new ServiceCollection().AddZabbixPushAgent("web-01")
            .AddServerActive(new DnsEndPoint("zbx-1", 10051))
            .AddServerActive(cluster => cluster.AddNode(new DnsEndPoint("zbx-2", 10051)).AddNode(new IPEndPoint(IPAddress.Loopback, 10052)))
            .Services;

        Assert.Equal("zbx-1:10051,zbx-2:10051;127.0.0.1:10052", Options<ZabbixPushAgentOptions>(services, "web-01").ServerActive);
    }

    [Fact]
    public void An_endpoint_of_another_kind_is_refused_at_the_call()
    {
        IZabbixPushAgentBuilder agent = new ServiceCollection().AddZabbixPushAgent("web-01");

        ArgumentException refused = Assert.Throws<ArgumentException>(() => agent.AddServerActive(new UnixDomainSocketEndPoint("zabbix.sock")));

        Assert.Equal("node", refused.ParamName);
        Assert.Throws<ArgumentException>(() => ZabbixWireClient.CreateBuilder().WithServer(new UnixDomainSocketEndPoint("zabbix.sock")));
    }
}
