// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// A JSON-RPC batch: the calls added to it go to the server as one array in one request, each answer is matched to its call
/// by id (Zabbix 8.0 answers the calls it refuses first), and each call ends as it would have alone.
/// </summary>
public sealed class ApiBatchTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly ZabbixHostGroup[] s_groups = [new() { GroupId = 5, Name = "Linux servers" }];
    private static readonly ZabbixHost[] s_hosts = [new() { HostId = 10084, HostName = "web-01" }];

    [Fact]
    public async Task A_batch_sends_its_calls_in_one_request_and_each_reads_its_own_typed_result()
    {
        var api = new FakeZabbixApi(new Version(7, 0, 32)).Reply(ZabbixApiMethod.HostGroupGet, s_groups).Reply(ZabbixApiMethod.HostGet, s_hosts);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        ZabbixBatch batch = zabbix.CreateBatch();
        ZabbixBatchCall<IReadOnlyList<ZabbixHostGroup>> groups = batch.Add(z => z.HostGroups.GetAsync(q => q.Filter.Name = ["Linux servers"], Cancel));
        ZabbixBatchCall<IReadOnlyList<ZabbixHost>> hosts = batch.Add(z => z.Hosts.GetAsync(q => q.Filter.HostName = ["web-01"], Cancel));
        ZabbixBatchCall<JsonElement> raw = batch.Add(z => z.SendAsync(ZabbixApiMethod.HostGet, """{"output":["hostid"]}""", Cancel));
        Assert.Empty(seen.All);                                                       // adding sends nothing
        await batch.SendAsync(Cancel);

        Exchange exchange = Assert.Single(seen.All);
        JsonElement[] requests = [.. exchange.Request.EnumerateArray()];
        Assert.Equal(["hostgroup.get", "host.get", "host.get"], requests.Select(request => request.GetProperty("method").GetString()));
        Assert.Equal(3, requests.Select(request => request.GetProperty("id").GetInt64()).Distinct().Count());
        Assert.Equal("Linux servers", Assert.Single(groups.Value).Name);
        Assert.Equal("web-01", Assert.Single(hosts.Value).HostName);
        Assert.Equal(JsonValueKind.Array, raw.Value.ValueKind);
        Assert.True(groups.IsCompleted && hosts.IsCompleted && raw.IsCompleted);
        Assert.Null(groups.Exception);
        Assert.Equal([ZabbixApiMethod.HostGroupGet, ZabbixApiMethod.HostGet, ZabbixApiMethod.HostGet], api.Calls.Select(call => call.Method));
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    public async Task Each_answer_is_matched_by_id_whatever_its_place_and_a_refused_call_fails_alone(int major, bool refusedFirst)
    {
        var api = new FakeZabbixApi(new Version(major, 0, 0)).Reply(ZabbixApiMethod.HostGroupGet, s_groups).Reply(ZabbixApiMethod.HostGet, s_hosts);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
        var unknown = batch.Add(z => z.SendAsync(new ZabbixApiMethod("probe.nothing"), "{}", Cancel));
        var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
        await batch.SendAsync(Cancel);                                                // a call's refusal isn't the batch's

        Exchange exchange = Assert.Single(seen.All);
        long[] sent = [.. exchange.Request.EnumerateArray().Select(request => request.GetProperty("id").GetInt64())];
        long[] answered = [.. exchange.Reply.EnumerateArray().Select(answer => answer.GetProperty("id").GetInt64())];
        Assert.Equal(refusedFirst ? [sent[1], sent[0], sent[2]] : sent, answered);
        Assert.Equal("Linux servers", Assert.Single(groups.Value).Name);
        Assert.Equal("web-01", Assert.Single(hosts.Value).HostName);
        ZabbixApiException refusal = Assert.IsType<ZabbixApiException>(unknown.Exception);
        Assert.Equal(ZabbixApiErrorKind.MethodNotFound, refusal.Kind);
        Assert.Equal("probe.nothing", refusal.Method);
        Assert.Same(refusal, Assert.Throws<ZabbixApiException>(() => unknown.Value));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1 + Retries)]
    public async Task A_batch_that_holds_a_write_is_sent_once_under_a_503_and_a_batch_of_reads_is_retried(bool write, int attempts)
    {
        var api = new FakeZabbixApi(new Version(7, 4, 0)).Reply(ZabbixApiMethod.HostGroupGet, s_groups).ReplyStatus(ZabbixApiMethod.HostGet, HttpStatusCode.ServiceUnavailable);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen, retries: true);

        ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
        var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
        ZabbixBatchCall<ulong>? created = write ? batch.Add(z => z.HostGroups.CreateAsync("web servers", Cancel)) : null;
        HttpRequestException failure = await Assert.ThrowsAsync<HttpRequestException>(() => batch.SendAsync(Cancel));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.Equal(attempts, seen.All.Count);
        Assert.All(seen.All, exchange => Assert.Equal(write ? ZabbixApiMethod.HostGroupCreate : ZabbixApiMethod.HostGroupGet, exchange.Method));
        Assert.Same(failure, groups.Exception);                                       // every call fails with the batch
        Assert.Same(failure, hosts.Exception);
        if (created is not null) Assert.Same(failure, created.Exception);
    }

    [Fact]
    public async Task A_refusal_of_the_whole_array_fails_every_call_with_an_error_naming_its_method_and_SendAsync_throws_it()
    {
        using var server = new ScriptedServer((_, _) => Json("""{"jsonrpc":"2.0","error":{"code":-32600,"message":"Invalid request.","data":"The received JSON is not a valid JSON-RPC request."},"id":null}"""));
        (ServiceProvider provider, ZabbixClient zabbix) = Over(server);
        using (provider)
        {
            ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
            var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
            ZabbixApiException thrown = await Assert.ThrowsAsync<ZabbixApiException>(() => batch.SendAsync(Cancel));

            Assert.Equal(-32600, thrown.Code);
            Assert.Equal("hostgroup.get", Assert.IsType<ZabbixApiException>(groups.Exception).Method);
            Assert.Equal("host.get", Assert.IsType<ZabbixApiException>(hosts.Exception).Method);
            Assert.Same(thrown, groups.Exception);
        }
    }

    [Fact]
    public async Task An_empty_reply_fails_every_call_saying_those_before_the_failure_may_have_run()
    {
        using var server = new ScriptedServer((_, _) => Json(string.Empty));
        (ServiceProvider provider, ZabbixClient zabbix) = Over(server);
        using (provider)
        {
            ZabbixBatch batch = zabbix.CreateBatch();
            var created = batch.Add(z => z.HostGroups.CreateAsync("web servers", Cancel));
            var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
            InvalidDataException thrown = await Assert.ThrowsAsync<InvalidDataException>(() => batch.SendAsync(Cancel));

            Assert.Contains("may have run", thrown.Message, StringComparison.Ordinal);
            Assert.Same(thrown, created.Exception);
            Assert.Same(thrown, hosts.Exception);
            Assert.Equal(1, server.Requests);                                         // a write's batch is never sent again
        }
    }

    [Fact]
    public async Task A_call_the_reply_does_not_answer_fails_alone()
    {
        // Answers every request but the last.
        using var server = new ScriptedServer((body, _) =>
        {
            JsonElement[] requests = [.. JsonElement.Parse(body).EnumerateArray()];
            return Json("[" + string.Join(",", requests[..^1].Select(request => $$"""{"jsonrpc":"2.0","result":[],"id":{{request.GetProperty("id").GetInt64()}}}""")) + "]");
        });
        (ServiceProvider provider, ZabbixClient zabbix) = Over(server);
        using (provider)
        {
            ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
            var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
            await batch.SendAsync(Cancel);

            Assert.Empty(groups.Value);
            InvalidDataException missing = Assert.IsType<InvalidDataException>(hosts.Exception);
            Assert.Contains("no answer to host.get", missing.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_reply_that_answers_a_request_the_batch_did_not_send_is_not_the_batch_s_answer()
    {
        using var server = new ScriptedServer((_, _) => Json("""[{"jsonrpc":"2.0","result":[],"id":987654}]"""));
        (ServiceProvider provider, ZabbixClient zabbix) = Over(server);
        using (provider)
        {
            ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
            InvalidDataException thrown = await Assert.ThrowsAsync<InvalidDataException>(() => batch.SendAsync(Cancel));

            Assert.Same(thrown, groups.Exception);
        }
    }

    [Fact]
    public async Task A_call_is_read_only_once_its_batch_was_sent_and_a_batch_is_sent_once()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
        ZabbixBatchCall deleted = batch.Add(z => z.HostGroups.DeleteAsync(5, Cancel));

        Assert.False(groups.IsCompleted);
        Assert.Contains("SendAsync", Assert.Throws<InvalidOperationException>(() => groups.Value).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => deleted.Exception);
        await batch.SendAsync(Cancel);

        Assert.Single(groups.Value);
        Assert.IsType<ZabbixApiException>(deleted.Exception);                         // the fake has no hostgroup.delete
        Assert.Throws<InvalidOperationException>(() => batch.Add(z => z.HostGroups.GetAsync(Cancel)));
        Assert.Throws<InvalidOperationException>(() => { _ = batch.SendAsync(Cancel); });
        await zabbix.CreateBatch().SendAsync(Cancel);                                 // nothing to send: nothing sent
        Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostGroupGet);
    }

    [Fact]
    public async Task A_call_that_fails_before_anything_is_sent_has_its_outcome_at_once_and_is_not_sent()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, s_hosts);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        ZabbixBatch batch = zabbix.CreateBatch();
        var refused = batch.Add(z => z.HostGroups.GetAsync(q => q.Limit = 0, Cancel));
        var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
        Assert.True(refused.IsCompleted);
        Assert.IsType<ArgumentOutOfRangeException>(refused.Exception);
        Assert.Throws<ArgumentException>(() => batch.Add<int>(_ => throw new ArgumentException("Thrown before its task.")));   // as a direct call throws
        await batch.SendAsync(Cancel);

        Assert.Equal(["host.get"], Assert.Single(seen.All).Request.EnumerateArray().Select(request => request.GetProperty("method").GetString()));
        Assert.Single(hosts.Value);
    }

    [Fact]
    public async Task A_call_gated_on_the_version_waits_for_it_and_rides_in_the_batch()
    {
        var api = new FakeZabbixApi(new Version(8, 0, 0)).Reply(ZabbixApiMethod.HostGroupGet, s_groups).Reply(ZabbixApiMethod.DiscoveryRulePrototypeGet, Array.Empty<ZabbixDiscoveryRulePrototype>());
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        ZabbixBatch batch = zabbix.CreateBatch();
        var prototypes = batch.Add(z => z.DiscoveryRulePrototypes.GetAsync(Cancel));
        var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
        await batch.SendAsync(Cancel);

        Assert.Collection(seen.All,
            version => Assert.Equal("apiinfo.version", version.Request.GetProperty("method").GetString()),
            sent => Assert.Equal(["hostgroup.get", "discoveryruleprototype.get"], sent.Request.EnumerateArray().Select(request => request.GetProperty("method").GetString())));
        Assert.Empty(prototypes.Value);
        Assert.Single(groups.Value);
    }

    [Fact]
    public async Task A_call_whose_method_the_server_s_version_lacks_fails_at_once_and_the_others_are_sent()
    {
        var api = new FakeZabbixApi(new Version(7, 0, 32)).Reply(ZabbixApiMethod.HostGroupGet, s_groups);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);
        await zabbix.GetApiVersionAsync(Cancel);

        ZabbixBatch batch = zabbix.CreateBatch();
        var prototypes = batch.Add(z => z.DiscoveryRulePrototypes.GetAsync(Cancel));
        var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
        Assert.IsType<ZabbixVersionException>(prototypes.Exception);                  // the version was known: at once
        await batch.SendAsync(Cancel);

        Assert.Equal(["hostgroup.get"], seen.All[^1].Request.EnumerateArray().Select(request => request.GetProperty("method").GetString()));
        Assert.Single(groups.Value);
    }

    [Fact]
    public async Task A_call_that_is_several_requests_sends_the_first_in_the_batch_and_the_rest_on_their_own()
    {
        int asked = 0;
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups)
            .Reply(ZabbixApiMethod.EventGet, _ => Interlocked.Increment(ref asked) == 1 ? Array.Empty<ZabbixEvent>() : [new ZabbixEvent { EventId = 77, Name = "probe" }]);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        ZabbixBatch batch = zabbix.CreateBatch();
        ZabbixBatchCall<ZabbixEvent?> found = batch.Add(z => z.Events.FindAsync(77, Cancel));
        var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
        await batch.SendAsync(Cancel);

        Assert.Equal(77UL, found.Value?.EventId);                                     // its outcome is in when SendAsync returns
        Assert.Single(groups.Value);
        Exchange batched = Assert.Single(seen.All, exchange => exchange.Request.ValueKind == JsonValueKind.Array);
        Assert.Equal(["event.get", "hostgroup.get"], batched.Request.EnumerateArray().Select(request => request.GetProperty("method").GetString()).Order());
        Assert.Equal("event.get", seen.All[^1].Request.GetProperty("method").GetString());   // the next source, on its own
    }

    [Fact]
    public async Task A_method_sent_without_a_credential_goes_on_its_own_and_the_batch_carries_the_token()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        ZabbixBatch batch = zabbix.CreateBatch();
        var version = batch.Add(z => z.ApiInfo.GetVersionAsync(Cancel));
        var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
        await batch.SendAsync(Cancel);

        Exchange alone = Assert.Single(seen.All, exchange => exchange.Request.ValueKind == JsonValueKind.Object);
        Exchange batched = Assert.Single(seen.All, exchange => exchange.Request.ValueKind == JsonValueKind.Array);
        Assert.Equal("apiinfo.version", alone.Request.GetProperty("method").GetString());
        Assert.Null(alone.Bearer);
        Assert.Equal("tok", batched.Bearer);
        Assert.Equal(["hostgroup.get"], batched.Request.EnumerateArray().Select(request => request.GetProperty("method").GetString()));
        Assert.Equal(8, version.Value.Major);
        Assert.Single(groups.Value);
    }

    [Fact]
    public async Task A_batch_whose_every_call_was_refused_for_its_session_is_sent_once_more_after_a_new_login()
    {
        int logins = 0;
        var bearers = new ConcurrentQueue<string?>();
        using var server = new ScriptedServer((body, bearer) =>
        {
            JsonElement request = JsonElement.Parse(body);
            if (request.ValueKind == JsonValueKind.Object)                            // user.login, answered with the user's record
            {
                return Json($$"""{"jsonrpc":"2.0","result":{"userid":"1","username":"Admin","roleid":"3","mfaid":0,"sessionid":"session-{{Interlocked.Increment(ref logins)}}","debug_mode":0},"id":{{request.GetProperty("id").GetInt64()}}}""");
            }
            bearers.Enqueue(bearer);
            return Json(EachAnswered(request, bearer == "session-1"
                ? "\"error\":{\"code\":-32602,\"message\":\"Invalid params.\",\"data\":\"Session terminated, re-login, please.\"}"
                : "\"result\":[]"));
        });
        (ServiceProvider provider, ZabbixClient zabbix) = Over(server, credential: ZabbixCredential.FromLogin("Admin", "secret"));
        using (provider)
        {
            ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
            var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
            await batch.SendAsync(Cancel);

            Assert.Empty(groups.Value);
            Assert.Empty(hosts.Value);
            Assert.Equal(2, logins);
            Assert.Equal(["session-1", "session-2"], bearers);
        }
    }

    [Fact]
    public async Task A_batch_that_holds_a_logout_is_not_sent_again_after_a_new_login_when_its_session_was_refused()
    {
        // As for a logout sent alone: a new login would only be ended by the logout it was made for. Each call ends with
        // its refusal, and the session the server says is over is forgotten, so the next request logs in afresh rather
        // than send it again.
        int logins = 0;
        var bearers = new ConcurrentQueue<string?>();
        using var server = new ScriptedServer((body, bearer) =>
        {
            JsonElement request = JsonElement.Parse(body);
            long id = request.ValueKind == JsonValueKind.Object ? request.GetProperty("id").GetInt64() : 0;
            if (request.ValueKind == JsonValueKind.Object && request.GetProperty("method").GetString() == "user.login")
                return Json($$"""{"jsonrpc":"2.0","result":{"userid":"1","username":"Admin","roleid":"3","mfaid":0,"sessionid":"session-{{Interlocked.Increment(ref logins)}}","debug_mode":0},"id":{{id}}}""");
            bearers.Enqueue(bearer);
            if (request.ValueKind == JsonValueKind.Object) return Json($$"""{"jsonrpc":"2.0","result":[],"id":{{id}}}""");
            return Json(EachAnswered(request, bearer == "session-1"
                ? "\"error\":{\"code\":-32602,\"message\":\"Invalid params.\",\"data\":\"Session terminated, re-login, please.\"}"
                : "\"result\":true"));
        });
        (ServiceProvider provider, ZabbixClient zabbix) = Over(server, credential: ZabbixCredential.FromLogin("Admin", "secret"));
        using (provider)
        {
            ZabbixBatch batch = zabbix.CreateBatch();
            var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
            var logout = batch.Add(z => z.Users.LogOffAsync(Cancel));
            await batch.SendAsync(Cancel);

            Assert.Equal(ZabbixApiErrorKind.SessionTerminated, Assert.IsType<ZabbixApiException>(hosts.Exception).Kind);
            Assert.Equal(ZabbixApiErrorKind.SessionTerminated, Assert.IsType<ZabbixApiException>(logout.Exception).Kind);
            Assert.Equal(1, logins);

            await zabbix.Hosts.GetAsync(Cancel);

            Assert.Equal(2, logins);
            Assert.Equal(["session-1", "session-2"], bearers);
        }
    }

    [Fact]
    public async Task Each_call_is_a_span_and_a_duration_sample_of_its_own_as_when_sent_alone()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups);
        var services = new ServiceCollection();
        services.AddZabbixClient().UseFakeApi(api).WithToken("tok");
        using ServiceProvider provider = services.BuildValidated();
        using var capture = new ApiTelemetryCapture(provider);
        ZabbixClient zabbix = provider.GetRequiredService<ZabbixClient>();

        ZabbixBatch batch = zabbix.CreateBatch();
        batch.Add(z => z.HostGroups.GetAsync(Cancel));
        batch.Add(z => z.SendAsync(new ZabbixApiMethod("probe.nothing"), "{}", Cancel));
        await batch.SendAsync(Cancel);

        IReadOnlyList<Activity> spans = capture.Spans;
        Assert.Equal(2, spans.Count);
        Assert.Single(spans.Select(span => span.ParentSpanId).Distinct());           // siblings, under the caller's span
        Assert.Equal(2, spans.Select(span => span.GetTagItem("jsonrpc.request.id")).Distinct().Count());
        Activity refused = Assert.Single(spans, span => span.GetTagItem("rpc.method") is "_OTHER");
        Assert.Equal("-32601", refused.GetTagItem("error.type"));
        Assert.Equal("hostgroup.get", Assert.Single(spans, span => span.GetTagItem("error.type") is null).DisplayName);
        Assert.Equal(2, capture.Durations.GetMeasurementSnapshot().Count);
    }

    [Fact]
    public async Task A_client_replaced_for_a_test_runs_each_call_on_itself()
    {
        using var zabbix = new Replaced(new Groups(s_groups));

        ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.GetAsync(q => q.Filter.Name = ["Linux servers"], Cancel));
        await batch.SendAsync(Cancel);

        Assert.Same(s_groups, groups.Value);
    }

    [Fact]
    public async Task A_call_whose_own_token_ended_before_the_batch_was_sent_is_not_sent()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups).Reply(ZabbixApiMethod.HostGet, s_hosts);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);
        using var own = new CancellationTokenSource();

        ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.GetAsync(own.Token));
        var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
        await own.CancelAsync();
        await batch.SendAsync(Cancel);

        Assert.IsAssignableFrom<OperationCanceledException>(groups.Exception);
        Assert.Single(hosts.Value);
        Assert.Equal(["host.get"], Assert.Single(seen.All).Request.EnumerateArray().Select(request => request.GetProperty("method").GetString()));
    }

    [Fact]
    public async Task Cancelling_the_batch_cancels_its_request_and_every_call_waiting_on_it()
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new ScriptedServer(async (_, _, cancellationToken) =>
        {
            arrived.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, cancellationToken);
            return Json("[]");
        });
        (ServiceProvider provider, ZabbixClient zabbix) = Over(server);
        using (provider)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
            ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.GetAsync(Cancel));
            var hosts = batch.Add(z => z.Hosts.GetAsync(Cancel));
            Task sending = batch.SendAsync(stop.Token);
            await arrived.Task.WaitAsync(Cancel);
            await stop.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
            Assert.IsAssignableFrom<OperationCanceledException>(groups.Exception);
            Assert.IsAssignableFrom<OperationCanceledException>(hosts.Exception);
        }
    }

    [Fact]
    public async Task A_batch_waits_for_its_slowest_call_s_deadline()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups).Reply(ZabbixApiMethod.HostGet, s_hosts);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok")
            .WithTimeout(ZabbixApiMethod.HostGroupGet, TimeSpan.FromMinutes(5))
            .WithTimeout(ZabbixApiMethod.HostGet, TimeSpan.FromMinutes(2))
            .ConfigureHttpClientBuilder(http => http.AddHttpMessageHandler(() => seen))
            .Build();

        ZabbixBatch named = zabbix.CreateBatch();
        named.Add(z => z.HostGroups.GetAsync(Cancel));
        named.Add(z => z.Hosts.GetAsync(Cancel));
        await named.SendAsync(Cancel);
        ZabbixBatch mixed = zabbix.CreateBatch();
        mixed.Add(z => z.HostGroups.GetAsync(Cancel));
        mixed.Add(z => z.Templates.GetAsync(Cancel));
        await mixed.SendAsync(Cancel);

        Assert.Equal(TimeSpan.FromMinutes(5), seen.All[0].Deadline);                  // every method names one: the longest
        Assert.Null(seen.All[0].Longest);
        Assert.Null(seen.All[1].Deadline);                                            // one doesn't: the configured ones stand where longer
        Assert.Equal(TimeSpan.FromMinutes(5), seen.All[1].Longest);
    }

    private const int Retries = 2;

    // A client over the fake, with the exchanges recorded under the client's own pipeline: one entry per attempt.
    private static ZabbixClient Fake(FakeZabbixApi api, Exchanges seen, bool retries = false)
    {
        ZabbixClientBuilder builder = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok")
            .ConfigureHttpClientBuilder(http => http.AddHttpMessageHandler(() => seen));
        if (retries)
        {
            builder.ConfigureResilience(options =>
            {
                options.Retry.Delay = TimeSpan.FromMilliseconds(1);
                options.Retry.MaxRetryAttempts = Retries;
                options.CircuitBreaker.MinimumThroughput = 1000;
            });
        }
        return builder.Build();
    }

    // A client of the container over a scripted server, so the reply can be any text a server or a proxy could send.
    private static (ServiceProvider Provider, ZabbixClient Client) Over(HttpMessageHandler server, ZabbixCredential? credential = null)
    {
        var services = new ServiceCollection();
        IZabbixClientBuilder client = services.AddZabbixClient().WithEndpoint("https://zabbix.example/")
            .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => server));
        if (credential is null) client.WithToken("tok");
        else client.WithCredential(credential);
        ServiceProvider provider = services.BuildValidated();
        return (provider, provider.GetRequiredService<ZabbixClient>());
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // An answer to each request of an array, its member (a result or an error) written as given.
    private static string EachAnswered(JsonElement requests, string member)
        => "[" + string.Join(",", requests.EnumerateArray().Select(request =>
            "{\"jsonrpc\":\"2.0\"," + member + ",\"id\":" + request.GetProperty("id").GetInt64().ToString(CultureInfo.InvariantCulture) + "}")) + "]";

    /// <summary>One attempt the client's pipeline sent: the request, its bearer and options, and the reply.</summary>
    private sealed record Exchange(JsonElement Request, string? Bearer, JsonElement Reply, ZabbixApiMethod? Method, TimeSpan? Deadline, TimeSpan? Longest);

    /// <summary>Records every attempt, innermost in the client's pipeline, above the fake.</summary>
    private sealed class Exchanges : DelegatingHandler
    {
        private readonly ConcurrentQueue<Exchange> _all = new();

        public IReadOnlyList<Exchange> All => [.. _all];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = await request.Content!.ReadAsStringAsync(cancellationToken);
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            string reply = await response.Content.ReadAsStringAsync(cancellationToken);
            _all.Enqueue(new Exchange(
                JsonElement.Parse(body),
                request.Headers.Authorization?.Parameter,
                reply.Length == 0 ? default : JsonElement.Parse(reply),
                request.Options.TryGetValue(ZabbixHttp.Method, out ZabbixApiMethod method) ? method : null,
                request.Options.TryGetValue(ZabbixHttp.Deadline, out TimeSpan deadline) ? deadline : null,
                request.Options.TryGetValue(ZabbixHttp.LongestDeadline, out TimeSpan longest) ? longest : null));
            return response;
        }
    }

    /// <summary>A server whose every reply the test writes, from the request's body and bearer.</summary>
    private sealed class ScriptedServer(Func<string, string?, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        private int _requests;

        public ScriptedServer(Func<string, string?, HttpResponseMessage> answer)
            : this((body, bearer, _) => Task.FromResult(answer(body, bearer)))
        {
        }

        public int Requests => Volatile.Read(ref _requests);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            string body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return await answer(body, request.Headers.Authorization?.Parameter, cancellationToken);
        }
    }

    /// <summary>A client a test replaces, as the testing guide shows: a subclass that overrides the clients it reads.</summary>
    private sealed class Replaced(ZabbixHostGroupClient groups) : ZabbixClient
    {
        public override ZabbixHostGroupClient HostGroups => groups;
    }

    private sealed class Groups(IReadOnlyList<ZabbixHostGroup> groups) : ZabbixHostGroupClient
    {
        public override Task<IReadOnlyList<ZabbixHostGroup>> GetAsync(ZabbixHostGroupGetParameters parameters, CancellationToken cancellationToken = default)
            => Task.FromResult(groups);
    }
}
