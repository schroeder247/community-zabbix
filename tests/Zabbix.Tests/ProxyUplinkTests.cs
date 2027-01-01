// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Protocol;
using Community.Zabbix.Proxy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The active proxy's side of the server conversation: the configuration pulled with the revisions held and merged; a
/// refusal is a failure with the server's words, and a refusal naming the server's version is answered by announcing it;
/// history pushed with the caller's ids, <c>more</c> and <c>proxy_delay</c>; a probe without <c>history data</c>.
/// </summary>
public sealed class ProxyUplinkTests
{
    /// <summary>An exchange that records each request and answers from a queue.</summary>
    private sealed class Scripted(params string[] replies)
    {
        private readonly Queue<string> _replies = new(replies);

        public List<JsonElement> Sent { get; } = [];

        public ZabbixExchangeCallback Exchange => (request, _) =>
        {
            Sent.Add(JsonDocument.Parse(request).RootElement.Clone());
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(_replies.Dequeue()));
        };
    }

    private const string Session = "0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task A_config_pull_sends_the_revisions_held_and_merges_the_reply()
    {
        var server = new Scripted(ProxyConfigFixtures.Delta80);
        var uplink = new ZabbixProxyUplink(server.Exchange, "zbx-proxy-probe", new ZabbixProxyUplinkOptions { Version = new Version(8, 0, 0), Session = Session }, loggers: null, time: null, meters: null);
        using JsonDocument full = JsonDocument.Parse(ProxyConfigFixtures.Full80);
        ZabbixProxyConfiguration held = ZabbixProxyConfiguration.Empty.Merge(full.RootElement);

        ZabbixProxyConfiguration config = await uplink.GetConfigurationAsync(held, TestContext.Current.CancellationToken);

        JsonElement request = Assert.Single(server.Sent);
        Assert.Equal("proxy config", request.GetProperty("request").GetString());
        Assert.Equal("zbx-proxy-probe", request.GetProperty("host").GetString());
        Assert.Equal("8.0.0", request.GetProperty("version").GetString());
        Assert.Equal(Session, request.GetProperty("session").GetString());
        Assert.Equal(1793, request.GetProperty("config_revision").GetInt64());
        Assert.False(request.TryGetProperty("hostmap_revision", out _));                          // not in a proxy group
        Assert.Equal(2, config.Items.Count);
    }

    [Fact]
    public async Task A_refused_config_is_a_failure_logged_at_warning_with_the_server_s_words_on_the_exception_only()
    {
        var server = new Scripted("""{"response":"failed","info":"cannot collect configuration data"}""");
        var logger = new FakeLogger<ZabbixProxyUplink>();
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01", version: null, time: null, logger: logger, session: Session, telemetry: null);

        ZabbixProxyRefusedException refused = await Assert.ThrowsAsync<ZabbixProxyRefusedException>(() => uplink.GetConfigurationAsync(ZabbixProxyConfiguration.Empty, TestContext.Current.CancellationToken));

        Assert.Equal("cannot collect configuration data", refused.Info);
        FakeLogRecord record = Assert.Single(logger.Collector.GetSnapshot(), record => record.Id.Id == 7002);
        Assert.Equal(LogLevel.Warning, record.Level);
        // The server's words echo item keys and names: classified peer text, erased from the log by the fallback redactor.
        Assert.DoesNotContain("cannot collect configuration data", record.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(logger.Collector.GetSnapshot(), record => record.Id.Id == 7000);   // never "revision 0, 0 items"
    }

    [Fact]
    public async Task A_server_that_closes_without_answering_config_is_a_refusal_that_says_what_that_means()
    {
        // zbx_send_proxyconfig logs and sends nothing for a proxy it does not know, so the uplink must say more than
        // "the connection ended before a whole frame arrived".
        var logger = new FakeLogger<ZabbixProxyUplink>();
        var uplink = new ZabbixProxyUplink((_, cancellationToken) => new ValueTask<ReadOnlyMemory<byte>>(ZabbixHeader.ReadAsync(Stream.Null, cancellationToken)),
            "proxy-new", version: null, time: null, logger: logger, session: Session, telemetry: null);

        ZabbixProxyRefusedException refused = await Assert.ThrowsAsync<ZabbixProxyRefusedException>(() => uplink.GetConfigurationAsync(ZabbixProxyConfiguration.Empty, TestContext.Current.CancellationToken));

        Assert.True(ZabbixHeader.IsNoReply(refused.InnerException!));
        Assert.Contains("does not know proxy 'proxy-new'", refused.Message, StringComparison.Ordinal);
        Assert.Equal(LogLevel.Warning, Assert.Single(logger.Collector.GetSnapshot(), record => record.Id.Id == 7002).Level);
    }

    [Fact]
    public async Task A_refusal_naming_the_server_s_version_is_answered_by_announcing_it_and_asking_again()
    {
        var server = new Scripted("""{"response":"failed","info":"proxy and server major versions do not match","version":"8.0.0rc1"}""", ProxyConfigFixtures.Full80);
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01", new ZabbixProxyUplinkOptions { Version = new Version(7, 4, 0), Session = Session }, loggers: null, time: null, meters: null);

        ZabbixProxyConfiguration config = await uplink.GetConfigurationAsync(ZabbixProxyConfiguration.Empty, TestContext.Current.CancellationToken);

        Assert.Equal(["7.4.0", "8.0.0"], server.Sent.Select(request => request.GetProperty("version").GetString()));
        Assert.Equal(new Version(8, 0, 0), uplink.Version);
        Assert.Single(config.Items);
    }

    [Fact]
    public async Task An_upload_refused_for_the_proxy_s_version_asks_the_server_for_its_own_and_sends_the_page_again_at_it()
    {
        // The server refuses proxy data from a version it does not serve without naming its own (recv_proxy_data); its
        // refusal of a configuration request names it (zbx_send_proxyconfig), so the uplink asks that and sends again.
        var server = new Scripted(
            """{"response":"failed","info":"current proxy version is not supported by server"}""",
            """{"response":"failed","info":"proxy and server major versions do not match","version":"7.0.22"}""",
            """{"response":"success"}""");
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01", new ZabbixProxyUplinkOptions { Version = new Version(7, 4, 0), Session = Session }, loggers: null, time: null, meters: null);
        var page = new ZabbixProxyDataPage([new ZabbixProxyHistoryItem(1, 42, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), "1")]);

        ZabbixProxyResponse answer = await uplink.UploadAsync(page, ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);

        Assert.Equal("success", answer.Response);
        Assert.False(answer.IsVersionNotSupported);
        Assert.Equal(["proxy data", "proxy config", "proxy data"], server.Sent.Select(request => request.GetProperty("request").GetString()));
        Assert.Equal(["7.4.0", "7.4.0", "7.0.22"], server.Sent.Select(request => request.GetProperty("version").GetString()));
        Assert.Equal(server.Sent[0].GetProperty("history data")[0].GetProperty("id").GetInt64(), server.Sent[2].GetProperty("history data")[0].GetProperty("id").GetInt64());
        Assert.Equal(new Version(7, 0, 22), uplink.Version);
    }

    [Fact]
    public async Task An_upload_refused_for_its_version_by_a_server_that_names_none_stays_refused_and_says_so()
    {
        var server = new Scripted(
            """{"response":"failed","info":"current proxy version is not supported by server"}""",
            """{"response":"failed","info":"cannot collect configuration data"}""");
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01", new ZabbixProxyUplinkOptions { Version = new Version(7, 4, 0), Session = Session }, loggers: null, time: null, meters: null);
        var page = new ZabbixProxyDataPage([new ZabbixProxyHistoryItem(1, 42, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), "1")]);

        ZabbixProxyResponse answer = await uplink.UploadAsync(page, ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);

        Assert.True(answer.IsVersionNotSupported);
        Assert.Equal(2, server.Sent.Count);
        Assert.Equal(new Version(7, 4, 0), uplink.Version);
    }

    [Fact]
    public async Task History_is_pushed_with_the_ids_given_more_and_proxy_delay()
    {
        var server = new Scripted("""{"upload":"enabled","response":"success"}""", """{"upload":"disabled","response":"failed"}""");
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01", new ZabbixProxyUplinkOptions { Session = Session }, loggers: null, time: null, meters: null);

        ZabbixProxyResponse first = await uplink.UploadAsync(new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(41, 100, new ZabbixClock(1_700_000_000, 500), "0.5")] }, ZabbixProxyBacklog.More, TimeSpan.FromSeconds(12), TestContext.Current.CancellationToken);
        ZabbixProxyResponse second = await uplink.UploadAsync(new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(42, 101, new ZabbixClock(1_700_000_001, 0), "1")] }, ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);

        JsonElement page = server.Sent[0];
        Assert.Equal("proxy data", page.GetProperty("request").GetString());
        Assert.Equal(Session, page.GetProperty("session").GetString());
        Assert.Equal(1, page.GetProperty("more").GetInt32());
        Assert.Equal(12, page.GetProperty("proxy_delay").GetInt64());
        Assert.Equal(41, page.GetProperty("history data")[0].GetProperty("id").GetInt64());
        Assert.False(server.Sent[1].TryGetProperty("more", out _));
        Assert.False(server.Sent[1].TryGetProperty("proxy_delay", out _));
        Assert.True(first.IsSuccess);
        Assert.True(second.UploadDisabled);
        Assert.False(second.IsSuccess);
    }

    [Fact]
    public async Task The_uplink_keeps_its_session_s_ids_rising_and_a_page_sent_again_before_one_is_taken_keeps_its_ids()
    {
        // The server drops a row at or below the last id it took in the session (process_history_data_by_itemids): a row
        // numbered from the clock goes as it is, a lower one after it takes the next id, and the refused page sent again
        // keeps the id it went with, so the server would still drop what it already has.
        var server = new Scripted("""{"upload":"enabled","response":"success"}""", """{"response":"failed","info":"cannot process proxy data"}""",
            """{"upload":"enabled","response":"success"}""", """{"upload":"enabled","response":"success"}""");
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01");
        static ZabbixProxyDataPage Page(long id, string value) => new() { History = [new ZabbixProxyHistoryItem(id, 100, new ZabbixClock(1_700_000_000, 0), value)] };

        await uplink.UploadAsync(Page(1_700_000_000_000, "clock"), ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);
        ZabbixProxyResponse refused = await uplink.UploadAsync(Page(5, "low"), ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);
        await uplink.UploadAsync(Page(5, "low"), ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);
        await uplink.UploadAsync(Page(6, "next"), ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);

        Assert.False(refused.IsSuccess);
        Assert.Equal([1_700_000_000_000L, 1_700_000_000_001L, 1_700_000_000_001L, 1_700_000_000_002L],
            server.Sent.Select(request => request.GetProperty("history data")[0].GetProperty("id").GetInt64()));
    }

    [Fact]
    public async Task An_extreme_provider_sequence_cannot_wrap_the_sessions_next_history_id()
    {
        const string Success = """{"response":"success"}""";
        var server = new Scripted(Success, """{"response":"failed"}""", Success);
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01");
        static ZabbixProxyDataPage Page(long id) => new() { History = [new ZabbixProxyHistoryItem(id, 100, new ZabbixClock(1_700_000_000, 0), "42")] };

        foreach (long id in new[] { long.MaxValue, 1L, 1L })
            await uplink.UploadAsync(Page(id), ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);

        long[] ids = [.. server.Sent.Select(row => row.GetProperty("history data")[0].GetProperty("id").GetInt64())];
        Assert.True(ids[0] > 0 && ids[1] > ids[0]);
        Assert.Equal(ids[1], ids[2]);
    }

    [Fact]
    public void A_session_s_ids_rise_and_only_the_head_a_page_shares_with_the_one_not_yet_taken_keeps_its_ids()
    {
        var ids = new ZabbixProxyHistoryIds();
        static ZabbixProxyHistoryItem Row(long id, string value) => new(id, 100, new ZabbixClock(1_700_000_000, 0), value);
        static long[] Wire(IReadOnlyList<ZabbixProxyHistoryItem> rows) => [.. rows.Select(row => row.Sequence)];
        IReadOnlyList<ZabbixProxyHistoryItem> rising = [Row(3, "a"), Row(7, "b")];

        Assert.Same(rising, ids.Assign(rising));                                           // rising ids go as they are
        Assert.Equal([8L, 9L, 9L], Wire(ids.Assign([Row(1, "c"), Row(2, "d"), Row(2, "d")])));   // the next ids; one row, one id
        Assert.Equal([8L, 9L, 10L], Wire(ids.Assign([Row(1, "c"), Row(2, "d"), Row(4, "e")])));  // not taken: the head keeps its ids
        Assert.Equal([11L, 12L, 13L], Wire(ids.Assign([Row(5, "f"), Row(2, "d"), Row(4, "e")])));  // a new row first: none after it reuses
        ids.Taken();
        Assert.Equal([14L], Wire(ids.Assign([Row(2, "d")])));                              // taken: the same row is a new one
    }

    [Fact]
    public void A_log_position_that_joins_or_moves_on_a_page_sent_again_leaves_the_values_their_ids()
    {
        // The server stored the first page and its reply was lost. A value sent again under a new id is stored twice.
        var ids = new ZabbixProxyHistoryIds();
        static ZabbixProxyHistoryItem Row(long id, string? value, long clock = 1_700_000_000) => new(id, 100, new ZabbixClock(clock, 0), value);
        static long[] Wire(IReadOnlyList<ZabbixProxyHistoryItem> rows) => [.. rows.Select(row => row.Sequence)];

        Assert.Equal([1L, 2L], Wire(ids.Assign([Row(1, "a"), Row(2, "b")])));
        Assert.Equal([3L, 1L, 2L], Wire(ids.Assign([Row(0, null), Row(1, "a"), Row(2, "b")])));                       // a position joins
        Assert.Equal([4L, 1L, 2L], Wire(ids.Assign([Row(0, null, 1_700_000_001), Row(1, "a"), Row(2, "b")])));        // it moves on
        Assert.Equal([4L, 1L, 2L, 5L], Wire(ids.Assign([Row(0, null, 1_700_000_001), Row(1, "a"), Row(2, "b"), Row(3, "c")])));
    }

    [Fact]
    public async Task The_delay_an_upload_reports_is_whole_seconds_and_never_negative()
    {
        // The protocol's proxy_delay is the age of the oldest value left behind, in whole seconds.
        var server = new Scripted("""{"upload":"enabled","response":"success"}""");
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01");
        ZabbixProxyDataPage page = new() { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "1")] };

        await uplink.UploadAsync(page, ZabbixProxyBacklog.More, TimeSpan.FromMilliseconds(1_999), TestContext.Current.CancellationToken);

        Assert.Equal(1, server.Sent[0].GetProperty("proxy_delay").GetInt64());
        Assert.Equal("proxyDelay", (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => uplink.UploadAsync(page, ZabbixProxyBacklog.None, TimeSpan.FromSeconds(-1), TestContext.Current.CancellationToken))).ParamName);
        Assert.Single(server.Sent);                                                          // a refused delay sends nothing
    }

    [Fact]
    public async Task A_probe_carries_no_history_data_key()
    {
        var server = new Scripted("""{"upload":"disabled","response":"success"}""");
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01", new ZabbixProxyUplinkOptions { Session = Session }, loggers: null, time: null, meters: null);

        ZabbixProxyResponse probe = await uplink.ProbeAsync(TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(server.Sent).TryGetProperty("history data", out _));
        Assert.True(probe.UploadDisabled);
    }

    [Fact]
    public async Task A_page_carries_discovery_autoregistration_availability_and_task_results_under_their_own_wire_keys()
    {
        var server = new Scripted("""{"upload":"enabled","response":"success"}""");
        var uplink = new ZabbixProxyUplink(server.Exchange, "proxy-01", new ZabbixProxyUplinkOptions { Session = Session }, loggers: null, time: null, meters: null);
        var page = new ZabbixProxyDataPage
        {
            Discovery = [new ZabbixProxyDiscoveryItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), networkDiscoveryRuleId: 5, networkDiscoveryCheckId: 6, ip: IPAddress.Parse("10.0.0.1"), dns: null, port: 22, value: "ssh", status: 0)],
            Autoregistration = [new ZabbixProxyAutoregistrationItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), "new-host", ip: IPAddress.Parse("10.0.0.2"), dns: null, port: 10050, hostMetadata: "linux", connection: ZabbixProxyAutoregistrationConnection.Default, tlsAccepted: ZabbixTlsConnectMode.Unencrypted)],
            Availability = [new ZabbixProxyAvailabilityItem(interfaceId: 7, available: ZabbixAvailability.True, error: null)],
            Tasks = [new ZabbixProxyTaskResult(type: ZabbixProxyTaskType.RemoteCommandResult, clock: DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), ttl: TimeSpan.Zero, status: 0, info: "done", parentTaskId: 9)],
        };

        ZabbixProxyResponse response = await uplink.UploadAsync(page, ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);

        JsonElement sent = Assert.Single(server.Sent);
        Assert.False(sent.TryGetProperty("history data", out _));
        Assert.Equal(5, sent.GetProperty("discovery data")[0].GetProperty("drule").GetInt64());
        Assert.Equal("new-host", sent.GetProperty("auto registration")[0].GetProperty("host").GetString());
        Assert.Equal(7, sent.GetProperty("interface availability")[0].GetProperty("interfaceid").GetInt64());
        Assert.Equal(9, sent.GetProperty("tasks")[0].GetProperty("parent_taskid").GetInt64());
        Assert.True(response.IsSuccess);
    }

    /// <summary>
    /// A discovered host is written as upstream's proxy writes it (<c>discoverer.c</c> <c>process_services</c>, then
    /// <c>zbx_discovery_update_interface_proxy</c> → <c>zbx_pb_discovery_write_host</c>): each service row, then the row with
    /// <c>dcheck</c> 0, port 0 and value "" that closes the host, up when any service is and down otherwise (also with no
    /// services at all). A service cannot claim <c>dcheck</c> 0, which the server reads as that closing row.
    /// </summary>
    [Fact]
    public void A_discovered_host_s_rows_are_its_services_then_the_dcheck_0_row_that_closes_it()
    {
        var clock = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var up = new ZabbixProxyDiscoveredHost(5, IPAddress.Parse("10.0.0.1"), clock, [new ZabbixProxyDiscoveredService(6, 22, isUp: false), new ZabbixProxyDiscoveredService(7, 80, isUp: true, "http")]);
        var down = new ZabbixProxyDiscoveredHost(5, IPAddress.Parse("10.0.0.2"), clock, []);

        IReadOnlyList<ZabbixProxyDiscoveryItem> rows = up.ToRows();

        Assert.Equal(
            [new ZabbixProxyDiscoveryItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), 5, 6, IPAddress.Parse("10.0.0.1"), "", 22, "", 1), new ZabbixProxyDiscoveryItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), 5, 7, IPAddress.Parse("10.0.0.1"), "", 80, "http", 0), new ZabbixProxyDiscoveryItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), 5, 0, IPAddress.Parse("10.0.0.1"), "", 0, "", 0)],
            rows);
        Assert.Equal([new ZabbixProxyDiscoveryItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), 5, 0, IPAddress.Parse("10.0.0.2"), "", 0, "", 1)], down.ToRows());
        Assert.Contains("\"dcheck\":0", JsonSerializer.Serialize(rows[^1], ZabbixProxyJson.Default.ZabbixProxyDiscoveryItem), StringComparison.Ordinal);
        Assert.Equal("networkDiscoveryCheckId", Assert.Throws<ArgumentOutOfRangeException>(() => new ZabbixProxyDiscoveredService(0, 22, isUp: true)).ParamName);
        Assert.Equal("networkDiscoveryRuleId", Assert.Throws<ArgumentOutOfRangeException>(() => new ZabbixProxyDiscoveredHost(0, IPAddress.Parse("10.0.0.1"), clock, [])).ParamName);
        Assert.Throws<ArgumentNullException>(() => new ZabbixProxyDiscoveredHost(5, null!, clock, []));
    }

    [Fact]
    public void A_new_session_is_the_32_hex_digits_the_server_requires()
    {
        var uplink = new ZabbixProxyUplink((_, _) => default, "proxy-01");

        Assert.Matches("^[0-9a-f]{32}$", uplink.Session);
    }

    [Fact]
    public async Task A_config_pull_and_a_page_each_leave_a_span_and_a_duration_sample_tagged_with_the_outcome()
    {
        using ServiceProvider provider = new ServiceCollection().AddMetrics().BuildServiceProvider();
        IMeterFactory meters = provider.GetRequiredService<IMeterFactory>();
        using var durations = new MetricCollector<double>(meters, ZabbixProxyTelemetry.Name, ZabbixProxyTelemetry.DurationInstrument);
        string proxy = "proxy-" + Guid.NewGuid().ToString("N");                                 // the source is process-wide: keep only this test's spans
        var spans = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ZabbixProxyTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = span => { if (Equals(span.GetTagItem("zabbix.proxy.name"), proxy)) spans.Enqueue(span); },
        };
        ActivitySource.AddActivityListener(listener);
        using var telemetry = new ZabbixProxyTelemetry(meters, TimeProvider.System);
        var server = new Scripted("""{"response":"failed","info":"no"}""", """{"upload":"enabled","response":"success"}""");
        var uplink = new ZabbixProxyUplink(server.Exchange, proxy, null, null, null, Session, telemetry);

        await Assert.ThrowsAsync<ZabbixProxyRefusedException>(() => uplink.GetConfigurationAsync(ZabbixProxyConfiguration.Empty, TestContext.Current.CancellationToken));
        await uplink.UploadAsync(new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(0, 0), "1")] }, ZabbixProxyBacklog.None, TimeSpan.Zero, TestContext.Current.CancellationToken);

        Activity[] seen = [.. spans];
        Assert.Equal([ZabbixProxyTelemetry.ConfigSpan, ZabbixProxyTelemetry.DataSpan], seen.Select(span => span.OperationName));
        Assert.Equal("refused", seen[0].GetTagItem("error.type"));
        Assert.Equal(ActivityStatusCode.Ok, seen[1].Status);
        Assert.Collection(durations.GetMeasurementSnapshot(),
            m => { Assert.Equal("config", m.Tags["zabbix.proxy.operation"]); Assert.Equal("refused", m.Tags["error.type"]); },
            m => { Assert.Equal("data", m.Tags["zabbix.proxy.operation"]); Assert.False(m.Tags.ContainsKey("error.type")); });
    }

    [Fact]
    public async Task A_configuration_on_its_own_exchange_may_take_600_seconds_once_connected_and_be_larger_than_a_plain_frame()
    {
        // A proxy with many hosts is sent tens of megabytes, which a busy server or a slow link takes longer than the
        // connection's timeout to send: the configuration exchange accepts a large reply and has upstream's 600 seconds once
        // connected, as ZabbixActiveProxy's has, so a caller composing over the public uplink isn't cut at 10 seconds.
        var time = new FakeTimeProvider();
        byte[] head = Encoding.UTF8.GetBytes("{\"full_sync\":1,\"config_revision\":7,\"data\":{\"hosts\":{\"fields\":[\"hostid\",\"host\",\"status\"],\"data\":[[10,\"web-01\",0]]}},\"padding\":\"");
        byte[] config = new byte[head.Length + (30 << 20) + 2];
        head.CopyTo(config, 0);
        config.AsSpan(head.Length, 30 << 20).Fill((byte)'x');
        "\"}"u8.CopyTo(config.AsSpan(head.Length + (30 << 20)));
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var slow = new FramesTests.Peer(async (stream, _, stopping) =>
        {
            asked.TrySetResult();
            await release.Task.WaitAsync(stopping);
            await ZabbixHeader.WriteAsync(stream, config, stopping);
        });
        using var link = new ZabbixWireLink([slow.Node.ToDnsEndPoint()], new ZabbixConnectionOptions { Timeout = TimeSpan.FromSeconds(10) }, loggers: null, time);
        var uplink = new ZabbixProxyUplink(link.AsExchange(ZabbixExchangeOptions.AcceptLargeReplies), "proxy-01", options: null, loggers: null, time, meters: null,
            link.AsExchange(ZabbixExchangeOptions.AcceptLargeReplies, ZabbixProxyUplink.ConfigurationTimeout));

        Task<ZabbixProxyConfiguration> pulling = uplink.GetConfigurationAsync(ZabbixProxyConfiguration.Empty, TestContext.Current.CancellationToken);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(30));                                                   // three times the connection's timeout
        release.SetResult();
        ZabbixProxyConfiguration pulled = await pulling.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal((7L, 1), (pulled.ConfigurationRevision, pulled.Hosts.Count));
        Assert.Equal(TimeSpan.FromSeconds(600), ZabbixProxyUplink.ConfigurationTimeout);
        Assert.Throws<ArgumentOutOfRangeException>(() => link.AsExchange(ZabbixExchangeOptions.None, TimeSpan.Zero));
    }
}
