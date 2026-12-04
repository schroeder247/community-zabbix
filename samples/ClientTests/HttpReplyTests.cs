// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace ClientTests;

/// <summary>
/// The real API client over a handler that answers its HTTP calls: what the client sends and how it reads the reply are
/// tested too. <c>ConfigureHttpClientBuilder</c> puts the handler where the client's own connection would be.
/// </summary>
public sealed class HttpReplyTests
{
    [Fact]
    public async Task The_names_are_the_visible_names_sorted()
    {
        var api = new ScriptedApi().On("host.get", """[{"hostid":"10084","host":"web-02","name":"Web 2"},{"hostid":"10085","host":"web-01","name":"Web 1"}]""");
        await using ZabbixClient zabbix = Client(api);

        IReadOnlyList<string> names = await new HostReport(zabbix).NamesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Web 1", "Web 2"], names);
        Assert.Contains("host.get", api.Methods);
    }

    [Fact]
    public async Task An_error_the_API_answers_is_a_ZabbixApiException()
    {
        await using ZabbixClient zabbix = Client(new ScriptedApi());     // answers every method "Method not found"

        ZabbixApiException error = await Assert.ThrowsAsync<ZabbixApiException>(
            () => new HostReport(zabbix).NamesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(-32601, error.Code);
    }

    private static ZabbixClient Client(ScriptedApi api) => ZabbixClient.CreateBuilder()
        .WithEndpoint("https://zabbix.example/")
        .WithToken("test-token")
        .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => api))
        .Build();

    /// <summary>Answers each JSON-RPC call by its method, and records the methods called.</summary>
    private sealed class ScriptedApi : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _results = [];

        public List<string> Methods { get; } = [];

        public ScriptedApi On(string method, string result)
        {
            _results[method] = result;
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using JsonDocument call = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            string method = call.RootElement.GetProperty("method").GetString()!;
            string id = call.RootElement.GetProperty("id").GetRawText();
            lock (Methods) Methods.Add(method);

            string reply = _results.TryGetValue(method, out string? result)
                ? $$"""{"jsonrpc":"2.0","result":{{result}},"id":{{id}}}"""
                : $$"""{"jsonrpc":"2.0","error":{"code":-32601,"message":"Method not found.","data":"{{method}}"},"id":{{id}}}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }
}
