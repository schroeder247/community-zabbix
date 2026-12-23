// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// The client's own HTTP pipeline in an application: one resilience handler decides what is sent again, whatever an
/// application's <c>ConfigureHttpClientDefaults</c> adds to every client.
/// </summary>
public sealed class ApiClientHttpTests
{
    private const int Retries = 3;

    private sealed class FailingServer : HttpMessageHandler
    {
        private int _attempts;

        public int Attempts => Volatile.Read(ref _attempts);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _attempts);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
    }

    // An application's service defaults, as Aspire writes them: a standard resilience handler on every HttpClient. Its
    // backoff is short so the test counts the attempts that reach the server instead of waiting them out.
    private static void ServiceDefaults(IServiceCollection services)
        => services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler(options =>
        {
            options.Retry.Delay = TimeSpan.FromMilliseconds(1);
            options.CircuitBreaker.MinimumThroughput = 1000;
        }));

    private static void Client(IServiceCollection services, FailingServer server)
        => services.AddZabbixClient("prod")
            .WithEndpoint("https://zabbix.example/")
            .WithToken("tok")
            .ConfigureResilience(options =>
            {
                options.Retry.Delay = TimeSpan.FromMilliseconds(1);
                options.Retry.MaxRetryAttempts = Retries;
                options.CircuitBreaker.MinimumThroughput = 1000;
            })
            .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => server));

    [Theory]
    [InlineData("host.create", 1, true)]
    [InlineData("host.get", 1 + Retries, true)]
    [InlineData("host.create", 1, false)]
    [InlineData("host.get", 1 + Retries, false)]
    public async Task Under_an_applications_service_defaults_only_the_clients_own_handler_sends_a_call_again(string method, int attempts, bool defaultsFirst)
    {
        using var server = new FailingServer();
        var services = new ServiceCollection();
        if (defaultsFirst) ServiceDefaults(services);
        Client(services, server);
        if (!defaultsFirst) ServiceDefaults(services);
        using ServiceProvider provider = services.BuildValidated();
        IZabbixTransport transport = provider.GetRequiredKeyedService<IZabbixTransport>("prod");

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await transport.SendAsync(method, new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken));

        Assert.Equal(attempts, server.Attempts);
    }

    // The handler the factory builds for the client, under the delegating handlers the pipeline puts over it.
    private static SocketsHttpHandler PrimaryOf(IServiceProvider provider, string name)
    {
        HttpMessageHandler handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(ZabbixHttp.GetClientName(name));
        while (handler is DelegatingHandler outer) handler = outer.InnerHandler!;
        return Assert.IsType<SocketsHttpHandler>(handler);
    }

    [Fact]
    public void A_proxy_changes_the_clients_own_handler_and_keeps_its_lifetime_redirect_rule_and_connection_cap()
    {
        var proxy = new WebProxy("http://proxy.example:3128");
        var services = new ServiceCollection();
        services.AddZabbixClient("prod").WithEndpoint("https://zabbix.example/").WithProxy(proxy).WithMaxConnectionsPerServer(7);
        using ServiceProvider provider = services.BuildServiceProvider();

        SocketsHttpHandler primary = PrimaryOf(provider, "prod");

        Assert.Same(proxy, primary.Proxy);
        Assert.True(primary.UseProxy);
        Assert.Equal(TimeSpan.FromMinutes(5), primary.PooledConnectionLifetime);
        Assert.False(primary.AllowAutoRedirect);
        Assert.Equal(7, primary.MaxConnectionsPerServer);
    }

    [Fact]
    public void A_client_certificate_and_a_handler_change_after_Bind_apply_after_the_SDKs_settings()
    {
        using var key = ECDsa.Create();
        using X509Certificate2 certificate = new CertificateRequest("CN=client", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));
        IConfiguration section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Endpoint"] = "https://zabbix.example/",
            ["MaxConnectionsPerServer"] = "9",
        }).Build();
        var services = new ServiceCollection();
        services.AddZabbixClient("prod")
            .Bind(section)
            .WithClientCertificate(certificate)
            .ConfigureSocketsHttpHandler(handler => handler.EnableMultipleHttp2Connections = true);
        using ServiceProvider provider = services.BuildServiceProvider();

        SocketsHttpHandler primary = PrimaryOf(provider, "prod");

        Assert.Same(certificate, Assert.Single(primary.SslOptions.ClientCertificates!));
        Assert.True(primary.EnableMultipleHttp2Connections);
        Assert.Equal(TimeSpan.FromMinutes(5), primary.PooledConnectionLifetime);
        Assert.False(primary.AllowAutoRedirect);
        Assert.Equal(9, primary.MaxConnectionsPerServer);
    }

    [Fact]
    public void A_handler_change_runs_after_the_SDKs_settings_so_it_may_override_them()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient("prod").WithEndpoint("https://zabbix.example/").ConfigureSocketsHttpHandler(handler => handler.PooledConnectionLifetime = TimeSpan.FromMinutes(1));
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Equal(TimeSpan.FromMinutes(1), PrimaryOf(provider, "prod").PooledConnectionLifetime);
    }

    [Fact]
    public void Every_public_string_endpoint_parameter_is_marked_as_a_uri()
    {
        ParameterInfo[] endpoints = [.. typeof(ZabbixClient).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly).Cast<MethodBase>()
                .Concat(type.GetConstructors()))
            .SelectMany(method => method.GetParameters())
            .Where(parameter => parameter.Name == "endpoint" && parameter.ParameterType == typeof(string))];

        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, parameter => Assert.Equal(StringSyntaxAttribute.Uri, Assert.Single(parameter.GetCustomAttributes<StringSyntaxAttribute>()).Syntax));
    }
}
