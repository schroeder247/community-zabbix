// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Proxy;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// What a proxy holds about the agents that report to it: which belong to another proxy of its group, what each session was
/// told, how far each log was read, which are alive, and what an unknown one is registered as.
/// </summary>
public sealed class ProxyAgentsTests
{
    private const string SessionToken = "0123456789abcdef0123456789abcdef";

    private static readonly ZabbixItemId Log = new(101);

    // proxy-01 monitors web-01 (hostid 10), proxy-02 web-02 and proxy-03, which has no address, web-03.
    private const string Grouped = """
        {"full_sync":1,"config_revision":5,
         "proxy_group":{"full_sync":1,"hostmap_revision":9,"failover_delay":"40s"},
         "data":{
          "hosts":{"fields":["hostid","host","status","name","tls_connect","tls_accept"],"data":[[10,"web-01",0,"Web 01",1,1]]},
          "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps","delay"],"data":[[101,7,10,"log[/var/log/app.log]",0,"",0,"30s"]]},
          "globalmacro":{"fields":["globalmacroid","macro","value","type"],"data":[[1,"{$PORT}","10061",0]]},
          "proxy":{"fields":["proxyid","name","local_address","local_port"],"data":[[1,"proxy-01","192.0.2.1","10051"],[2,"proxy-02","2001:db8::2","{$PORT}"],[3,"proxy-03","",""]]},
          "host_proxy":{"fields":["hostproxyid","host","proxyid","revision","tls_accept","tls_issuer","tls_subject","tls_psk_identity","tls_psk"],
                        "data":[[21,"web-01",1,3,1,"","","",""],[22,"web-02",2,4,2,"","","web-02-key","1f87b595725ac58dd977beef14b97461"],[23,"web-03",3,4,1,"","","",""]]}}}
        """;

    private static ZabbixProxyConfiguration Merge(ZabbixProxyConfiguration held, string reply)
    {
        using JsonDocument document = JsonDocument.Parse(reply);
        return held.Merge(document.RootElement);
    }

    private static ZabbixProxyConfiguration Config() => Merge(ZabbixProxyConfiguration.Empty, Grouped);

    private static ZabbixProxyAgents Agents(TimeProvider time, ZabbixProxyNameLookup? names = null) => new(() => "proxy-01", time, names);

    private static ZabbixRequest Request(string json, ZabbixConnectionSecurity? security = null)
        => new(Encoding.UTF8.GetBytes(json), new IPEndPoint(IPAddress.Loopback, 40000), security ?? ZabbixConnectionSecurity.Unencrypted);

    private static async Task<string> ChecksAsync(ZabbixProxyAgents agents, ZabbixProxyConfiguration config, string host = "web-01", long revision = 0, ZabbixConnectionSecurity? security = null, string more = "",
        ZabbixStore<ZabbixProxyAutoregistrationItem>? store = null, string session = SessionToken)
    {
        await using var own = new ZabbixMemoryStore<ZabbixProxyAutoregistrationItem>();
        ReadOnlyMemory<byte> reply = await ZabbixProxyPaging.ActiveChecksAsync(
            Request($$"""{"request":"active checks","host":"{{host}}","version":"7.0.0","variant":2,"config_revision":{{revision}},"session":"{{session}}"{{more}}}""", security), config, agents, store ?? own, TestContext.Current.CancellationToken);
        return Encoding.UTF8.GetString(reply.Span);
    }

    // ----- the proxy group ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_agent_of_a_host_another_proxy_monitors_is_sent_there_and_only_over_a_connection_the_host_accepts()
    {
        ZabbixProxyAgents agents = Agents(new FakeTimeProvider());
        ZabbixProxyConfiguration config = Config();

        string elsewhere = await ChecksAsync(agents, config, "web-02", security: ZabbixConnectionSecurity.FromPsk("web-02-key"));
        string inTheClear = await ChecksAsync(agents, config, "web-02");
        string nowhere = await ChecksAsync(agents, config, "web-03");
        string here = await ChecksAsync(agents, config);

        Assert.Equal("""{"response":"failed","redirect":{"revision":4,"address":"[2001:db8::2]:10061"}}""", elsewhere);
        Assert.DoesNotContain("redirect", inTheClear, StringComparison.Ordinal);              // where a host is monitored is told to its own agent only
        Assert.DoesNotContain("redirect", nowhere, StringComparison.Ordinal);                 // a proxy without an address
        Assert.StartsWith("""{"response":"success",""", here, StringComparison.Ordinal);
    }

    [Fact]
    public void A_group_s_hosts_connect_here_under_their_own_keys_before_they_are_sent_on()
        => Assert.Equal("1f87b595725ac58dd977beef14b97461", Config().FindPsk("web-02-key"));

    [Fact]
    public void A_delta_of_the_map_moves_a_host_removes_another_and_a_reply_without_a_group_ends_the_map()
    {
        ZabbixProxyConfiguration full = Config();

        ZabbixProxyConfiguration moved = Merge(full, """
            {"config_revision":6,"proxy_group":{"hostmap_revision":10,"failover_delay":"1m","del_hostproxyids":[23]},
             "data":{"host_proxy":{"fields":["hostproxyid","host","proxyid","revision","tls_accept","tls_issuer","tls_subject","tls_psk_identity","tls_psk"],"data":[[21,"web-01",2,10,1,"","","",""]]}}}
            """);
        ZabbixProxyConfiguration ungrouped = Merge(moved, """{"config_revision":7,"data":{}}""");

        Assert.Equal((9, 10, 0), (full.HostmapRevision, moved.HostmapRevision, ungrouped.HostmapRevision));
        Assert.Equal((2UL, 10L), (moved.Group.Find("web-01")!.ProxyId, moved.Group.Find("web-01")!.Revision));
        Assert.Equal(TimeSpan.FromMinutes(1), moved.Group.FailoverDelay);
        Assert.Null(moved.Group.Find("web-03"));
        Assert.NotNull(moved.Group.Find("web-02"));
        Assert.Null(ungrouped.Group.Find("web-02"));
    }

    [Fact]
    public async Task A_proxy_the_server_has_not_answered_for_one_and_a_half_failover_periods_tells_its_agents_to_ask_again_elsewhere()
    {
        const string reset = """{"response":"failed","redirect":{"reset":true}}""";
        var time = new FakeTimeProvider();
        ZabbixProxyAgents agents = Agents(time);
        ZabbixProxyConfiguration config = Config();

        time.Advance(TimeSpan.FromSeconds(59));
        string before = await ChecksAsync(agents, config);
        time.Advance(TimeSpan.FromSeconds(1));                                                // 1.5 × 40 s
        string offline = await ChecksAsync(agents, config);
        string again = await ChecksAsync(agents, config);
        time.Advance(ZabbixProxyRedirects.ResetEvery);
        string later = await ChecksAsync(agents, config);
        agents.Redirects.Online();
        string online = await ChecksAsync(agents, config);

        Assert.Equal((reset, reset), (offline, later));
        Assert.All([before, again, online], answer => Assert.StartsWith("""{"response":"success",""", answer, StringComparison.Ordinal));
    }

    // ----- the configuration sessions ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_session_is_told_its_items_once_and_again_when_the_revision_changes()
    {
        ZabbixProxyAgents agents = Agents(new FakeTimeProvider());
        ZabbixProxyConfiguration config = Config();

        string first = await ChecksAsync(agents, config);
        string same = await ChecksAsync(agents, config, revision: 5);
        string restarted = await ChecksAsync(agents, config, revision: 5, session: new string('b', 32));
        string changed = await ChecksAsync(agents, Merge(config, """{"config_revision":8,"proxy_group":{"hostmap_revision":9,"failover_delay":"40s"},"data":{}}"""), revision: 5);

        Assert.Contains("\"config_revision\":5", first, StringComparison.Ordinal);
        Assert.Equal("""{"response":"success"}""", same);
        Assert.Contains("\"itemid\":101", restarted, StringComparison.Ordinal);                // a session this proxy told nothing, whatever it says it holds
        Assert.Contains("\"config_revision\":8", changed, StringComparison.Ordinal);
    }

    // ----- the log positions -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_restarted_agent_reads_a_log_on_from_where_the_proxy_last_heard_it_was()
    {
        ZabbixProxyAgents agents = Agents(new FakeTimeProvider());
        ZabbixProxyConfiguration config = Config();

        agents.Positions.Read(config.Items[Log], new ZabbixLogDetails { LastLogSize = 4096, ModifiedTime = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000) }, new ZabbixClock(1_700_000_001, 0), alone: false);

        Assert.Contains("\"lastlogsize\":4096,\"mtime\":1700000000", await ChecksAsync(agents, config), StringComparison.Ordinal);
        Assert.Empty(agents.Positions.Waiting(10));                                            // it went with its value
    }

    [Fact]
    public void A_position_without_a_value_waits_until_the_server_took_it_and_one_that_moved_on_waits_still()
    {
        var positions = new ZabbixProxyLogPositions();
        ZabbixProxyConfigurationItem item = Config().Items[Log];
        positions.Read(item, new ZabbixLogDetails { LastLogSize = 10 }, new ZabbixClock(1, 0), alone: true);
        List<ZabbixProxyHistoryItem> sent = positions.Waiting(10);

        positions.Read(item, new ZabbixLogDetails { LastLogSize = 20 }, new ZabbixClock(2, 0), alone: true);
        positions.Taken(sent);
        ZabbixProxyHistoryItem next = Assert.Single(positions.Waiting(10));
        positions.Taken([next]);

        Assert.Equal((0L, (string?)null, 20L), (next.Sequence, next.Value, next.Log?.LastLogSize));
        Assert.Empty(positions.Waiting(10));
    }

    [Fact]
    public void A_position_is_forgotten_with_its_item_or_its_item_s_key()
    {
        ZabbixProxyAgents agents = Agents(new FakeTimeProvider());
        ZabbixProxyConfiguration config = Config();
        agents.Positions.Read(config.Items[Log], new ZabbixLogDetails { LastLogSize = 10 }, new ZabbixClock(1, 0), alone: true);

        agents.Configured(Merge(config, """{"config_revision":6,"data":{"items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps","delay"],"data":[[101,7,10,"log[/var/log/other.log]",0,"",0,"30s"]]}}}"""));

        Assert.Empty(agents.Positions.Waiting(10));
    }

    // ----- the heartbeats ----------------------------------------------------------------------------------------------

    private static void Beat(ZabbixProxyAgents agents, ZabbixProxyConfiguration config, string host = "web-01", int every = 60)
        => Assert.True(ZabbixProxyPaging.TakeHeartbeat(Request($$"""{"request":"active check heartbeat","host":"{{host}}","heartbeat_freq":{{every}}}"""), config, agents).IsEmpty);

    [Fact]
    public void A_host_is_available_for_two_of_its_agent_s_intervals_and_the_server_is_told_each_change_once()
    {
        var time = new FakeTimeProvider();
        ZabbixProxyAgents agents = Agents(time);
        ZabbixProxyConfiguration config = Merge(Config(), """{"config_revision":7,"data":{}}""");      // in no group, so it is never told to reset
        ZabbixAvailability? Next()
        {
            (List<ZabbixProxyHostAvailabilityItem> rows, bool all) = agents.Heartbeats.Due();
            agents.Heartbeats.Taken(rows, all);
            return rows.SingleOrDefault()?.ActiveAvailable;
        }

        Beat(agents, config);
        Assert.Equal(ZabbixAvailability.True, Next());
        time.Advance(TimeSpan.FromSeconds(120));
        Assert.Null(Next());
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(ZabbixAvailability.False, Next());
        Beat(agents, config);
        Assert.Equal(ZabbixAvailability.True, Next());
        time.Advance(ZabbixProxyHeartbeats.ResendEvery);
        Beat(agents, config);
        Assert.Equal(ZabbixAvailability.True, Next());                                         // every state again, changed or not
        Assert.Null(Next());
    }

    [Fact]
    public void A_heartbeat_says_nothing_for_an_unknown_host_or_with_an_interval_no_agent_has()
    {
        ZabbixProxyAgents agents = Agents(new FakeTimeProvider());
        ZabbixProxyConfiguration config = Config();

        Beat(agents, config, "nobody");
        Beat(agents, config, every: 0);
        Beat(agents, config, every: 3601);

        Assert.Empty(agents.Heartbeats.Due().Rows);
    }

    [Fact]
    public void A_heartbeat_of_a_host_another_proxy_monitors_is_answered_with_that_proxy()
        => Assert.Contains("\"address\":\"[2001:db8::2]:10061\"", Encoding.UTF8.GetString(ZabbixProxyPaging.TakeHeartbeat(
            Request("""{"request":"active check heartbeat","host":"web-02","heartbeat_freq":60}""", ZabbixConnectionSecurity.FromPsk("web-02-key")), Config(), Agents(new FakeTimeProvider())).Span), StringComparison.Ordinal);

    // ----- autoregistration --------------------------------------------------------------------------------------------

    private sealed class Names(TimeProvider time, bool answers = true) : ZabbixProxyNameLookup(time)
    {
        protected override Task<IPHostEntry> QueryAsync(string nameOrAddress, CancellationToken cancellationToken) => !answers
            ? Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ContinueWith(_ => new IPHostEntry(), TaskScheduler.Default)
            : nameOrAddress switch
            {
                "127.0.0.1" => Task.FromResult(new IPHostEntry { HostName = "edge.example.com", AddressList = [IPAddress.Loopback] }),
                "agent.example.com" => Task.FromResult(new IPHostEntry { HostName = "agent.example.com", AddressList = [IPAddress.Parse("192.0.2.7")] }),
                _ => Task.FromException<IPHostEntry>(new System.Net.Sockets.SocketException(11001)),
            };
    }

    private static async Task<ZabbixProxyAutoregistrationItem> RegisteredAsync(string more)
    {
        var time = new FakeTimeProvider();
        await using var store = new ZabbixMemoryStore<ZabbixProxyAutoregistrationItem>();
        _ = await ChecksAsync(Agents(time, new Names(time)), Config(), "new-01", more: more, store: store);
        Assert.True(store.TryLease(out ZabbixStoreEntry<ZabbixProxyAutoregistrationItem> row));
        return row.Record;
    }

    [Fact]
    public async Task An_unknown_agent_is_registered_at_the_address_it_came_from_with_the_name_that_address_has()
    {
        ZabbixProxyAutoregistrationItem row = await RegisteredAsync("");

        Assert.Equal((IPAddress.Loopback, "edge.example.com", (ZabbixProxyAutoregistrationConnection?)null), (row.IP, row.Dns, row.Connection));
    }

    [Theory]
    [InlineData("agent.example.com", "192.0.2.7", "agent.example.com", ZabbixProxyAutoregistrationConnection.Dns)]
    [InlineData("unresolved.example.com", null, "unresolved.example.com", ZabbixProxyAutoregistrationConnection.Dns)]
    [InlineData("198.51.100.4", "198.51.100.4", null, ZabbixProxyAutoregistrationConnection.IP)]
    public async Task An_agent_that_says_how_it_is_reached_is_registered_so(string reach, string? ip, string? dns, ZabbixProxyAutoregistrationConnection connection)
    {
        ZabbixProxyAutoregistrationItem row = await RegisteredAsync($",\"interface\":\"{reach}\"");

        Assert.Equal((ip, dns, connection), (row.IP?.ToString(), row.Dns, row.Connection));
    }

    [Fact]
    public async Task A_resolver_that_does_not_answer_holds_an_agent_no_longer_than_the_limit()
    {
        var time = new FakeTimeProvider();
        Task<string?> lookup = new Names(time, answers: false).NameOfAsync(IPAddress.Loopback, TestContext.Current.CancellationToken).AsTask();
        Assert.False(lookup.IsCompleted);

        time.Advance(ZabbixProxyNameLookup.Longest);

        Assert.Null(await lookup);
    }

    // ----- the macro function fmttime -------------------------------------------------------------------------------------

    // The fields of strftime that depend on the date, compared with what glibc writes in the C locale.
    private const string EveryField = "%A|%B|%c|%C|%D|%e|%g|%G|%h|%k|%l|%P|%r|%R|%U|%w|%W|%x|%X|%V|%n%t|%Q|%Oe|%j";

    [Theory]
    [InlineData("1700000000", "%Y-%m-%d %H:%M:%S", null, "2023-11-14 22:13:20")]
    [InlineData("2023-11-14T22:13:20", "%d.%m.%y %I:%M %p", null, "14.11.23 10:13 PM")]
    [InlineData("08:05:09", "%F %T", null, "2024-02-29 08:05:09")]                          // today
    [InlineData("1700000000", "%F %T", "/d", "2023-11-14 00:00:00")]
    [InlineData("1700000000", "%F", "/w", "2023-11-13")]                                     // Monday
    [InlineData("1700000000", "%F", "-1M/M", "2023-10-01")]
    [InlineData("1700000000", "%F %T", "+1d-2h", "2023-11-15 20:13:20")]
    [InlineData("1700000000", "%a %b %j %V %u %%", null, "Tue Nov 318 46 2 %")]
    [InlineData("1700000000", "%s %z", null, "1700000000 +0000")]
    [InlineData("1704067199", EveryField, null, "Sunday|December|Sun Dec 31 23:59:59 2023|20|12/31/23|31|23|2023|Dec|23|11|pm|11:59:59 PM|23:59|53|0|52|12/31/23|23:59:59|52|\n\t|%Q|31|365")]
    [InlineData("1609632000", EveryField, null, "Sunday|January|Sun Jan  3 00:00:00 2021|20|01/03/21| 3|20|2020|Jan| 0|12|am|12:00:00 AM|00:00|01|0|00|01/03/21|00:00:00|53|\n\t|%Q| 3|003")]
    [InlineData("1293840000", EveryField, null, "Saturday|January|Sat Jan  1 00:00:00 2011|20|01/01/11| 1|10|2010|Jan| 0|12|am|12:00:00 AM|00:00|00|6|00|01/01/11|00:00:00|52|\n\t|%Q| 1|001")]
    [InlineData("1483272000", EveryField, null, "Sunday|January|Sun Jan  1 12:00:00 2017|20|01/01/17| 1|16|2016|Jan|12|12|pm|12:00:00 PM|12:00|01|0|00|01/01/17|12:00:00|52|\n\t|%Q| 1|001")]
    [InlineData("1700000000", "%T", "+90s/m", "22:14:00")]
    [InlineData("1700000000", "%T", "-15m/h", "21:00:00")]
    [InlineData("1700000000", "%F", "+2w", "2023-11-28")]
    [InlineData("1700000000", "%F", "+1y/y", "2024-01-01")]
    [InlineData("1700000000", "%T", "/s", "22:13:20")]
    [InlineData("1700000000", "%F", "/q", null)]
    [InlineData("1700000000", "%F", "+1q", null)]
    [InlineData("1700000000", "%F", "/", null)]
    [InlineData("soon", "%F", null, null)]
    [InlineData("1700000000", "%F", "1d", null)]
    [InlineData("1700000000", "%F", "-9999y", null)]
    [InlineData("1700000000", "", null, null)]
    public void A_time_is_written_as_the_server_writes_it(string value, string format, string? shift, string? expected)
        => Assert.Equal(expected, ZabbixProxyMacros.FormatTime(value, shift is null ? [format] : [format, shift], new DateTimeOffset(2024, 2, 29, 12, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));

    [Fact]
    public void A_key_s_fmttime_reads_the_proxy_s_clock_and_time_zone()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2024, 2, 29, 23, 30, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("plus one", TimeSpan.FromHours(1), "plus one", "plus one"));
        using JsonDocument document = JsonDocument.Parse(Grouped.Replace("log[/var/log/app.log]", "log[/var/log/{{$AT}.fmttime(%F)}.log]", StringComparison.Ordinal).Replace("{$PORT}\",\"10061", "{$AT}\",\"00:10:00", StringComparison.Ordinal));
        ZabbixProxyConfiguration config = ZabbixProxyConfiguration.Empty.MergeAt(document.RootElement, time);

        Assert.Equal("log[/var/log/2024-03-01.log]", config.ResolveKey(config.Items[Log]).ToString());
    }
}
