// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The testing package's server under real agents: a push agent's values and an active agent's checks reach it on its
/// loopback port, through the verbs the agents already have, and it records each value it took.
/// </summary>
public sealed class FakeZabbixServerTests
{
    [Fact]
    public async Task A_push_agent_s_values_are_received_by_host_and_key()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new FakeZabbixServer();
        await server.StartAsync(cancellationToken);

        await using (ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
            .AddServer(server.EndPoint)
            .AddPoll(new ZabbixItemKey<long>("app.busy.hosts"), TimeSpan.FromMinutes(1), () => 2)
            .Configure(options => options.Send.BatchSize = 1)
            .Build())
        {
            await agent.StartAsync(cancellationToken);
            await ReceivedAsync(server, 1, cancellationToken);
        }

        ZabbixValue value = Assert.Single(server.Received);
        Assert.Equal(("web-01", "app.busy.hosts", "2", true), (value.HostName, value.Key.Name, value.Value, value.IsSupported));
    }

    [Fact]
    public async Task An_active_agent_collects_the_items_the_server_gives_it_and_they_are_received_by_host_and_key()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new FakeZabbixServer();
        server.AddItem("web-01", ZabbixItemKey.Parse("app.queue[orders]"), TimeSpan.FromSeconds(1))
            .AddItem("db-01", ZabbixItemKey.Parse("app.queue[other]"), TimeSpan.FromSeconds(1));
        await server.StartAsync(cancellationToken);

        await using (ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder("web-01")
            .AddServer(server.EndPoint)
            .AddItem("app.queue", key => key.Parameters[0] == "orders" ? "7" : "0")
            .Configure(options => options.Send.BatchSize = 1)
            .Build())
        {
            await agent.StartAsync(cancellationToken);
            await ReceivedAsync(server, 1, cancellationToken);
        }

        Assert.All(server.Received, value => Assert.Equal(("web-01", "app.queue[orders]", "7"), (value.HostName, value.Key.ToString(), value.Value)));
    }

    [Fact]
    public async Task The_server_says_where_it_listens_once_it_has_started()
    {
        await using var server = new FakeZabbixServer();

        Assert.Throws<InvalidOperationException>(() => server.EndPoint);
        await server.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal("127.0.0.1", server.EndPoint.Host);
        Assert.InRange(server.EndPoint.Port, 1, 65535);
    }

    [Fact]
    public async Task An_active_check_is_whole_seconds_of_a_named_host()
    {
        await using var server = new FakeZabbixServer();

        Assert.Throws<ArgumentException>(() => server.AddItem("", ZabbixItemKey.Parse("agent.ping"), TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentException>(() => server.AddItem("web-01", default, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => server.AddItem("web-01", ZabbixItemKey.Parse("agent.ping"), TimeSpan.FromMilliseconds(500)));
        Assert.Throws<ArgumentOutOfRangeException>(() => server.AddItem("web-01", ZabbixItemKey.Parse("agent.ping"), TimeSpan.FromMilliseconds(1500)));
    }

    // Received is read as it stands; a test that needs a count waits for it, never longer than the test's own deadline.
    private static async Task ReceivedAsync(FakeZabbixServer server, int count, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        while (server.Received.Count < count) await Task.Delay(TimeSpan.FromMilliseconds(20), deadline.Token);
    }
}
