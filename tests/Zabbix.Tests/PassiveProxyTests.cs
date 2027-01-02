// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Community.Zabbix.Protocol;
using Community.Zabbix.Proxy;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The passive proxy's two conversations as the server holds them (<c>proxypoller.c</c>): for
/// <c>proxy config</c> the proxy answers with its revisions, the configuration follows on the same connection and is
/// acknowledged; for <c>proxy data</c> the proxy answers with a page carrying its session, the server's acknowledgement
/// follows, and only that acknowledgement takes the page out of the store.
/// </summary>
public sealed class PassiveProxyTests
{
    private const string Config = """
        {"full_sync":1,"config_revision":9,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},
         "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[[100,2,10,"cpu",0,"",0]]}}}
        """;

    // agent-01 is monitored: an enabled active item (answered), a disabled one (not) and a trapper item (not active, not answered).
    // agent-02 is not monitored.
    private const string ActiveConfig = """
        {"full_sync":1,"config_revision":11,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[20,"agent-01",0],[21,"agent-02",1]]},
         "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps","delay"],
          "data":[[200,7,20,"agent.ping",0,"",0,"30s"],[201,7,20,"agent.disabled",1,"",0,"1m"],[202,2,20,"trap.only",0,"",0,"0"]]}}}
        """;

    private sealed record Running(ServiceProvider Provider, ZabbixPassiveProxy Proxy, FakeLogCollector Logs) : IAsyncDisposable
    {
        public ZabbixServerNode Node => new(((IPEndPoint)Proxy.Listener!.LocalEndPoints[0]!).Address.ToString(), ((IPEndPoint)Proxy.Listener!.LocalEndPoints[0]!).Port);

        private bool _stopped;

        private IHostedLifecycleService Hosted => (IHostedLifecycleService)Provider.GetServices<IHostedService>().Single();

        // The host's stop, as the host makes it once, with the token it gives: a test that bounds the stop calls it.
        public async Task StopAsync(CancellationToken cancellationToken)
        {
            _stopped = true;
            await Hosted.StoppingAsync(cancellationToken);
            await Hosted.StopAsync(cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_stopped) await StopAsync(default);
            await Hosted.StoppedAsync(default);
            await Provider.DisposeAsync();
        }
    }

    private static async Task<Running> StartAsync(Action<IZabbixPassiveProxyBuilder>? compose = null, Action<IServiceCollection>? register = null, IPAddress? server = null)
    {
        var services = new ServiceCollection();
        register?.Invoke(services);
        services.AddLogging(logging => logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug));
        IZabbixPassiveProxyBuilder proxy = services.AddZabbixPassiveProxy("proxy-02")
            .Listen(IPAddress.Loopback, 0)
            .AllowServer(server ?? IPAddress.Loopback)                                     // the server's requests come from here only
            .AllowPeer(IPAddress.Loopback)                                                 // and the agents and senders from here
            .WithVersion("7.4.0")
            .Configure(o => o.PageSize = 2);
        compose?.Invoke(proxy);
        ServiceProvider provider = services.BuildValidated();
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();
        await hosted.StartingAsync(default);
        await hosted.StartAsync(default);
        return new Running(provider, provider.GetRequiredKeyedService<ZabbixPassiveProxy>("proxy-02"), provider.GetFakeLogCollector());
    }

    /// <summary>The server's side of one connection: frames written and read in turn.</summary>
    private sealed class ServerSide : IAsyncDisposable
    {
        private readonly TcpClient _client = new();
        private NetworkStream? _stream;

        public static async Task<ServerSide> ConnectAsync(ZabbixServerNode node)
        {
            var side = new ServerSide();
            await side._client.ConnectAsync(node.Host, node.Port, TestContext.Current.CancellationToken);
            side._stream = side._client.GetStream();
            return side;
        }

        public Task SendAsync(string json) => ZabbixHeader.WriteAsync(_stream!, Encoding.UTF8.GetBytes(json), TestContext.Current.CancellationToken);

        public async Task<JsonElement> ReceiveAsync() => JsonDocument.Parse(await ZabbixHeader.ReadAsync(_stream!, TestContext.Current.CancellationToken)).RootElement.Clone();

        public async ValueTask DisposeAsync()
        {
            if (_stream is not null) await _stream.DisposeAsync();
            _client.Dispose();
        }
    }

    private static async Task ConfigureAsync(Running proxy, string config = Config)
    {
        await using ServerSide server = await OpenConfigurationAsync(proxy);
        await server.SendAsync(config);
        await server.ReceiveAsync();
    }

    // The server's push up to the proxy's revisions; the configuration goes next. A push right after another can find the
    // first one's sync still marked in progress, and is answered failed: the server pushes again, and so does this.
    private static async Task<ServerSide> OpenConfigurationAsync(Running proxy)
    {
        while (true)
        {
            ServerSide server = await ServerSide.ConnectAsync(proxy.Node);
            await server.SendAsync("""{"request":"proxy config"}""");
            if (!(await server.ReceiveAsync()).TryGetProperty("response", out _)) return server;
            await server.DisposeAsync();
            await Task.Yield();                                                          // the first push's finally is a few instructions away
        }
    }

    private static async Task<JsonElement> PullAsync(Running proxy, string? ack)
    {
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);
        await server.SendAsync("""{"request":"proxy data"}""");
        JsonElement page = await server.ReceiveAsync();
        if (ack is not null)
        {
            await server.SendAsync(ack);
            await server.ReceiveAsync().ContinueWith(static _ => { }, TaskScheduler.Default);   // the proxy closes; nothing more comes
        }
        return page;
    }

    private static long[] Ids(JsonElement page)
        => page.TryGetProperty("history data", out JsonElement rows) ? [.. rows.EnumerateArray().Select(row => row.GetProperty("id").GetInt64())] : [];

    [Fact]
    public async Task The_config_request_is_answered_with_the_revisions_held_and_the_configuration_that_follows_is_merged_and_acknowledged()
    {
        await using Running proxy = await StartAsync();
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);

        await server.SendAsync("""{"request":"proxy config"}""");
        JsonElement state = await server.ReceiveAsync();
        await server.SendAsync(Config);
        JsonElement ack = await server.ReceiveAsync();

        Assert.Equal(0, state.GetProperty("config_revision").GetInt64());                    // nothing held yet: a full sync
        Assert.Equal("7.4.0", state.GetProperty("version").GetString());
        Assert.Equal(proxy.Proxy.Session, state.GetProperty("session").GetString());
        Assert.Equal("success", ack.GetProperty("response").GetString());
        Assert.Equal(9, proxy.Proxy.Configuration.ConfigurationRevision);
        Assert.Single(proxy.Proxy.Configuration.Items);                                              // the request itself was never taken as the config
    }

    [Fact]
    public async Task What_a_durable_store_held_waits_for_the_first_configuration_however_often_the_server_pulls_before_it()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"zbx-proxy-{Guid.NewGuid():N}");
        try
        {
            await using (var earlier = new ZabbixFileStore(directory, new ZabbixStorePolicy<ZabbixValue> { Name = "proxy-02" }))
                await earlier.WriteAsync(new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UtcNow), TestContext.Current.CancellationToken);
            await using Running proxy = await StartAsync(builder => builder.UseFileStore(directory));

            long[] before = Ids(await PullAsync(proxy, """{"response":"success"}"""));
            await ConfigureAsync(proxy);
            long[] after = Ids(await PullAsync(proxy, """{"response":"success"}"""));

            Assert.Empty(before);
            Assert.Single(after);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private const string HostKey = "1f87b595725ac58dd977beef14b97461";
    private const string NewHostKey = "2f87b595725ac58dd977beef14b97461";

    // A host that is reached only over its own key, and its active item.
    private static string PskConfig(int revision, string key) => """
        {"full_sync":1,"config_revision":@revision,"data":{"hosts":{"fields":["hostid","host","status","tls_accept","tls_psk_identity","tls_psk"],"data":[[20,"agent-01",0,2,"agent-01 key","@key"]]},
         "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps","delay"],"data":[[200,7,20,"agent.ping",0,"",0,"30s"]]}}}
        """.Replace("@revision", revision.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("@key", key, StringComparison.Ordinal);

    private static async Task<string?> AskOverAsync(Running proxy, string request, string key)
    {
        var tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Psk, PskIdentity = "agent-01 key", Psk = key };
        ReadOnlyMemory<byte> reply = await ZabbixFrames.Connect(proxy.Node, new ZabbixConnectionOptions { Tls = tls })(Encoding.UTF8.GetBytes(request), TestContext.Current.CancellationToken);
        using JsonDocument answer = JsonDocument.Parse(reply);
        return answer.RootElement.TryGetProperty("info", out JsonElement info) ? info.GetString() : answer.RootElement.GetProperty("response").GetString();
    }

    [Fact]
    public async Task A_host_connects_with_the_key_the_server_s_configuration_gives_it_and_with_its_new_one_once_it_changes()
    {
        const string ask = """{"request":"active checks","host":"agent-01"}""";
        await using Running proxy = await StartAsync();                                   // no key of its own, TlsAccept left at unencrypted

        await Assert.ThrowsAnyAsync<Exception>(() => AskOverAsync(proxy, ask, HostKey));     // no configuration, no key
        await ConfigureAsync(proxy, PskConfig(1, HostKey));
        string? first = await AskOverAsync(proxy, ask, HostKey);
        await ConfigureAsync(proxy, PskConfig(2, NewHostKey));
        string? changed = await AskOverAsync(proxy, ask, NewHostKey);

        Assert.Equal(("success", "success"), (first, changed));
        await Assert.ThrowsAnyAsync<Exception>(() => AskOverAsync(proxy, ask, HostKey));
    }

    [Theory]
    [InlineData("proxy config")]
    [InlineData("proxy data")]
    [InlineData("proxy tasks")]
    public async Task A_host_s_key_doesn_t_make_its_holder_the_server(string request)
    {
        await using Running proxy = await StartAsync();                                   // the host connects from the server's own address
        await ConfigureAsync(proxy, PskConfig(1, HostKey));

        string? answer = await AskOverAsync(proxy, $$"""{"request":"{{request}}"}""", HostKey);

        Assert.Equal($"{request} is answered to the proxy's server only", answer);
    }

    [Fact]
    public async Task A_page_carries_the_session_and_leaves_the_store_only_on_the_server_s_acknowledgement()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy);
        using ZabbixSender sender = new ZabbixSender([proxy.Node]);
        ZabbixSenderResponse trapped = await sender.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch), new ZabbixValue("web-01", "cpu", "2", DateTimeOffset.UnixEpoch), new ZabbixValue("web-01", "cpu", "3", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);
        Assert.Equal(3, trapped.Processed);

        JsonElement unacknowledged = await PullAsync(proxy, ack: null);                     // the server went away before its ack
        JsonElement again = await PullAsync(proxy, """{"response":"success"}""");
        int heldAfterAck = proxy.Proxy.Store!.Count;
        JsonElement last = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Matches("^[0-9a-f]{32}$", unacknowledged.GetProperty("session").GetString());
        Assert.Equal(1, unacknowledged.GetProperty("more").GetInt32());
        Assert.Equal(Ids(unacknowledged), Ids(again));                                       // the same ids: the server's last_id de-duplicates
        Assert.Equal(1, heldAfterAck);
        Assert.Equal(["3"], last.GetProperty("history data").EnumerateArray().Select(row => row.GetProperty("value").GetString()));
        Assert.False(last.TryGetProperty("more", out _));
        Assert.True(Ids(last)[0] > Ids(again)[^1]);
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7031 && record.Level == LogLevel.Warning);
    }

    /// <summary>
    /// The passive proxy takes a refused page apart as the active one does (the shared data sender): a page refused for a
    /// discovery row the server cannot read is followed, one pull at a time, by the history alone (taken), then the
    /// discovery row alone (refused, so dropped, logged and counted), and the values behind it flow on the next pull
    /// instead of the same page being re-sent for ever.
    /// </summary>
    [Fact]
    public async Task A_refused_page_is_taken_apart_over_the_next_pulls_and_the_history_behind_it_flows()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy);
        const string Unreadable = """{"response":"failed","info":"cannot find pair with name \"ip\""}""";
        proxy.Proxy.DiscoveryStore!.TryWrite(new ZabbixProxyDiscoveryItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), networkDiscoveryRuleId: 5, networkDiscoveryCheckId: 6, ip: null!, dns: null, port: 22, value: "ssh", status: 0));
        using ZabbixSender sender2 = new ZabbixSender([proxy.Node]);
        await sender2.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);

        JsonElement refused = await PullAsync(proxy, Unreadable);
        JsonElement control = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement alone = await PullAsync(proxy, Unreadable);
        using ZabbixSender sender3 = new ZabbixSender([proxy.Node]);
        await sender3.SendAsync([new ZabbixValue("web-01", "cpu", "2", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);
        JsonElement next = await PullAsync(proxy, """{"response":"success"}""");

        Assert.True(refused.TryGetProperty("discovery data", out _));
        Assert.Equal(Ids(refused), Ids(control));                                                 // the history alone, the same ids
        Assert.False(control.TryGetProperty("discovery data", out _));
        Assert.Empty(Ids(alone));
        Assert.Equal(1, alone.GetProperty("discovery data").GetArrayLength());
        Assert.Equal(["2"], next.GetProperty("history data").EnumerateArray().Select(row => row.GetProperty("value").GetString()));
        Assert.Equal(0, proxy.Proxy.DiscoveryStore.Count);
        Assert.Equal(0, proxy.Proxy.Store!.Count);
        Assert.Equal(LogLevel.Error, Assert.Single(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7040).Level);
    }

    [Fact]
    public async Task Upload_disabled_holds_the_pages_until_a_pull_s_empty_probe_is_taken()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy);
        using ZabbixSender sender2 = new ZabbixSender([proxy.Node]);
        await sender2.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);

        JsonElement disabled = await PullAsync(proxy, """{"response":"failed","upload":"disabled","info":"history upload is disabled"}""");
        JsonElement probe = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement resumed = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Single(Ids(disabled));
        Assert.Empty(Ids(probe));                                                                 // held: the pull is answered with the probe
        Assert.Equal(Ids(disabled), Ids(resumed));                                                // the held page, with its ids
        Assert.Equal(0, proxy.Proxy.Store!.Count);
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7012);
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7013);
    }

    [Fact]
    public async Task A_provider_s_ids_above_the_store_s_never_leave_the_store_s_later_values_at_or_below_the_session_s_last_id()
    {
        // As from an active proxy (ProxyProviderTests): the server drops a row at or below the last id it took in the
        // session, so the store's sequence 1, pulled after a provider's row numbered from the clock, goes with the next id.
        int asked = 0;
        await using Running proxy = await StartAsync(builder => builder.AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(Interlocked.Increment(ref asked) == 1
            ? new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1_700_000_000_000, 100, new ZabbixClock(1_700_000_000, 0), "provided")] }
            : null)));
        await ConfigureAsync(proxy);

        JsonElement provided = await PullAsync(proxy, """{"response":"success"}""");
        await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "cpu", "stored", DateTimeOffset.FromUnixTimeSeconds(1_700_000_001)), TestContext.Current.CancellationToken);
        JsonElement stored = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Equal([1_700_000_000_000L], Ids(provided));
        Assert.Equal([1_700_000_000_001L], Ids(stored));
    }

    [Fact]
    public async Task The_proxy_s_own_check_written_to_its_store_is_pulled_by_item_id()
    {
        // An External check is the proxy's own to run: its value, written to Store, is kept until the server pulls it, as a
        // trapped value is, whatever the item's type.
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, """
            {"full_sync":1,"config_revision":9,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},
             "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[[101,10,10,"site.check",0,"",0]]}}}
            """);

        await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "site.check", "200", DateTimeOffset.FromUnixTimeSeconds(1_700_000_000)), TestContext.Current.CancellationToken);
        JsonElement page = await PullAsync(proxy, """{"response":"success"}""");

        JsonElement row = Assert.Single(page.GetProperty("history data").EnumerateArray());
        Assert.Equal((101L, "200"), (row.GetProperty("itemid").GetInt64(), row.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task A_page_pulled_again_before_the_server_took_one_goes_with_the_ids_it_went_with()
    {
        int asked = 0;
        await using Running proxy = await StartAsync(builder => builder.AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(Interlocked.Increment(ref asked) == 1
            ? new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1_700_000_000_000, 100, new ZabbixClock(1_700_000_000, 0), "provided")] }
            : null)));
        await ConfigureAsync(proxy);
        await PullAsync(proxy, """{"response":"success"}""");
        await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "cpu", "stored", DateTimeOffset.FromUnixTimeSeconds(1_700_000_001)), TestContext.Current.CancellationToken);

        JsonElement unanswered = await PullAsync(proxy, ack: null);                          // the server never acknowledged it
        JsonElement again = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Equal([1_700_000_000_001L], Ids(unanswered));
        Assert.Equal(Ids(unanswered), Ids(again));
    }

    [Fact]
    public async Task The_duration_histogram_carries_only_bounded_tags_whatever_the_peer_s_port_the_revision_or_the_page()
    {
        await using Running proxy = await StartAsync(register: services => services.AddMetrics());
        using var durations = new MetricCollector<double>(proxy.Provider.GetRequiredService<IMeterFactory>(), ZabbixProxyTelemetry.Name, ZabbixProxyTelemetry.DurationInstrument);
        await ConfigureAsync(proxy);
        await ConfigureAsync(proxy, Config.Replace("\"config_revision\":9", "\"config_revision\":10", StringComparison.Ordinal));
        using ZabbixSender sender = new ZabbixSender([proxy.Node]);
        await sender.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch), new ZabbixValue("web-01", "cpu", "2", DateTimeOffset.UnixEpoch), new ZabbixValue("web-01", "cpu", "3", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);
        await PullAsync(proxy, """{"response":"success"}""");                                // a page of two values, on one connection
        await PullAsync(proxy, """{"response":"success"}""");                                // a page of one, on another

        IReadOnlyList<CollectedMeasurement<double>> measured = durations.GetMeasurementSnapshot();
        string[] bounded = ["zabbix.proxy.name", "zabbix.proxy.operation", "zabbix.proxy.mode", "zabbix.proxy.upload", "error.type"];

        Assert.Equal(4, measured.Count);
        Assert.All(measured, measurement => Assert.All(measurement.Tags.Keys, key => Assert.Contains(key, bounded)));
        Assert.Equal(
            measured.Select(measurement => (measurement.Tags["zabbix.proxy.operation"], measurement.Tags.GetValueOrDefault("error.type"))).Distinct().Count(),
            measured.Select(measurement => string.Join(';', measurement.Tags.OrderBy(tag => tag.Key, StringComparer.Ordinal).Select(tag => $"{tag.Key}={tag.Value}"))).Distinct().Count());
    }

    [Fact]
    public async Task Every_provider_added_is_asked_for_each_pull_in_the_order_it_was_added()
    {
        await using Running proxy = await StartAsync(builder => builder
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "first")] }))
            .AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(2, 100, new ZabbixClock(1_700_000_000, 0), "second")] })));
        await ConfigureAsync(proxy);

        JsonElement provided = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement again = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Equal(["first", "second"], provided.GetProperty("history data").EnumerateArray().Select(row => row.GetProperty("value").GetString()));
        Assert.Equal(2, again.GetProperty("history data").GetArrayLength());                  // asked again for the next pull
    }

    [Fact]
    public async Task Discovery_and_availability_entries_written_to_their_stores_are_pulled_under_their_own_wire_keys()
    {
        await using Running proxy = await StartAsync();
        proxy.Proxy.DiscoveryStore!.TryWrite(new ZabbixProxyDiscoveryItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), networkDiscoveryRuleId: 5, networkDiscoveryCheckId: 6, ip: IPAddress.Parse("10.0.0.1"), dns: null, port: 22, value: "ssh", status: 0));
        proxy.Proxy.AvailabilityStore!.TryWrite(new ZabbixProxyAvailabilityItem(interfaceId: 7, available: ZabbixAvailability.True, error: null));

        JsonElement page = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Equal(5, page.GetProperty("discovery data")[0].GetProperty("drule").GetInt64());
        Assert.Equal(7, page.GetProperty("interface availability")[0].GetProperty("interfaceid").GetInt64());
        Assert.Equal(0, proxy.Proxy.DiscoveryStore!.Count);
        Assert.Equal(0, proxy.Proxy.AvailabilityStore!.Count);
    }

    [Fact]
    public async Task Tasks_in_the_server_s_acknowledgement_are_read_and_reported()
    {
        await using Running proxy = await StartAsync();

        await PullAsync(proxy, """{"response":"success","tasks":[{"type":2,"clock":1,"ttl":0,"command_type":0,"command":"echo","execute_on":1}]}""");
        await proxy.Proxy.TasksIdleAsync();   // tasks run apart from the exchange (ZabbixProxyTaskRunner)

        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7015 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A_configuration_that_is_not_json_is_answered_failed_and_logged()
    {
        await using Running proxy = await StartAsync();
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);

        await server.SendAsync("""{"request":"proxy config"}""");
        await server.ReceiveAsync();
        await server.SendAsync("""{"data":{"hosts":{"fields":["hostid","host"],"data":[[10]]}}}""");
        JsonElement ack = await server.ReceiveAsync();
        // One conversation per connection (ZabbixListener): the proxy closes right after logging the failure, so waiting
        // for that close — not just the reply — is what makes the log observable below, without a sleep-then-assert race.
        await server.ReceiveAsync().ContinueWith(static _ => { }, TaskScheduler.Default);

        Assert.Equal("failed", ack.GetProperty("response").GetString());
        Assert.Equal(0, proxy.Proxy.Configuration.ConfigurationRevision);
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7031 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A_stored_value_whose_item_left_the_configuration_is_dropped_and_counted()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy);
        using ZabbixSender sender = new ZabbixSender([proxy.Node]);
        await sender.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);
        await ConfigureAsync(proxy, """{"data":{},"del_hostids":[10],"config_revision":10}""");   // proxyconfigread.c's delta shape

        JsonElement page = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Empty(Ids(page));
        Assert.Equal(0, proxy.Proxy.Store!.Count);
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7014 && record.Level == LogLevel.Warning);
    }

    // ----- active checks: a real agent polling the passive proxy directly ----------------------------------------------

    [Fact]
    public async Task Active_checks_answers_the_enabled_active_items_of_a_monitored_host_and_nothing_else()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, ActiveConfig);
        await using ServerSide agent = await ServerSide.ConnectAsync(proxy.Node);

        await agent.SendAsync("""{"request":"active checks","host":"agent-01"}""");
        JsonElement answer = await agent.ReceiveAsync();

        Assert.Equal("success", answer.GetProperty("response").GetString());
        Assert.Equal(11, answer.GetProperty("config_revision").GetInt64());
        JsonElement item = Assert.Single(answer.GetProperty("data").EnumerateArray());
        Assert.Equal(200, item.GetProperty("itemid").GetInt64());
        Assert.Equal("agent.ping", item.GetProperty("key").GetString());
        Assert.Equal("30s", item.GetProperty("delay").GetString());
    }

    // agent-04's keys carry a host macro and {HOST.HOST}, as active templates' keys do (net.tcp.service[http,,{$HTTP.PORT}]).
    private const string ActiveMacroKeyConfig = """
        {"full_sync":1,"config_revision":13,"data":{"hosts":{"fields":["hostid","host","status","name"],"data":[[40,"agent-04",0,"Agent 04"]]},
         "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps","delay"],
          "data":[[400,7,40,"net.tcp.service[http,,{$HTTP.PORT}]",0,"",0,"1m"],[401,7,40,"web.page.get[{HOST.HOST}]",0,"",0,"1m"]]},
         "hostmacro":{"fields":["hostmacroid","hostid","macro","value","type","automatic"],"data":[[1,40,"{$HTTP.PORT}","8080",0,0]]}}}
        """;

    [Fact]
    public async Task Active_checks_sends_each_key_with_its_macros_expanded()
    {
        // The protocol's key is "item key with expanded macros": an agent given {$HTTP.PORT} as written checks no port.
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, ActiveMacroKeyConfig);
        await using ServerSide agent = await ServerSide.ConnectAsync(proxy.Node);

        await agent.SendAsync("""{"request":"active checks","host":"agent-04"}""");
        JsonElement answer = await agent.ReceiveAsync();

        Assert.Equal(["net.tcp.service[http,,8080]", "web.page.get[agent-04]"], answer.GetProperty("data").EnumerateArray().Select(item => item.GetProperty("key").GetString()).Order(StringComparer.Ordinal));
    }

    // agent-03's items carry a timeout column, one delay a host macro (active.c send_list_of_active_checks_json).
    private const string ActiveTimeoutConfig = """
        {"full_sync":1,"config_revision":12,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[30,"agent-03",0]]},
         "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps","delay","timeout"],
          "data":[[300,7,30,"agent.ping",0,"",0,"{$PING.DELAY}","{$PING.TIMEOUT}"],[301,7,30,"agent.version",0,"",0,"1m",""]]},
         "hostmacro":{"fields":["hostmacroid","hostid","macro","value","type","automatic"],"data":[[1,30,"{$PING.DELAY}","15s",0,0],[2,30,"{$PING.TIMEOUT}","5s",0,0]]},
         "settings":{"fields":["name","type","value_str","value_int"],"data":[["timeout_zabbix_agent",1,"4s",0]]}}}
        """;

    [Fact]
    public async Task Active_checks_carries_lastlogsize_mtime_and_the_item_s_timeout_with_its_macros_resolved()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, ActiveTimeoutConfig);
        await using ServerSide agent = await ServerSide.ConnectAsync(proxy.Node);

        await agent.SendAsync("""{"request":"active checks","host":"agent-03"}""");
        Dictionary<long, JsonElement> items = (await agent.ReceiveAsync()).GetProperty("data").EnumerateArray().ToDictionary(item => item.GetProperty("itemid").GetInt64());

        // A C agent skips an item without lastlogsize and Agent 2 refuses the list without mtime (active_checks.c, serverconnector.go).
        Assert.All(items.Values, item => Assert.Equal((0L, 0), (item.GetProperty("lastlogsize").GetInt64(), item.GetProperty("mtime").GetInt32())));
        Assert.Equal(("15s", "5s"), (items[300].GetProperty("delay").GetString(), items[300].GetProperty("timeout").GetString()));
        Assert.Equal("4s", items[301].GetProperty("timeout").GetString());                  // none of its own: the proxy's agent timeout, as dbconfig.c timeout_orig
    }

    [Fact]
    public void A_passive_proxy_without_a_version_fails_at_start()
    {
        var services = new ServiceCollection();
        services.AddZabbixPassiveProxy("proxy-02").Listen(IPAddress.Any, 0).AllowPeer(IPAddress.Loopback);
        using ServiceProvider provider = services.BuildValidated();

        // The server never tells a passive proxy its version (proxy.c zbx_get_proxy_compatibility), so none is guessed.
        var failure = Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<ZabbixProxyOptions>>().Get("proxy-02"));

        Assert.Contains(failure.Failures, message => message.Contains("Version", StringComparison.Ordinal));
    }

    [Fact]
    public void A_server_entry_that_is_no_address_is_refused_as_the_Server_and_not_as_an_allowed_peer()
    {
        // The listener admits the server beside its allowed peers, and read the two as one list: a bad Server was
        // reported a second time under AllowedPeers, a member the caller never set.
        var options = new ZabbixProxyOptions { Name = "proxy-02", Version = "7.0", Server = "not a peer!" };

        Microsoft.Extensions.Options.ValidateOptionsResult result = new ZabbixProxyOptionsValidator(passive: true).Validate("proxy-02", options);

        Assert.Contains(result.Failures!, message => message.Contains("Server: \"not a peer!\"", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Failures!, message => message.Contains("AllowedPeers", StringComparison.Ordinal));
    }

    [Fact]
    public void An_allowed_peer_that_is_no_address_is_still_refused_beside_a_good_Server()
    {
        var options = new ZabbixProxyOptions { Name = "proxy-02", Version = "7.0", Server = "127.0.0.1" };
        options.Trapper.AllowedPeers.Add("not a peer!");

        Microsoft.Extensions.Options.ValidateOptionsResult result = new ZabbixProxyOptionsValidator(passive: true).Validate("proxy-02", options);

        Assert.Contains(result.Failures!, message => message.Contains("AllowedPeers", StringComparison.Ordinal) && message.Contains("not a peer!", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Failures!, message => message.Contains("Server: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Active_checks_for_an_unknown_host_is_refused_by_name_as_the_server_refuses_it()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, ActiveConfig);
        await using ServerSide agent = await ServerSide.ConnectAsync(proxy.Node);

        await agent.SendAsync("""{"request":"active checks","host":"nowhere"}""");
        JsonElement answer = await agent.ReceiveAsync();

        Assert.Equal("failed", answer.GetProperty("response").GetString());
        Assert.Equal("host \"nowhere\" is not in the configuration", answer.GetProperty("info").GetString());
    }

    [Fact]
    public async Task Active_checks_for_a_host_not_monitored_is_refused_without_its_items()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, ActiveConfig);
        await using ServerSide agent = await ServerSide.ConnectAsync(proxy.Node);

        await agent.SendAsync("""{"request":"active checks","host":"agent-02"}""");
        JsonElement answer = await agent.ReceiveAsync();

        Assert.Equal("failed", answer.GetProperty("response").GetString());
        Assert.Equal("""host "agent-02" not monitored""", answer.GetProperty("info").GetString());
    }

    [Fact]
    public async Task An_unknown_agent_s_active_checks_writes_one_autoregistration_row_and_is_still_refused()
    {
        // Zabbix autoregisters an unknown active agent when it asks for checks; through a proxy the row travels in proxy
        // data's auto registration, once a host every 120 seconds unless what it announced changed. A known host writes none.
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, ActiveConfig);
        const string Unknown = """{"request":"active checks","host":"new-host","host_metadata":"linux","version":"7.4.0","variant":2,"config_revision":0,"session":"0123456789abcdef0123456789abcdef"}""";

        JsonElement first = await AskAsync(proxy, Unknown);
        JsonElement again = await AskAsync(proxy, Unknown);
        await AskAsync(proxy, """{"request":"active checks","host":"agent-01"}""");
        JsonElement page = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Equal(("failed", "host \"new-host\" is not in the configuration"), (first.GetProperty("response").GetString(), first.GetProperty("info").GetString()));
        Assert.Equal("failed", again.GetProperty("response").GetString());
        JsonElement row = Assert.Single(page.GetProperty("auto registration").EnumerateArray());
        Assert.Equal(("new-host", "linux", "127.0.0.1"), (row.GetProperty("host").GetString(), row.GetProperty("host_metadata").GetString(), row.GetProperty("ip").GetString()));
    }

    [Fact]
    public async Task An_active_check_heartbeat_is_taken_without_a_reply_or_a_warning()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, ActiveConfig);
        await using ServerSide agent = await ServerSide.ConnectAsync(proxy.Node);

        await agent.SendAsync("""{"request":"active check heartbeat","host":"agent-01","heartbeat_freq":60}""");
        InvalidDataException closed = await Assert.ThrowsAsync<InvalidDataException>(agent.ReceiveAsync);

        Assert.True(ZabbixHeader.IsNoReply(closed));
        Assert.DoesNotContain(proxy.Logs.GetSnapshot(), record => record.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task A_trapper_hosts_name_that_did_not_resolve_is_looked_up_again_when_the_server_next_pushes_the_same_configuration()
    {
        // The configuration's lookup finds nothing (DNS is down); the next push of the same configuration looks the name up
        // again once the server has its answer, and the proxy closes the connection when it has.
        int lookups = 0;
        ZabbixPeerResolverCallback resolve = (_, _) => ValueTask.FromResult<IReadOnlyList<IPAddress>>(Interlocked.Increment(ref lookups) == 1 ? [] : [IPAddress.Loopback]);
        await using Running proxy = await StartAsync(builder => builder.Configure(o => o.Resolve = resolve));
        await ConfigureAsync(proxy, Config.Replace("[100,2,10,\"cpu\",0,\"\",0]", "[100,2,10,\"cpu\",0,\"sender.example\",0]", StringComparison.Ordinal));
        using var sender = new ZabbixSender(proxy.Node.Host, proxy.Node.Port);
        var value = new ZabbixValue("web-01", "cpu", "0.5", DateTimeOffset.FromUnixTimeSeconds(1_700_000_000));
        ZabbixSenderResponse refused = await sender.SendAsync([value], TestContext.Current.CancellationToken);

        await using (ServerSide server = await OpenConfigurationAsync(proxy))
        {
            await server.SendAsync("{}");                                                          // the same configuration
            Assert.Equal("success", (await server.ReceiveAsync()).GetProperty("response").GetString());
            Assert.True(ZabbixHeader.IsNoReply(await Assert.ThrowsAsync<InvalidDataException>(server.ReceiveAsync)));   // closed: the conversation is over
        }
        ZabbixSenderResponse taken = await sender.SendAsync([value], TestContext.Current.CancellationToken);

        Assert.Equal((0, 1), (refused.Processed, taken.Processed));
        Assert.Equal(9, proxy.Proxy.Configuration.ConfigurationRevision);
    }

    [Fact]
    public async Task A_configuration_handler_that_throws_is_logged_and_answered_failed_and_the_configuration_held_stays()
    {
        await using Running proxy = await StartAsync(builder => builder.OnConfiguration((_, _) => throw new InvalidOperationException("the application's own fault")));
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);

        await server.SendAsync("""{"request":"proxy config"}""");
        await server.ReceiveAsync();
        await server.SendAsync(Config);
        JsonElement answer = await server.ReceiveAsync();

        Assert.Equal("failed", answer.GetProperty("response").GetString());
        Assert.DoesNotContain("own fault", answer.GetProperty("info").GetString(), StringComparison.Ordinal);    // a fixed sentence: the fault is the application's
        Assert.Equal(0, proxy.Proxy.Configuration.ConfigurationRevision);
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7034 && record.Level == LogLevel.Warning && record.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task A_passive_proxy_opens_its_trapper_whatever_UseTrapper_says()
    {
        // The server reaches a passive proxy on its trapper, so it opens it even when the option, which only an active proxy
        // reads, says not to.
        await using ZabbixPassiveProxy proxy = ZabbixPassiveProxy.CreateBuilder("proxy-02").WithVersion("7.4")
            .Listen(IPAddress.Loopback, 0).AllowServer(IPAddress.Loopback).AllowPeer(IPAddress.Loopback)
            .Configure(o => o.UseTrapper = false).Build();
        await proxy.StartAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(proxy.Listener);
        Assert.NotEmpty(proxy.Listener.LocalEndPoints);
        await proxy.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_passive_proxy_that_names_no_allowed_peer_is_refused_for_its_trapper()
    {
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
            ZabbixPassiveProxy.CreateBuilder("proxy-02").WithVersion("7.4").Configure(o => o.UseTrapper = false).Build());

        Assert.Contains("Trapper", refused.Message + refused.InnerException?.Message, StringComparison.Ordinal);
    }

    // One frame to the proxy, as an agent sends it, and the reply.
    private static async Task<JsonElement> AskAsync(Running proxy, string request)
    {
        await using ServerSide agent = await ServerSide.ConnectAsync(proxy.Node);
        await agent.SendAsync(request);
        return await agent.ReceiveAsync();
    }


    // ----- the extension points: OnConfiguration, providers, OnStatistics ---------------------------------------------------------------

    [Fact]
    public void A_verdict_takes_the_configuration_unless_it_gives_a_reason()
    {
        ZabbixProxyConfigurationVerdict refused = ZabbixProxyConfigurationVerdict.Refuse("This proxy takes at most 10,000 hosts.");

        Assert.Equal((true, null), (default(ZabbixProxyConfigurationVerdict).IsAccepted, default(ZabbixProxyConfigurationVerdict).Reason));
        Assert.Equal(ZabbixProxyConfigurationVerdict.Accepted, default);
        Assert.Equal((false, "This proxy takes at most 10,000 hosts."), (refused.IsAccepted, refused.Reason));
        Assert.NotEqual(ZabbixProxyConfigurationVerdict.Accepted, refused);
        Assert.Throws<ArgumentException>(() => ZabbixProxyConfigurationVerdict.Refuse(" "));        // a refusal says why
    }

    [Fact]
    public async Task A_registered_config_handler_can_veto_a_pushed_configuration()
    {
        await using Running proxy = await StartAsync(builder => builder.OnConfiguration((_, _) => ValueTask.FromResult(ZabbixProxyConfigurationVerdict.Refuse("not today"))));
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);

        await server.SendAsync("""{"request":"proxy config"}""");
        await server.ReceiveAsync();
        await server.SendAsync(Config);
        JsonElement ack = await server.ReceiveAsync();

        Assert.Equal("failed", ack.GetProperty("response").GetString());
        Assert.Equal("not today", ack.GetProperty("info").GetString());
        Assert.Equal(0, proxy.Proxy.Configuration.ConfigurationRevision);
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7032 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A_registered_config_handler_that_accepts_lets_the_configuration_through()
    {
        (long Incoming, long Current) seen = default;
        await using Running proxy = await StartAsync(builder => builder.OnConfiguration((context, _) =>
        {
            seen = (context.Incoming.ConfigurationRevision, context.Current.ConfigurationRevision);
            return ValueTask.FromResult(ZabbixProxyConfigurationVerdict.Accepted);
        }));
        await ConfigureAsync(proxy);

        Assert.Equal((9, 0), seen);                                                             // the one pushed, beside the empty one held
        Assert.Equal(9, proxy.Proxy.Configuration.ConfigurationRevision);
    }

    [Fact]
    public async Task A_registered_data_provider_s_page_is_merged_into_the_pulled_page()
    {
        await using Running proxy = await StartAsync(builder => builder.AddProvider((_, _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
            new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "provided")] })));

        JsonElement page = await PullAsync(proxy, """{"response":"success"}""");

        JsonElement item = Assert.Single(page.GetProperty("history data").EnumerateArray());
        Assert.Equal("provided", item.GetProperty("value").GetString());
    }

    [Fact]
    public async Task Zabbix_stats_with_no_provider_answers_success_with_an_empty_data_object()
    {
        await using Running proxy = await StartAsync();
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);

        await server.SendAsync("""{"request":"zabbix.stats"}""");
        JsonElement answer = await server.ReceiveAsync();

        Assert.Equal("success", answer.GetProperty("response").GetString());
        Assert.Empty(answer.GetProperty("data").EnumerateObject());
    }

    [Fact]
    public async Task Zabbix_stats_is_answered_by_the_registered_provider_written_as_the_wire_client_reads_it()
    {
        var statistics = new ZabbixServerStatistics { Uptime = TimeSpan.FromSeconds(123), HostCount = 3, Version = new Version(7, 4, 15) };
        await using Running proxy = await StartAsync(builder => builder.OnStatistics((_, _) => ValueTask.FromResult<ZabbixServerStatistics?>(statistics)));
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);

        await server.SendAsync("""{"request":"zabbix.stats"}""");
        JsonElement answer = await server.ReceiveAsync();

        Assert.Equal("success", answer.GetProperty("response").GetString());
        Assert.Equal((123, 3, "7.4.15"), (answer.GetProperty("data").GetProperty("uptime").GetInt32(), answer.GetProperty("data").GetProperty("hosts").GetInt32(), answer.GetProperty("data").GetProperty("version").GetString()));
        Assert.Equal(JsonSerializer.Serialize(statistics, (JsonTypeInfo<ZabbixServerStatistics>)ZabbixWireJson.Options.GetTypeInfo(typeof(ZabbixServerStatistics))), answer.GetProperty("data").GetRawText());
    }

    [Fact]
    public async Task Zabbix_stats_for_the_queue_is_answered_by_OnQueue_with_the_count()
    {
        ZabbixProxyStatisticsRequest? asked = null;
        await using Running proxy = await StartAsync(builder => builder
            .OnStatistics((_, _) => throw new InvalidOperationException("the queue is OnQueue's"))
            .OnQueue((request, _) =>
            {
                asked = request;
                return ValueTask.FromResult<long?>(5);
            }));
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);

        await server.SendAsync("""{"request":"zabbix.stats","type":"queue","params":{"from":"10m"}}""");
        JsonElement answer = await server.ReceiveAsync();

        Assert.Equal(5, answer.GetProperty("queue").GetInt64());                         // beside response, as the server's trapper answers
        Assert.Equal((ZabbixProxyStatisticsType.Queue, "10m"), (asked!.Type, asked.From?.ToString()));
    }

    [Fact]
    public async Task A_stats_provider_that_throws_is_logged_and_the_reply_carries_no_data()
    {
        await using Running proxy = await StartAsync(builder => builder.OnStatistics((_, _) => throw new InvalidOperationException("stats boom")));
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);

        await server.SendAsync("""{"request":"zabbix.stats"}""");
        JsonElement answer = await server.ReceiveAsync();

        Assert.Equal("success", answer.GetProperty("response").GetString());
        Assert.Empty(answer.GetProperty("data").EnumerateObject());
        Assert.Contains(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7033 && record.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Tasks_in_the_server_s_acknowledgement_reach_a_registered_handler_and_its_result_is_pulled_next()
    {
        var seen = new TaskCompletionSource<ZabbixProxyTask>();
        await using Running proxy = await StartAsync(builder => builder.OnTask((task, _) =>
        {
            seen.TrySetResult(task);
            return ValueTask.FromResult<ZabbixProxyTaskResult?>(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, status: 0, "done", task.ParentTaskId ?? 0UL));
        }));

        await PullAsync(proxy, """{"response":"success","tasks":[{"type":2,"clock":9,"ttl":0,"command_type":0,"command":"ls","execute_on":1,"parent_taskid":3}]}""");
        ZabbixProxyTask task = await seen.Task.WaitAsync(TestContext.Current.CancellationToken);
        await proxy.Proxy.TasksIdleAsync();                                                  // the handler has returned and its result is stored
        Assert.Equal("ls", task.Command);

        JsonElement next = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement result = Assert.Single(next.GetProperty("tasks").EnumerateArray());
        Assert.Equal("done", result.GetProperty("info").GetString());
        Assert.Equal(3, result.GetProperty("parent_taskid").GetInt64());
    }

    [Fact]
    public async Task The_server_s_requests_from_a_peer_that_is_not_its_server_are_answered_failed_and_change_nothing()
    {
        // Upstream's passive proxy takes proxy config, proxy data and proxy tasks from its Server= line only. A sender the
        // trapper admits that pulled proxy data and answered success would delete history the server never saw; one that
        // pushed an empty full sync would empty the configuration.
        await using Running proxy = await StartAsync(server: IPAddress.Parse("192.0.2.10"));   // the peers here are loopback, a sender's
        await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch), TestContext.Current.CancellationToken);
        int held = proxy.Proxy.Store.Count;

        JsonElement pull = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement tasks = await TasksAsync(proxy, """{"response":"success"}""");
        await using ServerSide config = await ServerSide.ConnectAsync(proxy.Node);
        await config.SendAsync("""{"request":"proxy config"}""");
        JsonElement configured = await config.ReceiveAsync();

        Assert.Equal(["failed", "failed", "failed"], new[] { pull, tasks, configured }.Select(answer => answer.GetProperty("response").GetString()));
        Assert.Equal(held, proxy.Proxy.Store.Count);                                            // nothing was taken
        Assert.Equal(3, proxy.Logs.GetSnapshot().Count(record => record.Id.Id == 7035 && record.Level == LogLevel.Warning));
    }

    [Fact]
    public async Task A_passive_proxy_without_its_server_does_not_start()
    {
        // Upstream's passive proxy requires Server= too: without it, no one could act as the server, or everyone could.
        await using ZabbixPassiveProxy proxy = ZabbixPassiveProxy.CreateBuilder("proxy-02").Listen(IPAddress.Loopback, 0).AllowPeer(IPAddress.Loopback).WithVersion("7.4.0").Build();

        Exception refused = await Assert.ThrowsAnyAsync<Exception>(() => proxy.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("Server is required for a passive proxy", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_task_that_runs_long_holds_neither_the_pull_that_brought_it_nor_the_next()
    {
        // Run inline, a long command would hold the server's connection past its deadline and the result would be lost:
        // the pull that brought it is answered at once, and the result goes with a pull after the handler returns.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Running proxy = await StartAsync(builder => builder.OnTask(async ValueTask<ZabbixProxyTaskResult?> (task, cancellationToken) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, status: 0, "slept", task.ParentTaskId ?? 0UL);
        }));

        await PullAsync(proxy, """{"response":"success","tasks":[{"type":2,"clock":9,"ttl":0,"command_type":0,"command":"sleep 600","execute_on":1,"parent_taskid":5}]}""")
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        JsonElement during = await PullAsync(proxy, """{"response":"success"}""").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        release.TrySetResult();
        await proxy.Proxy.TasksIdleAsync();
        JsonElement after = await PullAsync(proxy, """{"response":"success"}""");

        Assert.False(during.TryGetProperty("tasks", out _));
        JsonElement result = Assert.Single(after.GetProperty("tasks").EnumerateArray());
        Assert.Equal("slept", result.GetProperty("info").GetString());
        Assert.Equal(5, result.GetProperty("parent_taskid").GetInt64());
    }

    [Fact]
    public async Task A_task_handler_that_ignores_its_token_holds_the_stop_no_longer_than_the_stop_s_token()
    {
        // The stop cancels a running task and waited for it to return: a handler that didn't held the host's stop without end.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Running proxy = await StartAsync(builder => builder.OnTask(async ValueTask<ZabbixProxyTaskResult?> (task, _) =>
        {
            started.TrySetResult();
            await release.Task;                                                                   // its token never looked at
            return null;
        }));
        try
        {
            await PullAsync(proxy, """{"response":"success","tasks":[{"type":2,"clock":9,"ttl":0,"command_type":0,"command":"sleep 600","execute_on":1,"parent_taskid":5}]}""")
                .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await proxy.StopAsync(deadline.Token).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.False(release.Task.IsCompleted);                                               // the stop returned without it
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task Task_results_go_up_with_the_probe_while_uploads_are_disabled()
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy);
        using ZabbixSender sender = new ZabbixSender([proxy.Node]);
        await sender.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);
        await PullAsync(proxy, """{"response":"failed","upload":"disabled","info":"history upload is disabled"}""");
        proxy.Proxy.TasksStore!.TryWrite(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, DateTimeOffset.FromUnixTimeSeconds(9), TimeSpan.Zero, status: 0, "done", 3));

        JsonElement probe = await PullAsync(proxy, """{"response":"success","upload":"disabled"}""");

        Assert.Empty(Ids(probe));                                                                 // the history stays held
        Assert.Equal("done", Assert.Single(probe.GetProperty("tasks").EnumerateArray()).GetProperty("info").GetString());
        Assert.Equal(0, proxy.Proxy.TasksStore.Count);                                            // taken: they left their store
        Assert.True(proxy.Proxy.IsHeld);
    }

    [Fact]
    public async Task A_proxy_tasks_pull_takes_no_task_result_from_a_refused_page_being_taken_apart()
    {
        // The refused page's task results are the isolation's to send and settle: a proxy tasks pull in between that took
        // them too would have them settled by its acknowledgement before the isolation sent them.
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy);
        const string Unreadable = """{"response":"failed","info":"cannot find pair with name \"ip\""}""";
        proxy.Proxy.DiscoveryStore!.TryWrite(new ZabbixProxyDiscoveryItem(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), networkDiscoveryRuleId: 5, networkDiscoveryCheckId: 6, ip: null!, dns: null, port: 22, value: "ssh", status: 0));
        proxy.Proxy.TasksStore!.TryWrite(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, DateTimeOffset.FromUnixTimeSeconds(9), TimeSpan.Zero, status: 0, "done", 3));
        using ZabbixSender sender = new ZabbixSender([proxy.Node]);
        await sender.SendAsync([new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch)], TestContext.Current.CancellationToken);

        JsonElement refused = await PullAsync(proxy, Unreadable);
        JsonElement between = await TasksAsync(proxy, """{"response":"success"}""");
        JsonElement control = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement discovery = await PullAsync(proxy, Unreadable);
        JsonElement tasks = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Equal(1, refused.GetProperty("tasks").GetArrayLength());
        Assert.False(between.TryGetProperty("tasks", out _));
        Assert.False(control.TryGetProperty("tasks", out _));
        Assert.False(discovery.TryGetProperty("tasks", out _));
        Assert.Equal("done", Assert.Single(tasks.GetProperty("tasks").EnumerateArray()).GetProperty("info").GetString());
        Assert.Equal(0, proxy.Proxy.TasksStore.Count);
    }

    [Fact]
    public async Task A_proxy_the_server_asks_for_tasks_and_never_configures_says_once_that_its_version_may_be_the_reason()
    {
        // The server pushes a configuration only to a passive proxy whose version it takes as current (proxypoller.c), tells
        // the proxy nothing when it does not, and goes on asking for tasks: tasks for a while and no configuration ever is
        // the one sign a proxy has of a version the server does not serve.
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        await using Running proxy = await StartAsync(register: services => services.AddSingleton<TimeProvider>(time));
        const string Success = """{"response":"success"}""";

        await TasksAsync(proxy, Success);
        time.Advance(TimeSpan.FromSeconds(29));
        await TasksAsync(proxy, Success);
        Assert.DoesNotContain(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7036);
        time.Advance(TimeSpan.FromSeconds(2));
        await TasksAsync(proxy, Success);
        await TasksAsync(proxy, Success);

        FakeLogRecord said = Assert.Single(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7036);
        Assert.Equal(LogLevel.Warning, said.Level);
        Assert.Contains("7.4.0", said.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_proxy_the_server_has_configured_is_never_told_its_version_may_be_wrong()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        await using Running proxy = await StartAsync(register: services => services.AddSingleton<TimeProvider>(time));
        const string Success = """{"response":"success"}""";

        await TasksAsync(proxy, Success);
        await ConfigureAsync(proxy);
        time.Advance(TimeSpan.FromMinutes(5));
        await TasksAsync(proxy, Success);

        Assert.DoesNotContain(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7036);
    }

    // ----- proxy tasks: the server's first question to a passive proxy (proxypoller.c proxy_get_tasks) -------------------

    private static async Task<JsonElement> TasksAsync(Running proxy, string? ack)
    {
        await using ServerSide server = await ServerSide.ConnectAsync(proxy.Node);
        await server.SendAsync("""{"request":"proxy tasks"}""");
        JsonElement answer = await server.ReceiveAsync();
        if (ack is not null)
        {
            await server.SendAsync(ack);
            await server.ReceiveAsync().ContinueWith(static _ => { }, TaskScheduler.Default);   // the proxy closes; nothing more comes
        }
        return answer;
    }

    [Fact]
    public async Task Proxy_tasks_is_answered_with_the_proxy_s_version_and_clock_so_the_server_rates_it_current()
    {
        await using Running proxy = await StartAsync();

        JsonElement answer = await TasksAsync(proxy, """{"response":"success"}""");

        Assert.Equal("7.4.0", answer.GetProperty("version").GetString());                     // not empty: an empty answer is a pre-3.4 proxy
        Assert.True(answer.GetProperty("clock").GetInt64() > 0);
        Assert.True(answer.TryGetProperty("ns", out _));
        Assert.False(answer.TryGetProperty("tasks", out _));                                 // nothing to report
        Assert.False(answer.TryGetProperty("history data", out _));                          // tasks only: history is proxy data's
        Assert.DoesNotContain(proxy.Logs.GetSnapshot(), record => record.Id.Id == 6101);    // not handed to the trapper
    }

    [Fact]
    public async Task Task_results_travel_with_proxy_tasks_and_leave_their_store_only_on_the_acknowledgement()
    {
        await using Running proxy = await StartAsync();
        proxy.Proxy.TasksStore!.TryWrite(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, DateTimeOffset.FromUnixTimeSeconds(9), TimeSpan.Zero, status: 0, "done", 3));

        JsonElement unacknowledged = await TasksAsync(proxy, ack: null);                    // the server went away before its ack
        JsonElement again = await TasksAsync(proxy, """{"response":"success"}""");

        Assert.Equal("done", Assert.Single(unacknowledged.GetProperty("tasks").EnumerateArray()).GetProperty("info").GetString());
        Assert.Equal(3, Assert.Single(again.GetProperty("tasks").EnumerateArray()).GetProperty("parent_taskid").GetInt64());
        Assert.Equal(0, proxy.Proxy.TasksStore!.Count);
        Assert.False((await TasksAsync(proxy, """{"response":"success"}""")).TryGetProperty("tasks", out _));
    }

    [Fact]
    public async Task Tasks_in_the_proxy_tasks_acknowledgement_reach_the_registered_handler()
    {
        var seen = new TaskCompletionSource<ZabbixProxyTask>();
        await using Running proxy = await StartAsync(builder => builder.OnTask((task, _) =>
        {
            seen.TrySetResult(task);
            return ValueTask.FromResult<ZabbixProxyTaskResult?>(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, status: 0, "ran", task.ParentTaskId ?? 0UL));
        }));

        await TasksAsync(proxy, """{"response":"success","tasks":[{"type":2,"clock":9,"ttl":0,"command_type":0,"command":"uptime","execute_on":1,"parent_taskid":4}]}""");
        ZabbixProxyTask task = await seen.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await proxy.Proxy.TasksIdleAsync();
        JsonElement next = await TasksAsync(proxy, """{"response":"success"}""");

        Assert.Equal("uptime", task.Command);
        Assert.Equal("ran", Assert.Single(next.GetProperty("tasks").EnumerateArray()).GetProperty("info").GetString());
    }

    // ----- handlers that take a service from the proxy's container -------------------------------------------------------

    private interface ITaskRunner
    {
        ValueTask<ZabbixProxyTaskResult?> RunAsync(ZabbixProxyTask task, CancellationToken cancellationToken);
    }

    private sealed class ScopedRunner : ITaskRunner, IAsyncDisposable
    {
        public static int Made;
        public static int Disposed;

        public ScopedRunner() => Interlocked.Increment(ref Made);

        public bool IsDisposed { get; private set; }

        public ValueTask<ZabbixProxyTaskResult?> RunAsync(ZabbixProxyTask task, CancellationToken cancellationToken)
            => ValueTask.FromResult<ZabbixProxyTaskResult?>(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, status: 0, "from the scope", task.ParentTaskId ?? 0UL));

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            Interlocked.Increment(ref Disposed);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task A_task_handler_takes_its_service_from_a_scope_of_its_own_that_ends_when_it_returns()
    {
        var seen = new TaskCompletionSource<ScopedRunner>();
        int madeBefore = Volatile.Read(ref ScopedRunner.Made);
        await using Running proxy = await StartAsync(
            builder => builder.OnTask(async (ITaskRunner runner, ZabbixProxyTask task, CancellationToken cancellationToken) =>
            {
                ZabbixProxyTaskResult? result = await runner.RunAsync(task, cancellationToken);
                seen.TrySetResult((ScopedRunner)runner);
                return result;
            }),
            services => services.AddScoped<ITaskRunner, ScopedRunner>());

        await TasksAsync(proxy, """{"response":"success","tasks":[{"type":2,"clock":9,"ttl":0,"command_type":0,"command":"uptime","execute_on":1,"parent_taskid":4}]}""");
        ScopedRunner runner = await seen.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await proxy.Proxy.TasksIdleAsync();
        JsonElement next = await TasksAsync(proxy, """{"response":"success"}""");

        Assert.Equal("from the scope", Assert.Single(next.GetProperty("tasks").EnumerateArray()).GetProperty("info").GetString());
        Assert.Equal(1, Volatile.Read(ref ScopedRunner.Made) - madeBefore);                      // one task, one scope
        Assert.True(runner.IsDisposed);                                                           // the scope ended with the task
    }

    [Fact]
    public async Task A_handler_s_service_the_container_lacks_fails_the_start_naming_the_service_and_the_verb()
    {
        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(
            builder => builder.OnTask((ITaskRunner runner, ZabbixProxyTask task, CancellationToken cancellationToken) => runner.RunAsync(task, cancellationToken))));

        Assert.Contains(nameof(ITaskRunner), refused.Message, StringComparison.Ordinal);
        Assert.Contains("OnTask", refused.Message, StringComparison.Ordinal);
    }

    private sealed class Counter
    {
        public static int Made;

        public Counter() => Interlocked.Increment(ref Made);
    }

    [Fact]
    public async Task Statistics_queue_configuration_and_provider_handlers_take_a_service_from_a_scope_per_call()
    {
        int madeBefore = Volatile.Read(ref Counter.Made);
        await using Running proxy = await StartAsync(
            builder => builder
                .OnConfiguration((Counter _, ZabbixProxyConfigurationContext _, CancellationToken _) => ValueTask.FromResult(ZabbixProxyConfigurationVerdict.Accepted))
                .OnStatistics((Counter _, ZabbixProxyStatisticsRequest request, CancellationToken _) => ValueTask.FromResult<ZabbixServerStatistics?>(new ZabbixServerStatistics { HostCount = 7 }))
                .OnQueue((Counter _, ZabbixProxyStatisticsRequest request, CancellationToken _) => ValueTask.FromResult<long?>(5))
                .AddProvider((Counter _, ZabbixProxyConfiguration configuration, CancellationToken _) => ValueTask.FromResult<ZabbixProxyDataPage?>(
                    new ZabbixProxyDataPage { History = [new ZabbixProxyHistoryItem(1, 100, new ZabbixClock(1_700_000_000, 0), "provided")] })),
            services => services.AddScoped<Counter>());
        await ConfigureAsync(proxy);
        JsonElement page = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement statistics, queue;
        await using (ServerSide server = await ServerSide.ConnectAsync(proxy.Node))
        {
            await server.SendAsync("""{"request":"zabbix.stats"}""");
            statistics = await server.ReceiveAsync();
        }
        await using (ServerSide server = await ServerSide.ConnectAsync(proxy.Node))
        {
            await server.SendAsync("""{"request":"zabbix.stats","type":"queue","params":{"from":"10m"}}""");
            queue = await server.ReceiveAsync();
        }

        Assert.Equal("provided", page.GetProperty("history data")[0].GetProperty("value").GetString());
        Assert.Equal(7, statistics.GetProperty("data").GetProperty("hosts").GetInt32());
        Assert.Equal(5, queue.GetProperty("queue").GetInt64());
        Assert.True(Volatile.Read(ref Counter.Made) - madeBefore >= 4);                           // the configuration, the page, the two requests
    }

    // ----- a proxy that has just started, or stops, with values in hand ------------------------------------------------

    [Fact]
    public async Task An_agent_keeps_its_values_while_the_proxy_has_no_configuration_and_delivers_them_after()
    {
        await using Running proxy = await StartAsync();
        const string data = """{"request":"agent data","session":"0123456789abcdef0123456789abcdef","host":"web-01","version":"7.4.0","data":[{"id":1,"itemid":10,"value":"1","clock":1700000000,"ns":0}]}""";

        JsonElement early = await AskAsync(proxy, data);
        await ConfigureAsync(proxy);
        JsonElement later = await AskAsync(proxy, data);

        Assert.Equal("failed", early.GetProperty("response").GetString());                      // the frame, not its rows: kept and sent again
        Assert.Equal("the proxy has no configuration from the server yet", early.GetProperty("info").GetString());
        Assert.Equal("success", later.GetProperty("response").GetString());
    }

    [Fact]
    public async Task A_restarted_proxy_s_first_pull_carries_a_full_page_of_what_its_durable_store_kept_and_says_there_is_more()
    {
        var rows = new SortedList<long, (DateTimeOffset, ZabbixValue)>();
        for (int i = 1; i <= 5; i++) rows.Add(i, (TimeProvider.System.GetUtcNow(), new ZabbixValue("web-01", "cpu", i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch.AddSeconds(i))));
        await using Running proxy = await StartAsync(builder => builder.UseStore(context => new ListBackedStore<ZabbixValue>(context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory, rows)));
        await ConfigureAsync(proxy);

        JsonElement first = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement second = await PullAsync(proxy, """{"response":"success"}""");
        JsonElement third = await PullAsync(proxy, """{"response":"success"}""");

        Assert.Equal([2, 2, 1], new[] { first, second, third }.Select(page => Ids(page).Length));
        Assert.Equal([true, true, false], new[] { first, second, third }.Select(page => page.TryGetProperty("more", out JsonElement more) && more.GetInt32() == 1));
    }

    [Fact]
    public async Task A_proxy_that_stops_with_values_in_memory_counts_them_as_lost_and_says_so()
    {
        Running proxy = await StartAsync();
        await ConfigureAsync(proxy);
        for (int i = 0; i < 3; i++) await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch.AddSeconds(i)), TestContext.Current.CancellationToken);
        await PullAsync(proxy, ack: null);                                                     // two in flight, never acknowledged
        await proxy.DisposeAsync();

        FakeLogRecord lost = Assert.Single(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7023);
        Assert.Equal(LogLevel.Warning, lost.Level);
        Assert.Contains("3 value(s)", lost.Message, StringComparison.Ordinal);
        Assert.Equal(3, proxy.Proxy.Status.AbandonedCount);
    }

    [Fact]
    public async Task A_proxy_that_stops_with_values_in_a_durable_store_loses_none_and_says_nothing()
    {
        Running proxy = await StartAsync(builder => builder.UseStore(context => new ListBackedStore<ZabbixValue>(context.Policy, context.LoggerFactory, context.TimeProvider, context.MeterFactory)));
        await ConfigureAsync(proxy);
        await proxy.Proxy.Store!.WriteAsync(new ZabbixValue("web-01", "cpu", "1", DateTimeOffset.UnixEpoch), TestContext.Current.CancellationToken);
        await proxy.DisposeAsync();

        Assert.DoesNotContain(proxy.Logs.GetSnapshot(), record => record.Id.Id == 7023);
        Assert.Equal(0, proxy.Proxy.Status.AbandonedCount);
    }

    [Theory]
    [InlineData("""{"request":"active checks","host":"agent-01","host_metadata":"caf\xE9"}""", "success")]    // a byte that is not UTF-8
    [InlineData("""{"request":"\ud800"}""", "failed")]                                                         // half a surrogate pair
    [InlineData("""{"request":"active checks","host":"\ud800"}""", "failed")]
    public async Task Text_a_JSON_reader_cannot_take_is_answered_and_faults_nothing(string frame, string expected)
    {
        await using Running proxy = await StartAsync();
        await ConfigureAsync(proxy, ActiveConfig);
        byte[] payload = Encoding.Latin1.GetBytes(frame.Replace("\\xE9", "\u00E9", StringComparison.Ordinal));

        ReadOnlyMemory<byte> reply = await ZabbixFrames.Connect(proxy.Node, new ZabbixConnectionOptions())(payload, TestContext.Current.CancellationToken);

        using JsonDocument answer = JsonDocument.Parse(reply);
        Assert.Equal(expected, answer.RootElement.GetProperty("response").GetString());
        Assert.DoesNotContain(proxy.Logs.GetSnapshot(), record => record.Level >= LogLevel.Error);
    }
}
