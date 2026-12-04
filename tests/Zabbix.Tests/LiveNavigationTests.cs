// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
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
    public async Task A_template_and_a_user_read_by_name_and_a_missing_name_does_not_exist(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "named");

        ZabbixTemplate template = await scope.Server.Templates["Linux by Zabbix agent"].GetAsync(Cancel);
        ZabbixUser admin = await scope.Server.Users["Admin"].GetAsync(Cancel);

        Assert.Equal("Linux by Zabbix agent", template.HostName);
        Assert.NotNull(template.TemplateId);
        Assert.Equal("Admin", admin.UserName);
        Assert.False(await scope.Server.Templates[scope.Name("none")].ExistsAsync(Cancel));
        await Assert.ThrowsAsync<ZabbixNotFoundException>(() => scope.Server.Proxies[scope.Name("none")].GetAsync(Cancel));
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_proxy_group_by_name_is_changed_and_deleted_by_its_name(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "named-pg");
        string name = scope.Name("pg");
        ulong id = await scope.Server.ProxyGroups.CreateAsync(name, Cancel);
        scope.Defer(async () =>
        {
            if (await scope.Server.ProxyGroups[id].ExistsAsync(Cancel)) await scope.Server.ProxyGroups.DeleteAsync(id, Cancel);
        });

        await scope.Server.ProxyGroups[name].UpdateAsync(g => g.Description = "by name", Cancel);
        Assert.Equal("by name", (await scope.Server.ProxyGroups[id].GetAsync(Cancel)).Description);

        await scope.Server.ProxyGroups[name].DeleteAsync(Cancel);
        Assert.False(await scope.Server.ProxyGroups[id].ExistsAsync(Cancel));
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_host_links_a_template_and_a_group_as_they_were_read(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "named-link");
        ulong groupId = await scope.Server.HostGroups.CreateAsync(scope.Name("group"), Cancel);
        scope.Delete("hostgroup", [groupId]);
        ZabbixHostGroup group = Assert.Single(await scope.Server.HostGroups.GetAsync(q => q.GroupIds = [groupId], Cancel));
        // its items are active checks, so a host without an agent interface takes it
        ZabbixTemplate template = await scope.Server.Templates["Linux by Zabbix agent active"].GetAsync(Cancel);

        ulong hostId = await scope.Server.Hosts.CreateAsync(new ZabbixHostCreateRequest(scope.Name("host"), [new(group)]) { Templates = [new(template)] }, Cancel);
        scope.Delete("host", [hostId]);

        Assert.Contains(await scope.Server.Templates.GetAsync(q => q.HostIds = [hostId], Cancel), linked => linked.TemplateId == template.TemplateId);
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task The_audit_log_enumerates_past_one_page_as_its_count_says(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "enumerate");
        // a bound in the past, so rows written while the test reads don't move the count
        DateTimeOffset till = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds());
        long count = await scope.Server.AuditLogs.CountAsync(q => q.TimeTo = till, Cancel);
        Assert.SkipWhen(count <= 5_000, $"the audit log holds {count} rows, not more than one page");

        List<ZabbixAuditLogRecord> rows = [];
        await foreach (ZabbixAuditLogRecord row in scope.Server.AuditLogs.EnumerateAsync(q => q.TimeTo = till, Cancel)) rows.Add(row);

        Assert.Equal(count, rows.Count);
        Assert.Equal(rows.Count, rows.Select(row => row.AuditId).Distinct().Count());
        Assert.Equal(rows.Select(row => row.Clock), rows.Select(row => row.Clock).Order());
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task The_audit_log_enumerated_from_a_time_returns_no_row_older_than_it(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "enumerate-from");
        DateTimeOffset till = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds());
        // the middle of what the log holds, so rows on both sides of the bound exist
        ZabbixAuditLogRecord oldest = Assert.Single(await scope.Server.AuditLogs.GetAsync(q => { q.Sort = [ZabbixAuditLogRecordFields.Clock]; q.Limit = 1; }, Cancel));
        DateTimeOffset from = DateTimeOffset.FromUnixTimeSeconds((oldest.Clock!.Value.ToUnixTimeSeconds() + till.ToUnixTimeSeconds()) / 2);
        long count = await scope.Server.AuditLogs.CountAsync(q => { q.TimeFrom = from; q.TimeTo = till; }, Cancel);

        List<ZabbixAuditLogRecord> rows = [];
        await foreach (ZabbixAuditLogRecord row in scope.Server.AuditLogs.EnumerateAsync(q => { q.TimeFrom = from; q.TimeTo = till; }, Cancel)) rows.Add(row);

        Assert.NotEmpty(rows);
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
        await foreach (ZabbixEvent e in scope.Server.Events.EnumerateAsync(q => q.TimeTo = till, Cancel)) events.Add(e.EventId!.Value);
        int alerts = 0;
        await foreach (ZabbixAlert _ in scope.Server.Alerts.EnumerateAsync(q => q.TimeTo = till, Cancel)) alerts++;

        Assert.Equal(await scope.Server.Events.CountAsync(q => q.TimeTo = till, Cancel), events.Count);
        Assert.Equal(events.Order(), events);
        Assert.Equal(await scope.Server.Alerts.CountAsync(q => q.TimeTo = till, Cancel), alerts);
    }
}
