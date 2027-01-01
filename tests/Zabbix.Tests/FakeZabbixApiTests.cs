// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// The testing package's API fake under the real client: what it's given is what the client returns, what the client
/// sends is what it records, and the client's connection is never made.
/// </summary>
public sealed class FakeZabbixApiTests
{
    [Fact]
    public async Task A_host_array_the_fake_replies_with_is_what_the_client_s_GetAsync_returns()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, new[]
        {
            new ZabbixHost { HostId = 10084, HostName = "web-01", VisibleName = "Web 1" },
            new ZabbixHost { HostId = 10085, HostName = "web-02" },
        });
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.ListAsync(q => q.Output = [ZabbixHostFields.HostName], TestContext.Current.CancellationToken);

        Assert.Equal([(10084UL, "web-01", "Web 1"), (10085UL, "web-02", null)], hosts.Select(host => (host.HostId, host.HostName!, host.VisibleName)));
    }

    [Fact]
    public async Task Each_call_is_recorded_with_its_method_and_the_parameters_the_client_wrote()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, Array.Empty<ZabbixHost>());
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        await zabbix.Hosts.ListAsync(q => q.Output = [ZabbixHostFields.HostName], TestContext.Current.CancellationToken);

        ZabbixApiCall call = Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostGet);
        Assert.Equal("host", Assert.Single(call.Parameters.GetProperty("output").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task A_reply_made_from_the_parameters_reads_each_call_s_own()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet,
            parameters => new[] { new ZabbixHost { HostName = parameters.GetProperty("filter").GetProperty("host")[0].GetString() } });
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.ListAsync(q => q.Filter.HostName = ["db-01"], TestContext.Current.CancellationToken);

        Assert.Equal("db-01", Assert.Single(hosts).HostName);
    }

    [Fact]
    public async Task The_client_s_connection_is_never_made_and_its_endpoint_is_never_resolved()
    {
        bool connected = false;
        List<Uri?> sent = [];
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, Array.Empty<ZabbixHost>());
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
            .WithEndpoint("https://zabbix.invalid/")                                              // a name no resolver answers
            .WithToken("test-token")
            .ConfigureSocketsHttpHandler(handler => handler.ConnectCallback = (_, _) =>              // runs only if a connection is attempted
            {
                connected = true;
                return ValueTask.FromException<Stream>(new HttpRequestException("this test has no network"));
            })
            .UseFakeApi(api)
            .ConfigureHttpClientBuilder(http => http.AddHttpMessageHandler(() => new Watching(sent)))
            .Build();

        await zabbix.Hosts.ListAsync(q => q.Output = [ZabbixHostFields.HostName], TestContext.Current.CancellationToken);

        Assert.False(connected);
        Assert.NotEmpty(sent);
        Assert.All(sent, uri => Assert.True(uri!.IsLoopback, $"{uri} is not a loopback address"));
    }

    [Fact]
    public async Task The_version_the_fake_was_made_with_is_the_one_apiinfo_version_answers()
    {
        await using ZabbixClient older = ZabbixClient.CreateBuilder().UseFakeApi(new FakeZabbixApi(new Version(7, 0, 32))).Build();
        await using ZabbixClient newest = ZabbixClient.CreateBuilder().UseFakeApi(new FakeZabbixApi()).Build();
        Version described = ZabbixApiMethods.All.Values.Max(method => method.Since)!;

        Assert.Equal(new Version(7, 0, 32), await older.GetApiVersionAsync(TestContext.Current.CancellationToken));
        Assert.Equal(new Version(described.Major, described.Minor, 0), await newest.GetApiVersionAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_error_the_fake_replies_with_is_the_client_s_ZabbixApiException()
    {
        var api = new FakeZabbixApi()
            .ReplyError(ZabbixApiMethod.HostGet, -32500, "Application error.", "No permissions to referred object or it does not exist!");
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        ZabbixApiException error = await Assert.ThrowsAsync<ZabbixApiException>(
            () => zabbix.Hosts.ListAsync(q => q.Output = [ZabbixHostFields.HostName], TestContext.Current.CancellationToken));

        Assert.Equal((-32500, "Application error.", "No permissions to referred object or it does not exist!"), (error.Code, error.ServerMessage, error.Detail));
    }

    [Fact]
    public async Task A_method_the_fake_has_no_answer_for_is_one_the_server_does_not_have()
    {
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(new FakeZabbixApi()).Build();

        ZabbixApiException error = await Assert.ThrowsAsync<ZabbixApiException>(
            () => zabbix.Hosts.ListAsync(q => q.Output = [ZabbixHostFields.HostName], TestContext.Current.CancellationToken));

        Assert.Equal(-32601, error.Code);
    }

    [Fact]
    public void A_result_the_api_s_contract_cannot_write_fails_when_it_is_given()
    {
        Assert.Throws<NotSupportedException>(() => new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, new Uncontracted()));
        Assert.Throws<ArgumentException>(() => new FakeZabbixApi().Reply(default, Array.Empty<ZabbixHost>()));
    }

    [Fact]
    public void A_json_element_is_written_as_it_is()
    {
        using JsonDocument result = JsonDocument.Parse("""[{"hostid":"1","host":"web-01"}]""");

        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, result.RootElement);

        Assert.Empty(api.Calls);
    }

    private sealed class Uncontracted;

    private sealed class Watching(List<Uri?> sent) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (sent) sent.Add(request.RequestUri);
            return base.SendAsync(request, cancellationToken);
        }
    }

    public static TheoryData<ZabbixApiErrorKind> WrittenKinds => [.. Enum.GetValues<ZabbixApiErrorKind>().Where(kind => kind != ZabbixApiErrorKind.Unknown)];

    [Theory]
    [MemberData(nameof(WrittenKinds))]
    public async Task An_error_faked_by_its_kind_comes_back_as_that_kind(ZabbixApiErrorKind kind)
    {
        var api = new FakeZabbixApi().ReplyError(ZabbixApiMethod.HostCreate, kind);
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();
        using JsonDocument parameters = JsonDocument.Parse("""{"host":"web-01"}""");

        ZabbixApiException refused = await Assert.ThrowsAsync<ZabbixApiException>(() => zabbix.SendAsync(ZabbixApiMethod.HostCreate, parameters.RootElement, TestContext.Current.CancellationToken));

        Assert.Equal(kind, refused.Kind);
    }

    [Fact]
    public void Unknown_is_no_kind_a_server_writes()
        => Assert.Throws<ArgumentOutOfRangeException>("kind", () => new FakeZabbixApi().ReplyError(ZabbixApiMethod.HostGet, ZabbixApiErrorKind.Unknown));

    [Fact]
    public async Task A_status_faked_for_a_read_is_retried_and_for_a_write_is_sent_once()
    {
        var api = new FakeZabbixApi()
            .ReplyStatus(ZabbixApiMethod.HostGet, System.Net.HttpStatusCode.ServiceUnavailable)
            .ReplyStatus(ZabbixApiMethod.HostCreate, System.Net.HttpStatusCode.ServiceUnavailable);
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api)
            .ConfigureResilience(options => options.Retry.Delay = TimeSpan.Zero)
            .Build();
        using JsonDocument parameters = JsonDocument.Parse("""{"host":"web-01"}""");

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => zabbix.SendAsync(ZabbixApiMethod.HostGet, parameters.RootElement, TestContext.Current.CancellationToken));
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => zabbix.SendAsync(ZabbixApiMethod.HostCreate, parameters.RootElement, TestContext.Current.CancellationToken));

        Assert.True(api.Calls.Count(call => call.Method == ZabbixApiMethod.HostGet) > 1);
        Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostCreate);
        Assert.Throws<ArgumentOutOfRangeException>("status", () => api.ReplyStatus(ZabbixApiMethod.HostGet, System.Net.HttpStatusCode.OK));
    }

    [Fact]
    public async Task Every_call_of_a_batch_a_status_answers_is_recorded_in_order()
    {
        var api = new FakeZabbixApi().ReplyStatus(ZabbixApiMethod.HostGet, System.Net.HttpStatusCode.ServiceUnavailable);
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();
        ZabbixBatch batch = zabbix.CreateBatch();
        batch.Add(z => z.HostGroups.ListAsync(TestContext.Current.CancellationToken));
        batch.Add(z => z.Hosts.ListAsync(TestContext.Current.CancellationToken));
        batch.Add(z => z.HostGroups.CreateAsync("web servers", TestContext.Current.CancellationToken));   // a write: sent once

        await Assert.ThrowsAsync<HttpRequestException>(() => batch.SendAsync(TestContext.Current.CancellationToken));

        // The status is the whole batch's answer, and the fake was sent every call of it, the ones after host.get too.
        Assert.Equal([ZabbixApiMethod.HostGroupGet, ZabbixApiMethod.HostGet, ZabbixApiMethod.HostGroupCreate],
            api.Calls.Select(call => call.Method).Where(method => method != ZabbixApiMethod.ApiInfoGetVersion));
    }

    [Fact]
    public async Task A_call_s_parameters_read_back_as_the_request_record()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, Array.Empty<ZabbixHost>());
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        await zabbix.Hosts.ListAsync(q => q.Filter.HostName = ["db-01"], TestContext.Current.CancellationToken);

        ZabbixHostGetParameters get = Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostGet).ParametersAs<ZabbixHostGetParameters>();
        Assert.Equal(["db-01"], get.Filter.HostName!);
        Assert.Throws<InvalidOperationException>(() => new ZabbixApiCall { Method = ZabbixApiMethod.HostGet, Parameters = default }.ParametersAs<ZabbixHostGetParameters>());
    }
}
