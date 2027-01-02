// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The Zabbix protocol's one client: it belongs to one server or proxy, sends values and asks that server, and reads items
/// from the agents each call names. What each request puts on the wire is pinned on what sends it
/// (<see cref="ZabbixSenderTests"/>, <see cref="ZabbixServerWireTests"/>); these pin the client's own promises.
/// </summary>
public sealed class ZabbixWireClientTests
{
    private static readonly ZabbixValue Value = new("web-01", "app.requests", 42L, DateTimeOffset.UnixEpoch);

    private static ZabbixExchangeCallback Answering(string reply, List<JsonElement>? sent = null) => (request, _) =>
    {
        if (sent is not null && request.Span.IndexOf((byte)'{') == 0) sent.Add(JsonDocument.Parse(request).RootElement.Clone());
        return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(reply));
    };

    private static string Processed(int count) => MockTrapper.Success(count, 0);

    private const string Pong = """{"response":"success","data":{}}""";

    private const string AgentAnswer = """{"version":"7.0.0","variant":1,"data":[{"value":"1"}]}""";

    // ----- which server -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_client_built_from_a_host_and_port_sends_to_it()
    {
        (int port, Task<int> received) = MockTrapper.Collect(1);
        using var wire = new ZabbixWireClient($"127.0.0.1:{port}");

        ZabbixSenderResponse sent = await wire.SendAsync([Value], TestContext.Current.CancellationToken);

        Assert.Equal(1, await received.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(1, sent.Processed);
    }

    [Fact]
    public async Task The_nodes_of_an_HA_cluster_are_tried_in_order()
    {
        (int port, Task<int> received) = MockTrapper.Collect(1);
        using var wire = new ZabbixWireClient($"127.0.0.1:{ClosedPorts.Next()};127.0.0.1:{port}");

        await wire.SendAsync([Value], TestContext.Current.CancellationToken);

        Assert.Equal(1, await received.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_client_built_from_endpoints_tries_them_in_order_as_one_cluster()
    {
        (int port, Task<int> received) = MockTrapper.Collect(1);
        using var wire = new ZabbixWireClient(new DnsEndPoint("127.0.0.1", ClosedPorts.Next()), new DnsEndPoint("127.0.0.1", port));
        using var listened = new ZabbixWireClient(new IPEndPoint(IPAddress.Loopback, port));     // what a listener hands out

        await wire.SendAsync([Value], TestContext.Current.CancellationToken);

        Assert.Equal(1, await received.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal($"127.0.0.1:{port}", listened.Options.Server);
        Assert.Equal("nodes", Assert.ThrowsAny<ArgumentException>(() => new ZabbixWireClient(ReadOnlySpan<DnsEndPoint>.Empty)).ParamName);
        Assert.Equal("nodes", Assert.ThrowsAny<ArgumentException>(() => new ZabbixWireClient(new DnsEndPoint("zbx-1", 10051), new DnsEndPoint("zbx-1", 10051))).ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("zbx1,zbx2")]        // two destinations are two clients
    [InlineData("zbx1;zbx1")]        // ServerActive refuses a node named twice
    [InlineData("a b")]
    public void A_server_that_names_no_one_server_is_refused_where_it_is_passed(string server)
        => Assert.Equal("server", Assert.ThrowsAny<ArgumentException>(() => new ZabbixWireClient(server)).ParamName);

    [Fact]
    public async Task A_request_to_the_server_with_none_set_says_what_to_set()
    {
        using var wire = new ZabbixWireClient();

        InvalidOperationException sending = await Assert.ThrowsAsync<InvalidOperationException>(() => wire.SendAsync([Value], TestContext.Current.CancellationToken));
        InvalidOperationException asking = await Assert.ThrowsAsync<InvalidOperationException>(() => wire.GetStatusAsync(TestContext.Current.CancellationToken));

        Assert.Contains("WithServer", sending.Message, StringComparison.Ordinal);
        Assert.Equal(sending.Message, asking.Message);
    }

    [Fact]
    public async Task A_client_keeps_its_own_copy_of_the_options_it_was_given()
    {
        (int port, Task<int> received) = MockTrapper.Collect(1);
        var options = new ZabbixWireClientOptions { Server = $"127.0.0.1:{port}", Connection = { Timeout = TimeSpan.FromSeconds(10) } };
        await using var wire = new ZabbixWireClient(options);
        options.Server = "a b";                                                            // a change after the client was built doesn't reach it
        options.Connection.Timeout = TimeSpan.Zero;

        await wire.SendAsync([Value], TestContext.Current.CancellationToken);

        Assert.Equal(1, await received.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(($"127.0.0.1:{port}", TimeSpan.FromSeconds(10)), (wire.Options.Server, wire.Options.Connection.Timeout));
        Assert.Null(typeof(ZabbixWireClient).GetProperty(nameof(ZabbixWireClient.Options), System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance));
    }

    [Fact]
    public async Task Options_that_cannot_be_used_fail_the_first_request_as_the_client_s_state()
    {
        using var unparsable = new ZabbixWireClient(new ZabbixWireClientOptions { Server = "a b" });
        using var badConnection = new ZabbixWireClient(new ZabbixWireClientOptions { Server = "127.0.0.1", Connection = new ZabbixConnectionOptions { Timeout = TimeSpan.Zero } });

        InvalidOperationException server = await Assert.ThrowsAsync<InvalidOperationException>(() => unparsable.PingAsync(TestContext.Current.CancellationToken));
        InvalidOperationException connection = await Assert.ThrowsAsync<InvalidOperationException>(() => badConnection.PingAsync(TestContext.Current.CancellationToken));

        Assert.Contains("a b", server.Message, StringComparison.Ordinal);
        Assert.Contains("Timeout", connection.Message, StringComparison.Ordinal);
        Assert.IsType<OptionsValidationException>(connection.InnerException);
    }

    // ----- what the options carry ---------------------------------------------------------------------------------

    [Fact]
    public async Task The_session_goes_with_the_server_s_requests()
    {
        var sent = new List<JsonElement>();
        using var wire = new ZabbixWireClient(Answering(Pong, sent), new ZabbixWireClientOptions { Token = "the-session" }, null, null, null);

        await wire.PingAsync(TestContext.Current.CancellationToken);

        Assert.Equal("the-session", Assert.Single(sent).GetProperty("sid").GetString());
    }

    [Fact]
    public void The_builder_s_token_is_the_options_token()
    {
        using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder().WithServer("zbx-server-01").WithToken("the-session").Build();

        Assert.Equal(("zbx-server-01:10051", "the-session"), (wire.Options.Server, wire.Options.Token));
    }

    [Fact]
    public void Configuration_sets_the_token_by_its_name()
    {
        IConfiguration section = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Server"] = "zbx-server-01", ["Token"] = "the-token" }).Build();

        using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder().Bind(section).Build();

        Assert.Equal("the-token", wire.Options.Token);
    }

    [Fact]
    public async Task The_batch_size_splits_a_send()
    {
        var frames = new List<int>();
        ZabbixExchangeCallback exchange = (request, _) =>
        {
            int values = MockTrapper.Values(request.ToArray());
            frames.Add(values);
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(Processed(values)));
        };
        using var wire = new ZabbixWireClient(exchange, new ZabbixWireClientOptions { BatchSize = 2 }, null, null, null);

        ZabbixSenderResponse sent = await wire.SendAsync(Enumerable.Repeat(Value, 5).ToArray(), TestContext.Current.CancellationToken);

        Assert.Equal([2, 2, 1], frames);
        Assert.Equal(5, sent.Processed);
    }

    [Fact]
    public async Task The_check_timeout_goes_with_an_agent_read()
    {
        var sent = new List<JsonElement>();
        using var wire = new ZabbixWireClient(Answering(AgentAnswer, sent), new ZabbixWireClientOptions { CheckTimeout = TimeSpan.FromSeconds(7) }, null, null, null);

        await wire.GetAgentItemAsync("web-01", "agent.ping", TestContext.Current.CancellationToken);

        Assert.Equal(7, Assert.Single(sent).GetProperty("data")[0].GetProperty("timeout").GetInt32());
    }

    [Theory]
    [InlineData(0, ZabbixWireClientOptions.DefaultMaxBatchBytes, 3)]
    [InlineData(1, 35, 3)]
    [InlineData(1, ZabbixWireClientOptions.DefaultMaxBatchBytes + 1, 3)]
    [InlineData(1, ZabbixWireClientOptions.DefaultMaxBatchBytes, 0)]
    [InlineData(1, ZabbixWireClientOptions.DefaultMaxBatchBytes, 601)]
    [InlineData(1, ZabbixWireClientOptions.DefaultMaxBatchBytes, 1.5)]
    public async Task A_setting_outside_what_the_protocol_takes_is_refused_at_the_first_request(int batchSize, long maxBatchBytes, double checkTimeout)
    {
        ZabbixWireClientOptions options = new() { BatchSize = batchSize, MaxBatchBytes = maxBatchBytes, CheckTimeout = TimeSpan.FromSeconds(checkTimeout) };
        using var sending = new ZabbixWireClient(Answering(Processed(1)), options, null, null, null);
        using var reading = new ZabbixWireClient(Answering(AgentAnswer), options, null, null, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sending.SendAsync([Value], TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => reading.GetAgentItemAsync("web-01", "agent.ping", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("the-session\n")]                                                           // read from a file, with its line end
    [InlineData("the-session\r\n")]
    [InlineData("the session")]
    public async Task A_token_that_is_not_one_word_is_refused_at_validation(string token)
    {
        IConfiguration section = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Server"] = "zbx-server-01", ["Token"] = token }).Build();
        using var given = new ZabbixWireClient(Answering(Pong), new ZabbixWireClientOptions { Token = token }, null, null, null);

        ArgumentException verb = Assert.ThrowsAny<ArgumentException>(() => ZabbixWireClient.CreateBuilder().WithToken(token));
        InvalidOperationException bound = Assert.Throws<InvalidOperationException>(() => ZabbixWireClient.CreateBuilder().Bind(section).Build().Dispose());
        InvalidOperationException first = await Assert.ThrowsAsync<InvalidOperationException>(() => given.PingAsync(TestContext.Current.CancellationToken));

        Assert.Equal("token", verb.ParamName);
        Assert.Contains("line end", bound.Message, StringComparison.Ordinal);
        Assert.IsType<OptionsValidationException>(first.InnerException);
        Assert.DoesNotContain("the-session", verb.Message + bound.Message + first.Message, StringComparison.Ordinal);
    }

    // ----- the token in clear -------------------------------------------------------------------------------------

    // A server on this machine that answers every request as a ping's success; its Frames are what each request carried.
    private static FramesTests.Peer Pinged() => new((stream, _, stopping) => ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(Pong), stopping));

    private static string? Sid(string frame)
    {
        using JsonDocument request = JsonDocument.Parse(frame);
        return request.RootElement.TryGetProperty("sid", out JsonElement sid) ? sid.GetString() : null;
    }

    [Fact]
    public async Task A_token_is_refused_at_the_first_request_when_a_node_on_another_host_is_unencrypted_and_nothing_is_written()
    {
        await using FramesTests.Peer peer = Pinged();
        using var wire = new ZabbixWireClient(new ZabbixWireClientOptions { Server = $"{peer.Node};zbx-server-02", Token = "the-session" });

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => wire.PingAsync(TestContext.Current.CancellationToken));

        Assert.Contains("zbx-server-02:10051", refused.Message, StringComparison.Ordinal);                 // the HA node that isn't this machine
        Assert.Contains(nameof(ZabbixWireClientOptions.AllowUnencryptedCredentials), refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("the-session", refused.Message, StringComparison.Ordinal);
        Assert.False(peer.Frames.Reader.TryRead(out _));                                                   // not even the first node, on this machine, was sent anything
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_test_whose_body_can_hold_credentials_is_held_to_the_token_s_rule_without_a_token(bool item)
    {
        await using FramesTests.Peer peer = Pinged();
        using var wire = new ZabbixWireClient(new ZabbixWireClientOptions { Server = $"{peer.Node};zbx-server-02" });

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            if (item) await wire.TestItemAsync(new ZabbixItemTestRequest(new ZabbixItemTestItem { Password = "hunter2" }), TestContext.Current.CancellationToken);
            else await wire.SendAlertAsync(9, "ops", "s", "hunter2", TestContext.Current.CancellationToken);
        });

        Assert.Contains("zbx-server-02:10051", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", refused.Message, StringComparison.Ordinal);
        Assert.False(peer.Frames.Reader.TryRead(out _));
        await wire.PingAsync(TestContext.Current.CancellationToken);                                       // a request with nothing to keep still goes
    }

    [Fact]
    public async Task A_token_goes_unencrypted_to_a_server_on_this_machine()
    {
        await using FramesTests.Peer peer = Pinged();
        using var wire = new ZabbixWireClient(new ZabbixWireClientOptions { Server = peer.Node.ToString(), Token = "the-session" });

        await wire.PingAsync(TestContext.Current.CancellationToken);

        Assert.Equal("the-session", Sid(await peer.Frames.Reader.ReadAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task AllowUnencryptedCredentials_lets_the_token_go_unencrypted_to_another_host()
    {
        await using FramesTests.Peer peer = Pinged();
        string server = $"{peer.Node};zbx-server-02";
        using var configured = new ZabbixWireClient(new ZabbixWireClientOptions { Server = server, Token = "the-session", AllowUnencryptedCredentials = true });
        using ZabbixWireClient built = ZabbixWireClient.CreateBuilder().WithServer(peer.Node).WithServer("zbx-server-02").WithToken("the-session").AllowUnencryptedCredentials().Build();

        await configured.PingAsync(TestContext.Current.CancellationToken);
        await built.PingAsync(TestContext.Current.CancellationToken);

        Assert.Equal("the-session", Sid(await peer.Frames.Reader.ReadAsync(TestContext.Current.CancellationToken)));
        Assert.Equal("the-session", Sid(await peer.Frames.Reader.ReadAsync(TestContext.Current.CancellationToken)));
        Assert.True(built.Options.AllowUnencryptedCredentials);
    }

    [Fact]
    public async Task A_given_exchange_carries_the_token_whatever_server_the_options_name()
    {
        // The exchange decides how it connects, so the options' Connection doesn't apply to it, and neither does the check.
        var sent = new List<JsonElement>();
        using var wire = new ZabbixWireClient(Answering(Pong, sent), new ZabbixWireClientOptions { Server = "zbx-server-02", Token = "the-session" }, null, null, null);

        await wire.PingAsync(TestContext.Current.CancellationToken);

        Assert.Equal("the-session", Assert.Single(sent).GetProperty("sid").GetString());
    }

    [Theory]
    [InlineData(null, "zbx-server-02", null, false, true)]                                    // no token, nothing to keep
    [InlineData("tok", "zbx-server-02", null, false, false)]
    [InlineData("tok", "zbx-server-02", ZabbixTlsConnectMode.Unencrypted, false, false)]
    [InlineData("tok", "zbx-server-02", ZabbixTlsConnectMode.Psk, false, true)]
    [InlineData("tok", "zbx-server-02", ZabbixTlsConnectMode.Certificate, false, true)]
    [InlineData("tok", "zbx-server-02", null, true, true)]
    [InlineData("tok", "10.0.0.1", null, false, false)]
    [InlineData("tok", "loopback", null, false, false)]                                       // Uri reads it as localhost; a resolver looks it up as written
    [InlineData("tok", "localhost", null, false, true)]
    [InlineData("tok", "LocalHost", null, false, true)]
    [InlineData("tok", "127.0.0.1", null, false, true)]
    [InlineData("tok", "127.0.0.2", null, false, true)]
    [InlineData("tok", "::1", null, false, true)]
    [InlineData("tok", "::ffff:127.0.0.1", null, false, true)]
    public void The_token_goes_unencrypted_only_to_a_loopback_node_unless_the_options_allow_it(string? token, string host, ZabbixTlsConnectMode? tls, bool allow, bool allowed)
    {
        var options = new ZabbixWireClientOptions { Token = token, AllowUnencryptedCredentials = allow };
        options.Connection.Tls = tls is { } mode ? new ZabbixTlsOptions { Mode = mode } : null;

        Assert.Equal(allowed, options.AllowsTokenTo(new ZabbixServerNode(host)));
    }

    // ----- agents -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_client_with_no_server_reads_from_the_agents_each_call_names()
    {
        (int one, Task<string> first) = MockTrapper.Answer(AgentAnswer);
        (int two, Task<string> second) = MockTrapper.Answer(AgentAnswer);
        using var wire = new ZabbixWireClient();

        ZabbixAgentAnswer a = await wire.GetAgentItemAsync($"127.0.0.1:{one}", "agent.ping", TestContext.Current.CancellationToken);
        ZabbixAgentAnswer b = await wire.GetAgentItemAsync($"127.0.0.1:{two}", ZabbixItemKey.Parse("agent.hostname"), TestContext.Current.CancellationToken);

        Assert.Equal(("1", "1"), (a.Value, b.Value));
        Assert.Contains("agent.ping", await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Contains("agent.hostname", await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_agent_named_by_its_endpoint_is_read_as_its_text_reads_it()
    {
        (int one, Task<string> first) = MockTrapper.Answer(AgentAnswer);
        (int two, Task<string> second) = MockTrapper.Answer(AgentAnswer);
        using var wire = new ZabbixWireClient();

        ZabbixAgentAnswer answer = await wire.GetAgentItemAsync(new System.Net.DnsEndPoint("127.0.0.1", one), ZabbixItemKeys.Agent.HostName.Key, TestContext.Current.CancellationToken);
        bool ping = await wire.GetAgentItemAsync(new System.Net.DnsEndPoint("127.0.0.1", two), ZabbixItemKeys.Agent.Ping, TestContext.Current.CancellationToken);

        Assert.Equal(("1", true), (answer.Value, ping));
        Assert.Contains("agent.hostname", await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Contains("agent.ping", await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_agent_endpoint_without_a_port_is_refused_as_the_argument()
    {
        using var wire = new ZabbixWireClient();

        ArgumentException portless = await Assert.ThrowsAsync<ArgumentException>(() => wire.GetAgentItemAsync(new System.Net.DnsEndPoint("web-01", 0), ZabbixItemKeys.Agent.Ping.Key, TestContext.Current.CancellationToken));
        ArgumentNullException missing = await Assert.ThrowsAsync<ArgumentNullException>(() => wire.GetAgentItemAsync((System.Net.DnsEndPoint)null!, ZabbixItemKeys.Agent.Ping, TestContext.Current.CancellationToken));

        Assert.Equal(("agent", "agent"), (portless.ParamName, missing.ParamName));
    }

    [Fact]
    public void An_agent_listens_on_10050_unless_it_names_another_port()
        => Assert.Equal(10050, ZabbixWireClient.DefaultAgentPort);

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a b")]
    public async Task An_agent_that_does_not_parse_is_refused_as_the_argument(string agent)
    {
        using var wire = new ZabbixWireClient();

        ArgumentException refused = await Assert.ThrowsAnyAsync<ArgumentException>(() => wire.GetAgentItemAsync(agent, "agent.ping", TestContext.Current.CancellationToken));

        Assert.Equal("agent", refused.ParamName);
    }

    [Fact]
    public async Task What_a_client_learns_about_an_older_agent_stays_with_that_agent()
    {
        var requests = new List<string>();
        ZabbixExchangeCallback exchange = (request, _) =>
        {
            string text = Encoding.UTF8.GetString(request.Span);
            requests.Add(text);
            bool older = requests.Count <= 3;       // the first agent is older than 7.0: it reads JSON as a key
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(older ? "1" : AgentAnswer));
        };
        using var wire = new ZabbixWireClient(exchange);

        await wire.GetAgentItemAsync("old-agent", "agent.ping", TestContext.Current.CancellationToken);   // JSON, then plaintext
        await wire.GetAgentItemAsync("old-agent", "agent.ping", TestContext.Current.CancellationToken);   // plaintext at once
        await wire.GetAgentItemAsync("new-agent", "agent.ping", TestContext.Current.CancellationToken);   // JSON again

        Assert.Equal(4, requests.Count);
        Assert.Equal([true, false, false, true], requests.Select(request => request.StartsWith('{')));
    }

    private sealed class Unbuildable(IComparer<Version> missing)
    {
        public IComparer<Version> Comparer => missing;
    }

    [Fact]
    public void A_builder_whose_services_cannot_be_built_says_so_as_its_state()
    {
        // As every builder's Build() does: a registration in Services whose constructor needs what nobody registered is the
        // builder's state, an InvalidOperationException, with the container's failure inside.
        ZabbixWireClientBuilder builder = ZabbixWireClient.CreateBuilder().WithServer("zbx-server-01");
        builder.Services.AddSingleton<Unbuildable>();

        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => builder.Build().Dispose());

        Assert.IsType<AggregateException>(refused.InnerException);
    }

    // An exchange for two agents told apart by the key asked: old.key goes to an agent older than 7.0, which reads the JSON
    // request as a key and answers in plaintext; any other key to an agent that answers in JSON.
    private static ZabbixExchangeCallback OldAndNewAgents(List<string> requests) => (request, _) =>
    {
        string text = Encoding.UTF8.GetString(request.Span);
        requests.Add(text);
        return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(text.Contains("old.key", StringComparison.Ordinal) ? "1" : AgentAnswer));
    };

    [Fact]
    public async Task What_a_client_learns_about_an_agent_holds_however_the_agent_is_named()
    {
        var requests = new List<string>();
        using var wire = new ZabbixWireClient(OldAndNewAgents(requests));

        await wire.GetAgentItemAsync("old-agent", "old.key", TestContext.Current.CancellationToken);                          // JSON, then plaintext
        await wire.GetAgentItemAsync("OLD-AGENT:10050", "old.key", TestContext.Current.CancellationToken);                    // the same agent: plaintext at once
        await wire.GetAgentItemAsync(new DnsEndPoint("old-agent", 10050), ZabbixItemKey.Parse("old.key"), TestContext.Current.CancellationToken);  // and again
        ZabbixAgentAnswer byText = await wire.GetAgentItemAsync(new DnsEndPoint("old-agent", 10050), "old.key", TestContext.Current.CancellationToken);   // the key as text, as with the agent as text

        Assert.Equal("1", byText.Value);
        Assert.Equal([true, false, false, false, false], requests.Select(request => request.StartsWith('{')));
    }

    [Fact]
    public async Task A_client_remembers_a_bounded_number_of_agents()
    {
        // A client in a container lives as long as the process, and a service may read from a whole fleet through it: past
        // MaxAgents agents it forgets what it learned, and an older agent is asked in JSON again before plaintext.
        var requests = new List<string>();
        using var wire = new ZabbixWireClient(OldAndNewAgents(requests));
        await wire.GetAgentItemAsync("old-agent", "old.key", TestContext.Current.CancellationToken);

        for (int agent = 0; agent < ZabbixWireClient.MaxAgents; agent++)
            await wire.GetAgentItemAsync($"agent-{agent}", "agent.ping", TestContext.Current.CancellationToken);
        await wire.GetAgentItemAsync("old-agent", "old.key", TestContext.Current.CancellationToken);

        Assert.Equal([true, false, true, false], requests.Where(request => request.Contains("old.key", StringComparison.Ordinal)).Select(request => request.StartsWith('{')));
    }

    [Fact]
    public async Task A_read_from_an_agent_may_take_its_check_timeout_and_the_agent_is_asked_once()
    {
        // The agent is told the check's timeout, 10 s, so the connection's own deadline, 2 s, must not cut the read short and
        // have the pipeline ask again: zabbix_get and the server's poller give a read its timeout and a second more.
        var time = new FakeTimeProvider();
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var agent = new FramesTests.Peer(async (stream, _, stopping) =>
        {
            await answer.Task.WaitAsync(stopping);
            await ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(AgentAnswer), stopping);
        });
        using var wire = new ZabbixWireClient(new ZabbixWireClientOptions
        {
            Connection = new ZabbixConnectionOptions { Timeout = TimeSpan.FromSeconds(2) },
            CheckTimeout = TimeSpan.FromSeconds(10),
            Resilience = RetryTesting.RequestAtOnce(),
        }, null, time, null);

        Task<ZabbixAgentAnswer> reading = wire.GetAgentItemAsync(agent.Node.ToString(), "slow.check", TestContext.Current.CancellationToken);
        await agent.Frames.Reader.ReadAsync(TestContext.Current.CancellationToken);           // the agent has the request
        time.Advance(TimeSpan.FromSeconds(5));                                                  // past the connection's deadline, within the check's
        answer.SetResult();

        Assert.Equal("1", (await reading).Value);
        Assert.False(agent.Frames.Reader.TryRead(out _));                                       // asked once
    }

    [Fact]
    public async Task A_failure_on_the_second_node_names_the_second_node()
    {
        // The first node refuses the connect, so the link fails over to the second, a standby that resets the request: the
        // failure and its log name the node that failed, not the first one configured.
        await using var standby = new FramesTests.Peer(FramesTests.Peer.Reset);
        var logs = new FakeLogCollector();
        using var provider = new FakeLoggerProvider(logs);
        using var loggers = new LoggerFactory([provider]);
        using var wire = new ZabbixWireClient(new ZabbixWireClientOptions { Server = $"127.0.0.1:{ClosedPorts.Next()};{standby.Node}", Resilience = RetryTesting.RequestAtOnce() }, loggers, null, null);

        Exception failure = await Assert.ThrowsAnyAsync<Exception>(() => wire.PingAsync(TestContext.Current.CancellationToken));

        Assert.Equal("status.get", failure.Data["Zabbix.Request"]);
        Assert.Equal(standby.Node.ToString(), failure.Data["Zabbix.Node"]);
        FakeLogRecord failed = Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 1302);
        Assert.Contains(failed.StructuredState!, pair => pair is { Key: "Node" } && pair.Value == standby.Node.ToString());
    }

    // ----- redirects ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_send_follows_a_proxy_group_s_redirect_and_a_request_to_the_server_does_not()
    {
        await using var target = new FramesTests.Peer((stream, _, stopping) => ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(Processed(1)), stopping));
        byte[] redirect = Encoding.UTF8.GetBytes($$"""{"redirect":{"revision":1,"address":"{{target.Node}}"},"response":"failed"}""");
        await using var moved = new FramesTests.Peer((stream, _, stopping) => ZabbixHeader.WriteAsync(stream, redirect, stopping));
        using var sending = new ZabbixWireClient(moved.Node.ToString());
        using var asking = new ZabbixWireClient(new ZabbixWireClientOptions { Server = moved.Node.ToString() }.RetryingAtOnce());

        ZabbixSenderResponse sent = await sending.SendAsync([Value], TestContext.Current.CancellationToken);
        Exception? refused = await Record.ExceptionAsync(() => asking.PingAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, sent.Processed);
        Assert.Equal(1, target.Frames.Reader.Count);       // only the send reached the redirect's target
        Assert.NotNull(refused);
    }

    // ----- lifetime and logging -----------------------------------------------------------------------------------

    [Fact]
    public async Task A_disposed_client_refuses_every_request_naming_itself()
    {
        var wire = new ZabbixWireClient("127.0.0.1:9");
        await wire.DisposeAsync();
        await wire.DisposeAsync();

        ObjectDisposedException sending = await Assert.ThrowsAsync<ObjectDisposedException>(() => wire.SendAsync([Value], TestContext.Current.CancellationToken));
        ObjectDisposedException reading = await Assert.ThrowsAsync<ObjectDisposedException>(() => wire.GetAgentItemAsync("web-01", "agent.ping", TestContext.Current.CancellationToken));

        Assert.Equal((typeof(ZabbixWireClient).FullName, typeof(ZabbixWireClient).FullName), (sending.ObjectName, reading.ObjectName));
    }

    [Fact]
    public async Task A_client_from_the_container_outlives_a_caller_s_dispose_until_the_container_is_disposed()
    {
        (int port, Task<int> received) = MockTrapper.Collect(2);
        var services = new ServiceCollection();
        services.AddZabbixWireClient("prod").WithServer($"127.0.0.1:{port}");
        await using ServiceProvider provider = services.BuildServiceProvider();
        ZabbixWireClient wire = provider.GetRequiredService<IZabbixWireClientFactory>().CreateClient("prod");
        ZabbixWireClient injected = provider.GetRequiredKeyedService<ZabbixWireClient>("prod");
        await using ZabbixWireClient built = ZabbixWireClient.CreateBuilder().WithServer($"127.0.0.1:{port}").Build();

        DisposeAsACallerWould(wire);                                                       // the container's client: left running
        await wire.DisposeAsync();
        await wire.SendAsync([Value], TestContext.Current.CancellationToken);
        await injected.SendAsync([Value], TestContext.Current.CancellationToken);
        Assert.Equal(2, await received.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        await provider.DisposeAsync();                                                     // the container releases it
        await built.DisposeAsync();                                                        // a builder's client is its caller's

        Assert.Same(wire, injected);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => wire.SendAsync([Value], TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => built.SendAsync([Value], TestContext.Current.CancellationToken));
    }

    // A caller's using block, written by code that doesn't know the client is the container's.
    private static void DisposeAsACallerWould(IDisposable disposable) => disposable.Dispose();

    [Fact]
    public async Task A_given_exchange_stays_the_caller_s()
    {
        int calls = 0;
        ZabbixExchangeCallback exchange = (_, _) =>
        {
            calls++;
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(Pong));
        };
        var wire = new ZabbixWireClient(exchange);
        await wire.PingAsync(TestContext.Current.CancellationToken);

        await wire.DisposeAsync();
        await exchange(ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken);

        Assert.Equal(2, calls);
        Assert.Empty(wire.Links);
    }

    [Fact]
    public async Task All_of_a_client_s_logs_carry_its_name()
    {
        var logs = new FakeLogCollector();
        using var provider = new FakeLoggerProvider(logs);
        using var loggers = new LoggerFactory([provider]);
        ZabbixExchangeCallback exchange = (request, _) => ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(
            request.Span.IndexOf("sender data"u8) >= 0 ? Processed(1) : request.Span.IndexOf("status.get"u8) >= 0 ? Pong : AgentAnswer));
        using var wire = new ZabbixWireClient(exchange, new ZabbixWireClientOptions(), loggers, null, null);

        await wire.SendAsync([Value], TestContext.Current.CancellationToken);
        await wire.PingAsync(TestContext.Current.CancellationToken);
        await wire.GetAgentItemAsync("web-01", "agent.ping", TestContext.Current.CancellationToken);

        // The client's resilience pipeline logs under Polly's own category, as every Polly pipeline does, and at Debug.
        IReadOnlyList<FakeLogRecord> polly = [.. logs.GetSnapshot().Where(record => record.Category == "Polly")];
        Assert.NotEmpty(logs.GetSnapshot());
        Assert.All(logs.GetSnapshot().Except(polly), record => Assert.Equal(typeof(ZabbixWireClient).FullName, record.Category));
        Assert.All(polly, record => Assert.Equal(LogLevel.Debug, record.Level));
    }

    // ----- standing in for it ---------------------------------------------------------------------------------------

    private sealed class Stand : ZabbixWireClient
    {
        public List<string> Calls { get; } = [];

        public override Task<ZabbixSenderResponse> SendAsync(IReadOnlyCollection<ZabbixValue> values, CancellationToken cancellationToken = default)
        {
            Calls.Add("send");
            return Task.FromResult(new ZabbixSenderResponse(values.Count, 0, values.Count, TimeSpan.Zero, "scripted"));
        }

        public override Task<ZabbixAgentAnswer> GetAgentItemAsync(string agent, ZabbixItemKey key, CancellationToken cancellationToken = default)
        {
            Calls.Add(agent);
            return Task.FromResult(ZabbixAgentAnswer.Supported(key, "stood in"));
        }

        public override Task PingAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add("ping");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_test_stands_in_for_the_client_by_overriding_its_virtual_members()
    {
        using var stand = new Stand();

#pragma warning disable xUnit1051 // a call that leaves the optional token out is what this pins
        ZabbixSenderResponse sent = await stand.SendAsync([Value]);
        ZabbixAgentAnswer read = await stand.GetAgentItemAsync("web-01", "agent.ping");
#pragma warning restore xUnit1051
        await stand.PingAsync(TestContext.Current.CancellationToken);

        Assert.Equal((1, "stood in"), (sent.Processed, read.Value));
        Assert.Equal(["send", "web-01", "ping"], stand.Calls);
    }

    [Fact]
    public async Task A_connection_refused_is_the_failure_it_always_was()
    {
        using var wire = new ZabbixWireClient(new ZabbixWireClientOptions { Server = $"127.0.0.1:{ClosedPorts.Next()}" }.RetryingAtOnce());

        await Assert.ThrowsAsync<SocketException>(() => wire.SendAsync([Value], TestContext.Current.CancellationToken));
    }
}
