// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.Tests;

/// <summary>
/// A proxy admits a trapped value by Zabbix's own rules (<c>sender_item_validator</c>,
/// <c>agent_item_validator</c>): the item's type, its <c>trapper_hosts</c> with macros resolved, the literal key, and,
/// per protocol version, what an empty allowed-hosts list means.
/// </summary>
public sealed class ProxyAdmissionTests
{
    private static readonly ZabbixComponentVersion V70 = new(7, 0, 31);
    private static readonly ZabbixComponentVersion V80 = new(8, 0, 0);

    private static ZabbixProxyConfiguration Config(string items, string macros = "")
    {
        string reply = """
            {"full_sync":1,"config_revision":1,"data":{
             "hosts":{"fields":["hostid","host","status","name"],"data":[[10,"web-01",0,"Web 01"],[11,"off-01",1,"Off 01"]]},
             "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[
            """ + items + "]}" + macros + "}}";
        using JsonDocument document = JsonDocument.Parse(reply);
        return ZabbixProxyConfiguration.Empty.Merge(document.RootElement);
    }

    private static ValueTask<ZabbixProxyAdmission> RuleAsync(ZabbixProxyConfiguration config, ZabbixComponentVersion? protocol = null, ZabbixPeerResolverCallback? resolve = null)
        => ZabbixProxyAdmission.CreateAsync(config, protocol ?? V70, resolve ?? ((_, _) => ValueTask.FromResult<IReadOnlyList<IPAddress>>([])), TestContext.Current.CancellationToken);

    private static ZabbixValue Value(string key, string host = "web-01") => new(host, key, "1", DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(2, 0, null)]
    [InlineData(19, 1, null)]
    [InlineData(19, 0, "trapping is not enabled")]
    [InlineData(0, 0, "item type \"0\" cannot be used with traps")]
    [InlineData(7, 0, "item type \"7\" cannot be used with traps")]
    public async Task Sender_data_is_taken_by_a_trapper_item_or_an_http_agent_item_that_allows_traps(int type, int allowTraps, string? refusal)
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config($"[100,{type},10,\"k\",0,\"\",{allowTraps}]"));

        Assert.Equal(refusal, rule.GetRefusalReason(Value("k"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
    }

    [Fact]
    public async Task A_name_the_resolver_refuses_outright_admits_no_one_and_fails_nothing_else()
    {
        // Dns.GetHostAddressesAsync throws ArgumentOutOfRangeException for a name past 255 characters, as a macro that held
        // a list resolves to: the rule must still be made (it was the configuration loop's end), and the name admits no one.
        string name = new('a', 300);
        ZabbixProxyAdmission rule = await RuleAsync(Config($$"""[100,2,10,"k",0,"{{name}}",0]"""),
            resolve: (host, _) => host.Length > 255 ? throw new ArgumentOutOfRangeException(nameof(host)) : ValueTask.FromResult<IReadOnlyList<IPAddress>>([IPAddress.Loopback]));

        Assert.StartsWith("the peer 127.0.0.1 is not one of the item's allowed hosts", rule.GetRefusalReason(Value("k"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Agent_data_is_taken_only_by_an_active_agent_item()
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config("""[100,7,10,"active",0,"",0],[101,2,10,"trap",0,"",0]"""));

        Assert.Null(rule.GetRefusalReason(Value("active"), ZabbixProxyTrapRequest.AgentData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
        Assert.NotNull(rule.GetRefusalReason(Value("trap"), ZabbixProxyTrapRequest.AgentData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
    }

    [Theory]
    [InlineData("7.0", true)]
    [InlineData("8.0", false)]
    public async Task An_empty_trapper_hosts_admits_everyone_on_7_x_and_no_one_from_8_0(string protocol, bool admitted)
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config("""[100,2,10,"k",0,"",0]"""), protocol == "7.0" ? V70 : V80);

        Assert.Equal(admitted, rule.GetRefusalReason(Value("k"), ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("192.0.2.7"), ZabbixConnectionSecurity.Unencrypted) is null);
    }

    [Fact]
    public async Task The_8_0_default_resolves_through_the_global_macro_and_a_mapped_peer_matches_its_ipv4_form()
    {
        using JsonDocument document = JsonDocument.Parse(ProxyConfigFixtures.Full80);
        ZabbixProxyConfiguration config = ZabbixProxyConfiguration.Empty.Merge(document.RootElement);
        ZabbixProxyAdmission rule = await RuleAsync(config, V80);
        ZabbixValue value = Value("zbx.trap", "zbx-proxy-h1");

        Assert.Null(rule.GetRefusalReason(value, ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
        Assert.Null(rule.GetRefusalReason(value, ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("::ffff:127.0.0.1"), ZabbixConnectionSecurity.Unencrypted));
        Assert.Null(rule.GetRefusalReason(value, ZabbixProxyTrapRequest.SenderData, IPAddress.IPv6Loopback, ZabbixConnectionSecurity.Unencrypted));
        Assert.StartsWith("the peer 192.0.2.7 is not one of the item's allowed hosts", rule.GetRefusalReason(value, ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("192.0.2.7"), ZabbixConnectionSecurity.Unencrypted), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_host_macro_is_found_before_its_template_s_and_the_template_s_before_the_global()
    {
        const string Macros = """
            ,"globalmacro":{"fields":["globalmacroid","macro","value","type"],"data":[[1,"{$A}","203.0.113.1",0],[2,"{$B}","203.0.113.2",0],[3,"{$C}","203.0.113.3",0]]},
            "hosts_templates":{"fields":["hosttemplateid","hostid","templateid","link_type"],"data":[[1,10,20,0]]},
            "hostmacro":{"fields":["hostmacroid","hostid","macro","value","type","automatic"],"data":[[1,10,"{$A}","198.51.100.1",0,0],[2,20,"{$A}","198.51.100.9",0,0],[3,20,"{$B}","198.51.100.2",0,0]]}
            """;
        ZabbixProxyAdmission rule = await RuleAsync(Config("""[100,2,10,"a",0,"{$A}",0],[101,2,10,"b",0,"{$B}",0],[102,2,10,"c",0,"{$C}",0]""", Macros));

        Assert.Null(rule.GetRefusalReason(Value("a"), ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("198.51.100.1"), ZabbixConnectionSecurity.Unencrypted));    // the host's
        Assert.Null(rule.GetRefusalReason(Value("b"), ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("198.51.100.2"), ZabbixConnectionSecurity.Unencrypted));    // the template's
        Assert.Null(rule.GetRefusalReason(Value("c"), ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("203.0.113.3"), ZabbixConnectionSecurity.Unencrypted));     // the global
        Assert.NotNull(rule.GetRefusalReason(Value("a"), ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("198.51.100.9"), ZabbixConnectionSecurity.Unencrypted));
    }

    [Fact]
    public async Task Cidr_blocks_and_dns_names_in_trapper_hosts_are_honoured()
    {
        ZabbixPeerResolverCallback resolve = (name, _) => ValueTask.FromResult<IReadOnlyList<IPAddress>>(name == "collector.example" ? [IPAddress.Parse("192.0.2.50")] : []);
        ZabbixProxyAdmission rule = await RuleAsync(Config("""[100,2,10,"k",0,"10.0.0.0/8,collector.example",0]"""), resolve: resolve);

        Assert.Null(rule.GetRefusalReason(Value("k"), ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("10.20.30.40"), ZabbixConnectionSecurity.Unencrypted));
        Assert.Null(rule.GetRefusalReason(Value("k"), ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("192.0.2.50"), ZabbixConnectionSecurity.Unencrypted));
        Assert.NotNull(rule.GetRefusalReason(Value("k"), ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("192.0.2.51"), ZabbixConnectionSecurity.Unencrypted));
    }

    [Fact]
    public async Task A_name_is_looked_up_again_for_the_next_pull_and_a_lookup_that_fails_keeps_the_addresses_the_last_one_found()
    {
        // DNS is down when the configuration is admitted (the system's resolver then finds nothing), is back by the next pull
        // of the same configuration, and goes again: the sender is refused, then admitted, and stays admitted on the
        // addresses the lookup that worked found, in the same configuration and in the next revision.
        var answers = new Queue<Func<IReadOnlyList<IPAddress>>>([() => [], () => [IPAddress.Parse("192.0.2.50")], () => throw new SocketException((int)SocketError.TryAgain),
            () => throw new SocketException((int)SocketError.TryAgain)]);
        ZabbixPeerResolverCallback resolve = (_, _) => ValueTask.FromResult(answers.Dequeue()());
        ZabbixValue value = Value("k");
        IPAddress sender = IPAddress.Parse("192.0.2.50");
        ZabbixProxyConfiguration config = Config("""[100,2,10,"k",0,"collector.example",0]""");

        ZabbixProxyAdmission admitted = await RuleAsync(config, resolve: resolve);
        ZabbixProxyAdmission next = await admitted.NextAsync(config, V70, resolve, TestContext.Current.CancellationToken);
        ZabbixProxyAdmission outage = await next.NextAsync(config, V70, resolve, TestContext.Current.CancellationToken);
        ZabbixProxyAdmission revised = await outage.NextAsync(Config("""[100,2,10,"k",0,"collector.example",0],[101,2,10,"other",0,"",0]"""), V70, resolve, TestContext.Current.CancellationToken);

        Assert.StartsWith("the peer 192.0.2.50 is not one of the item's allow", admitted.GetRefusalReason(value, ZabbixProxyTrapRequest.SenderData, sender, ZabbixConnectionSecurity.Unencrypted), StringComparison.Ordinal);
        Assert.Null(next.GetRefusalReason(value, ZabbixProxyTrapRequest.SenderData, sender, ZabbixConnectionSecurity.Unencrypted));
        Assert.Null(outage.GetRefusalReason(value, ZabbixProxyTrapRequest.SenderData, sender, ZabbixConnectionSecurity.Unencrypted));
        Assert.Null(revised.GetRefusalReason(value, ZabbixProxyTrapRequest.SenderData, sender, ZabbixConnectionSecurity.Unencrypted));
        Assert.Same(config, outage.Configuration);
        Assert.Empty(answers);
    }

    [Fact]
    public async Task The_key_and_the_host_are_matched_literally()
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config("""[100,2,10,"cpu",0,"",0]"""));

        Assert.Null(rule.GetRefusalReason(Value("cpu"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
        Assert.NotNull(rule.GetRefusalReason(Value("CPU"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
        Assert.NotNull(rule.GetRefusalReason(Value("cpu", "WEB-01"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
    }

    [Fact]
    public async Task A_disabled_item_or_an_unmonitored_host_is_refused()
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config("""[100,2,10,"off",1,"",0],[101,2,11,"k",0,"",0]"""));

        Assert.Equal("the item is disabled", rule.GetRefusalReason(Value("off"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
        Assert.Equal("the host is not monitored", rule.GetRefusalReason(Value("k", "off-01"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted));
        Assert.False(rule.Knows(Value("off")));
    }

    [Fact]
    public async Task The_store_takes_the_proxy_s_own_checks_of_any_type_and_the_intake_still_refuses_values_from_outside_by_type()
    {
        // Knows is the store's Admit: the proxy's own checks (an External check, as samples/CustomProxy runs them) write
        // there directly, so it asks only for an enabled item of a monitored host. A trapped value still meets the type
        // rules at the intake first: sender data never reaches an External item, agent data never a trapper item.
        ZabbixProxyAdmission rule = await RuleAsync(Config("""[100,10,10,"ext",0,"",0],[101,2,10,"trap",0,"",0],[102,10,10,"off",1,"",0],[103,10,11,"k",0,"",0]"""));
        await using var store = new ZabbixMemoryStore<ZabbixValue>();
        var refused = new List<string>();
        System.Threading.Channels.ChannelWriter<ZabbixValue> sender = rule.CreateWriter(store, ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted, (_, reason) => refused.Add(reason));
        System.Threading.Channels.ChannelWriter<ZabbixValue> agent = rule.CreateWriter(store, ZabbixProxyTrapRequest.AgentData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted, (_, reason) => refused.Add(reason));

        Assert.True(rule.Knows(Value("ext")));
        Assert.True(rule.Knows(Value("trap")));
        Assert.False(rule.Knows(Value("off")));                                              // a disabled item
        Assert.False(rule.Knows(Value("k", "off-01")));                                      // a host not monitored
        Assert.False(rule.Knows(Value("nothing")));                                          // no such item
        Assert.False(sender.TryWrite(Value("ext")));
        Assert.False(agent.TryWrite(Value("trap")));
        Assert.Equal(["item type \"10\" cannot be used with traps", "item type \"2\" does not take agent data"], refused);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task An_async_write_refused_by_admission_finishes_once_even_when_the_channel_is_writable()
    {
        var version = new Version(8, 0, 1);
        var rule = await ZabbixProxyAdmission.CreateAsync(Config("""[100,2,10,"k",0,"127.0.0.1",0]"""), version, TestContext.Current.CancellationToken);
        Assert.Equal(version, rule.Protocol);
        var channel = Channel.CreateBounded<ZabbixValue>(1);
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int refusals = 0;
        var writer = rule.CreateWriter(channel.Writer, ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback,
            ZabbixConnectionSecurity.Unencrypted, (_, _) =>
            {
                if (++refusals > 1) guard.Cancel(); // bound a regression in ChannelWriter's synchronous retry loop
            });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.WriteAsync(Value("unknown"), guard.Token).AsTask());
        Assert.Contains("no such host and key", error.Message, StringComparison.Ordinal);
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.WriteAsync(Value("unknown"), stopped.Token).AsTask());
        Assert.Equal(1, refusals);
        Assert.False(channel.Reader.TryRead(out _));
        Assert.False(writer.TryComplete()); // the request does not own the shared writer
        await writer.WriteAsync(Value("k"), guard.Token);
        Assert.True(channel.Reader.TryRead(out _));
    }

    [Fact]
    public async Task An_admitted_async_write_waits_for_capacity_and_honours_cancellation_and_completion()
    {
        var cancel = TestContext.Current.CancellationToken;
        var rule = await ZabbixProxyAdmission.CreateAsync(Config("""[100,2,10,"k",0,"127.0.0.1",0]"""), new Version(7, 4, 17), cancel);
        var channel = Channel.CreateBounded<ZabbixValue>(1);
        var writer = rule.CreateWriter(channel.Writer, ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted);
        Assert.True(writer.TryWrite(Value("k")));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        Task pending = writer.WriteAsync(Value("k"), stop.Token).AsTask();
        Assert.False(pending.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.True(channel.Reader.TryRead(out _));
        Assert.True(await writer.WaitToWriteAsync(cancel));
        channel.Writer.Complete();
        Assert.False(await writer.WaitToWriteAsync(cancel));
        await Assert.ThrowsAsync<ChannelClosedException>(() => writer.WriteAsync(Value("k"), cancel).AsTask());
    }

    [Fact]
    public async Task The_intake_writes_what_the_rule_admits_and_reports_each_refusal()
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config("""[100,2,10,"k",0,"192.0.2.1",0]"""));
        await using var store = new ZabbixMemoryStore<ZabbixValue>();
        var refused = new List<string>();
        System.Threading.Channels.ChannelWriter<ZabbixValue> fromAllowed = rule.CreateWriter(store, ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("192.0.2.1"), ZabbixConnectionSecurity.Unencrypted, (_, reason) => refused.Add(reason));
        System.Threading.Channels.ChannelWriter<ZabbixValue> fromOther = rule.CreateWriter(store, ZabbixProxyTrapRequest.SenderData, IPAddress.Parse("192.0.2.2"), ZabbixConnectionSecurity.Unencrypted, (_, reason) => refused.Add(reason));

        Assert.True(fromAllowed.TryWrite(Value("k")));
        Assert.False(fromOther.TryWrite(Value("k")));

        Assert.Equal(1, store.Count);
        Assert.Single(refused);
    }
}
