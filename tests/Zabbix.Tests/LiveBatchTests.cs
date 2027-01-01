// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// A JSON-RPC batch against each version's own frontend: the calls go in one request, every answer reaches its own call
/// whatever its place in the reply (7.0 and 7.4 answer in the request order, 8.0 answers the calls it refuses first), and a
/// refused call, a read or a write, fails alone while the calls after it run.
/// </summary>
public sealed class LiveBatchTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_batch_of_reads_answers_each_call_as_it_would_alone_and_a_refused_call_fails_alone(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "batch-reads");
        var group = await scope.Server.HostGroups.CreateAsync(scope.Name("group"), Cancel);
        scope.Delete("hostgroup", [group]);
        using var seen = new Replies();
        await using ZabbixClient zabbix = Connect(scope.Target, seen);

        await using ZabbixBatch batch = zabbix.CreateBatch();
        var groups = batch.Add(z => z.HostGroups.ListAsync(q => q.GroupIds = [group], Cancel));
        var unknown = batch.Add(z => z.SendAsync(new ZabbixApiMethod("probe.nothing"), "{}", Cancel));
        var templates = batch.Add(z => z.Templates.ListAsync(q => q.Filter.HostName = ["Linux by Zabbix agent"], Cancel));
        var count = batch.Add(z => z.HostGroups.CountAsync(q => q.GroupIds = [group], Cancel));
        await batch.SendAsync(Cancel);

        Assert.Equal(await scope.Server.HostGroups.ListAsync(q => q.GroupIds = [group], Cancel), groups.Value);
        Assert.Equal(await scope.Server.Templates.ListAsync(q => q.Filter.HostName = ["Linux by Zabbix agent"], Cancel), templates.Value);
        Assert.Equal(1, count.Value);
        ZabbixApiException refusal = Assert.IsType<ZabbixApiException>(unknown.Exception);
        Assert.Equal(ZabbixApiErrorKind.MethodNotFound, refusal.Kind);
        Assert.Equal("probe.nothing", refusal.Method);

        // The server's own order: 8.0 answers the call it refuses (an unknown method) before the calls it runs.
        (long[] sent, long[] answered) = Assert.Single(seen.Batches);
        Assert.Equal(4, sent.Length);
        Assert.Equal(version == "8.0" ? [sent[1], sent[0], sent[2], sent[3]] : sent, answered);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_batch_of_writes_runs_each_call_and_a_refused_write_does_not_stop_those_after_it(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "batch-writes");
        string taken = scope.Name("taken");
        var existing = await scope.Server.HostGroups.CreateAsync(taken, Cancel);
        scope.Delete("hostgroup", [existing]);
        using var seen = new Replies();
        await using ZabbixClient zabbix = Connect(scope.Target, seen);

        await using ZabbixBatch creating = zabbix.CreateBatch();
        var first = creating.Add(z => z.HostGroups.CreateAsync(scope.Name("first"), Cancel));
        var duplicate = creating.Add(z => z.HostGroups.CreateAsync(taken, Cancel));      // the name is taken
        var second = creating.Add(z => z.HostGroups.CreateAsync(scope.Name("second"), Cancel));
        await creating.SendAsync(Cancel);
        scope.Delete("hostgroup", [first.Value, second.Value]);

        ZabbixApiException refusal = Assert.IsType<ZabbixApiException>(duplicate.Exception);
        Assert.Equal("hostgroup.create", refusal.Method);
        IReadOnlyList<ZabbixHostGroup> created = await scope.Server.HostGroups.ListAsync(q => q.GroupIds = [first.Value, second.Value, existing], Cancel);
        Assert.Equal([existing, first.Value, second.Value], created.Select(made => made.GroupId!.Value).Order());

        await using ZabbixBatch deleting = zabbix.CreateBatch();
        ZabbixBatchCall deletedFirst = deleting.Add(z => z.HostGroups.DeleteAsync(first.Value, Cancel));
        ZabbixBatchCall missing = deleting.Add(z => z.HostGroups.DeleteAsync(first.Value, Cancel));   // deleted by the call before it
        ZabbixBatchCall deletedSecond = deleting.Add(z => z.HostGroups.DeleteAsync(second.Value, Cancel));
        await deleting.SendAsync(Cancel);

        Assert.Null(deletedFirst.Exception);
        Assert.Equal(ZabbixApiErrorKind.PermissionOrNotFound, Assert.IsType<ZabbixApiException>(missing.Exception).Kind);
        Assert.Null(deletedSecond.Exception);
        Assert.Equal([existing], (await scope.Server.HostGroups.ListAsync(q => q.GroupIds = [first.Value, second.Value, existing], Cancel)).Select(left => left.GroupId!.Value));
        Assert.All(seen.Batches, batch => Assert.Equal(batch.Sent, batch.Answered));       // the server ran them in order
    }

    // A client of the lab's server whose batches' requests and replies are recorded, innermost in its pipeline.
    private static ZabbixClient Connect(LiveTarget target, Replies seen)
        => ZabbixClient.CreateBuilder().WithEndpoint(target.Endpoint).WithToken(target.Token)
            .ConfigureHttpClientBuilder(http => http.AddHttpMessageHandler(() => seen))
            .Build();

    /// <summary>The ids each batch sent, in order, and the ids its reply answered, in the server's order.</summary>
    private sealed class Replies : DelegatingHandler
    {
        private readonly ConcurrentQueue<(long[] Sent, long[] Answered)> _batches = new();

        public IReadOnlyList<(long[] Sent, long[] Answered)> Batches => [.. _batches];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using JsonDocument sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
            if (sent.RootElement.ValueKind != JsonValueKind.Array) return response;
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            using JsonDocument answered = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            _batches.Enqueue((Ids(sent.RootElement), Ids(answered.RootElement)));
            return response;
        }

        private static long[] Ids(JsonElement array) => [.. array.EnumerateArray().Select(element => element.GetProperty("id").GetInt64())];
    }
}
