// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using Community.Zabbix.Listening;
using Community.Zabbix.Protocol;

namespace Community.Zabbix.Tests;

/// <summary>
/// Where a listener binds (ADR 0019 §1): a socket per endpoint the <c>Listen…</c> verbs add, or per address of the
/// configuration's list, each with the port the platform picked for port 0; <c>[::]</c> takes both families, and a peer
/// that reaches it over IPv4 is checked as its IPv4 address.
/// </summary>
public sealed class ListenVerbTests
{
    private static ValueTask<ReadOnlyMemory<byte>> Echo(ZabbixRequest request, CancellationToken _) => ValueTask.FromResult(request.Payload);

    private static async Task<ReadOnlyMemory<byte>> SendAsync(IPAddress address, int port)
        => await ZabbixFrames.Connect(new ZabbixServerNode(address.ToString(), port))("hello"u8.ToArray(), TestContext.Current.CancellationToken);

    private static int PortOf(EndPoint endPoint) => ((IPEndPoint)endPoint).Port;

    // Why these tests can't use IPv6 here, or null when they can. A platform can report IPv6 support and still refuse ::1 or a
    // dual-mode socket (IPv6 turned off on the adapter, or a container without it): the listener then warns and goes on with
    // IPv4, so a test of what IPv6 does skips rather than fails.
    private static readonly Lazy<string?> s_noIPv6 = new(() =>
    {
        if (!Socket.OSSupportsIPv6) return "The host has no IPv6.";
        try
        {
            using var loopback = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
            loopback.Bind(new IPEndPoint(IPAddress.IPv6Loopback, 0));
            using var dual = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { DualMode = true };
            dual.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
            return null;
        }
        catch (SocketException failure)
        {
            return $"The host can't bind [::1] or a dual-mode [::] socket ({failure.SocketErrorCode}).";
        }
    });

    [Fact]
    public async Task Two_listen_calls_bind_two_sockets_and_each_answers()
    {
        await using ZabbixListener listener = ZabbixListener.CreateBuilder()
            .Listen(IPAddress.Loopback, 0)
            .Listen(new IPEndPoint(IPAddress.Loopback, 0))
            .AllowPeer(IPAddress.Loopback)
            .OnRequest(Echo)
            .Build();
        Assert.Empty(listener.LocalEndPoints);

        await listener.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, listener.LocalEndPoints.Count);
        Assert.NotEqual(PortOf(listener.LocalEndPoints[0]), PortOf(listener.LocalEndPoints[1]));
        foreach (EndPoint bound in listener.LocalEndPoints)
            Assert.Equal("hello"u8.ToArray(), (await SendAsync(IPAddress.Loopback, PortOf(bound))).ToArray());
        await listener.StopAsync(TestContext.Current.CancellationToken);
        Assert.Empty(listener.LocalEndPoints);
    }

    [Fact]
    public async Task ListenAnyIP_accepts_on_both_loopback_addresses_with_one_socket()
    {
        Assert.SkipWhen(s_noIPv6.Value is not null, s_noIPv6.Value ?? string.Empty);
        await using ZabbixListener listener = ZabbixListener.CreateBuilder()
            .ListenAnyIP(0)
            .AllowPeer(IPAddress.Loopback)
            .AllowPeer(IPAddress.IPv6Loopback)
            .OnRequest(Echo)
            .Build();

        await listener.StartAsync(TestContext.Current.CancellationToken);

        var bound = (IPEndPoint)Assert.Single(listener.LocalEndPoints);
        Assert.Equal(IPAddress.IPv6Any, bound.Address);
        Assert.Equal("hello"u8.ToArray(), (await SendAsync(IPAddress.Loopback, bound.Port)).ToArray());
        Assert.Equal("hello"u8.ToArray(), (await SendAsync(IPAddress.IPv6Loopback, bound.Port)).ToArray());
    }

    [Fact]
    public async Task An_address_list_in_the_options_binds_a_socket_per_address()
    {
        Assert.SkipWhen(s_noIPv6.Value is not null, s_noIPv6.Value ?? string.Empty);
        await using ZabbixListener listener = ZabbixListener.CreateBuilder()
            .Configure(o => (o.Address, o.Port) = ("127.0.0.1,::1", 0))
            .AllowPeer(IPAddress.Loopback)
            .AllowPeer(IPAddress.IPv6Loopback)
            .OnRequest(Echo)
            .Build();

        await listener.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal([IPAddress.Loopback, IPAddress.IPv6Loopback], listener.LocalEndPoints.Select(e => ((IPEndPoint)e).Address));
    }

    [Fact]
    public async Task A_peer_reaching_a_dual_mode_socket_over_IPv4_is_admitted_by_its_IPv4_address()
    {
        Assert.SkipWhen(s_noIPv6.Value is not null, s_noIPv6.Value ?? string.Empty);
        EndPoint? seen = null;
        await using ZabbixListener listener = ZabbixListener.CreateBuilder()
            .ListenAnyIP(0)
            .AllowPeer(IPAddress.Loopback)
            .OnRequest((request, ct) =>
            {
                seen = request.Peer;
                return Echo(request, ct);
            })
            .Build();
        await listener.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal("hello"u8.ToArray(), (await SendAsync(IPAddress.Loopback, PortOf(listener.LocalEndPoints[0]))).ToArray());
        Assert.Equal(IPAddress.Loopback.MapToIPv6(), ((IPEndPoint)seen!).Address);                // it arrives as ::ffff:127.0.0.1
    }

    [Fact]
    public async Task A_peer_reaching_a_dual_mode_socket_over_IPv4_is_refused_when_its_IPv4_address_is_not_allowed()
    {
        Assert.SkipWhen(s_noIPv6.Value is not null, s_noIPv6.Value ?? string.Empty);
        await using ZabbixListener listener = ZabbixListener.CreateBuilder()
            .ListenAnyIP(0)
            .AllowPeer(IPAddress.Parse("10.0.0.5"))
            .OnRequest(Echo)
            .Build();
        await listener.StartAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<Exception>(() => SendAsync(IPAddress.Loopback, PortOf(listener.LocalEndPoints[0])));
    }

    [Fact]
    public async Task The_allowed_list_reads_an_IPv4_mapped_peer_as_its_IPv4_address()
    {
        ZabbixAllowedPeers allowed = ZabbixAllowedPeers.Parse("10.0.0.5", null);

        Assert.True(await allowed.ContainsAsync(IPAddress.Parse("::ffff:10.0.0.5"), TestContext.Current.CancellationToken));
        Assert.False(await allowed.ContainsAsync(IPAddress.Parse("::ffff:10.0.0.6"), TestContext.Current.CancellationToken));
    }
}
