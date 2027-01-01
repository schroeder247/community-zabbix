// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// What the API client takes from configuration and puts on the wire beside the call: the unnamed client's door on the host
/// builder (row <c>Zabbix:Client</c>, then <c>ConnectionStrings:Zabbix</c>), a login from configuration, a method in
/// <c>Timeouts</c> that names no API method, the <c>User-Agent</c> every request carries, an HTTP 500 with no body, and
/// the raw door's text form.
/// </summary>
public sealed class ApiClientConfigurationTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static HostApplicationBuilder Builder(params (string Key, string Value)[] settings)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, (string?)setting.Value)));
        return builder;
    }

    private static IConfiguration Section(params (string Key, string Value)[] settings)
        => new ConfigurationBuilder().AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, (string?)setting.Value))).Build();

    private static string[] Failures(IServiceProvider services, string name = "")
        => [.. Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(name)).Failures];

    [Fact]
    public async Task The_unnamed_client_takes_its_server_from_the_Zabbix_connection_string_and_is_the_plain_type()
    {
        HostApplicationBuilder builder = Builder(("ConnectionStrings:Zabbix", "Endpoint=https://cs.example/;ApiToken=tok"));
        builder.AddZabbixClient();
        using IHost host = builder.Build();
        await host.StartAsync(Cancel);

        ZabbixClient client = host.Services.GetRequiredService<ZabbixClient>();

        Assert.Equal(new Uri("https://cs.example/api_jsonrpc.php"), client.Endpoint);
        await host.StopAsync(Cancel);
    }

    [Fact]
    public void The_unnamed_client_reads_its_row_first_and_the_connection_string_after_it()
    {
        HostApplicationBuilder builder = Builder(
            ("Zabbix:Client:Endpoint", "https://row.example/"),
            ("Zabbix:Client:MaxConnectionsPerServer", "7"));
        builder.AddZabbixClient();
        using IHost host = builder.Build();

        ZabbixClientOptions options = host.Services.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(Options.DefaultName);

        Assert.Equal(new Uri("https://row.example/"), options.Endpoint);
        Assert.Equal(7, options.MaxConnectionsPerServer);
    }

    [Fact]
    public async Task The_unnamed_client_with_no_server_fails_at_start_naming_both_places()
    {
        HostApplicationBuilder builder = Builder();
        builder.AddZabbixClient();
        using IHost host = builder.Build();

        OptionsValidationException failed = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(Cancel));

        Assert.Contains(failed.Failures, failure => failure.Contains("Zabbix:Client:Endpoint", StringComparison.Ordinal) && failure.Contains("ConnectionStrings:Zabbix", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_client_on_the_host_builder_registers_the_unnamed_row_too_when_the_document_has_one()
    {
        HostApplicationBuilder builder = Builder(
            ("Zabbix:Client:Endpoint", "https://one.example/"),
            ("Zabbix:Clients:prod:Endpoint", "https://prod.example/"));
        builder.AddZabbixClients();
        using IHost host = builder.Build();

        Assert.Equal(new Uri("https://one.example/api_jsonrpc.php"), host.Services.GetRequiredService<ZabbixClient>().Endpoint);
        Assert.Equal(new Uri("https://prod.example/api_jsonrpc.php"), host.Services.GetRequiredKeyedService<ZabbixClient>("prod").Endpoint);
    }

    [Fact]
    public async Task A_login_in_configuration_logs_in_once_and_sends_its_session()
    {
        var api = new FakeZabbixApi().On("user.login", """{"userid":"1","sessionid":"0424bd59b807674191e7d77572075f33","mfaid":0}""").Reply(ZabbixApiMethod.HostGet, Array.Empty<ZabbixHost>());
        var services = new ServiceCollection();
        services.AddZabbixClient()
            .Bind(Section(("UserName", "Admin"), ("Password", "zabbix")))
            .UseFakeApi(api);
        await using ServiceProvider provider = services.BuildValidated();
        ZabbixClient client = provider.GetRequiredService<ZabbixClient>();

        await client.Hosts.ListAsync(new Requests.ZabbixHostGetParameters(), Cancel);
        await client.Hosts.ListAsync(new Requests.ZabbixHostGetParameters(), Cancel);

        ZabbixApiCall login = Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.UserLogOn);
        Assert.Equal("Admin", login.Parameters.GetProperty("username").GetString());
        Assert.Equal(2, api.Calls.Count(call => call.Method == ZabbixApiMethod.HostGet));
    }

    [Fact]
    public void A_login_in_the_connection_string_is_read_into_the_options()
    {
        HostApplicationBuilder builder = Builder(("ConnectionStrings:Zabbix", "Endpoint=https://cs.example/;UserName=Admin;Password=zabbix"));
        builder.AddZabbixClient();
        using IHost host = builder.Build();

        ZabbixClientOptions options = host.Services.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(Options.DefaultName);

        Assert.Equal(("Admin", "zabbix"), (options.UserName, options.Password));
    }

    [Fact]
    public void A_token_and_a_login_together_fail_validation_and_so_does_half_a_login()
    {
        var both = new ServiceCollection();
        both.AddZabbixClient().Bind(Section(("Endpoint", "https://zbx.example/"), ("ApiToken", "tok"), ("UserName", "Admin"), ("Password", "zabbix")));
        var half = new ServiceCollection();
        half.AddZabbixClient().Bind(Section(("Endpoint", "https://zbx.example/"), ("UserName", "Admin")));
        var inCode = new ServiceCollection();
        inCode.AddZabbixClient().Bind(Section(("Endpoint", "https://zbx.example/"), ("UserName", "Admin"), ("Password", "zabbix"))).WithToken("tok");
        using ServiceProvider bothProvider = both.BuildValidated();
        using ServiceProvider halfProvider = half.BuildValidated();
        using ServiceProvider inCodeProvider = inCode.BuildValidated();

        Assert.Contains(Failures(bothProvider), failure => failure.Contains("ApiToken", StringComparison.Ordinal) && failure.Contains("login", StringComparison.Ordinal));
        Assert.Contains(Failures(halfProvider), failure => failure.Contains("Password", StringComparison.Ordinal));
        Assert.Contains(Failures(inCodeProvider), failure => failure.Contains("login", StringComparison.Ordinal));
    }

    [Fact]
    public void A_login_over_plain_http_to_another_host_fails_validation()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient().Bind(Section(("Endpoint", "http://zbx.example/"), ("UserName", "Admin"), ("Password", "zabbix")));
        using ServiceProvider provider = services.BuildValidated();

        Assert.Contains(Failures(provider), failure => failure.Contains("in clear", StringComparison.Ordinal));
    }

    [Fact]
    public void The_options_start_with_a_deadline_for_each_long_method_and_for_a_write()
    {
        var options = new ZabbixClientOptions();

        Assert.Equal(TimeSpan.FromSeconds(100), options.WriteTimeout);
        Assert.Equal(TimeSpan.FromSeconds(300), options.Timeouts["configuration.import"]);
        Assert.Equal(TimeSpan.FromSeconds(300), options.Timeouts["Configuration.Export"]);
        Assert.Equal(TimeSpan.FromSeconds(300), options.Timeouts["template.massadd"]);
        Assert.Equal(TimeSpan.FromSeconds(100), options.Timeouts["history.get"]);
        Assert.Equal(TimeSpan.FromSeconds(100), options.Timeouts["trend.get"]);
        // Each default names a method of the model, or the options would fail their own validation.
        Assert.All(options.Timeouts.Keys, method => Assert.True(ZabbixApiMethods.TryGet(ZabbixApiMethod.FromWire(method), out _), method));
    }

    [Fact]
    public void One_timeout_replaces_every_default_deadline_and_a_method_a_verb_named_keeps_its_own()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient("prod")
            .WithEndpoint("https://zbx.example/")
            .WithTimeout(ZabbixApiMethod.HistoryGet, TimeSpan.FromSeconds(100))        // the default's own value, yet named
            .WithTimeout(TimeSpan.FromSeconds(30))
            .WithTimeout(ZabbixApiMethod.ConfigurationExport, TimeSpan.FromMinutes(2));
        using ServiceProvider provider = services.BuildServiceProvider();

        ZabbixClientOptions options = provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get("prod");

        Assert.Equal(TimeSpan.FromSeconds(30), options.WriteTimeout);
        Assert.Equal(["configuration.export", "history.get"], options.Timeouts.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(TimeSpan.FromSeconds(100), options.Timeouts["history.get"]);
        Assert.Equal(TimeSpan.FromMinutes(2), options.Timeouts["configuration.export"]);
    }

    // Whether an entry is still the SDK's default is a fact the options keep, not a guess from its value: an entry the
    // application or its configuration wrote stays, also when it holds the very value the default has.
    [Fact]
    public void One_timeout_keeps_an_entry_the_application_or_its_configuration_wrote_whatever_its_value()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient("prod")
            .Bind(Section(("Endpoint", "https://zbx.example/"), ("Timeouts:trend.get", "00:01:40")))             // the default's own value
            .Configure(options => options.Timeouts["history.get"] = TimeSpan.FromSeconds(100))                   // and here
            .WithTimeout(TimeSpan.FromSeconds(5))
            .Configure(options => options.Timeouts.Add("configuration.import", TimeSpan.FromSeconds(300)));      // written after the verb
        using ServiceProvider provider = services.BuildServiceProvider();

        ZabbixClientOptions options = provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get("prod");

        Assert.Equal(TimeSpan.FromSeconds(5), options.WriteTimeout);
        Assert.Equal(["configuration.import", "history.get", "trend.get"], options.Timeouts.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(TimeSpan.FromSeconds(100), options.Timeouts["history.get"]);
        Assert.Equal(TimeSpan.FromSeconds(100), options.Timeouts["trend.get"]);
    }

    [Fact]
    public void An_entry_removed_and_written_again_is_the_caller_s_and_a_second_timeout_removes_nothing_more()
    {
        var options = new ZabbixClientOptions();
        options.Timeouts.Remove("history.get");
        options.Timeouts["HISTORY.GET"] = TimeSpan.FromSeconds(100);
        options.Timeouts.Remove(new KeyValuePair<string, TimeSpan>("trend.get", TimeSpan.FromSeconds(1)));   // no such pair: still the default

        options.UseTimeout(TimeSpan.FromSeconds(5));
        options.Timeouts["host.massadd"] = TimeSpan.FromSeconds(300);
        options.UseTimeout(TimeSpan.FromSeconds(6));

        Assert.Equal(TimeSpan.FromSeconds(6), options.WriteTimeout);
        Assert.Equal(["HISTORY.GET", "host.massadd"], options.Timeouts.Keys.Order(StringComparer.Ordinal));
        Assert.True(options.Timeouts.ContainsKey("history.get"));
    }

    [Fact]
    public void A_default_deadline_binds_from_configuration_and_a_write_timeout_must_be_positive()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient("prod").Bind(Section(("Endpoint", "https://zbx.example/"), ("Timeouts:history.get", "00:10:00"), ("WriteTimeout", "00:03:00")));
        services.AddZabbixClient("bad").Bind(Section(("Endpoint", "https://zbx.example/"), ("WriteTimeout", "00:00:00")));
        using ServiceProvider provider = services.BuildServiceProvider();

        ZabbixClientOptions options = provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get("prod");

        Assert.Equal(TimeSpan.FromMinutes(10), options.Timeouts["history.get"]);
        Assert.Equal(TimeSpan.FromSeconds(300), options.Timeouts["configuration.import"]);
        Assert.Equal(TimeSpan.FromMinutes(3), options.WriteTimeout);
        Assert.Contains(Failures(provider, "bad"), failure => failure.Contains("WriteTimeout must be positive", StringComparison.Ordinal));
    }

    [Fact]
    public void A_misspelt_method_in_Timeouts_fails_validation_naming_the_key()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient("prod").Bind(Section(("Endpoint", "https://zbx.example/"), ("Timeouts:configuration.imprt", "00:05:00")));
        using ServiceProvider provider = services.BuildValidated();

        Assert.Contains(Failures(provider, "prod"), failure => failure.Contains("Timeouts:configuration.imprt names no API method", StringComparison.Ordinal));
    }

    [Fact]
    public void A_known_method_in_Timeouts_and_one_a_verb_named_pass_validation()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient("prod")
            .Bind(Section(("Endpoint", "https://zbx.example/"), ("Timeouts:Configuration.Import", "00:05:00")))
            .WithTimeout(new ZabbixApiMethod("vendor.call"), TimeSpan.FromMinutes(1));
        using ServiceProvider provider = services.BuildValidated();

        ZabbixClientOptions options = provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get("prod");

        Assert.Equal(TimeSpan.FromMinutes(1), options.Timeouts["vendor.call"]);
    }

    private sealed class Recorder(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return answer(request);
        }
    }

    private static HttpResponseMessage Envelope(HttpRequestMessage request, string result)
    {
        using JsonDocument body = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
        long id = body.RootElement.GetProperty("id").GetInt64();
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"jsonrpc":"2.0","result":{{result}},"id":{{id}}}""", Encoding.UTF8, "application/json"),
        };
    }

    private static ZabbixClient Client(Recorder recorder, Action<IZabbixClientBuilder>? configure = null)
    {
        IZabbixClientBuilder builder = ZabbixClient.CreateBuilder()
            .WithEndpoint("https://zbx.example/")
            .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => recorder))
            .ConfigureResilience(options => options.Retry.ShouldHandle = _ => Polly.PredicateResult.False());
        configure?.Invoke(builder);
        return ((ZabbixClientBuilder)builder).Build();
    }

    [Fact]
    public async Task Every_request_names_the_sdk_and_its_version_in_the_User_Agent()
    {
        using var recorder = new Recorder(request => Envelope(request, "\"7.0.0\""));
        await using ZabbixClient client = Client(recorder);

        await client.SendAsync(ZabbixApiMethod.ApiInfoGetVersion, "[]", Cancel);

        string agent = recorder.Requests.Single().Headers.UserAgent.ToString();
        Assert.StartsWith("Community.Zabbix/", agent, StringComparison.Ordinal);
        Assert.Contains("(.NET " + Environment.Version.ToString(3), agent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_application_name_comes_first_in_the_User_Agent_and_a_cleared_header_sends_none()
    {
        using var named = new Recorder(request => Envelope(request, "\"7.0.0\""));
        using var cleared = new Recorder(request => Envelope(request, "\"7.0.0\""));
        await using ZabbixClient first = Client(named, builder => builder.WithApplicationName("inventory-sync"));
        await using ZabbixClient second = Client(cleared, builder => builder.ConfigureHttpClientBuilder(http => http.ConfigureHttpClient(c => c.DefaultRequestHeaders.UserAgent.Clear())));

        await first.SendAsync(ZabbixApiMethod.ApiInfoGetVersion, "[]", Cancel);
        await second.SendAsync(ZabbixApiMethod.ApiInfoGetVersion, "[]", Cancel);

        Assert.StartsWith("inventory-sync Community.Zabbix/", named.Requests.Single().Headers.UserAgent.ToString(), StringComparison.Ordinal);
        Assert.Empty(cleared.Requests.Single().Headers.UserAgent);
    }

    [Theory]
    [InlineData("inventory sync")]
    [InlineData("")]
    [InlineData("a\tb")]
    public void An_application_name_that_is_no_product_token_is_refused_by_the_verb(string id)
        => Assert.ThrowsAny<ArgumentException>(() => ZabbixClient.CreateBuilder().WithApplicationName(id));

    [Fact]
    public async Task An_HTTP_500_with_no_body_names_the_frontend_s_php_limits()
    {
        using var recorder = new Recorder(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new ByteArrayContent([]) });
        await using ZabbixClient client = Client(recorder);

        HttpRequestException failed = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(ZabbixApiMethod.HostGet, "{}", Cancel));

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Contains("memory_limit", failed.Message, StringComparison.Ordinal);
        Assert.Contains("host.get", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_HTTP_500_with_a_page_keeps_the_status_s_own_message()
    {
        using var recorder = new Recorder(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("<html>Fatal error</html>", Encoding.UTF8, "text/html") });
        await using ZabbixClient client = Client(recorder);

        HttpRequestException failed = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(ZabbixApiMethod.HostGet, "{}", Cancel));

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.DoesNotContain("memory_limit", failed.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently, "https://user:secret@zbx.example/zabbix/api_jsonrpc.php?sid=abc")]
    [InlineData(HttpStatusCode.Found, "/zabbix/api_jsonrpc.php")]
    public async Task A_redirect_names_where_the_frontend_moved_without_query_or_user_info(HttpStatusCode status, string location)
    {
        using var recorder = new Recorder(_ => new HttpResponseMessage(status)
        {
            Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) },
            Content = new StringContent("<html>Moved</html>", Encoding.UTF8, "text/html"),
        });
        await using ZabbixClient client = Client(recorder);

        HttpRequestException failed = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(ZabbixApiMethod.HostGet, "{}", Cancel));

        Assert.Equal(status, failed.StatusCode);
        Assert.Contains("a redirect to https://zbx.example/zabbix/api_jsonrpc.php.", failed.Message, StringComparison.Ordinal);
        Assert.Contains("host.get", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sid", failed.Message, StringComparison.Ordinal);
        Assert.Equal("https://zbx.example/zabbix/api_jsonrpc.php", failed.Data["Location"]);
        Assert.Single(recorder.Requests);                                // named, never followed
    }

    [Fact]
    public async Task A_redirect_without_a_location_keeps_the_status_s_own_message()
    {
        using var recorder = new Recorder(_ => new HttpResponseMessage(HttpStatusCode.MovedPermanently) { Content = new ByteArrayContent([]) });
        await using ZabbixClient client = Client(recorder);

        HttpRequestException failed = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(ZabbixApiMethod.HostGet, "{}", Cancel));

        Assert.Equal(HttpStatusCode.MovedPermanently, failed.StatusCode);
        Assert.False(failed.Data.Contains("Location"));
    }

    [Fact]
    public void The_default_handler_asks_for_compressed_replies_and_a_caller_can_turn_that_off()
    {
        DecompressionMethods? asked = null, cleared = null;
        var services = new ServiceCollection();
        services.AddZabbixClient("prod").WithEndpoint("https://zbx.example/").ConfigureSocketsHttpHandler(handler => asked = handler.AutomaticDecompression);
        services.AddZabbixClient("plain").WithEndpoint("https://zbx.example/")
            .ConfigureSocketsHttpHandler(handler => handler.AutomaticDecompression = DecompressionMethods.None)
            .ConfigureSocketsHttpHandler(handler => cleared = handler.AutomaticDecompression);
        using ServiceProvider provider = services.BuildServiceProvider();
        IHttpMessageHandlerFactory handlers = provider.GetRequiredService<IHttpMessageHandlerFactory>();

        using HttpMessageHandler prod = handlers.CreateHandler(ZabbixHttp.GetClientName("prod"));
        using HttpMessageHandler plain = handlers.CreateHandler(ZabbixHttp.GetClientName("plain"));

        Assert.Equal(DecompressionMethods.All, asked);
        Assert.Equal(DecompressionMethods.None, cleared);
    }

    [Fact]
    public async Task The_raw_door_s_text_form_sends_the_bytes_the_element_form_sends()
    {
        using var recorder = new Recorder(request => Envelope(request, """[{"hostid":"10084"}]"""));
        await using ZabbixClient client = Client(recorder);
        const string Parameters = """{"output":["hostid"],"filter":{"host":["web-01"]}}""";
        using JsonDocument parsed = JsonDocument.Parse(Parameters);

        JsonElement fromText = await client.SendAsync(ZabbixApiMethod.HostGet, Parameters, Cancel);
        await client.SendAsync(ZabbixApiMethod.HostGet, parsed.RootElement, Cancel);

        Assert.Equal(Params(recorder.Bodies[1]), Params(recorder.Bodies[0]));
        Assert.Equal("10084", fromText[0].GetProperty("hostid").GetString());
    }

    [Fact]
    public async Task The_raw_door_s_text_form_refuses_text_that_is_not_one_JSON_value_before_sending()
    {
        using var recorder = new Recorder(request => Envelope(request, "[]"));
        await using ZabbixClient client = Client(recorder);

        await Assert.ThrowsAnyAsync<JsonException>(() => client.SendAsync(ZabbixApiMethod.HostGet, """{"output": """, Cancel));
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.SendAsync(ZabbixApiMethod.HostGet, (string)null!, Cancel));
        Assert.Empty(recorder.Requests);
    }

    private static string Params(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("params").GetRawText();
    }
}
