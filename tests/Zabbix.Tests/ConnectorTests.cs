// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Community.Zabbix.Connector;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The connector stream is NDJSON read by the platform as top-level JSON values into typed records; the endpoint
/// answers a bad body 400 with a JSON <c>error</c> before writing anything, and a closed sink 503 (the server re-sends:
/// at least once).
/// </summary>
public sealed class ConnectorTests
{
    private const string Lines = """
        {"host":{"host":"web-01","name":"Web 01"},"groups":["Linux servers"],"item_tags":[{"tag":"component","value":"cpu"}],"itemid":100,"name":"CPU load","clock":1700000000,"ns":501,"value":0.42,"type":0}
        {"clock":1700000001,"ns":0,"value":1,"eventid":77,"name":"High load","severity":3,"hosts":[{"host":"web-01","name":"Web 01"}],"groups":["Linux servers"],"tags":[{"tag":"scope","value":"performance"}]}
        """;

    // cachehistory.c: a log value carries timestamp, source, severity and eventid (the log's) beside itemid.
    private const string LogLine = """{"host":{"host":"web-01","name":"Web 01"},"groups":[],"item_tags":[],"itemid":200,"name":"syslog","clock":1700000002,"ns":7,"timestamp":1699999999,"source":"kernel","severity":4,"eventid":1234,"value":"oops","type":2}""";

    [Fact]
    public void Lines_become_values_and_events_by_their_id_field()
    {
        IReadOnlyList<ZabbixConnectorRecord> records = ZabbixConnectorFeed.Parse(Lines);

        Assert.Equal(2, records.Count);
        ZabbixConnectorValue value = Assert.IsType<ZabbixConnectorValue>(records[0]);
        ZabbixConnectorEvent @event = Assert.IsType<ZabbixConnectorEvent>(records[1]);
        Assert.Equal(100UL, value.ItemId);
        Assert.Equal("web-01", value.Host!.HostName);
        Assert.Equal("0.42", value.Value);
        Assert.Equal(new ZabbixClock(1_700_000_000, 501), value.Exact);
        Assert.Equal("cpu", value.ItemTags![0].Value);
        Assert.Equal(77UL, @event.EventId);
        Assert.Equal(ZabbixSeverity.Average, @event.Severity);
        Assert.Equal(ZabbixItemValueType.Float, value.Type);
        Assert.Equal("performance", @event.Tags![0].Value);
        // the connector's tags are the API's own tag record, so one helper reads both
        Assert.IsType<ZabbixTag>(@event.Tags[0]);
        Assert.IsType<ZabbixTag>(value.ItemTags[0]);
    }

    [Fact]
    public void A_log_value_keeps_its_log_fields_and_stays_a_value()
    {
        ZabbixConnectorValue log = Assert.IsType<ZabbixConnectorValue>(ZabbixConnectorFeed.Parse(Encoding.UTF8.GetBytes(LogLine)));

        Assert.Equal(200UL, log.ItemId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_699_999_999), log.Timestamp);
        Assert.Equal("kernel", log.Source);
        Assert.Equal(4, log.Severity);                                                    // a log's own severity, not a trigger's
        Assert.Equal(ZabbixItemValueType.Log, log.Type);
        Assert.Equal(1234, log.LogEventId);
        Assert.Equal("oops", log.Value);
    }

    [Theory]
    [InlineData("""{"neither":true}""")]
    [InlineData("null")]
    [InlineData("[1]")]
    public void A_line_that_is_neither_a_value_nor_an_event_is_refused(string line)
        => Assert.Throws<JsonException>(() => ZabbixConnectorFeed.Parse(line));

    [Fact]
    public async Task A_body_is_read_as_top_level_values_off_a_stream()
    {
        using var body = new MemoryStream(Encoding.UTF8.GetBytes(Lines + "\n" + LogLine + "\n"));

        List<ZabbixConnectorRecord> records = await ZabbixConnectorFeed.ReadAsync(body, TestContext.Current.CancellationToken).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([typeof(ZabbixConnectorValue), typeof(ZabbixConnectorEvent), typeof(ZabbixConnectorValue)], records.Select(record => record.GetType()));
    }

    private static async Task<(WebApplication App, Uri Endpoint, FakeLogCollector Logs)> HostAsync(ChannelWriter<ZabbixConnectorRecord> sink, ZabbixConnectorOptions? options = null)
    {
        var logs = new FakeLogCollector();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILoggerProvider>(_ => new FakeLoggerProvider(logs));   // the container owns and disposes it
        WebApplication app = builder.Build();
        app.MapZabbixConnector("/zabbix/connector", sink, options ?? new ZabbixConnectorOptions { AllowAnonymous = true });
        await app.StartAsync();
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (app, new Uri(address + "/zabbix/connector"), logs);
    }

    [Fact]
    public async Task The_endpoint_takes_a_post_into_the_channel_and_answers_200()
    {
        Channel<ZabbixConnectorRecord> sink = Channel.CreateBounded<ZabbixConnectorRecord>(16);
        (WebApplication app, Uri endpoint, _) = await HostAsync(sink.Writer);
        await using (app)
        {
            using var http = new HttpClient();

            using HttpResponseMessage ok = await http.PostAsync(endpoint, new StringContent(Lines, Encoding.UTF8, "application/x-ndjson"), TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.IsType<ZabbixConnectorValue>(await sink.Reader.ReadAsync(TestContext.Current.CancellationToken));
            Assert.IsType<ZabbixConnectorEvent>(await sink.Reader.ReadAsync(TestContext.Current.CancellationToken));
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task A_bad_line_is_answered_400_with_a_json_error_and_nothing_is_written()
    {
        Channel<ZabbixConnectorRecord> sink = Channel.CreateUnbounded<ZabbixConnectorRecord>();
        (WebApplication app, Uri endpoint, FakeLogCollector logs) = await HostAsync(sink.Writer);
        await using (app)
        {
            using var http = new HttpClient();

            using HttpResponseMessage bad = await http.PostAsync(endpoint, new StringContent(Lines + "\n{not json\n", Encoding.UTF8, "application/x-ndjson"), TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            using JsonDocument error = JsonDocument.Parse(await bad.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.False(string.IsNullOrEmpty(error.RootElement.GetProperty("error").GetString()));
            Assert.False(sink.Reader.TryRead(out _));                                             // the good lines before it were not written
            FakeLogRecord rejected = Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 6301);
            Assert.Equal(LogLevel.Warning, rejected.Level);
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task A_closed_sink_is_answered_503_so_the_server_re_sends()
    {
        Channel<ZabbixConnectorRecord> sink = Channel.CreateUnbounded<ZabbixConnectorRecord>();
        sink.Writer.Complete();
        (WebApplication app, Uri endpoint, FakeLogCollector logs) = await HostAsync(sink.Writer);
        await using (app)
        {
            using var http = new HttpClient();

            using HttpResponseMessage closed = await http.PostAsync(endpoint, new StringContent(Lines, Encoding.UTF8, "application/x-ndjson"), TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, closed.StatusCode);
            using JsonDocument error = JsonDocument.Parse(await closed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.True(error.RootElement.TryGetProperty("error", out _));
            FakeLogRecord refused = Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 6302);
            Assert.Equal(LogLevel.Warning, refused.Level);
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public void An_endpoint_that_names_no_admission_rule_is_refused_at_mapping()
    {
        WebApplication app = WebApplication.CreateSlimBuilder().Build();
        Channel<ZabbixConnectorRecord> sink = Channel.CreateUnbounded<ZabbixConnectorRecord>();

        Assert.Throws<ArgumentException>(() => app.MapZabbixConnector("/zabbix/connector", sink.Writer, new ZabbixConnectorOptions()));
    }

    [Fact]
    public async Task A_post_without_the_bearer_token_is_answered_401_and_nothing_is_written()
    {
        Channel<ZabbixConnectorRecord> sink = Channel.CreateUnbounded<ZabbixConnectorRecord>();
        (WebApplication app, Uri endpoint, FakeLogCollector logs) = await HostAsync(sink.Writer, new ZabbixConnectorOptions { BearerToken = "s3cret-token" });
        await using (app)
        {
            using var http = new HttpClient();
            using var missing = new StringContent(Lines, Encoding.UTF8, "application/x-ndjson");
            using var wrong = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(Lines, Encoding.UTF8, "application/x-ndjson") };
            wrong.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "s3cret-tokeN");
            using var right = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(Lines, Encoding.UTF8, "application/x-ndjson") };
            right.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "s3cret-token");

            using HttpResponseMessage none = await http.PostAsync(endpoint, missing, TestContext.Current.CancellationToken);
            using HttpResponseMessage bad = await http.SendAsync(wrong, TestContext.Current.CancellationToken);
            Assert.False(sink.Reader.TryRead(out _));
            using HttpResponseMessage ok = await http.SendAsync(right, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
            Assert.Equal("Bearer", Assert.Single(none.Headers.WwwAuthenticate).Scheme);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.True(sink.Reader.TryRead(out _));
            Assert.Equal(2, logs.GetSnapshot().Count(record => record.Id.Id == 6303));
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task A_post_from_a_peer_outside_the_list_is_answered_403()
    {
        Channel<ZabbixConnectorRecord> sink = Channel.CreateUnbounded<ZabbixConnectorRecord>();
        var options = new ZabbixConnectorOptions();
        options.AllowedPeers.Add("192.0.2.0/24");
        (WebApplication app, Uri endpoint, _) = await HostAsync(sink.Writer, options);
        await using (app)
        {
            using var http = new HttpClient();
            using var body = new StringContent(Lines, Encoding.UTF8, "application/x-ndjson");

            using HttpResponseMessage refused = await http.PostAsync(endpoint, body, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.False(sink.Reader.TryRead(out _));
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    // ----- the endpoint over AddZabbixConnector's named, reloadable options -------------------------------------------------

    private static async Task<(WebApplication App, Uri Endpoint, FakeLogCollector Logs)> HostAsync(Action<WebApplicationBuilder> register, Func<WebApplication, ZabbixConnectorEndpointConventionBuilder> map)
    {
        var logs = new FakeLogCollector();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILoggerProvider>(_ => new FakeLoggerProvider(logs));
        register(builder);
        WebApplication app = builder.Build();
        map(app);
        await app.StartAsync();
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (app, new Uri(address + "/zabbix/connector"), logs);
    }

    private static HttpRequestMessage Post(Uri endpoint, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(Lines, Encoding.UTF8, "application/x-ndjson") };
        if (token is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    [Fact]
    public void Mapping_without_AddZabbixConnector_throws_naming_it()
    {
        WebApplication app = WebApplication.CreateSlimBuilder().Build();
        Channel<ZabbixConnectorRecord> sink = Channel.CreateUnbounded<ZabbixConnectorRecord>();

        InvalidOperationException missing = Assert.Throws<InvalidOperationException>(() => app.MapZabbixConnector("/zabbix/connector", sink.Writer));
        InvalidOperationException unnamed = Assert.Throws<InvalidOperationException>(() => app.MapZabbixConnector("/zabbix/connector", "audit", (_, _) => ValueTask.CompletedTask));

        Assert.Contains("AddZabbixConnector", missing.Message, StringComparison.Ordinal);
        Assert.Contains("AddZabbixConnector", unnamed.Message, StringComparison.Ordinal);
        Assert.Contains("audit", unnamed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_connector_s_peers_take_the_verbs_a_listener_s_take_and_write_the_same_text()
    {
        var services = new ServiceCollection();
        services.AddZabbixConnector(options => options
            .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
            .AllowPeer(IPAddress.Loopback)
            .AllowPeer("monitor.example"));
        services.AddZabbixListener("intake").AllowPeer(IPNetwork.Parse("10.0.0.0/8")).AllowPeer(IPAddress.Loopback).AllowPeer("monitor.example");
        using ServiceProvider provider = services.BuildServiceProvider();

        IList<string> peers = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ZabbixConnectorOptions>>().Value.AllowedPeers;

        Assert.Equal(["10.0.0.0/8", "127.0.0.1", "monitor.example"], peers);
        Assert.Equal(peers, provider.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<ZabbixListenerOptions>>().Get("intake").AllowedPeers);
        Assert.Throws<ArgumentException>(() => new ZabbixConnectorOptions().AllowPeer("10.0.0.1"));
    }

    [Fact]
    public void Options_that_name_no_admission_rule_are_refused_at_mapping()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddZabbixConnector(_ => { });
        WebApplication app = builder.Build();

        Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => app.MapZabbixConnector("/zabbix/connector", Channel.CreateUnbounded<ZabbixConnectorRecord>().Writer));
    }

    [Fact]
    public void The_endpoint_s_builder_is_sealed_takes_the_application_s_conventions_and_stays_out_of_the_api_description()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddZabbixConnector(options => options.AllowAnonymous = true);
        WebApplication app = builder.Build();

        ZabbixConnectorEndpointConventionBuilder mapped = app.MapZabbixConnector("/zabbix/connector", Channel.CreateUnbounded<ZabbixConnectorRecord>().Writer)
            .RequireAuthorization()
            .WithName("zabbix-connector");
        Endpoint endpoint = Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints));

        Assert.True(typeof(ZabbixConnectorEndpointConventionBuilder).IsSealed);
        Assert.NotNull(mapped);
        Assert.NotNull(endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>());
        Assert.True(endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()?.ExcludeFromDescription);
        Assert.Equal("Community.Zabbix", typeof(ZabbixConnectorEndpointRouteBuilderExtensions).Namespace);
    }

    [Fact]
    public async Task A_handler_is_answered_200_once_it_returns_and_503_when_it_throws()
    {
        var taken = new List<ZabbixConnectorRecord>();
        bool fail = false;
        (WebApplication app, Uri endpoint, FakeLogCollector logs) = await HostAsync(
            builder => builder.Services.AddZabbixConnector(options => options.AllowAnonymous = true),
            app => app.MapZabbixConnector("/zabbix/connector", async (records, cancellationToken) =>
            {
                await Task.Yield();
                if (fail) throw new InvalidOperationException("the application's own fault");
                taken.AddRange(records);
            }));
        await using (app)
        {
            using var http = new HttpClient();

            using HttpRequestMessage first = Post(endpoint, token: null);
            using HttpResponseMessage ok = await http.SendAsync(first, TestContext.Current.CancellationToken);
            int afterOk = taken.Count;
            fail = true;
            using HttpRequestMessage second = Post(endpoint, token: null);
            using HttpResponseMessage failed = await http.SendAsync(second, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal(2, afterOk);                                                             // every record was taken before the 200
            Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
            using JsonDocument error = JsonDocument.Parse(await failed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.True(error.RootElement.TryGetProperty("error", out _));
            Assert.DoesNotContain("own fault", error.RootElement.GetProperty("error").GetString(), StringComparison.Ordinal);
            Assert.Equal(LogLevel.Warning, Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 6304).Level);
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    private sealed class Inbox : IAsyncDisposable
    {
        public static int Disposed;

        public List<ZabbixConnectorRecord> Records { get; } = [];

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposed);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task A_handler_takes_a_service_from_the_request_s_scope()
    {
        var seen = new List<Inbox>();
        int disposedBefore = Volatile.Read(ref Inbox.Disposed);
        (WebApplication app, Uri endpoint, _) = await HostAsync(
            builder => builder.Services.AddScoped<Inbox>().AddZabbixConnector("audit", options => options.AllowAnonymous = true),
            app => app.MapZabbixConnector("/zabbix/connector", "audit", (Inbox inbox, IReadOnlyList<ZabbixConnectorRecord> records, CancellationToken _) =>
            {
                inbox.Records.AddRange(records);
                lock (seen) seen.Add(inbox);
                return ValueTask.CompletedTask;
            }));
        await using (app)
        {
            using var http = new HttpClient();
            using HttpRequestMessage first = Post(endpoint, token: null);
            using HttpRequestMessage second = Post(endpoint, token: null);

            using HttpResponseMessage one = await http.SendAsync(first, TestContext.Current.CancellationToken);
            using HttpResponseMessage two = await http.SendAsync(second, TestContext.Current.CancellationToken);

            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (one.StatusCode, two.StatusCode));
            Assert.Equal(2, seen.Distinct().Count());                                            // a scope per request
            Assert.All(seen, inbox => Assert.Equal(2, inbox.Records.Count));
            Assert.True(Volatile.Read(ref Inbox.Disposed) - disposedBefore >= 2);
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public void A_handler_s_service_the_container_lacks_is_refused_at_mapping()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddZabbixConnector(options => options.AllowAnonymous = true);
        WebApplication app = builder.Build();

        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => app.MapZabbixConnector("/zabbix/connector", (Inbox inbox, IReadOnlyList<ZabbixConnectorRecord> records, CancellationToken _) => ValueTask.CompletedTask));

        Assert.Contains(nameof(Inbox), refused.Message, StringComparison.Ordinal);
        Assert.Contains("MapZabbixConnector", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reloading_the_section_changes_the_accepted_token_with_no_restart()
    {
        Channel<ZabbixConnectorRecord> sink = Channel.CreateUnbounded<ZabbixConnectorRecord>();
        IConfigurationRoot configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Zabbix:Connector:BearerToken"] = "first-token" }).Build();
        (WebApplication app, Uri endpoint, _) = await HostAsync(
            builder => builder.Services.AddZabbixConnector(configuration.GetSection("Zabbix:Connector")),
            app => app.MapZabbixConnector("/zabbix/connector", sink.Writer));
        await using (app)
        {
            using var http = new HttpClient();
            using HttpRequestMessage before = Post(endpoint, "first-token");
            using HttpResponseMessage accepted = await http.SendAsync(before, TestContext.Current.CancellationToken);

            configuration["Zabbix:Connector:BearerToken"] = "second-token";
            configuration.Reload();
            using HttpRequestMessage stale = Post(endpoint, "first-token");
            using HttpRequestMessage rotated = Post(endpoint, "second-token");
            using HttpResponseMessage refused = await http.SendAsync(stale, TestContext.Current.CancellationToken);
            using HttpResponseMessage taken = await http.SendAsync(rotated, TestContext.Current.CancellationToken);

            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.OK), (accepted.StatusCode, refused.StatusCode, taken.StatusCode));
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task The_host_builder_door_binds_the_named_row_and_follows_its_reload()
    {
        Channel<ZabbixConnectorRecord> sink = Channel.CreateUnbounded<ZabbixConnectorRecord>();
        IConfigurationRoot configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Zabbix:Connectors:events:BearerToken"] = "first-token" }).Build();
        (WebApplication app, Uri endpoint, _) = await HostAsync(
            builder =>
            {
                builder.Configuration.AddConfiguration(configuration);
                builder.AddZabbixConnector("events");
            },
            app => app.MapZabbixConnector("/zabbix/connector", "events", sink.Writer));
        await using (app)
        {
            using var http = new HttpClient();
            using HttpRequestMessage before = Post(endpoint, "first-token");
            using HttpResponseMessage accepted = await http.SendAsync(before, TestContext.Current.CancellationToken);

            configuration["Zabbix:Connectors:events:BearerToken"] = "second-token";
            configuration.Reload();
            using HttpRequestMessage stale = Post(endpoint, "first-token");
            using HttpRequestMessage rotated = Post(endpoint, "second-token");
            using HttpResponseMessage refused = await http.SendAsync(stale, TestContext.Current.CancellationToken);
            using HttpResponseMessage taken = await http.SendAsync(rotated, TestContext.Current.CancellationToken);

            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.OK), (accepted.StatusCode, refused.StatusCode, taken.StatusCode));
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
