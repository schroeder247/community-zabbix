// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// What a typed query (ADR 0032) sends: each condition lowers to the get's own parameters, exactly as Zabbix reads them,
/// and a query no record can match sends nothing at all.
/// </summary>
public sealed class TypedQueryTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset s_monday = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    private static long Seconds(DateTimeOffset time) => time.ToUnixTimeSeconds();

    private static async Task<JsonElement> SentAsync(ZabbixApiMethod method, Func<ZabbixClient, Task> query, Version? version = null)
    {
        FakeZabbixApi api = (version is null ? new FakeZabbixApi() : new FakeZabbixApi(version)).Reply(method, parameters => JsonElement.Parse(parameters.TryGetProperty("countOutput", out _) ? "\"0\"" : "[]"));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();
        await query(zabbix);
        return Assert.Single(api.Calls, call => call.Method == method).Parameters;
    }

    private static string Json(JsonElement parameters, string name)
        => parameters.TryGetProperty(name, out JsonElement value) ? value.GetRawText() : "(absent)";

    [Fact]
    public async Task Equality_and_in_on_two_fields_lower_to_one_filter()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.Status == ZabbixHostStatus.Enabled && h.HostName.In("web-01", "web-02"))
            .ToListAsync(Cancel));

        Assert.Equal("""{"status":0,"host":["web-01","web-02"]}""", Json(sent, "filter"));
        Assert.Equal("(absent)", Json(sent, "searchByAny"));
    }

    [Fact]
    public async Task An_id_filter_takes_the_objects_id_type_and_sends_what_a_number_sends()
    {
        ZabbixHostId created = new(10084);
        JsonElement typed = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.HostId == created)
            .ToListAsync(Cancel));
        JsonElement number = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.HostId.In(10084UL, 10085UL))
            .ToListAsync(Cancel));

        Assert.Equal(Json(typed, "filter"), Json(await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.HostId == 10084UL)
            .ToListAsync(Cancel)), "filter"));
        Assert.Contains("10084", Json(typed, "filter"), StringComparison.Ordinal);
        Assert.Contains("10085", Json(number, "filter"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_conditions_on_one_field_intersect()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.HostName.In("a", "b", "c"))
            .Where(h => h.HostName.In("b", "c", "d"))
            .ToListAsync(Cancel));

        Assert.Equal("""{"host":["b","c"]}""", Json(sent, "filter"));
    }

    [Fact]
    public async Task Or_across_filter_fields_sets_search_by_any()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.HostName == "web-01" || h.Status == ZabbixHostStatus.Disabled)
            .ToListAsync(Cancel));

        Assert.Equal("""{"host":"web-01","status":1}""", Json(sent, "filter"));
        Assert.Equal("true", Json(sent, "searchByAny"));
    }

    [Fact]
    public async Task Contains_starts_with_and_like_pick_the_search_mode()
    {
        JsonElement contains = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.Where(h => h.VisibleName.Contains("web")).ToListAsync(Cancel));
        JsonElement starts = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("web")).ToListAsync(Cancel));
        JsonElement like = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.Where(h => h.VisibleName.Like("web-*-prod")).ToListAsync(Cancel));
        JsonElement excluded = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.Where(h => !h.VisibleName.Contains("test")).ToListAsync(Cancel));

        Assert.Equal("""{"name":"web"}""", Json(contains, "search"));
        Assert.Equal("(absent)", Json(contains, "startSearch"));
        Assert.Equal("true", Json(starts, "startSearch"));
        Assert.Equal("""{"name":"web-*-prod"}""", Json(like, "search"));
        Assert.Equal("true", Json(like, "searchWildcardsEnabled"));
        Assert.Equal("true", Json(excluded, "excludeSearch"));
    }

    [Fact]
    public async Task An_inclusive_range_takes_whole_seconds_inward()
    {
        // problem.get compares clock >= time_from and clock <= time_till.
        JsonElement sent = await SentAsync(ZabbixApiMethod.ProblemGet, zabbix => zabbix.Problems
            .Where(p => p.Clock >= s_monday.AddMilliseconds(500) && p.Clock < s_monday.AddDays(1))
            .ToListAsync(Cancel));

        Assert.Equal((Seconds(s_monday) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Json(sent, "time_from").Trim('"'));
        Assert.Equal((Seconds(s_monday.AddDays(1)) - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Json(sent, "time_till").Trim('"'));
    }

    [Fact]
    public async Task An_id_range_sends_its_bounds()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.EventGet, zabbix => zabbix.Events
            .Where(e => e.EventId > 100UL && e.EventId <= 200UL)
            .ToListAsync(Cancel));

        Assert.Equal("101", Json(sent, "eventid_from").Trim('"'));
        Assert.Equal("200", Json(sent, "eventid_till").Trim('"'));
    }

    [Fact]
    public async Task Switches_lists_and_flags_go_to_their_own_parameters()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.ProblemGet, zabbix => zabbix.Problems
            .Where(p => !p.Acknowledged && p.HostId.In(10084UL) && p.Recent)
            .ToListAsync(Cancel));

        Assert.Equal("false", Json(sent, "acknowledged"));
        Assert.Equal("""["10084"]""", Json(sent, "hostids"));
        Assert.Equal("true", Json(sent, "recent"));
    }

    [Fact]
    public async Task Tag_conditions_lower_to_the_tag_filter_and_its_evaluation()
    {
        JsonElement all = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.Tags["env"] == "prod" && h.Tags["team"].Exists())
            .ToListAsync(Cancel));
        JsonElement any = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.Tags["env"] == "prod" || h.Tags["env"] == "staging")
            .ToListAsync(Cancel));

        Assert.Equal("""[{"tag":"env","operator":1,"value":"prod"},{"tag":"team","operator":4,"value":""}]""", Json(all, "tags"));
        Assert.Equal("0", Json(all, "evaltype"));
        Assert.Contains("staging", Json(any, "tags"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Order_take_and_select_set_sort_limit_and_output()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .OrderBy(h => h.HostName).ThenByDescending(h => h.HostId)
            .Take(5)
            .Select(h => new { h.HostId, h.HostName })
            .ToListAsync(Cancel));

        Assert.Equal("""["host","hostid"]""", Json(sent, "sortfield"));
        Assert.Equal("""["ASC","DESC"]""", Json(sent, "sortorder"));
        Assert.Equal("5", Json(sent, "limit"));
        Assert.Equal("""["hostid","host"]""", Json(sent, "output"));
    }

    [Fact]
    public async Task Include_and_a_select_that_reads_a_select_option_s_property_set_the_option()
    {
        JsonElement included = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.Status == ZabbixHostStatus.Enabled)
            .Include(h => h.HostGroups)
            .ToListAsync(Cancel));
        JsonElement selected = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Select(h => new { h.HostName, Groups = h.HostGroups!.Select(g => g.Name).ToList() })
            .ToListAsync(Cancel));

        Assert.Equal("\"extend\"", Json(included, "selectHostGroups"));
        Assert.Equal("\"extend\"", Json(selected, "selectHostGroups"));
        Assert.Equal("""["host"]""", Json(selected, "output"));
    }

    [Fact]
    public async Task Include_refuses_a_property_no_select_option_fills()
    {
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(new FakeZabbixApi()).WithToken("tok").Build();

        ArgumentException refused = Assert.Throws<ArgumentException>(() => zabbix.Hosts.AsQuery().Include(h => h.HostName));

        Assert.Contains("HostName", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_apm_attribute_filter_lowers_as_a_tag_filter_with_its_own_evaluation()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.ApmTraceGet, zabbix => zabbix.ApmTraces
            .Where(t => t.Timestamp >= s_monday && t.Timestamp < s_monday.AddHours(1))
            .Where(t => t.ResourceAttributes["service.name"] == "checkout" && t.SpanAttributes["http.route"].Exists())
            .ToListAsync(Cancel), new Version(8, 0, 0));

        Assert.Equal("""[{"key":"service.name","operator":1,"value":"checkout"}]""", Json(sent, "resource_attributes"));
        Assert.Equal("""[{"key":"http.route","operator":4,"value":""}]""", Json(sent, "span_attributes"));
        Assert.Equal("0", Json(sent, "resource_attributes_evaltype"));
    }

    [Fact]
    public async Task A_get_without_filter_or_search_queries_its_own_parameters()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.TrendGet, zabbix => zabbix.Trends
            .Where(t => t.ItemId.In(23296UL) && t.Clock >= s_monday)
            .Take(10)
            .ToListAsync(Cancel));

        Assert.Equal("""["23296"]""", Json(sent, "itemids"));
        Assert.Equal(Seconds(s_monday).ToString(System.Globalization.CultureInfo.InvariantCulture), Json(sent, "time_from").Trim('"'));
        Assert.Equal("(absent)", Json(sent, "filter"));
    }

    [Fact]
    public async Task Delete_on_a_query_reads_the_ids_and_deletes_them_in_one_call()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("""[{"hostid":"10"},{"hostid":"11"}]"""))
            .Reply(ZabbixApiMethod.HostDelete, JsonElement.Parse("""{"hostids":["10","11"]}"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyList<ZabbixHostId> deleted = await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).DeleteAsync(Cancel);

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11)], deleted);
        Assert.Equal("""["hostid"]""", Json(Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostGet).Parameters, "output"));
        Assert.Equal("""["10","11"]""", Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostDelete).Parameters.GetRawText());
    }

    [Fact]
    public async Task Update_on_a_query_sends_the_same_change_for_every_record_in_one_call()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.ItemGet, JsonElement.Parse("""[{"itemid":"7"},{"itemid":"8"}]"""))
            .Reply(ZabbixApiMethod.ItemUpdate, JsonElement.Parse("""{"itemids":["7","8"]}"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyList<ZabbixItemId> updated = await zabbix.Items
            .Where(i => i.HostId == 10084UL && i.Key.StartsWith("vfs.fs."))
            .UpdateAsync(i => i.Status = ZabbixItemStatus.Disabled, Cancel);

        Assert.Equal([new ZabbixItemId(7), new ZabbixItemId(8)], updated);
        Assert.Equal("""["itemid"]""", Json(Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.ItemGet).Parameters, "output"));
        Assert.Equal("""[{"itemid":"7","status":1},{"itemid":"8","status":1}]""", Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.ItemUpdate).Parameters.GetRawText());
    }

    [Fact]
    public async Task An_update_on_a_query_that_selects_nothing_sends_only_the_read()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("[]"));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        Assert.Empty(await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled, Cancel));
        Assert.DoesNotContain(api.Calls, call => call.Method == ZabbixApiMethod.HostUpdate);
        await Assert.ThrowsAsync<InvalidOperationException>(() => zabbix.Hosts.AsQuery().UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled, Cancel));
    }

    [Fact]
    public async Task Mass_add_on_a_host_query_links_the_same_groups_and_templates_to_every_host_in_one_call()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("""[{"hostid":"10"},{"hostid":"11"}]"""))
            .Reply(ZabbixApiMethod.HostMassAdd, JsonElement.Parse("""{"hostids":["10","11"]}"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyList<ZabbixHostId> added = await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("web-"))
            .MassAddAsync(r =>
            {
                r.Groups = [new ZabbixHostGroupId(4)];
                r.Templates = [new ZabbixTemplateId(10001)];
            }, Cancel);

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11)], added);
        Assert.Equal("""["hostid"]""", Json(Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostGet).Parameters, "output"));
        JsonElement sent = Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostMassAdd).Parameters;
        Assert.Equal("""[{"hostid":"10"},{"hostid":"11"}]""", Json(sent, "hosts"));
        Assert.Equal("""[{"groupid":"4"}]""", Json(sent, "groups"));
        Assert.Equal("""[{"templateid":"10001"}]""", Json(sent, "templates"));
    }

    [Fact]
    public async Task Mass_remove_on_a_template_query_sends_the_selected_ids()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.TemplateGet, JsonElement.Parse("""[{"templateid":"10001"}]"""))
            .Reply(ZabbixApiMethod.TemplateMassRemove, JsonElement.Parse("""{"templateids":["10001"]}"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        await zabbix.Templates.Where(t => t.VisibleName.StartsWith("Legacy "))
            .MassRemoveAsync(r => r.GroupIds = [new ZabbixTemplateGroupId(12)], Cancel);

        JsonElement sent = Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.TemplateMassRemove).Parameters;
        Assert.Equal("""["10001"]""", Json(sent, "templateids"));
        Assert.Equal("""["12"]""", Json(sent, "groupids"));
    }

    [Fact]
    public async Task Mass_add_on_a_host_group_query_adds_the_hosts_to_every_group()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.HostGroupGet, JsonElement.Parse("""[{"groupid":"4"},{"groupid":"5"}]"""))
            .Reply(ZabbixApiMethod.HostGroupMassAdd, JsonElement.Parse("""{"groupids":["4","5"]}"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        await zabbix.HostGroups.Where(g => g.Name.StartsWith("Linux"))
            .MassAddAsync(r => r.Hosts = [new ZabbixHostId(10)], Cancel);

        JsonElement sent = Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.HostGroupMassAdd).Parameters;
        Assert.Equal("""[{"groupid":"4"},{"groupid":"5"}]""", Json(sent, "groups"));
        Assert.Equal("""[{"hostid":"10"}]""", Json(sent, "hosts"));
    }

    [Fact]
    public async Task A_mass_action_that_names_nothing_to_add_or_selects_nothing_sends_no_change()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGroupGet, JsonElement.Parse("[]"));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        await Assert.ThrowsAsync<ArgumentException>(() => zabbix.HostGroups.Where(g => g.Name.StartsWith("Linux")).MassRemoveAsync(_ => { }, Cancel));
        Assert.Empty(api.Calls);
        Assert.Empty(await zabbix.HostGroups.Where(g => g.Name.StartsWith("Linux")).MassRemoveAsync(r => r.HostIds = [new ZabbixHostId(10)], Cancel));
        Assert.DoesNotContain(api.Calls, call => call.Method == ZabbixApiMethod.HostGroupMassRemove);
        await Assert.ThrowsAsync<InvalidOperationException>(() => zabbix.Hosts.AsQuery().MassRemoveAsync(r => r.GroupIds = [new ZabbixHostGroupId(4)], Cancel));
    }

    private static FakeZabbixApi ThreeHosts(string? refused = null) => new FakeZabbixApi()
        .Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("""[{"hostid":"10"},{"hostid":"11"},{"hostid":"12"}]"""))
        .Reply(ZabbixApiMethod.HostDelete, parameters => parameters.GetRawText().Contains(refused ?? "none", StringComparison.Ordinal)
            ? throw new InvalidOperationException("refused")
            : JsonElement.Parse("{\"hostids\":" + parameters.GetRawText() + "}"));

    [Fact]
    public async Task A_query_with_a_batch_size_acts_on_its_records_in_that_many_calls()
    {
        FakeZabbixApi api = ThreeHosts();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyList<ZabbixHostId> deleted = await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).WithBatchSize(1).DeleteAsync(Cancel);

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11), new ZabbixHostId(12)], deleted);
        Assert.Equal(["""["10"]""", """["11"]""", """["12"]"""], api.Calls.Where(call => call.Method == ZabbixApiMethod.HostDelete).Select(call => call.Parameters.GetRawText()));
    }

    [Fact]
    public async Task Batches_in_parallel_answer_in_the_order_of_the_records()
    {
        FakeZabbixApi api = ThreeHosts();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").WithMaxDegreeOfParallelism(3).Build();

        IReadOnlyList<ZabbixHostId> deleted = await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).WithBatchSize(1).DeleteAsync(Cancel);

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11), new ZabbixHostId(12)], deleted);
        Assert.Equal(3, api.Calls.Count(call => call.Method == ZabbixApiMethod.HostDelete));
    }

    [Fact]
    public async Task A_batch_that_fails_stops_the_run_and_names_what_succeeded_failed_and_was_not_sent()
    {
        FakeZabbixApi api = ThreeHosts(refused: "11");
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        var failure = await Assert.ThrowsAsync<ZabbixBatchException<ZabbixHostId>>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).WithBatchSize(1).DeleteAsync(Cancel));

        Assert.Equal([new ZabbixHostId(10)], failure.Succeeded);
        Assert.Equal([new ZabbixHostId(11)], failure.Failed);
        Assert.Equal([new ZabbixHostId(12)], failure.NotSent);
        Assert.Equal([10UL], failure.Answered);
        Assert.Equal("host.delete", failure.Method);
        Assert.Single(failure.InnerExceptions);
        Assert.Equal(2, api.Calls.Count(call => call.Method == ZabbixApiMethod.HostDelete));
    }

    [Fact]
    public async Task The_continue_policy_sends_every_batch_and_still_throws_at_the_end()
    {
        FakeZabbixApi api = ThreeHosts(refused: "11");
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        var failure = await Assert.ThrowsAsync<ZabbixBatchException<ZabbixHostId>>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-"))
            .WithBatchOptions(o => { o.BatchSize = 1; o.FailurePolicy = ZabbixBatchFailurePolicy.Continue; }).DeleteAsync(Cancel));

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(12)], failure.Succeeded);
        Assert.Equal([new ZabbixHostId(11)], failure.Failed);
        Assert.Empty(failure.NotSent);
    }

    // Four hosts whose delete the server refuses while it carries host 11: as a missing object (no position named), or as
    // the validator does, naming 11's position in the call.
    private static FakeZabbixApi FourHosts(bool named = false) => new FakeZabbixApi()
        .Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("""[{"hostid":"10"},{"hostid":"11"},{"hostid":"12"},{"hostid":"13"}]"""))
        .Reply(ZabbixApiMethod.HostDelete, parameters =>
        {
            string[] ids = [.. parameters.EnumerateArray().Select(id => id.GetString()!)];
            int bad = Array.IndexOf(ids, "11");
            if (bad < 0) return JsonElement.Parse("{\"hostids\":" + parameters.GetRawText() + "}");
            throw named
                ? new ZabbixApiException(-32602, "Invalid params.", $"Invalid parameter \"/{bad + 1}\": an object is expected.", "host.delete")
                : new ZabbixApiException(-32500, "Application error.", "No permissions to referred object or it does not exist!", "host.delete");
        });

    private static string[] Deletes(FakeZabbixApi api) => [.. api.Calls.Where(call => call.Method == ZabbixApiMethod.HostDelete).Select(call => call.Parameters.GetRawText())];

    [Fact]
    public async Task Bisect_halves_a_refused_batch_down_to_the_object_the_server_refuses()
    {
        FakeZabbixApi api = FourHosts();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").WithBatchFailurePolicy(ZabbixBatchFailurePolicy.Bisect).Build();

        var failure = await Assert.ThrowsAsync<ZabbixBatchException<ZabbixHostId>>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).DeleteAsync(Cancel));

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(12), new ZabbixHostId(13)], failure.Succeeded);
        Assert.Equal([new ZabbixHostId(11)], failure.Failed);
        Assert.Equal([10UL, 12UL, 13UL], failure.Answered);
        Assert.Equal(ZabbixApiErrorKind.PermissionOrNotFound, Assert.IsType<ZabbixApiException>(Assert.Single(failure.Failures).Value).Kind);
        Assert.Equal(["""["10","11","12","13"]""", """["10","11"]""", """["10"]""", """["11"]""", """["12","13"]"""], Deletes(api));
    }

    [Fact]
    public async Task A_position_the_validator_names_fails_that_object_and_sends_the_rest_again_as_they_are()
    {
        FakeZabbixApi api = FourHosts(named: true);
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        var failure = await Assert.ThrowsAsync<ZabbixBatchException<ZabbixHostId>>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-"))
            .WithBatchFailurePolicy(ZabbixBatchFailurePolicy.Bisect).DeleteAsync(Cancel));

        Assert.Equal([new ZabbixHostId(11)], failure.Failed);
        Assert.Equal(["""["10","11","12","13"]""", """["10"]""", """["12","13"]"""], Deletes(api));
    }

    [Fact]
    public async Task Retry_individually_sends_each_object_of_a_refused_batch_on_its_own()
    {
        FakeZabbixApi api = FourHosts();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        var failure = await Assert.ThrowsAsync<ZabbixBatchException<ZabbixHostId>>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-"))
            .WithBatchFailurePolicy(ZabbixBatchFailurePolicy.RetryIndividually).DeleteAsync(Cancel));

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(12), new ZabbixHostId(13)], failure.Succeeded);
        Assert.Equal([new ZabbixHostId(11)], failure.Failed);
        Assert.Equal(["""["10","11","12","13"]""", """["10"]""", """["11"]""", """["12"]""", """["13"]"""], Deletes(api));
    }

    [Fact]
    public async Task A_failure_that_is_not_a_refusal_of_the_objects_is_never_sent_again()
    {
        FakeZabbixApi api = ThreeHosts(refused: "11");
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        var failure = await Assert.ThrowsAsync<ZabbixBatchException<ZabbixHostId>>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-"))
            .WithBatchFailurePolicy(ZabbixBatchFailurePolicy.Bisect).DeleteAsync(Cancel));

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11), new ZabbixHostId(12)], failure.Failed);
        Assert.Single(failure.InnerExceptions);
        Assert.Single(Deletes(api));
    }

    [Fact]
    public async Task The_stop_policy_never_splits_a_refused_batch()
    {
        FakeZabbixApi api = FourHosts();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        var failure = await Assert.ThrowsAsync<ZabbixBatchException<ZabbixHostId>>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).WithBatchSize(2).DeleteAsync(Cancel));

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11)], failure.Failed);
        Assert.Equal([new ZabbixHostId(12), new ZabbixHostId(13)], failure.NotSent);
        Assert.Single(Deletes(api));
    }

    [Fact]
    public async Task The_client_default_the_call_lambda_and_the_options_object_split_a_list_call_alike()
    {
        FakeZabbixApi api = ThreeHosts();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").WithBatchSize(2).Build();
        ZabbixHostId[] ids = [new(10), new(11), new(12)];

        await zabbix.Hosts.DeleteAsync(ids, Cancel);
        Assert.Equal(2, api.Calls.Count(call => call.Method == ZabbixApiMethod.HostDelete));
        await zabbix.Hosts.DeleteAsync(ids, o => o.BatchSize = 1, Cancel);
        Assert.Equal(5, api.Calls.Count(call => call.Method == ZabbixApiMethod.HostDelete));
        await zabbix.Hosts.DeleteAsync(ids, new ZabbixBatchOptions { BatchSize = 3 }, Cancel);
        Assert.Equal(6, api.Calls.Count(call => call.Method == ZabbixApiMethod.HostDelete));
    }

    [Fact]
    public async Task A_mass_action_in_batches_sends_the_same_change_for_each_batch_of_records()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("""[{"hostid":"10"},{"hostid":"11"}]"""))
            .Reply(ZabbixApiMethod.HostMassAdd, parameters => JsonElement.Parse("{\"hostids\":[" + parameters.GetProperty("hosts")[0].GetProperty("hostid").GetRawText() + "]}"));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyList<ZabbixHostId> added = await zabbix.Hosts.Where(h => h.VisibleName.StartsWith("web-")).WithBatchSize(1)
            .MassAddAsync(r => r.Groups = [new ZabbixHostGroupId(4)], Cancel);

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11)], added);
        Assert.Equal(["""[{"hostid":"10"}]""", """[{"hostid":"11"}]"""], api.Calls.Where(call => call.Method == ZabbixApiMethod.HostMassAdd).Select(call => Json(call.Parameters, "hosts")));
        Assert.All(api.Calls.Where(call => call.Method == ZabbixApiMethod.HostMassAdd), call => Assert.Equal("""[{"groupid":"4"}]""", Json(call.Parameters, "groups")));
    }

    [Fact]
    public async Task An_action_on_a_query_with_no_condition_is_refused_before_any_call()
    {
        var api = new FakeZabbixApi();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        await Assert.ThrowsAsync<InvalidOperationException>(() => zabbix.Hosts.AsQuery().DeleteAsync(Cancel));
        Assert.DoesNotContain(api.Calls, call => call.Method == ZabbixApiMethod.HostGet || call.Method == ZabbixApiMethod.HostDelete);
    }

    [Fact]
    public async Task Acknowledge_on_a_problem_query_acts_on_its_events()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.ProblemGet, JsonElement.Parse("""[{"eventid":"501"}]"""))
            .Reply(ZabbixApiMethod.EventAcknowledge, JsonElement.Parse("""{"eventids":["501"]}"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        await zabbix.Problems.Where(p => p.Tags["team"] == "web" && !p.Acknowledged)
            .AcknowledgeAsync(ZabbixEventActions.Acknowledge | ZabbixEventActions.Message, r => r.Message = "on it", Cancel);

        JsonElement sent = Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.EventAcknowledge).Parameters;
        Assert.Equal("""["501"]""", Json(sent, "eventids"));
        Assert.Equal("\"on it\"", Json(sent, "message"));
    }

    [Fact]
    public async Task Count_by_object_groups_event_counts_by_objectid()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.EventGet, JsonElement.Parse("""[{"objectid":"13","rowscount":"2"},{"objectid":"14","rowscount":"5"}]"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyDictionary<ulong, long> counts = await zabbix.Events.Where(e => e.Severity.In(ZabbixSeverity.High)).CountByObjectAsync(Cancel);

        Assert.Equal(5, counts[14]);
        JsonElement sent = Assert.Single(api.Calls).Parameters;
        Assert.Equal("""["objectid"]""", Json(sent, "groupBy"));
        Assert.Equal("true", Json(sent, "countOutput"));
    }

    [Fact]
    public async Task Count_asks_for_the_count_only()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.HostGet, async zabbix =>
            Assert.Equal(0, await zabbix.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled).CountAsync(Cancel)));

        Assert.Equal("true", Json(sent, "countOutput"));
    }

    [Fact]
    public async Task A_query_no_record_can_match_sends_nothing()
    {
        var api = new FakeZabbixApi();
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.Where(h => h.HostId == 1UL && h.HostId == 2UL).ToListAsync(Cancel);

        Assert.Empty(hosts);
        Assert.DoesNotContain(api.Calls, call => call.Method == ZabbixApiMethod.HostGet);
    }

    [Fact]
    public async Task Configure_reaches_what_the_query_does_not_model_and_runs_last()
    {
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(new FakeZabbixApi()).WithToken("tok").Build();

        Requests.ZabbixHostGetParameters? parameters = zabbix.Hosts
            .Where(h => h.Status == ZabbixHostStatus.Enabled)
            .Take(5)
            .Configure(p => p.Limit = 3)
            .ToParameters();

        Assert.Equal(3, parameters?.Limit);
    }

    [Fact]
    public async Task The_clients_mass_add_splits_its_records_into_batches_and_keeps_the_rest_of_the_request()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostMassAdd, call => JsonElement.Parse("""{"hostids":[""" + string.Join(',', call.GetProperty("hosts").EnumerateArray().Select(host => host.GetProperty("hostid").GetRawText())) + "]}"));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyList<ZabbixHostId> added = await zabbix.Hosts.MassAddAsync(new ZabbixHostMassAddRequest
        {
            Hosts = [new() { HostId = 10 }, new() { HostId = 11 }, new() { HostId = 12 }],
            Groups = [new() { GroupId = 4 }],
        }, o => o.BatchSize = 2, Cancel);

        Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11), new ZabbixHostId(12)], added);
        JsonElement[] sent = [.. api.Calls.Where(call => call.Method == ZabbixApiMethod.HostMassAdd).Select(call => call.Parameters)];
        Assert.Equal(["""[{"hostid":"10"},{"hostid":"11"}]""", """[{"hostid":"12"}]"""], sent.Select(call => Json(call, "hosts")));
        Assert.All(sent, call => Assert.Equal("""[{"groupid":"4"}]""", Json(call, "groups")));
    }

    [Fact]
    public async Task The_clients_acknowledge_splits_its_events_into_batches()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.EventAcknowledge, call => JsonElement.Parse("""{"eventids":""" + call.GetProperty("eventids").GetRawText() + "}"));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyList<ZabbixEventId> acknowledged = await zabbix.Events.AcknowledgeAsync(
            new ZabbixEventAcknowledgeRequest(ZabbixEventActions.Acknowledge, [new ZabbixEventId(1), new ZabbixEventId(2), new ZabbixEventId(3)]), o => o.BatchSize = 2, Cancel);

        Assert.Equal([new ZabbixEventId(1), new ZabbixEventId(2), new ZabbixEventId(3)], acknowledged);
        Assert.Equal(["""["1","2"]""", """["3"]"""], api.Calls.Where(call => call.Method == ZabbixApiMethod.EventAcknowledge).Select(call => Json(call.Parameters, "eventids")));
    }
}
