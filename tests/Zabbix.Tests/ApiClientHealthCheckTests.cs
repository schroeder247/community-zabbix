// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The API client's health check answers from the client's own traffic, and probes an idle client with
/// <c>apiinfo.version</c>, which carries no credential.
/// </summary>
public sealed class ApiClientHealthCheckTests
{
    private const string Check = "zabbix-client-prod";

    /// <summary>A server that answers every call with an empty result, or fails each with <see cref="Refusal"/>.</summary>
    private sealed class Server : HttpMessageHandler
    {
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        public List<string> Methods { get; } = [];

        public bool Authorized { get; private set; }

        public Exception? Refusal { get; set; }

        /// <summary>The <c>result</c> every call but <c>apiinfo.version</c> and <c>user.login</c> is answered with; an empty list unless set.</summary>
        public string Result { get; set; } = "[]";

        /// <summary>A page every call is answered with in place of JSON-RPC, when set: something other than the API at the endpoint.</summary>
        public string? Page { get; set; }

        /// <summary>The error object's <c>data</c> every call but <c>apiinfo.version</c> is answered with, when set.</summary>
        public string? Error { get; set; }

        /// <summary>What <c>user.login</c> answers with: the reply's <c>result</c>, or its error object's <c>data</c> when it starts with no brace.</summary>
        public string Login { get; set; } = """{"sessionid":"0123456789abcdef0123456789abcdef"}""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            if (Refusal is { } refusal) throw refusal;
            if (Page is { } page) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(page, Encoding.UTF8, "text/html") };
            using JsonDocument envelope = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            string method = envelope.RootElement.GetProperty("method").GetString()!;
            lock (Methods) Methods.Add(method);
            Authorized |= request.Headers.Authorization is not null && method == "apiinfo.version";
            string result = method == "apiinfo.version" ? "\"7.0.0\"" : Result;
            long id = envelope.RootElement.GetProperty("id").GetInt64();
            if (method == "user.login")
            {
                string login = Login.StartsWith('{')
                    ? string.Create(CultureInfo.InvariantCulture, $$"""{"jsonrpc":"2.0","result":{{Login}},"id":{{id}}}""")
                    : string.Create(CultureInfo.InvariantCulture, $$"""{"jsonrpc":"2.0","error":{"code":-32500,"message":"Application error.","data":"{{Login}}"},"id":{{id}}}""");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(login, Encoding.UTF8, "application/json") };
            }
            string reply = Error is { } error && method != "apiinfo.version"
                ? string.Create(CultureInfo.InvariantCulture, $$"""{"jsonrpc":"2.0","error":{"code":-32602,"message":"Invalid params.","data":"{{error}}"},"id":{{id}}}""")
                : string.Create(CultureInfo.InvariantCulture, $$"""{"jsonrpc":"2.0","result":{{result}},"id":{{id}}}""");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }

    private static ServiceProvider Build(Server server, FakeTimeProvider? time = null, bool login = false)
    {
        var services = new ServiceCollection();
        if (time is not null) services.AddSingleton<TimeProvider>(time);
        IZabbixClientBuilder client = services.AddZabbixClient("prod").WithEndpoint("https://zabbix.example/");
        client = login ? client.WithLogin(new NetworkCredential("monitor", "secret")) : client.WithToken("tok");
        client
            .ConfigureResilience(options => options.Retry.Delay = TimeSpan.FromMilliseconds(1))
            .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => server));
        services.AddHealthChecks().AddZabbixClient("prod", failureStatus: HealthStatus.Degraded);
        return services.BuildValidated();
    }

    private static async Task<HealthReportEntry> CheckAsync(ServiceProvider provider)
        => (await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken)).Entries[Check];

    [Fact]
    public async Task An_idle_client_whose_server_answers_apiinfo_version_is_healthy_and_the_probe_carries_no_credential()
    {
        using var server = new Server();
        using ServiceProvider provider = Build(server);

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Healthy, entry.Status);
        Assert.Equal(["apiinfo.version"], server.Methods);
        Assert.False(server.Authorized);
        Assert.Equal(["zabbix", "api"], entry.Tags);
    }

    [Fact]
    public async Task A_health_publisher_gets_the_kind_without_the_servers_text()
    {
        using var server = new Server { Refusal = new ZabbixApiException(-32602, "Invalid params.", "private-marker", "apiinfo.version") };
        using ServiceProvider provider = Build(server);
        HealthReportEntry entry = await CheckAsync(provider);
        Assert.Equal(HealthStatus.Healthy, entry.Status);
        Assert.Contains("Validation", entry.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("private-marker", entry.Description, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task A_refused_connection_reports_the_registrations_failure_status()
    {
        using var server = new Server { Refusal = new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused") };
        using ServiceProvider provider = Build(server);

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Degraded, entry.Status);
        Assert.IsType<HttpRequestException>(entry.Exception);
    }

    [Fact]
    public async Task Two_checks_within_the_window_send_one_request_and_a_later_one_probes_again()
    {
        var time = new FakeTimeProvider();
        using var server = new Server();
        using ServiceProvider provider = Build(server, time);

        await CheckAsync(provider);
        time.Advance(TimeSpan.FromSeconds(10));
        HealthReportEntry second = await CheckAsync(provider);
        int withinTheWindow = server.Requests;
        time.Advance(TimeSpan.FromMinutes(1));
        await CheckAsync(provider);

        Assert.Equal(HealthStatus.Healthy, second.Status);
        Assert.Equal(1, withinTheWindow);
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task A_busy_client_is_checked_by_its_own_calls_without_a_probe()
    {
        using var server = new Server();
        using ServiceProvider provider = Build(server);
        await provider.GetRequiredKeyedService<ZabbixClient>("prod").Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken);

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Healthy, entry.Status);
        Assert.DoesNotContain("apiinfo.version", server.Methods);
    }

    [Fact]
    public async Task A_recent_call_that_got_no_answer_reports_the_failure_status_without_a_probe()
    {
        using var server = new Server { Refusal = new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused") };
        using ServiceProvider provider = Build(server);
        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await provider.GetRequiredKeyedService<IZabbixTransport>("prod").SendAsync("host.create", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken));
        int sent = server.Requests;

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Degraded, entry.Status);
        Assert.Equal(sent, server.Requests);
    }

    [Fact]
    public async Task A_recent_call_whose_result_the_model_could_not_read_was_answered_so_the_server_is_healthy()
    {
        // The server answered with HTTP 200 and this call's envelope; what failed is the client's reading of it.
        using var server = new Server { Result = "\"not a list of hosts\"" };
        using ServiceProvider provider = Build(server);
        await Assert.ThrowsAsync<JsonException>(async () =>
            await provider.GetRequiredKeyedService<ZabbixClient>("prod").Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken));

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Healthy, entry.Status);
        Assert.Contains("was answered", entry.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("apiinfo.version", server.Methods);
    }

    [Fact]
    public async Task A_recent_call_whose_reply_was_larger_than_the_bound_was_answered_so_the_server_is_healthy()
    {
        using var server = new Server { Result = "[" + new string(' ', 4096) + "]" };
        var services = new ServiceCollection();
        services.AddZabbixClient("prod").WithEndpoint("https://zabbix.example/").WithToken("tok")
            .Configure(options => options.MaxResponseContentBytes = 1024)
            .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => server));
        services.AddHealthChecks().AddZabbixClient("prod", failureStatus: HealthStatus.Degraded);
        using ServiceProvider provider = services.BuildValidated();
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await provider.GetRequiredKeyedService<ZabbixClient>("prod").Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken));

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Healthy, entry.Status);
        Assert.DoesNotContain("apiinfo.version", server.Methods);
    }

    [Fact]
    public async Task A_recent_call_answered_by_something_other_than_the_api_reports_the_failure_status()
    {
        using var server = new Server { Page = "<html>Sign in</html>" };
        using ServiceProvider provider = Build(server);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await provider.GetRequiredKeyedService<ZabbixClient>("prod").Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken));

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Degraded, entry.Status);
        Assert.IsType<InvalidDataException>(entry.Exception);
    }

    [Theory]
    [InlineData("Not authorized.", "NotAuthorized")]
    [InlineData("Session terminated, re-login, please.", "SessionTerminated")]
    public async Task A_recent_call_refused_for_its_credential_reports_the_failure_status_and_says_which(string data, string kind)
    {
        using var server = new Server { Error = data };
        using ServiceProvider provider = Build(server);
        await Assert.ThrowsAsync<ZabbixApiException>(async () =>
            await provider.GetRequiredKeyedService<ZabbixClient>("prod").Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken));

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Degraded, entry.Status);
        Assert.Contains(kind, entry.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("apiinfo.version", server.Methods);
    }

    [Fact]
    public async Task A_recent_call_refused_for_anything_but_its_credential_is_healthy()
    {
        using var server = new Server { Error = "No permissions to referred object or it does not exist!" };
        using ServiceProvider provider = Build(server);
        await Assert.ThrowsAsync<ZabbixApiException>(async () =>
            await provider.GetRequiredKeyedService<ZabbixClient>("prod").Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken));

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Healthy, entry.Status);
    }

    [Fact]
    public async Task An_expired_token_fails_the_check_until_a_call_with_the_credential_succeeds_and_the_idle_probe_never_clears_it()
    {
        var time = new FakeTimeProvider();
        using var server = new Server { Error = "API token expired." };
        using ServiceProvider provider = Build(server, time);
        ZabbixClient client = provider.GetRequiredKeyedService<ZabbixClient>("prod");
        await Assert.ThrowsAsync<ZabbixApiException>(async () => await client.Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken));

        HealthReportEntry refused = await CheckAsync(provider);
        time.Advance(TimeSpan.FromSeconds(31));
        HealthReportEntry idle = await CheckAsync(provider);
        server.Error = null;
        await client.Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken);
        HealthReportEntry renewed = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Degraded, refused.Status);
        Assert.Contains("TokenExpired", refused.Description, StringComparison.Ordinal);
        Assert.Equal(HealthStatus.Degraded, idle.Status);
        Assert.Contains("TokenExpired", idle.Description, StringComparison.Ordinal);
        Assert.False(server.Authorized);
        Assert.Equal(HealthStatus.Healthy, renewed.Status);
    }

    [Fact]
    public async Task An_idle_probe_the_server_answers_does_not_clear_a_refused_credential()
    {
        var time = new FakeTimeProvider();
        using var server = new Server { Error = "Not authorized." };
        using ServiceProvider provider = Build(server, time);
        await Assert.ThrowsAsync<ZabbixApiException>(async () =>
            await provider.GetRequiredKeyedService<ZabbixClient>("prod").Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken));
        await provider.GetRequiredKeyedService<ZabbixClient>("prod").ApiInfo.GetVersionAsync(cancellationToken: TestContext.Current.CancellationToken);

        time.Advance(TimeSpan.FromMinutes(5));
        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Degraded, entry.Status);
        Assert.Contains("NotAuthorized", entry.Description, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Incorrect user name or password or account is temporarily blocked.", "LoginFailed")]
    [InlineData("""{"sessionid":"0123456789abcdef0123456789abcdef","mfaid":1}""", "second factor")]
    public async Task A_refused_login_or_second_factor_fails_the_check(string login, string says)
    {
        using var server = new Server { Login = login };
        using ServiceProvider provider = Build(server, login: true);
        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await provider.GetRequiredKeyedService<ZabbixClient>("prod").Hosts.ListAsync(cancellationToken: TestContext.Current.CancellationToken));

        HealthReportEntry entry = await CheckAsync(provider);

        Assert.Equal(HealthStatus.Degraded, entry.Status);
        Assert.Contains(says, entry.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("host.get", server.Methods);
    }
}
