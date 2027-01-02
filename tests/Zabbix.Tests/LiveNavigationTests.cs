// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// ADR 0018, sections 5 and 6, against each lab server: templates, users and proxy groups open by name, a read template and
/// host group link a host through the requests' constructors, and <c>EnumerateAsync</c> reads the audit log, which holds
/// more rows than one page, as one count says it has.
/// </summary>
public sealed class LiveNavigationTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_item_by_id_and_by_scoped_key_read_the_same_item_and_empty_history(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "resource");
        const string key = "lookup.probe";
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "web", [(key, ZabbixItemValueType.Unsigned)]);
        ZabbixItemId id = host[key].ItemId;
        ZabbixItemResource direct = scope.Server.Items.ById(id);
        ZabbixHostItemResource scoped = scope.Server.HostGroups.ById(host.GroupId).Hosts.ByName(host.Host).Items.ByKey(key);

        ZabbixHost projected = await scope.Server.Hosts.GetAsync(host.HostId, p => p.SelectItems = ZabbixOutput.Extend, Cancel);
        Assert.Equal(id, Assert.Single(projected.Items!).ItemId);
        Assert.Equal(id, (await scoped.GetAsync(Cancel)).ItemId);
        Assert.Equal(id, (await direct.GetAsync(Cancel)).ItemId);
        Assert.True(await direct.ExistsAsync(Cancel));
        Assert.Null(await direct.FindLastAsync(Cancel));
        Assert.Empty(await direct.EnumerateHistoryAsync(DateTimeOffset.UtcNow.AddHours(-1), null, Cancel).ToListAsync(Cancel));
        ZabbixNotFoundException missing = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => direct.GetLastAsync(Cancel));
        Assert.Equal(id.Value, missing.Id);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_template_and_a_user_read_by_name_and_a_missing_name_does_not_exist(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "named");

        ZabbixTemplate template = await scope.Server.Templates.ByName("Linux by Zabbix agent").GetAsync(Cancel);
        ZabbixUser admin = await scope.Server.Users.ByName("Admin").GetAsync(Cancel);

        Assert.Equal(template.TemplateId, (await scope.Server.Templates.GetByNameAsync("Linux by Zabbix agent", Cancel)).TemplateId);
        Assert.Equal(admin.UserId, (await scope.Server.Users.GetByNameAsync("Admin", Cancel)).UserId);
        Assert.Null(await scope.Server.Templates.FindByNameAsync(scope.Name("none"), Cancel));
        Assert.Equal("Linux by Zabbix agent", template.HostName);
        Assert.NotNull(template.TemplateId);
        Assert.Equal("Admin", admin.UserName);
        Assert.False(await scope.Server.Templates.ByName(scope.Name("none")).ExistsAsync(Cancel));
        await Assert.ThrowsAsync<ZabbixNotFoundException>(() => scope.Server.Proxies.ByName(scope.Name("none")).GetAsync(Cancel));
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_proxy_group_by_name_is_changed_and_deleted_by_its_name(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "named-pg");
        string name = scope.Name("pg");
        var id = await scope.Server.ProxyGroups.CreateAsync(name, Cancel);
        scope.Defer(async () =>
        {
            if (await scope.Server.ProxyGroups.ById(id).ExistsAsync(Cancel)) await scope.Server.ProxyGroups.DeleteAsync(id, Cancel);
        });

        await scope.Server.ProxyGroups.ByName(name).UpdateAsync(g => g.Description = "by name", Cancel);
        Assert.Equal("by name", (await scope.Server.ProxyGroups.ById(id).GetAsync(Cancel)).Description);

        await scope.Server.ProxyGroups.ByName(name).DeleteAsync(Cancel);
        Assert.False(await scope.Server.ProxyGroups.ById(id).ExistsAsync(Cancel));
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_host_links_a_template_and_a_group_as_they_were_read(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "named-link");
        var groupId = await scope.Server.HostGroups.CreateAsync(scope.Name("group"), Cancel);
        scope.Delete("hostgroup", [groupId]);
        ZabbixHostGroup group = Assert.Single(await scope.Server.HostGroups.ListAsync(q => q.GroupIds = [groupId], Cancel));
        // its items are active checks, so a host without an agent interface takes it
        ZabbixTemplate template = await scope.Server.Templates.ByName("Linux by Zabbix agent active").GetAsync(Cancel);

        var hostId = await scope.Server.Hosts.CreateAsync(new ZabbixHostCreateRequest(scope.Name("host"), [new(group)]) { Templates = [new(template)] }, Cancel);
        scope.Delete("host", [hostId]);

        ZabbixHost host = await scope.Server.Hosts.GetAsync(hostId, Cancel);
        Assert.Equal(scope.Name("host"), host.HostName);
        Assert.Equal(hostId, (await scope.Server.Hosts.GetByNameAsync(host.HostName!, Cancel)).HostId);
        Assert.Equal(hostId, (await scope.Server.HostGroups.ById(group.GroupId!.Value).Hosts.ByName(host.HostName!).GetAsync(Cancel)).HostId);
        Assert.Contains(await scope.Server.Templates.ListAsync(q => q.HostIds = [hostId], Cancel), linked => linked.TemplateId == template.TemplateId);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task The_audit_log_enumerates_past_one_page_as_its_count_says(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "enumerate");
        // a bound in the past, so rows written while the test reads don't move the count
        DateTimeOffset till = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds());
        long count = await scope.Server.AuditLogs.CountAsync(q => q.TimeTo = till, Cancel);
        Assert.SkipWhen(count <= 5_000, $"the audit log holds {count} rows, not more than one page");

        List<ZabbixAuditLogEntry> rows = [];
        await foreach (ZabbixAuditLogEntry row in scope.Server.AuditLogs.EnumerateAsync(q => q.TimeTo = till, Cancel)) rows.Add(row);

        Assert.Equal(count, rows.Count);
        Assert.Equal(rows.Count, rows.Select(row => row.AuditId).Distinct().Count());
        Assert.Equal(rows.Select(row => row.Clock), rows.Select(row => row.Clock).Order());
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task The_audit_log_enumerated_from_a_time_returns_no_row_older_than_it(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "enumerate-from");
        // the test writes the rows it reads: a server started a minute ago has none in any window chosen from its past
        DateTimeOffset from = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1);
        List<ulong> groups = [];
        for (int i = 0; i < 3; i++)
        {
            JsonElement created = await scope.Server.RpcAsync("hostgroup.create", new { name = scope.Name($"audited-{i}") });
            scope.Delete("hostgroup", created.Id("groupids"));
            groups.Add(ulong.Parse(created.Id("groupids"), System.Globalization.CultureInfo.InvariantCulture));
        }
        DateTimeOffset till = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1);
        await LiveApi.EventuallyAsync(() => Task.FromResult(DateTimeOffset.UtcNow > till.AddSeconds(1) ? "past" : null), "the clock to pass the upper bound", TimeSpan.FromSeconds(30));
        // only this test's own rows: other tests write to the same log at the same time, and a row of theirs can commit
        // after its own clock, so a count of the whole window taken before the enumeration can still move (81 against
        // 82 on a loaded server)
        long count = await scope.Server.AuditLogs.CountAsync(q => { q.TimeFrom = from; q.TimeTo = till; q.Filter.ResourceId = groups; }, Cancel);

        List<ZabbixAuditLogEntry> rows = [];
        await foreach (ZabbixAuditLogEntry row in scope.Server.AuditLogs.EnumerateAsync(q => { q.TimeFrom = from; q.TimeTo = till; q.Filter.ResourceId = groups; }, Cancel)) rows.Add(row);

        Assert.True(rows.Count >= 3, $"{rows.Count} rows for three groups created between {from} and {till}");
        Assert.Equal(groups.Order(), rows.Select(row => row.ResourceId!.Value).Distinct().Order());
        Assert.All(rows, row => Assert.True(row.Clock >= from && row.Clock <= till, $"{row.Clock} is outside {from}..{till}"));
        Assert.Equal(count, rows.Count);
        Assert.Equal(rows.Count, rows.Select(row => row.AuditId).Distinct().Count());
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task Events_and_alerts_enumerate_as_their_counts_say(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "enumerate-events");
        DateTimeOffset till = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds());

        List<ulong> events = [];
        await foreach (ZabbixEvent e in scope.Server.Events.EnumerateAsync(q => q.TimeTo = till, Cancel)) events.Add(e.EventId!.Value.Value);
        int alerts = 0;
        await foreach (ZabbixAlert _ in scope.Server.Alerts.EnumerateAsync(q => q.TimeTo = till, Cancel)) alerts++;

        Assert.Equal(await scope.Server.Events.CountAsync(q => q.TimeTo = till, Cancel), events.Count);
        Assert.Equal(events.Order(), events);
        Assert.Equal(await scope.Server.Alerts.CountAsync(q => q.TimeTo = till, Cancel), alerts);
    }
}
