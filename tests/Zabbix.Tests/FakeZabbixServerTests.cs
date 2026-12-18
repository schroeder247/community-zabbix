// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Protocol;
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
            .AddServerActive(server.EndPoint)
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
            .AddServerActive(server.EndPoint)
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

    [Fact]
    public async Task A_refused_host_s_values_fail_beside_the_others_as_the_trapper_counts_an_unknown_host_s()
    {
        await using var server = new FakeZabbixServer();
        server.Refuse("web-01");
        await server.StartAsync(TestContext.Current.CancellationToken);
        using var sender = new ZabbixSender(server.EndPoint.Host, server.EndPoint.Port);

        ZabbixSenderResponse taken = await sender.SendAsync(
            [new ZabbixValue("web-01", "app.busy", "1", DateTimeOffset.UnixEpoch), new ZabbixValue("web-02", "app.busy", "1", DateTimeOffset.UnixEpoch)],
            TestContext.Current.CancellationToken);

        // The server answers a sender success and counts each value whose host it doesn't know as failed.
        Assert.Equal((1, 1, 2), (taken.Processed, taken.Failed, taken.Total));
        Assert.Equal(["web-02"], server.Received.Select(value => value.HostName));
    }

    [Fact]
    public async Task A_refused_host_s_agent_data_is_answered_success_with_nothing_taken_and_its_active_checks_fail()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new FakeZabbixServer();
        server.AddItem("web-01", ZabbixItemKey.Parse("app.queue[orders]"), TimeSpan.FromSeconds(1)).Refuse("web-01");
        await server.StartAsync(cancellationToken);

        JsonElement checks = await ExchangeAsync(server, """{"request":"active checks","host":"web-01","version":"7.4.15","variant":1}""", cancellationToken);
        JsonElement data = await ExchangeAsync(server,
            """{"request":"agent data","session":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","host":"web-01","version":"7.4.15","variant":1,"data":[{"id":1,"itemid":1,"value":"7","clock":1,"ns":0}]}""",
            cancellationToken);

        // As the server answers a host it doesn't know: no checks, and an agent told its data is done with, so it doesn't send it again.
        Assert.Equal(("failed", "The fake server doesn't know the host web-01."), (checks.GetProperty("response").GetString(), checks.GetProperty("info").GetString()));
        Assert.Equal(("success", "The fake server doesn't know the host web-01."), (data.GetProperty("response").GetString(), data.GetProperty("info").GetString()));
        Assert.Empty(server.Received);
    }

    [Fact]
    public async Task An_agent_s_value_is_taken_by_its_item_id_whichever_host_the_item_is_of()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new FakeZabbixServer();
        server.AddItem("web-01", ZabbixItemKey.Parse("app.queue[orders]"), TimeSpan.FromSeconds(1));
        await server.StartAsync(cancellationToken);

        JsonElement data = await ExchangeAsync(server,
            """{"request":"agent data","session":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","host":"web-02","version":"7.4.15","variant":1,"data":[{"id":1,"itemid":1,"value":"7","clock":1,"ns":0}]}""",
            cancellationToken);

        // The server finds the item by its id and doesn't compare the item's host with the frame's.
        Assert.StartsWith("processed: 1; failed: 0; total: 1;", data.GetProperty("info").GetString(), StringComparison.Ordinal);
        Assert.Equal([("web-01", "app.queue[orders]")], server.Received.Select(value => (value.HostName, value.Key.ToString())));
    }

    // One frame to the server and its reply, as an agent exchanges it.
    private static async Task<JsonElement> ExchangeAsync(FakeZabbixServer server, string json, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(server.EndPoint.Host, server.EndPoint.Port, cancellationToken);
        await using NetworkStream stream = client.GetStream();
        await ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(json), cancellationToken);
        using JsonDocument reply = JsonDocument.Parse(await ZabbixHeader.ReadAsync(stream, cancellationToken));
        return reply.RootElement.Clone();
    }

    [Fact]
    public async Task The_trapper_s_seconds_spent_are_measured_on_the_server_s_clock()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        await using var server = new FakeZabbixServer(time);
        await server.StartAsync(TestContext.Current.CancellationToken);
        using var sender = new ZabbixSender(server.EndPoint.Host, server.EndPoint.Port);

        ZabbixSenderResponse taken = await sender.SendAsync([new ZabbixValue("web-01", "app.busy", "1", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.Zero, taken.TimeSpent);
        Assert.Throws<ArgumentNullException>("timeProvider", () => new FakeZabbixServer(null!));
    }
}
