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

        Assert.Equal(Json(typed, "hostids"), Json(await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.HostId == 10084UL)
            .ToListAsync(Cancel)), "hostids"));
        Assert.Equal("""["10084"]""", Json(typed, "hostids"));
        Assert.Equal("""["10084","10085"]""", Json(number, "hostids"));
    }

    // A get reads its own ids from its *ids option, which every object has; template.get answers nothing to
    // filter.templateid (CTemplate.php 7.0:270), and history.get checks a user's rights to itemids alone without reading
    // every item (CHistory.php 7.0:127).
    [Fact]
    public async Task An_own_id_goes_to_the_gets_id_list_beside_the_other_conditions()
    {
        JsonElement host = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.HostId.In(1, 2) && h.Status == ZabbixHostStatus.Enabled)
            .ToListAsync(Cancel));
        JsonElement template = await SentAsync(ZabbixApiMethod.TemplateGet, zabbix => zabbix.Templates
            .Where(t => t.TemplateId == 10001)
            .ToListAsync(Cancel));
        JsonElement history = await SentAsync(ZabbixApiMethod.HistoryGet, zabbix => zabbix.History
            .Where(h => h.ItemId == 7)
            .ToListAsync(Cancel));

        Assert.Equal(("""["1","2"]""", """{"status":0}"""), (Json(host, "hostids"), Json(host, "filter")));
        Assert.Equal(("""["10001"]""", "(absent)"), (Json(template, "templateids"), Json(template, "filter")));
        Assert.Equal(("""["7"]""", "(absent)"), (Json(history, "itemids"), Json(history, "filter")));
    }

    [Fact]
    public async Task An_own_id_ored_with_another_field_stays_in_the_filter()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts
            .Where(h => h.HostId == 1 || h.HostName == "web-01")
            .ToListAsync(Cancel));

        Assert.Equal(("(absent)", "true"), (Json(sent, "hostids"), Json(sent, "searchByAny")));
        Assert.Contains("\"hostid\"", Json(sent, "filter"), StringComparison.Ordinal);
    }

    // event.get and problem.get default source and object to trigger events (CEvent.php 7.0:56), so the two are the get's
    // own parameters: a filter beside the default matches nothing.
    [Fact]
    public async Task An_events_source_and_object_replace_the_gets_defaults()
    {
        JsonElement events = await SentAsync(ZabbixApiMethod.EventGet, zabbix => zabbix.Events
            .Where(e => e.Source == ZabbixEventSource.Internal && e.ObjectType == ZabbixEventObject.Item)
            .ToListAsync(Cancel));
        JsonElement problems = await SentAsync(ZabbixApiMethod.ProblemGet, zabbix => zabbix.Problems
            .Where(p => p.Source == ZabbixEventSource.Internal)
            .ToListAsync(Cancel));

        Assert.Equal(("3", "4", "(absent)"), (Json(events, "source"), Json(events, "object"), Json(events, "filter")));
        Assert.Equal(("3", "(absent)"), (Json(problems, "source"), Json(problems, "filter")));
    }

    [Fact]
    public async Task Several_event_ids_go_to_the_id_list_and_a_range_to_its_bounds()
    {
        JsonElement listed = await SentAsync(ZabbixApiMethod.EventGet, zabbix => zabbix.Events
            .Where(e => e.EventId.In(5, 9) && e.EventId >= 4)
            .ToListAsync(Cancel));

        Assert.Equal(("""["5","9"]""", "4", "(absent)"), (Json(listed, "eventids"), Json(listed, "eventid_from").Trim('"'), Json(listed, "eventid_till")));
    }

    // One id is the list of one, so the server looks it up by its key; the two bounds stay for a range.
    [Fact]
    public async Task One_event_id_is_a_list_and_between_is_the_bounds()
    {
        JsonElement one = await SentAsync(ZabbixApiMethod.EventGet, zabbix => zabbix.Events.Where(e => e.EventId == 5).ToListAsync(Cancel));
        JsonElement strict = await SentAsync(ZabbixApiMethod.ProblemGet, zabbix => zabbix.Problems.Where(p => p.EventId > 5 && p.EventId < 9).ToListAsync(Cancel));
        JsonElement both = await SentAsync(ZabbixApiMethod.EventGet, zabbix => zabbix.Events.Where(e => e.EventId.Between(5, 9)).ToListAsync(Cancel));

        Assert.Equal(("""["5"]""", "(absent)", "(absent)"), (Json(one, "eventids"), Json(one, "eventid_from"), Json(one, "eventid_till")));
        Assert.Equal(("6", "8", "(absent)"), (Json(strict, "eventid_from").Trim('"'), Json(strict, "eventid_till").Trim('"'), Json(strict, "eventids")));
        Assert.Equal(("5", "9"), (Json(both, "eventid_from").Trim('"'), Json(both, "eventid_till").Trim('"')));
    }

    // The APM gets compare a duration in nanoseconds, so a bound below a second is sent as it is, not rounded to one.
    [Fact]
    public async Task A_duration_range_is_sent_in_nanoseconds()
    {
        DateTimeOffset from = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        JsonElement sent = await SentAsync(ZabbixApiMethod.ApmSpanGet, zabbix => zabbix.ApmSpans
            .Where(s => s.Timestamp >= from && s.Timestamp < from.AddHours(1) && s.Duration >= TimeSpan.FromMilliseconds(1.5) && s.Duration <= TimeSpan.FromSeconds(2))
            .ToListAsync(Cancel), new Version(8, 0, 0));

        Assert.Equal(("1500000", "2000000000"), (Json(sent, "min_duration").Trim('"'), Json(sent, "max_duration").Trim('"')));
    }

    [Fact]
    public async Task History_sorts_by_the_nanoseconds_after_the_clock()
    {
        JsonElement sent = await SentAsync(ZabbixApiMethod.HistoryGet, zabbix => zabbix.History
            .OrderByDescending(h => h.Clock).ThenByDescending(h => h.ClockNanoseconds)
            .ToListAsync(Cancel));

        Assert.Equal(("""["clock","ns"]""", """["DESC","DESC"]"""), (Json(sent, "sortfield"), Json(sent, "sortorder")));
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
    public async Task A_select_that_reads_an_item_s_host_name_asks_for_the_host_s_name()
    {
        // The name is the SDK's own member over the item's hosts, which item.get's output never returns.
        JsonElement named = await SentAsync(ZabbixApiMethod.ItemGet, zabbix => zabbix.Items
            .Select(i => new { i.HostName, i.Key })
            .ToListAsync(Cancel));
        JsonElement whole = await SentAsync(ZabbixApiMethod.ItemGet, zabbix => zabbix.Items.AsQuery()
            .Include(i => i.Hosts)
            .Select(i => i.HostName)
            .ToListAsync(Cancel));

        Assert.Equal("""["host"]""", Json(named, "selectHosts"));
        Assert.Equal("""["key_"]""", Json(named, "output"));
        Assert.Equal("\"extend\"", Json(whole, "selectHosts"));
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
    public async Task A_cancelled_run_names_what_succeeded_what_was_cut_and_what_was_not_sent()
    {
        // Each batch is a call the server commits on its own: after a cancellation at the second of three, the first
        // host is gone, and the caller is told so instead of being left to read the server back.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        FakeZabbixApi api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("""[{"hostid":"10"},{"hostid":"11"},{"hostid":"12"}]"""))
            .Reply(ZabbixApiMethod.HostDelete, parameters =>
            {
                if (!parameters.GetRawText().Contains("11", StringComparison.Ordinal)) return JsonElement.Parse("{\"hostids\":" + parameters.GetRawText() + "}");
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            });
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        var canceled = await Assert.ThrowsAsync<ZabbixBatchCanceledException<ZabbixHostId>>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).WithBatchSize(1).DeleteAsync(stop.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(canceled);
        Assert.Equal(stop.Token, canceled.CancellationToken);
        Assert.Equal([new ZabbixHostId(10)], canceled.Succeeded);
        Assert.Equal([10UL], canceled.Answered);
        Assert.Equal([new ZabbixHostId(11)], canceled.Unconfirmed);
        Assert.Equal([new ZabbixHostId(12)], canceled.NotSent);
        Assert.Empty(canceled.Failed);
        Assert.Equal("host.delete", canceled.Method);
        Assert.Equal(2, api.Calls.Count(call => call.Method == ZabbixApiMethod.HostDelete));
    }

    // A refused batch is a transaction that changed nothing, and its parts go again one after another: a cancellation
    // inside the first of them leaves only that call in doubt.
    [Theory]
    [InlineData(ZabbixBatchFailurePolicy.Bisect)]
    [InlineData(ZabbixBatchFailurePolicy.RetryIndividually)]
    public async Task A_run_cancelled_inside_a_refused_batch_s_first_retry_names_the_refused_object_as_failed_and_the_rest_as_not_sent(ZabbixBatchFailurePolicy policy)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var sent = new List<int[]>();
        var refusal = new ZabbixApiException(-32602, "Invalid params.", "Invalid parameter \"/3/name\": cannot be empty.", "host.create");

        var canceled = await Assert.ThrowsAsync<ZabbixBatchCanceledException<int>>(() => ZabbixBatches.RunAsync<int, ulong>(
            "host.create", [1, 2, 3, 4, 5, 6, 7], new ZabbixBatchOptions { BatchSize = 5, FailurePolicy = policy },
            async (items, _) =>
            {
                sent.Add([.. items]);
                if (items.Count == 5) throw refusal;                         // the validator names the third object
                await stop.CancelAsync();                                    // inside the first retry: 1 and 2
                throw new OperationCanceledException(stop.Token);
            }, stop.Token));

        Assert.Equal([[1, 2, 3, 4, 5], [1, 2]], sent);
        Assert.Equal([1, 2], canceled.Unconfirmed);                          // the one call the cancellation cut
        Assert.Equal(3, Assert.Single(canceled.Failures).Key);               // refused, and the refusal changed nothing
        Assert.Same(refusal, canceled.Failures[0].Value);
        Assert.Equal([4, 5, 6, 7], canceled.NotSent);                        // the second retry, and the batch that never started
        Assert.Empty(canceled.Succeeded);
    }

    [Fact]
    public async Task A_run_cancelled_deep_in_a_bisection_keeps_the_halves_that_answered_and_those_never_sent_apart()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var refusal = new ZabbixApiException(-32500, "Application error.", "No permissions to referred object or it does not exist!", "host.delete");

        var progress = new ZabbixBatchProgress();
        var canceled = await Assert.ThrowsAsync<ZabbixBatchCanceledException<int>>(() => ZabbixBatches.RunAsync<int, ulong>(
            "host.delete", [1, 2, 3, 4, 5], new ZabbixBatchOptions(progress) { FailurePolicy = ZabbixBatchFailurePolicy.Bisect },
            async (items, _) =>
            {
                if (items.Count > 1) throw refusal;                          // 1..5, then 1..2
                if (items[0] == 1) return [1UL];
                await stop.CancelAsync();                                    // the call of 2
                throw new OperationCanceledException(stop.Token);
            }, stop.Token));

        Assert.Equal([1], canceled.Succeeded);
        Assert.Equal([1UL], canceled.Answered);
        Assert.Equal([2], canceled.Unconfirmed);
        Assert.Equal([3, 4, 5], canceled.NotSent);
        Assert.Empty(canceled.Failures);
        Assert.Equal((1L, 0L, 1L), (progress.Succeeded, progress.Failed, progress.Unconfirmed));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public async Task List_progress_counts_the_settled_objects_with_or_without_splitting(int? size)
    {
        var progress = new ZabbixBatchProgress();
        var options = new ZabbixBatchOptions(progress) { BatchSize = size, MaxDegreeOfParallelism = 4 };
        IReadOnlyList<int> result = await ZabbixBatches.RunAsync<int, int>("host.delete", [1, 2, 3, 4], options,
            (items, _) => Task.FromResult(items), Cancel);
        Assert.Equal([1, 2, 3, 4], result);
        Assert.Equal((4L, 0L, 0L), (progress.Succeeded, progress.Failed, progress.Unconfirmed));
    }

    [Fact]
    public async Task An_unsplit_timeout_is_reported_without_wrapping_or_retrying_it()
    {
        var progress = new ZabbixBatchProgress();
        var timeout = new TimeoutException();
        TimeoutException failure = await Assert.ThrowsAsync<TimeoutException>(() =>
            ZabbixBatches.RunAsync<int, int>("host.delete", [1, 2], new ZabbixBatchOptions(progress), (_, _) => throw timeout, Cancel));
        Assert.Same(timeout, failure);
        Assert.Equal((0L, 0L, 2L), (progress.Succeeded, progress.Failed, progress.Unconfirmed));
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, 2, 0)]
    [InlineData(HttpRequestError.NameResolutionError, 2, 0)]
    [InlineData(HttpRequestError.SecureConnectionError, 2, 0)]
    [InlineData(HttpRequestError.ResponseEnded, 0, 2)]
    [InlineData(HttpRequestError.Unknown, 0, 2)]
    public async Task A_request_that_never_left_failed_and_one_that_may_have_arrived_is_unconfirmed(HttpRequestError error, int failed, int unconfirmed)
    {
        var progress = new ZabbixBatchProgress();
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            ZabbixBatches.RunAsync<int, int>("host.delete", [1, 2], new ZabbixBatchOptions(progress), (_, _) => throw new HttpRequestException(error), Cancel));
        Assert.Equal((0L, (long)failed, (long)unconfirmed), (progress.Succeeded, progress.Failed, progress.Unconfirmed));
    }

    [Fact]
    public async Task A_run_cancelled_before_its_first_batch_sent_nothing_and_says_so()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        FakeZabbixApi api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.HostGet, _ =>
            {
                stop.Cancel();                                           // the records are read; the run's first batch never starts
                return JsonElement.Parse("""[{"hostid":"10"},{"hostid":"11"}]""");
            })
            .Reply(ZabbixApiMethod.HostDelete, parameters => JsonElement.Parse("{\"hostids\":" + parameters.GetRawText() + "}"));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        OperationCanceledException canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).WithBatchSize(1).DeleteAsync(stop.Token));

        Assert.DoesNotContain(api.Calls, call => call.Method == ZabbixApiMethod.HostDelete);
        if (canceled is ZabbixBatchCanceledException<ZabbixHostId> run)
        {
            Assert.Empty(run.Succeeded);
            Assert.Empty(run.Unconfirmed);
            Assert.Equal([new ZabbixHostId(10), new ZabbixHostId(11)], run.NotSent);
        }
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
    public async Task Acknowledge_with_a_message_sends_both_actions()
    {
        var api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.EventGet, JsonElement.Parse("""[{"eventid":"501"}]"""))
            .Reply(ZabbixApiMethod.EventAcknowledge, JsonElement.Parse("""{"eventids":["501"]}"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        await zabbix.Events.Where(e => e.Tags["team"] == "web").AcknowledgeAsync("on it", Cancel);
        await Assert.ThrowsAsync<ArgumentException>(() => zabbix.Events.Where(e => e.Tags["team"] == "web").AcknowledgeAsync(" ", Cancel));

        JsonElement sent = Assert.Single(api.Calls, call => call.Method == ZabbixApiMethod.EventAcknowledge).Parameters;
        Assert.Equal(((int)(ZabbixEventActions.Acknowledge | ZabbixEventActions.Message)).ToString(System.Globalization.CultureInfo.InvariantCulture), Json(sent, "action").Trim('"'));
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

    private static FakeZabbixApi Hosts(string count, string records) => new FakeZabbixApi()
        .Reply(ZabbixApiMethod.HostGet, parameters => JsonElement.Parse(parameters.TryGetProperty("countOutput", out _) ? count : records));

    [Fact]
    public async Task Count_after_take_is_at_most_what_take_reads()
    {
        // Zabbix counts every match whatever limit a count carries, so the count is held to the limit here: the count of
        // a query is the count of the list it reads, as in LINQ.
        FakeZabbixApi api = Hosts("\"4812\"", "[]");
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        Assert.Equal(10, await zabbix.Hosts.Take(10).CountAsync(Cancel));
        Assert.Equal(4812, await zabbix.Hosts.Take(5000).CountAsync(Cancel));
        Assert.Equal(4812, await zabbix.Hosts.CountAsync(Cancel));
        Assert.Equal(10, await zabbix.Hosts.Take(10).Select(h => h.HostName).CountAsync(Cancel));
        Assert.Equal(7, await zabbix.Hosts.Select(h => h.HostName).Take(7).CountAsync(Cancel));
        Assert.All(api.Calls, call => Assert.Equal("true", Json(call.Parameters, "countOutput")));
    }

    [Fact]
    public async Task A_projection_has_the_terminal_methods_of_its_query()
    {
        FakeZabbixApi api = Hosts("\"2\"", """[{"hostid":"10","host":"web-01"},{"hostid":"11","host":"web-02"}]""");
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();
        var names = zabbix.Hosts.Select(h => h.HostName);

        Assert.Equal("web-01", await names.FirstAsync(Cancel));
        Assert.Equal("1", Json(api.Calls[^1].Parameters, "limit"));
        Assert.True(await names.AnyAsync(Cancel));
        Assert.Equal("1", Json(api.Calls[^1].Parameters, "limit"));
        Assert.Equal(2, await names.CountAsync(Cancel));
        InvalidOperationException two = await Assert.ThrowsAsync<InvalidOperationException>(() => names.SingleAsync(Cancel));
        Assert.Equal("2", Json(api.Calls[^1].Parameters, "limit"));
        Assert.Contains("More than one", two.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => names.SingleOrDefaultAsync(Cancel));
    }

    [Fact]
    public async Task A_projection_s_first_and_single_tell_no_record_from_a_record_shaped_to_null()
    {
        FakeZabbixApi none = Hosts("\"0\"", "[]");
        FakeZabbixApi one = Hosts("\"1\"", """[{"hostid":"10"}]""");
        await using ZabbixClient empty = ZabbixClient.CreateBuilder().UseFakeApi(none).WithToken("tok").Build();
        await using ZabbixClient single = ZabbixClient.CreateBuilder().UseFakeApi(one).WithToken("tok").Build();

        await Assert.ThrowsAsync<InvalidOperationException>(() => empty.Hosts.Select(h => h.Description).FirstAsync(Cancel));
        await Assert.ThrowsAsync<InvalidOperationException>(() => empty.Hosts.Select(h => h.Description).SingleAsync(Cancel));
        Assert.Null(await empty.Hosts.Select(h => h.Description).SingleOrDefaultAsync(Cancel));
        Assert.False(await empty.Hosts.Select(h => h.Description).AnyAsync(Cancel));
        Assert.Null(await single.Hosts.Select(h => h.Description).FirstAsync(Cancel));      // a record, whose description the reply left out
        Assert.Null(await single.Hosts.Select(h => h.Description).SingleAsync(Cancel));
        Assert.True(await single.Hosts.Select(h => h.Description).AnyAsync(Cancel));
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

    [Fact]
    public async Task A_predicate_overload_sends_what_where_then_the_terminal_sends()
    {
        JsonElement first = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.AsQuery().FirstOrDefaultAsync(h => h.HostName == "web-01", Cancel));
        JsonElement any = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.AsQuery().AnyAsync(h => h.HostName == "web-01", Cancel));
        JsonElement count = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled).CountAsync(h => h.HostName == "web-01", Cancel));

        Assert.Equal("""{"host":"web-01"}""", Json(first, "filter"));
        Assert.Equal("1", Json(first, "limit"));
        Assert.Equal("""{"host":"web-01"}""", Json(any, "filter"));
        Assert.Equal("""{"status":0,"host":"web-01"}""", Json(count, "filter"));
        Assert.Equal("true", Json(count, "countOutput"));
    }

    [Fact]
    public async Task To_dictionary_and_hash_set_hold_what_the_get_answered()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("""[{"hostid":"10","host":"web-01"},{"hostid":"11","host":"web-02"}]"""));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();

        IReadOnlyDictionary<ZabbixHostId, ZabbixHost> hosts = await zabbix.Hosts.AsQuery().ToDictionaryAsync(h => h.HostId!.Value, Cancel);
        var names = await zabbix.Hosts.AsQuery().ToDictionaryAsync(h => h.HostId!.Value, h => h.HostName, Cancel);
        var shaped = await zabbix.Hosts.AsQuery().Select(h => h.HostName).ToHashSetAsync(StringComparer.OrdinalIgnoreCase, Cancel);

        Assert.Equal(2, hosts.Count);
        Assert.Equal("web-02", names[new ZabbixHostId(11)]);
        Assert.True(shaped.SetEquals(["WEB-01", "web-02"]));
    }

    [Fact]
    public async Task In_takes_values_an_array_and_a_sequence_alike()
    {
        ZabbixHostId[] array = [new(1), new(2)];
        JsonElement values = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.Where(h => h.HostId.In(new ZabbixHostId(1), new ZabbixHostId(2))).ToListAsync(Cancel));
        JsonElement fromArray = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.Where(h => h.HostId.In(array)).ToListAsync(Cancel));
        JsonElement fromSequence = await SentAsync(ZabbixApiMethod.HostGet, zabbix => zabbix.Hosts.Where(h => h.HostId.In(array.Where(_ => true))).ToListAsync(Cancel));

        Assert.Equal(Json(values, "filter"), Json(fromArray, "filter"));
        Assert.Equal(Json(values, "filter"), Json(fromSequence, "filter"));
    }
}
