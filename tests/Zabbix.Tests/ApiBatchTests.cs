// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Timeout;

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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        ZabbixBatchCall<IReadOnlyList<ZabbixHostGroup>> groups = batch.Add(z => z.HostGroups.ListAsync(q => q.Filter.Name = ["Linux servers"], Cancel));
        ZabbixBatchCall<IReadOnlyList<ZabbixHost>> hosts = batch.Add(z => z.Hosts.ListAsync(q => q.Filter.HostName = ["web-01"], Cancel));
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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
        var unknown = batch.Add(z => z.SendAsync(new ZabbixApiMethod("probe.nothing"), "{}", Cancel));
        var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
        var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
        ZabbixBatchCall<ZabbixHostGroupId>? created = write ? batch.Add(z => z.HostGroups.CreateAsync("web servers", Cancel)) : null;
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
            await using ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
            var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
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
            await using ZabbixBatch batch = zabbix.CreateBatch();
            var created = batch.Add(z => z.HostGroups.CreateAsync("web servers", Cancel));
            var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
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
            await using ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
            var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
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
            await using ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
        ZabbixBatchCall deleted = batch.Add(z => z.HostGroups.DeleteAsync(5, Cancel));

        Assert.False(groups.IsCompleted);
        Assert.Contains("SendAsync", Assert.Throws<InvalidOperationException>(() => groups.Value).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => deleted.Exception);
        await batch.SendAsync(Cancel);

        Assert.Single(groups.Value);
        Assert.IsType<ZabbixApiException>(deleted.Exception);                         // the fake has no hostgroup.delete
        Assert.Throws<InvalidOperationException>(() => batch.Add(z => z.HostGroups.ListAsync(Cancel)));
        Assert.Throws<InvalidOperationException>(() => { _ = batch.SendAsync(Cancel); });
        await batch.DisposeAsync();                                                   // sent: the calls keep their outcomes
        Assert.Single(groups.Value);
        Assert.Throws<ObjectDisposedException>(() => batch.Add(z => z.HostGroups.ListAsync(Cancel)));
        await using ZabbixBatch empty = zabbix.CreateBatch();
        await empty.SendAsync(Cancel);                                                // nothing to send: nothing sent
        Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostGroupGet);
    }

    [Fact]
    public async Task A_batch_disposed_before_it_was_sent_sends_nothing_cancels_its_calls_and_lets_go_of_their_token()
    {
        var api = new FakeZabbixApi(new Version(8, 0, 0)).Reply(ZabbixApiMethod.HostGroupGet, s_groups);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);
        using var stopping = new CancellationTokenSource();                           // a worker's token, which outlives the batch

        WeakReference[] dropped = await DisposedUnsentAsync(zabbix, stopping.Token);
        // The frames that ended the calls may still be unwinding for a moment; what the token holds, it holds for good.
        for (int tries = 0; tries < 100 && dropped.Any(reference => reference.IsAlive); tries++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), TimeProvider.System, Cancel);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.Equal(2, dropped.Length);                                              // the batch and the one request it held
        Assert.All(dropped, reference => Assert.False(reference.IsAlive));            // the token holds nothing of either

        // Dispose does the same; its calls end just after it returns.
        ZabbixBatchCall<IReadOnlyList<ZabbixHostGroup>> groups;
        using (ZabbixBatch batch = zabbix.CreateBatch())
            groups = batch.Add(z => z.HostGroups.ListAsync(stopping.Token));
        await groups.Completion!.WaitAsync(TimeSpan.FromSeconds(10), Cancel);
        Assert.IsAssignableFrom<OperationCanceledException>(groups.Exception);
        Assert.Empty(seen.All);                                                       // not a batch, nor the version one waited for
    }

    // A batch with a call held for it and one waiting on the version, under a long-lived token, disposed unsent. What it
    // returns refers weakly to the batch and to each request it held, the state of that request's registration on the
    // token, so the caller can see whether anything still holds them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> DisposedUnsentAsync(ZabbixClient zabbix, CancellationToken stopping)
    {
        await using ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.ListAsync(stopping));
        var prototypes = batch.Add(z => z.DiscoveryRulePrototypes.ListAsync(stopping));   // waits on the version
        var held = (System.Collections.IEnumerable)typeof(ZabbixBatch).GetField("_held", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(batch)!;
        WeakReference[] references = [new(batch), .. held.Cast<object>().Select(request => new WeakReference(request))];
        await batch.DisposeAsync();

        Assert.True(groups.IsCompleted && prototypes.IsCompleted);                    // DisposeAsync returns once each has its outcome
        Assert.IsAssignableFrom<OperationCanceledException>(groups.Exception);
        Assert.IsAssignableFrom<OperationCanceledException>(prototypes.Exception);
        Assert.Throws<ObjectDisposedException>(() => batch.Add(z => z.HostGroups.ListAsync(Cancel)));
        Assert.Throws<ObjectDisposedException>(() => { _ = batch.SendAsync(Cancel); });
        return references;
    }

    [Fact]
    public async Task A_batch_whose_version_read_failed_is_not_sent_and_every_call_and_SendAsync_fail_with_the_read_s_failure()
    {
        var methods = new ConcurrentQueue<string>();
        using var server = new ScriptedServer((body, _) =>
        {
            JsonElement request = JsonElement.Parse(body);
            methods.Enqueue(request.ValueKind == JsonValueKind.Array ? "a batch" : request.GetProperty("method").GetString()!);
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused.");
        });
        var services = new ServiceCollection();
        services.AddZabbixClient().WithEndpoint("https://zabbix.example/").WithToken("tok")
            .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => server))
            .ConfigureResilience(options => options.Retry.Delay = TimeSpan.FromMilliseconds(1));
        using ServiceProvider provider = services.BuildValidated();
        ZabbixClient zabbix = provider.GetRequiredService<ZabbixClient>();

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var prototypes = batch.Add(z => z.DiscoveryRulePrototypes.ListAsync(Cancel));  // waits on the version
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));                   // doesn't
        HttpRequestException thrown = await Assert.ThrowsAsync<HttpRequestException>(() => batch.SendAsync(Cancel));

        Assert.Equal(HttpRequestError.ConnectionError, thrown.HttpRequestError);
        Assert.Same(thrown, prototypes.Exception);
        Assert.Same(thrown, groups.Exception);
        Assert.NotEmpty(methods);
        Assert.All(methods, method => Assert.Equal("apiinfo.version", method));      // the batch never went to that server
    }

    [Fact]
    public async Task A_batch_lists_its_calls_in_the_order_they_were_added()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups).Reply(ZabbixApiMethod.HostGet, s_hosts);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
        var unknown = batch.Add(z => z.SendAsync(new ZabbixApiMethod("probe.nothing"), "{}", Cancel));
        IReadOnlyList<ZabbixBatchCall> two = batch.Calls;
        var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
        await batch.SendAsync(Cancel);

        Assert.Equal<ZabbixBatchCall>([groups, unknown, hosts], batch.Calls);
        Assert.Equal<ZabbixBatchCall>([groups, unknown], two);                        // a snapshot: a call added after isn't in it
        Assert.Same(unknown, Assert.Single(batch.Calls, call => call.Exception is not null));
    }

    [Fact]
    public async Task A_handler_reads_a_batch_s_methods_in_order_and_finds_none_on_a_call_sent_alone()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        await using ZabbixBatch batch = zabbix.CreateBatch();
        batch.Add(z => z.HostGroups.ListAsync(Cancel));
        batch.Add(z => z.HostGroups.CreateAsync("web servers", Cancel));
        await batch.SendAsync(Cancel);
        await zabbix.HostGroups.ListAsync(Cancel);

        Assert.Equal([ZabbixApiMethod.HostGroupGet, ZabbixApiMethod.HostGroupCreate], seen.All[0].BatchMethods);
        Assert.Equal(ZabbixApiMethod.HostGroupCreate, seen.All[0].Method);            // the write decides whether it's sent again
        Assert.Null(seen.All[1].BatchMethods);
        Assert.Equal(ZabbixApiMethod.HostGroupGet, seen.All[1].Method);
    }

    [Fact]
    public async Task A_call_that_fails_before_anything_is_sent_has_its_outcome_at_once_and_is_not_sent()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, s_hosts);
        using var seen = new Exchanges();
        await using ZabbixClient zabbix = Fake(api, seen);

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var refused = batch.Add(z => z.HostGroups.ListAsync(q => q.Limit = 0, Cancel));
        var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var prototypes = batch.Add(z => z.DiscoveryRulePrototypes.ListAsync(Cancel));
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var prototypes = batch.Add(z => z.DiscoveryRulePrototypes.ListAsync(Cancel));
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        ZabbixBatchCall<ZabbixEvent?> found = batch.Add(z => z.Events.FindAsync(77, Cancel));
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var version = batch.Add(z => z.ApiInfo.GetVersionAsync(Cancel));
        var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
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
            await using ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
            var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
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
            var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
            var logout = batch.Add(z => z.Users.LogOffAsync(Cancel));
            await batch.SendAsync(Cancel);

            Assert.Equal(ZabbixApiErrorKind.SessionTerminated, Assert.IsType<ZabbixApiException>(hosts.Exception).Kind);
            Assert.Equal(ZabbixApiErrorKind.SessionTerminated, Assert.IsType<ZabbixApiException>(logout.Exception).Kind);
            Assert.Equal(1, logins);

            await zabbix.Hosts.ListAsync(Cancel);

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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        batch.Add(z => z.HostGroups.ListAsync(Cancel));
        batch.Add(z => z.SendAsync(new ZabbixApiMethod("probe.nothing"), "{}", Cancel));
        await batch.SendAsync(Cancel);

        IReadOnlyList<Activity> spans = capture.Spans;
        Assert.Equal(2, spans.Count);
        Assert.Single(spans.Select(span => span.ParentSpanId).Distinct());           // siblings, under the caller's span
        Assert.Equal(2, spans.Select(span => span.GetTagItem("jsonrpc.request.id")).Distinct().Count());
        Activity refused = Assert.Single(spans, span => span.GetTagItem("rpc.method") is "_OTHER");
        Assert.Equal("-32601", refused.GetTagItem("error.type"));
        Assert.Equal("hostgroup.get", Assert.Single(spans, span => span.GetTagItem("error.type") is null).DisplayName);
        Assert.All(spans, span => Assert.Equal(2, span.GetTagItem(ZabbixTelemetryNames.Tags.ApiBatchSize)));   // its duration is the batch's

        await zabbix.HostGroups.ListAsync(Cancel);
        Assert.Null(Assert.Single(capture.Spans.Except(spans)).GetTagItem(ZabbixTelemetryNames.Tags.ApiBatchSize));   // a call sent alone
        Assert.Equal(3, capture.Durations.GetMeasurementSnapshot().Count);
        Assert.All(capture.Durations.GetMeasurementSnapshot(), sample => Assert.False(sample.Tags.ContainsKey(ZabbixTelemetryNames.Tags.ApiBatchSize)));
    }

    [Fact]
    public async Task A_client_replaced_for_a_test_runs_each_call_on_itself()
    {
        using var zabbix = new Replaced(new Groups(s_groups));

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.ListAsync(q => q.Filter.Name = ["Linux servers"], Cancel));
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

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.ListAsync(own.Token));
        var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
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
            await using ZabbixBatch batch = zabbix.CreateBatch();
            var groups = batch.Add(z => z.HostGroups.ListAsync(Cancel));
            var hosts = batch.Add(z => z.Hosts.ListAsync(Cancel));
            Task sending = batch.SendAsync(stop.Token);
            await arrived.Task.WaitAsync(Cancel);
            await stop.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
            Assert.IsAssignableFrom<OperationCanceledException>(groups.Exception);
            Assert.IsAssignableFrom<OperationCanceledException>(hosts.Exception);
        }
    }

    [Fact]
    public async Task A_batch_s_deadline_is_the_sum_of_its_calls_deadlines_since_Zabbix_runs_them_one_after_another()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups).Reply(ZabbixApiMethod.HostGet, s_hosts)
            .Reply(ZabbixApiMethod.TemplateGet, Array.Empty<ZabbixTemplate>()).Reply(ZabbixApiMethod.ProxyGet, Array.Empty<ZabbixProxy>());
        using var seen = new Exchanges();
        var services = new ServiceCollection();
        services.AddZabbixClient().UseFakeApi(api).WithToken("tok")
            .WithTimeout(ZabbixApiMethod.HostGroupGet, TimeSpan.FromMinutes(2))
            .WithTimeout(ZabbixApiMethod.HostGet, TimeSpan.FromMinutes(1))
            .ConfigureHttpClientBuilder(http => http.AddHttpMessageHandler(() => seen));
        using ServiceProvider provider = services.BuildValidated();
        ZabbixClient zabbix = provider.GetRequiredService<ZabbixClient>();
        HttpStandardResilienceOptions resilience = provider.GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>().Get(ZabbixHttp.GetResilienceName());
        (TimeSpan attempt, TimeSpan total) = (resilience.AttemptTimeout.Timeout, resilience.TotalRequestTimeout.Timeout);

        await using ZabbixBatch named = zabbix.CreateBatch();
        named.Add(z => z.HostGroups.ListAsync(Cancel));
        named.Add(z => z.Hosts.ListAsync(Cancel));
        await named.SendAsync(Cancel);
        await using ZabbixBatch mixed = zabbix.CreateBatch();
        mixed.Add(z => z.HostGroups.ListAsync(Cancel));
        mixed.Add(z => z.Templates.ListAsync(Cancel));
        mixed.Add(z => z.Proxies.ListAsync(Cancel));
        await mixed.SendAsync(Cancel);
        await zabbix.Templates.ListAsync(Cancel);

        Assert.Equal(TimeSpan.FromMinutes(3), seen.All[0].Deadline);                  // every method names one: their sum
        Assert.Equal((TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(3)), await DeadlinesAsync(resilience, seen.All[0].Message));
        Assert.Null(seen.All[1].Deadline);                                            // the other calls bring the configured ones
        Assert.Equal((TimeSpan.FromMinutes(2) + (2 * attempt), TimeSpan.FromMinutes(2) + (2 * total)), await DeadlinesAsync(resilience, seen.All[1].Message));
        Assert.Equal((attempt, total), await DeadlinesAsync(resilience, seen.All[2].Message));   // a call sent alone
    }

    // Zabbix runs the batch in one PHP request, which max_execution_time (300 s as installed) ends as a whole: the sum of
    // 200 writes' deadlines is hours no frontend runs for, and a stalled one would hold the caller that long.
    [Fact]
    public async Task A_batch_s_deadline_stops_at_five_minutes_or_at_the_longest_deadline_one_of_its_calls_has()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, s_groups).Reply(ZabbixApiMethod.HostGet, s_hosts)
            .Reply(ZabbixApiMethod.TemplateGet, Array.Empty<ZabbixTemplate>());
        using var seen = new Exchanges();
        var services = new ServiceCollection();
        services.AddZabbixClient().UseFakeApi(api).WithToken("tok")
            .WithTimeout(ZabbixApiMethod.HostGroupGet, TimeSpan.FromMinutes(4))
            .WithTimeout(ZabbixApiMethod.HostGet, TimeSpan.FromMinutes(20))
            .ConfigureHttpClientBuilder(http => http.AddHttpMessageHandler(() => seen));
        using ServiceProvider provider = services.BuildValidated();
        ZabbixClient zabbix = provider.GetRequiredService<ZabbixClient>();
        HttpStandardResilienceOptions resilience = provider.GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>().Get(ZabbixHttp.GetResilienceName());

        await using ZabbixBatch many = zabbix.CreateBatch();
        for (int i = 0; i < 50; i++) many.Add(z => z.HostGroups.ListAsync(Cancel));
        await many.SendAsync(Cancel);
        await using ZabbixBatch mixed = zabbix.CreateBatch();
        for (int i = 0; i < 50; i++) mixed.Add(z => z.HostGroups.ListAsync(Cancel));
        for (int i = 0; i < 50; i++) mixed.Add(z => z.Templates.ListAsync(Cancel));
        await mixed.SendAsync(Cancel);
        await using ZabbixBatch longer = zabbix.CreateBatch();
        longer.Add(z => z.Hosts.ListAsync(Cancel));
        for (int i = 0; i < 50; i++) longer.Add(z => z.HostGroups.ListAsync(Cancel));
        await longer.SendAsync(Cancel);

        Assert.Equal(ZabbixHttp.BatchCeiling, seen.All[0].Deadline);                  // 50 times four minutes
        Assert.Equal((ZabbixHttp.BatchCeiling, ZabbixHttp.BatchCeiling), await DeadlinesAsync(resilience, seen.All[1].Message));
        Assert.Equal(TimeSpan.FromMinutes(20), seen.All[2].Deadline);                 // one call alone may take longer: the batch may too
    }

    [Fact]
    public void A_batch_s_ceiling_follows_the_longest_deadline_of_a_call_named_or_configured()
    {
        TimeSpan ceiling = ZabbixHttp.BatchCeiling;

        Assert.Equal(TimeSpan.FromSeconds(200), ZabbixHttp.BatchDeadlineOf(TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(100), TimeSpan.Zero, 0));
        Assert.Equal(ceiling, ZabbixHttp.BatchDeadlineOf(TimeSpan.FromSeconds(20_000), TimeSpan.FromSeconds(100), TimeSpan.Zero, 0));
        Assert.Equal(ceiling, ZabbixHttp.BatchDeadlineOf(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromSeconds(30), 1000));
        Assert.Equal(TimeSpan.FromSeconds(90), ZabbixHttp.BatchDeadlineOf(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromSeconds(30), 3));
        Assert.Equal(TimeSpan.FromMinutes(10), ZabbixHttp.BatchDeadlineOf(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromMinutes(10), 4));   // the configured timeout is longer
        Assert.Equal(TimeSpan.FromHours(1), ZabbixHttp.BatchDeadlineOf(TimeSpan.FromHours(3), TimeSpan.FromHours(1), TimeSpan.FromSeconds(30), 4));
        Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), ZabbixHttp.BatchDeadlineOf(TimeSpan.MaxValue, TimeSpan.MaxValue, TimeSpan.Zero, 0));
    }

    [Fact]
    public void A_summed_deadline_stops_at_the_longest_a_timer_runs()
    {
        TimeSpan longest = TimeSpan.FromMilliseconds(int.MaxValue);

        Assert.Equal(TimeSpan.FromMinutes(25), ZabbixHttp.Plus(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(10), 120));
        Assert.Equal(TimeSpan.FromMinutes(5), ZabbixHttp.Plus(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(10), 0));
        Assert.Equal(longest, ZabbixHttp.Plus(TimeSpan.FromDays(20), TimeSpan.FromDays(1), 10_000));
        Assert.Equal(longest, ZabbixHttp.Plus(TimeSpan.MaxValue, TimeSpan.MaxValue, int.MaxValue));
    }

    // The attempt and total timeouts the client's pipeline gives a request, from the deadlines the request carries.
    private static async Task<(TimeSpan Attempt, TimeSpan Total)> DeadlinesAsync(HttpStandardResilienceOptions resilience, HttpRequestMessage request)
    {
        ResilienceContext context = ResilienceContextPool.Shared.Get(Cancel);
        try
        {
            context.SetRequestMessage(request);
            return (await resilience.AttemptTimeout.TimeoutGenerator!(new TimeoutGeneratorArguments(context)),
                await resilience.TotalRequestTimeout.TimeoutGenerator!(new TimeoutGeneratorArguments(context)));
        }
        finally
        {
            ResilienceContextPool.Shared.Return(context);
        }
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
    private sealed record Exchange(
        JsonElement Request, string? Bearer, JsonElement Reply, ZabbixApiMethod? Method, TimeSpan? Deadline, IReadOnlyList<ZabbixApiMethod>? BatchMethods, HttpRequestMessage Message);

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
                request.Options.TryGetValue(ZabbixHttp.BatchMethods, out IReadOnlyList<ZabbixApiMethod>? methods) ? methods : null,
                request));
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
        public override Task<IReadOnlyList<ZabbixHostGroup>> ListAsync(ZabbixHostGroupGetParameters parameters, CancellationToken cancellationToken = default)
            => Task.FromResult(groups);
    }
}
