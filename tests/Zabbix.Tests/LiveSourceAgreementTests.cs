// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// What the frontend's PHP does, held against each lab server: a switch the server reads as there or not, a last value
/// older than the history period, an event that is not a trigger's, and a tag filter without its tag. Each first sends
/// the request the SDK used to send, raw, and checks the server answers it the way that made the SDK wrong; then the
/// typed call, which must answer what its caller meant. And every select option's field list, field by field, against the
/// list the SDK checks before it sends.
/// </summary>
public sealed class LiveSourceAgreementTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_switch_set_to_false_means_false_on_every_version(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "src-flag");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "src-flag", [("zbxtest.trap", ZabbixItemValueType.Float)], r => r with { Status = ZabbixHostStatus.Disabled });
        string trigger = (await scope.Server.RpcAsync("trigger.create", new { description = "{HOST.HOST} is loaded", expression = $"last(/{host.Host}/zbxtest.trap)>0" })).Id("triggerids");
        ulong triggerId = ulong.Parse(trigger, CultureInfo.InvariantCulture);

        // the server reads false as "on": a disabled host is left out, and the trigger's name is expanded
        JsonElement raw = await scope.Server.RpcAsync("host.get", new { hostids = new[] { host.HostId }, monitored_hosts = false, output = new[] { "hostid" } });
        JsonElement rawTrigger = await scope.Server.RpcAsync("trigger.get", new { triggerids = new[] { trigger }, expandDescription = false, output = new[] { "description" } });
        Assert.Equal(0, raw.GetArrayLength());
        Assert.Equal(host.Host + " is loaded", rawTrigger[0].GetProperty("description").GetString());

        IReadOnlyList<ZabbixHost> off = await scope.Server.Hosts.ListAsync(q => { q.HostIds = [host.HostId]; q.MonitoredHosts = false; }, Cancel);
        IReadOnlyList<ZabbixHost> on = await scope.Server.Hosts.ListAsync(q => { q.HostIds = [host.HostId]; q.MonitoredHosts = true; }, Cancel);
        IReadOnlyList<ZabbixTrigger> plain = await scope.Server.Triggers.ListAsync(q => { q.TriggerIds = [triggerId]; q.ExpandDescription = false; }, Cancel);
        IReadOnlyList<ZabbixTrigger> expanded = await scope.Server.Triggers.ListAsync(q => { q.TriggerIds = [triggerId]; q.ExpandDescription = true; }, Cancel);

        Assert.Single(off);
        Assert.Empty(on);
        Assert.Equal("{HOST.HOST} is loaded", plain.Single().Name);
        Assert.Equal(host.Host + " is loaded", expanded.Single().Name);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_last_value_older_than_the_history_period_is_still_the_last_value(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "src-last");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "src-last", [("zbxtest.daily", ZabbixItemValueType.Float)]);
        // ten days: past the frontend's history period, whose longest setting is a week
        long clock = DateTimeOffset.UtcNow.AddDays(-10).ToUnixTimeSeconds();
        await LiveApi.EventuallyAsync(async () =>
        {
            // until the server's configuration cache knows the item, the push answers a row with an error
            JsonElement pushed = await scope.Server.RpcAsync("history.push", new[] { new { itemid = host["zbxtest.daily"].ItemId.ToString(CultureInfo.InvariantCulture), clock, ns = 0, value = "8.5" } });
            return pushed.TryGetProperty("data", out JsonElement rows) && rows.EnumerateArray().Any(row => row.TryGetProperty("error", out _)) ? null : "pushed";
        }, "history.push to take the value");
        await LiveApi.EventuallyAsync(async () => (await scope.Server.RpcAsync("history.get", new { history = 0, itemids = new[] { host["zbxtest.daily"].ItemId } })).GetArrayLength() > 0 ? "stored" : null, "the value in history");

        // item.get reads the history period only: it answers no last value
        JsonElement raw = await scope.Server.RpcAsync("item.get", new { itemids = new[] { host["zbxtest.daily"].ItemId }, output = new[] { "lastclock" } });
        Assert.Equal("0", raw[0].GetProperty("lastclock").GetString());

        ZabbixValue? last = await scope.Server.Hosts.ByName(host.Host).Items.ByKey("zbxtest.daily").FindLastAsync(Cancel);

        Assert.NotNull(last);
        Assert.Equal(8.5, double.Parse(last.Value, CultureInfo.InvariantCulture));
        Assert.Equal(clock, last.Instant.Seconds);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_internal_event_is_found_by_its_id(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "src-event");
        // internal events are raised only while an internal action is enabled
        string action = (await scope.Server.RpcAsync("action.create", new
        {
            name = scope.Name("internal"),
            eventsource = 3,
            status = 0,
            operations = new[] { new { operationtype = 0, opmessage = new { default_msg = 1 }, opmessage_grp = new[] { new { usrgrpid = "7" } } } },
        })).Id("actionids");
        scope.Delete("action", action);
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "src-event", [("zbxtest.number", ZabbixItemValueType.Float)]);
        string itemId = host["zbxtest.number"].ItemId.ToString(CultureInfo.InvariantCulture);
        // Text in a number item makes it unsupported, and the server raises the item's internal event on that change of state
        // only if its configuration cache holds an enabled internal action then. One sync of that cache hands the trapper the
        // item before it reads the action, so the first text can make the item unsupported with no event, and the same text
        // again is no change. Each attempt sends a number first, so the text is a new change every time; the number's own
        // change can raise a recovery event, so the loop asks for the problem.
        string eventId = await LiveApi.EventuallyAsync(async () =>
        {
            try { await scope.Server.RpcAsync("history.push", new[] { new { itemid = itemId, value = "1" }, new { itemid = itemId, value = "not a number" } }); }
            catch (ZabbixApiException) { return null; }
            JsonElement events = await scope.Server.RpcAsync("event.get", new { source = 3, @object = 4, objectids = new[] { itemId }, value = 1, output = new[] { "eventid" } });
            return events.GetArrayLength() > 0 ? events[0].GetProperty("eventid").GetString() : null;
        }, "the item's internal event");
        ulong id = ulong.Parse(eventId, CultureInfo.InvariantCulture);

        // by id alone the server reads trigger events only
        JsonElement raw = await scope.Server.RpcAsync("event.get", new { eventids = new[] { eventId }, output = new[] { "eventid" } });
        Assert.Equal(0, raw.GetArrayLength());

        ZabbixEvent? found = await scope.Server.Events.FindAsync(id, Cancel);
        ZabbixEvent? known = await scope.Server.Events.FindAsync(id, ZabbixEventSource.Internal, ZabbixEventObject.Item, Cancel);

        Assert.Equal(id, found?.EventId);
        Assert.Equal(id, known?.EventId);
        Assert.True(await scope.Server.Events.ById(id).ExistsAsync(Cancel));

        // a query by the source replaces the get's default; the same source as a filter beside it answers nothing
        ulong item = ulong.Parse(itemId, CultureInfo.InvariantCulture);
        IReadOnlyList<ZabbixEvent> bySource = await scope.Server.Events
            .Where(e => e.Source == ZabbixEventSource.Internal && e.ObjectType == ZabbixEventObject.Item && e.ObjectId == item && e.EventId.In(id))
            .ToListAsync(Cancel);
        JsonElement filtered = await scope.Server.RpcAsync("event.get", new { filter = new { source = 3, @object = 4, objectid = itemId }, output = new[] { "eventid" } });

        Assert.Equal(id, Assert.Single(bySource).EventId);
        Assert.Equal(0, filtered.GetArrayLength());
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_tag_filter_without_its_tag_is_refused_by_every_server_and_the_type_cannot_build_one(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "src-tag");

        foreach (string method in (string[])["event.get", "problem.get", "service.get"])
        {
            ZabbixApiException refused = await Assert.ThrowsAsync<ZabbixApiException>(() => scope.Server.RpcAsync(method, new { tags = new[] { new { value = "x" } }, limit = 1 }));
            Assert.Contains("tag", refused.Message, StringComparison.Ordinal);
        }

        IReadOnlyList<ZabbixProblem> problems = await scope.Server.Problems.ListAsync(q => { q.Tags = [new ZabbixTagFilter(scope.Name("tag"))]; q.Limit = 1; }, Cancel);
        IReadOnlyList<ZabbixEvent> events = await scope.Server.Events.ListAsync(q => { q.Tags = [new ZabbixTagFilter(scope.Name("tag")) { Value = "x" }]; q.Limit = 1; }, Cancel);

        Assert.Empty(problems);
        Assert.Empty(events);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task Every_field_a_select_lists_is_taken_alone_and_one_outside_the_list_is_refused(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "src-select");
        Version server = Version.Parse(version);
        using JsonDocument model = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Repository.Root, "schema", "zabbix-api.json"), Cancel));
        var failures = new List<string>();
        int options = 0;
        foreach (JsonElement type in model.RootElement.GetProperty("types").EnumerateArray())
        {
            if (type.GetProperty("role").GetString() != "get" || !type.TryGetProperty("method", out JsonElement api)) continue;
            ZabbixApiMethod method = ZabbixApiMethod.Parse(api.GetString()!);
            if (!ZabbixApiMethods.Supports(method, server)) continue;
            foreach (JsonElement field in type.GetProperty("fields").EnumerateArray())
            {
                string option = field.GetProperty("wire").GetString()!;
                if (!ZabbixApiMethods.SupportsField(method, option, server) || !ZabbixApiMethods.TryGetOutputFields(method, option, server, out IReadOnlyList<string>? listed)) continue;
                // a get the server refuses for a reason of its own (a store the lab has not configured) says nothing about the
                // option; a failed exchange is not such a refusal, and the sweep goes on to report it
                if (await RefusalAsync(scope, method, option, "extend") is { } own && !own.StartsWith("HTTP ", StringComparison.Ordinal)) continue;
                options++;
                foreach (string name in listed)
                {
                    if (await RefusalAsync(scope, method, option, new[] { name }) is { } refusal) failures.Add($"{method} {option} {name}: {refusal}");
                }
                // "value must be one of …", or "value must be "groupid"" where the list has one field (hostprototype.get's
                // selectGroupLinks); 7.0 names a deprecated alias by the option it stands for (select_alerts as selectAlerts)
                string? outside = await RefusalAsync(scope, method, option, new[] { "zbx_no_such_field" });
                if (outside is null || !outside.Contains("/1\": value must be ", StringComparison.Ordinal)) failures.Add($"{method} {option}: a field outside the list was answered with {outside ?? "a result"}");
            }
        }

        Assert.True(options > 50, $"only {options} select options were checked");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    // The server's refusal of one get that sets only the select option and a limit of one row, or null when it answers.
    // The server checks the option's fields before it reads a row, so the limit changes nothing the sweep holds; without it,
    // 8.0's item.get reads every item of every template, over 10,000 with each select, and passes PHP's 128 MB memory
    // limit: an empty HTTP 500 whose retries open the client's circuit for every call after it.
    private static async Task<string?> RefusalAsync(LiveScope scope, ZabbixApiMethod method, string option, object value)
    {
        try
        {
            await scope.Server.RpcAsync(method.ToString(), new Dictionary<string, object> { [option] = value, ["limit"] = 1 });
            return null;
        }
        catch (ZabbixApiException refused)
        {
            return refused.Message + " " + refused.Detail;
        }
        catch (HttpRequestException failed)
        {
            return "HTTP " + failed.StatusCode;
        }
    }
}
