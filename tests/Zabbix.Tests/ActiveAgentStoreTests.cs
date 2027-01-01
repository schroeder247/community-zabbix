// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.Hosting;
using Community.Zabbix.Storage;

namespace Community.Zabbix.Tests;

/// <summary>
/// An active agent over a durable store: what one process couldn't send goes first in the next one's session, under ids of
/// that session, and a value keeps its id however often it's sent again. The server is a listener on loopback; the test waits
/// for its frames.
/// </summary>
public sealed class ActiveAgentStoreTests : IDisposable
{
    private const string Items = """{"response":"success","data":[{"itemid":"101","key":"app.value","delay":"1s"}],"config_revision":"7"}""";
    private const string Refused = """{"response":"failed","info":"the database is down"}""";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"zbx-agent-{Guid.NewGuid():N}");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private static ZabbixActiveAgentBuilder Builder(string value = "1") => ZabbixActiveAgent.CreateBuilder("web-01")
        .AddItem("app.value", _ => value)
        .Configure(o => { o.HeartbeatInterval = TimeSpan.Zero; o.Send.FlushInterval = TimeSpan.FromMilliseconds(100); o.Send.DrainTimeout = TimeSpan.FromMilliseconds(100); });

    private static ZabbixActiveAgentBuilder Use(ZabbixActiveAgentBuilder builder, bool hybrid, string directory) => hybrid ? builder.UseHybridStore(directory) : builder.UseFileStore(directory);

    private static (long Id, string Value)[] Values(JsonElement frame) => [.. frame.GetProperty("data").EnumerateArray().Select(item => (item.GetProperty("id").GetInt64(), item.GetProperty("value").GetString()!))];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_one_process_couldn_t_send_goes_first_in_the_next_one_s_session(bool hybrid)
    {
        string session;
        (long Id, string Value)[] first;
        (long Id, string Value)[] again;
        await using (ActiveAgentTests.FakeServer down = await ActiveAgentTests.FakeServer.StartAsync((kind, _) => kind == "active checks" ? Items : Refused))
        await using (ZabbixActiveAgent agent = Use(Builder("old"), hybrid, _directory).AddServerActive(new System.Net.DnsEndPoint(down.Node.Host, down.Node.Port)).Build())
        {
            await agent.StartAsync(Ct);
            JsonElement frame = await down.NextAsync("agent data").WaitAsync(Guard, Ct);
            session = frame.GetProperty("session").GetString()!;
            first = Values(frame);
            again = Values(await down.NextAsync("agent data").WaitAsync(Guard, Ct));
            await agent.StopAsync(Ct);
        }

        await using ActiveAgentTests.FakeServer up = await ActiveAgentTests.FakeServer.StartAsync((kind, _) => kind == "active checks" ? Items : ActiveAgentTests.Success);
        // The next process is on the first one's store whatever node it's given: the store is named after the agent.
        await using ZabbixActiveAgent next = Use(Builder("new"), hybrid, _directory).AddServerActive(new System.Net.DnsEndPoint(up.Node.Host, up.Node.Port)).Build();
        await next.StartAsync(Ct);
        var received = new List<(long Id, string Value)>();
        string nextSession = "";
        while (!received.Exists(value => value.Value == "new"))
        {
            JsonElement frame = await up.NextAsync("agent data").WaitAsync(Guard, Ct);
            nextSession = frame.GetProperty("session").GetString()!;
            received.AddRange(Values(frame));
        }
        await next.StopAsync(Ct);

        Assert.Equal((1, "old"), first[0]);
        Assert.Equal(first, again[..first.Length]);                                          // sent again, under the same ids
        Assert.NotEqual(session, nextSession);
        Assert.Equal("old", received[0].Value);
        Assert.Equal(received.OrderBy(value => value.Value == "new").Select(value => value.Value), received.Select(value => value.Value));
        Assert.Equal(Enumerable.Range(1, received.Count).Select(id => (long)id), received.Select(value => value.Id));
    }

    [Fact]
    public async Task A_value_comes_back_from_the_files_as_it_was_stored_without_the_id_it_was_sent_under()
    {
        var policy = new ZabbixStorePolicy<ZabbixAgentDataItem> { Name = "web-01" };
        await using (var store = new ZabbixAgentDataStore(_directory, policy, loggers: null, time: null, meters: null))
        {
            await store.WriteAsync(new ZabbixAgentDataItem(ulong.MaxValue, "Ж line\n\0", 1_800_000_000, 999_999_999, null) { Id = 5 }, Ct);
            await store.WriteAsync(new ZabbixAgentDataItem(101, "Unsupported item key.", 1_800_000_001, 0, 1), Ct);
        }

        await using var reopened = new ZabbixAgentDataStore(_directory, policy, loggers: null, time: null, meters: null);
        Assert.True(await reopened.WaitToLeaseAsync(Ct).AsTask().WaitAsync(Guard, Ct));
        var records = new List<ZabbixAgentDataItem>();
        while (reopened.TryLease(out ZabbixStoreEntry<ZabbixAgentDataItem> entry)) records.Add(entry.Record);

        Assert.Equal([new ZabbixAgentDataItem(ulong.MaxValue, "Ж line\n\0", 1_800_000_000, 999_999_999, null), new ZabbixAgentDataItem(101, "Unsupported item key.", 1_800_000_001, 0, 1)], records);
    }

    [Fact]
    public async Task An_active_agent_s_files_are_apart_from_a_file_store_s_of_the_same_name()
    {
        await using var active = new ZabbixAgentDataStore(_directory, new ZabbixStorePolicy<ZabbixAgentDataItem> { Name = "web-01" }, loggers: null, time: null, meters: null);
        await using var push = new ZabbixFileStore(_directory, new ZabbixStorePolicy<ZabbixValue> { Name = "web-01" });

        Assert.NotEqual(push.Location, active.Location);
        Assert.Equal(_directory, Path.GetDirectoryName(active.Location));
    }

    [Fact]
    public async Task The_last_store_chosen_is_the_one_used()
    {
        await using ActiveAgentTests.FakeServer server = await ActiveAgentTests.FakeServer.StartAsync((kind, _) => kind == "active checks" ? Items : ActiveAgentTests.Success);
        await using ZabbixActiveAgent agent = Builder().UseFileStore(_directory).UseMemoryStore().AddServerActive(new System.Net.DnsEndPoint(server.Node.Host, server.Node.Port)).Build();
        await agent.StartAsync(Ct);
        await server.NextAsync("agent data").WaitAsync(Guard, Ct);
        await agent.StopAsync(Ct);

        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public void A_store_choice_that_can_t_work_is_refused_when_the_agent_is_built()
    {
        ZabbixActiveAgentBuilder Agent() => Builder().AddServerActive("zabbix.example");

        Assert.Throws<ArgumentException>(() => Agent().UseFileStore(" "));
        Assert.Throws<ArgumentException>(() => Agent().UseHybridStore(""));
        Assert.Contains("FullMode", Assert.ThrowsAny<Exception>(() => Agent().UseFileStore(_directory).Configure(o => o.FullMode = System.Threading.Channels.BoundedChannelFullMode.DropNewest).Build()).Message, StringComparison.Ordinal);
        Assert.Contains("MemoryBufferSize", Assert.ThrowsAny<Exception>(() => Agent().UseHybridStore(_directory).Configure(o => o.MemoryBufferSize = 1024).Build()).Message, StringComparison.Ordinal);
        Assert.Contains("MemoryBufferAge", Assert.ThrowsAny<Exception>(() => Agent().UseHybridStore(_directory).Configure(o => o.MemoryBufferAge = TimeSpan.FromSeconds(1)).Build()).Message, StringComparison.Ordinal);
    }
}
