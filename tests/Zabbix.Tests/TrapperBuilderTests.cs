// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Community.Zabbix.Listening;
using Community.Zabbix.Protocol;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// A push agent's trapper has a builder of its own (ADR 0019 §2): the peers verbs, the <c>Listen…</c> verbs and the
/// connection verbs reach the trapper's options, under the agent's name, and the agent's own connection is left alone.
/// </summary>
public sealed class TrapperBuilderTests
{
    private const string Key = "1f87b595725ac58dd977beef14b97461a7c1045b9a1c963065002c5473194952";
    private static readonly byte[] OneValue = """{"request":"sender data","data":[{"host":"web01","key":"a","value":"1"}]}"""u8.ToArray();

    private static ZabbixListenerOptions Trapper(ServiceProvider provider, string name)
        => provider.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get(name);

    [Fact]
    public void A_peer_allowed_in_the_trapper_s_builder_reads_back_from_its_options()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("relay").AddServerActive("zbx-1")
            .WithTrapper(t => t.AllowPeer(IPNetwork.Parse("10.0.0.0/8")).AllowPeer(IPAddress.Loopback));
        using ServiceProvider provider = services.BuildValidated();

        Assert.Equal([ZabbixPeer.Parse("10.0.0.0/8"), ZabbixPeer.Parse("127.0.0.1")], Trapper(provider, "relay").ParseAllowedPeers());
    }

    [Fact]
    public void The_trapper_s_builder_has_the_agent_s_name_and_container()
    {
        var services = new ServiceCollection();
        IZabbixTrapperBuilder? seen = null;
        services.AddZabbixPushAgent("relay").AddServerActive("zbx-1").WithTrapper(t => seen = t.AllowPeer(IPAddress.Loopback));

        Assert.Equal("relay", seen!.Name);
        Assert.Same(services, seen.Services);
    }

    [Fact]
    public void A_port_alone_listens_on_every_interface_as_ListenAnyIP_does()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("relay").AddServerActive("zbx-1").WithTrapper(10075).WithTrapper(t => t.AllowPeer(IPAddress.Loopback));
        using ServiceProvider provider = services.BuildValidated();

        Assert.Equal([new IPEndPoint(IPAddress.IPv6Any, 10075)], Trapper(provider, "relay").GetEndPoints());
    }

    [Fact]
    public void A_second_WithTrapper_adds_endpoints_to_the_one_trapper()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("relay").AddServerActive("zbx-1")
            .WithTrapper(t => t.Listen(IPAddress.Loopback, 10075).AllowPeer(IPAddress.Loopback))
            .WithTrapper(t => t.ListenLocalhost(10076));
        using ServiceProvider provider = services.BuildValidated();

        Assert.Single(provider.GetServices<IHostedService>(), service => service is ZabbixTrapperSource);
        Assert.Equal(["127.0.0.1:10075", "127.0.0.1:10076", "[::1]:10076"], Trapper(provider, "relay").GetEndPoints().Select(e => e.ToString()));
    }

    [Fact]
    public void A_trapper_without_a_listen_verb_listens_where_its_options_say()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("relay").AddServerActive("zbx-1").WithTrapper(t => t.AllowPeer(IPAddress.Loopback));
        using ServiceProvider provider = services.BuildValidated();

        Assert.Equal([new IPEndPoint(IPAddress.Any, ZabbixServerNode.DefaultPort)], Trapper(provider, "relay").GetEndPoints());
    }

    [Fact]
    public void The_connection_verbs_set_the_trapper_and_leave_the_agent_s_own_connection_alone()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("relay").AddServerActive("zbx-1")
            .WithTrapper(t => t.ListenAnyIP(0).AllowPeer(IPAddress.Loopback).WithPsk("relay", Convert.FromHexString(Key)).WithTimeout(TimeSpan.FromSeconds(7)));
        using ServiceProvider provider = services.BuildValidated();
        ZabbixListenerOptions trapper = Trapper(provider, "relay");
        ZabbixPushAgentOptions agent = provider.GetRequiredService<IOptionsMonitor<ZabbixPushAgentOptions>>().Get("relay");

        Assert.Equal((ZabbixTlsAcceptModes.Psk, "relay", Key), (trapper.TlsAccept, trapper.Tls?.PskIdentity, trapper.Tls?.Psk));
        Assert.Equal(TimeSpan.FromSeconds(7), trapper.Timeout);
        Assert.Null(agent.Connection.Tls);
    }

    [Fact]
    public void The_trapper_s_builder_refuses_a_missing_delegate()
    {
        var services = new ServiceCollection();
        IZabbixPushAgentBuilder agent = services.AddZabbixPushAgent("relay");

        Assert.Equal("configure", Assert.Throws<ArgumentNullException>(() => agent.WithTrapper((Action<IZabbixTrapperBuilder>)null!)).ParamName);
    }

    [Fact]
    public async Task A_key_allowed_in_the_trapper_s_builder_reaches_the_trapper_s_TLS()
    {
        var services = new ServiceCollection();
        services.AddZabbixPushAgent("relay").AddServerActive("zbx-1")
            .WithTrapper(t => t.Listen(IPAddress.Loopback, 0).AllowPeer(IPAddress.Loopback).AllowPsk("sender-01", Convert.FromHexString(Key)));
        await using ServiceProvider provider = services.BuildValidated();
        ZabbixTrapperSource source = provider.GetRequiredKeyedService<ZabbixTrapperSource>(new ZabbixTrapperKey("relay"));
        await source.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var bound = (IPEndPoint)Assert.Single(source.Listener.LocalEndPoints);
            var node = new ZabbixServerNode(bound.Address.ToString(), bound.Port);
            var psk = new ZabbixConnectionOptions { Tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Psk, PskIdentity = "sender-01", Psk = Key } };

            ReadOnlyMemory<byte> reply = await ZabbixFrames.Connect(node, psk)(OneValue, TestContext.Current.CancellationToken);
            Assert.Equal("success", JsonDocument.Parse(reply).RootElement.GetProperty("response").GetString());
            await Assert.ThrowsAnyAsync<Exception>(async () => await ZabbixFrames.Connect(node)(OneValue, TestContext.Current.CancellationToken));   // unencrypted is refused
        }
        finally { await source.StopAsync(TestContext.Current.CancellationToken); }
    }

    [Fact]
    public async Task A_loopback_address_that_can_t_bind_is_skipped_with_a_warning_that_names_it_and_the_error()
    {
        var options = new ZabbixListenerOptions();
        options.EndPoints.Add(new IPEndPoint(IPAddress.Loopback, 0));
        options.EndPoints.Add(new IPEndPoint(IPAddress.IPv6Loopback, 0));
        options.AllowedPeers.Add("127.0.0.1");
        var logs = new FakeLogCollector();
        using var loggers = new SingleLoggerFactory(new FakeLogger<ZabbixListener>(logs));
        await using var listener = new ZabbixListener(options, static (request, _) => ValueTask.FromResult(request.Payload), new NoIPv6Transport(ListenerTests.Transport()), loggers, time: null, meters: null);

        await listener.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(IPAddress.Loopback, ((IPEndPoint)Assert.Single(listener.LocalEndPoints)).Address);
        FakeLogRecord skipped = Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 6010);
        Assert.Equal(LogLevel.Warning, skipped.Level);
        Assert.Contains("[::1]:0", skipped.Message, StringComparison.Ordinal);
        Assert.Contains(NoIPv6Transport.Error, skipped.Message, StringComparison.Ordinal);
        await listener.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A host without IPv6: an IPv6 address doesn't bind, as the platform refuses an address family it lacks.</summary>
    private sealed class NoIPv6Transport(IConnectionListenerFactory inner) : IConnectionListenerFactory
    {
        public static readonly string Error = new SocketException((int)SocketError.AddressFamilyNotSupported).Message;

        public ValueTask<IConnectionListener> BindAsync(EndPoint endpoint, CancellationToken cancellationToken = default)
            => endpoint is IPEndPoint { AddressFamily: AddressFamily.InterNetworkV6 }
                ? throw new SocketException((int)SocketError.AddressFamilyNotSupported)
                : inner.BindAsync(endpoint, cancellationToken);
    }
}
