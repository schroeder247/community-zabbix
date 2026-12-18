// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// ADR 0018, section 6: events, problems, alerts and the audit log read page by page on the API's moving filter. A page
/// is 5,000 rows; events and problems continue from the last <c>eventid</c>, alerts and the audit log from the last
/// second, which is read again whole when a page ends inside it. A caller's limit caps the total, a lower bound on the
/// cursor's field seeds it and an upper bound ends the read, and the sort is the method's own.
/// </summary>
public sealed class EnumerateTests
{
    private const int Page = 5000;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Api(ZabbixClient Zabbix, FakeZabbixApi Script, ServiceProvider Provider) : IDisposable
    {
        public void Dispose() => Provider.Dispose();
    }

    private static Api Build(Func<FakeZabbixApi, FakeZabbixApi> script)
    {
        var services = new ServiceCollection();
        FakeZabbixApi fake = script(new FakeZabbixApi());
        services.AddSingleton(fake);
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(fake);
        ServiceProvider provider = services.BuildValidated();
        return new Api(provider.GetRequiredService<ZabbixClient>(), provider.GetRequiredService<FakeZabbixApi>(), provider);
    }

    private static long? Number(JsonElement parameters, string name)
        => parameters.TryGetProperty(name, out JsonElement value)
            ? value.ValueKind == JsonValueKind.String ? long.Parse(value.GetString()!, CultureInfo.InvariantCulture) : value.GetInt64()
            : null;

    // event.get or problem.get over events 1 to count, as the server answers eventid_from (inclusive) and limit
    private static string Events(JsonElement parameters, int count)
    {
        long from = Number(parameters, "eventid_from") ?? 1;
        long till = Math.Min(count, Number(parameters, "eventid_till") ?? long.MaxValue);
        long limit = Number(parameters, "limit") ?? long.MaxValue;
        var rows = new StringBuilder("[");
        for (long id = from; id <= till && id - from < limit; id++)
            rows.Append(id == from ? "" : ",").Append(CultureInfo.InvariantCulture, $$"""{"eventid":"{{id}}","clock":"{{1_000 + id}}"}""");
        return rows.Append(']').ToString();
    }

    // auditlog.get (bounds inclusive) or alert.get (bounds exclusive, CAlert.php) over rows 1 to count, three to a second
    private static string Clocked(JsonElement parameters, int count, string id, bool exclusive)
    {
        long from = Number(parameters, "time_from") is long f ? (exclusive ? f + 1 : f) : long.MinValue;
        long till = Number(parameters, "time_till") is long t ? (exclusive ? t - 1 : t) : long.MaxValue;
        long limit = Number(parameters, "limit") ?? long.MaxValue;
        var rows = new StringBuilder("[");
        long taken = 0;
        for (long row = 1; row <= count && taken < limit; row++)
        {
            long clock = 1_000 + row / 3;
            if (clock < from || clock > till) continue;
            rows.Append(taken++ == 0 ? "" : ",").Append(CultureInfo.InvariantCulture, $$"""{"{{id}}":"{{row}}","clock":"{{clock}}"}""");
        }
        return rows.Append(']').ToString();
    }

    [Fact]
    public async Task Two_and_a_half_pages_of_events_are_three_requests_on_a_rising_cursor_with_no_duplicate()
    {
        using Api api = Build(script => script.On("event.get", parameters => Events(parameters, 12_500)));

        List<ulong> ids = [];
        await foreach (ZabbixEvent e in api.Zabbix.Events.EnumerateAsync(q => q.Severities = [ZabbixSeverity.High], Cancel)) ids.Add(e.EventId!.Value.Value);

        Assert.Equal(12_500, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        JsonElement[] calls = [.. api.Script.ParamsOf("event.get")];
        Assert.Equal([null, 5001, 10001], calls.Select(call => Number(call, "eventid_from")));
        Assert.All(calls, call => Assert.Equal("""["eventid"]""", call.GetProperty("sortfield").GetRawText()));
        Assert.All(calls, call => Assert.Equal(Page, Number(call, "limit")));
        Assert.All(calls, call => Assert.Equal("""[4]""", call.GetProperty("severities").GetRawText()));
    }

    [Fact]
    public async Task A_stored_query_pages_as_the_lambda_with_the_same_values_does()
    {
        using Api lambda = Build(script => script.On("event.get", parameters => Events(parameters, 6_000)));
        using Api stored = Build(script => script.On("event.get", parameters => Events(parameters, 6_000)));
        var query = new ZabbixEventGetParameters { Severities = [ZabbixSeverity.High], EventIdFrom = 10 };

        List<ulong> byLambda = [];
        await foreach (ZabbixEvent e in lambda.Zabbix.Events.EnumerateAsync(q => { q.Severities = [ZabbixSeverity.High]; q.EventIdFrom = 10; }, Cancel)) byLambda.Add(e.EventId!.Value.Value);
        List<ulong> byParameters = [];
        await foreach (ZabbixEvent e in stored.Zabbix.Events.EnumerateAsync(query, Cancel)) byParameters.Add(e.EventId!.Value.Value);

        Assert.Equal(byLambda, byParameters);
        Assert.Equal(lambda.Script.ParamsOf("event.get").Select(call => call.GetRawText()), stored.Script.ParamsOf("event.get").Select(call => call.GetRawText()));
        Assert.Null(query.Sort);
        Assert.Throws<ArgumentNullException>(() => stored.Zabbix.Events.EnumerateAsync((ZabbixEventGetParameters)null!, Cancel));
        Assert.Contains("Sort", Assert.Throws<ArgumentException>(() => stored.Zabbix.Alerts.EnumerateAsync(new ZabbixAlertGetParameters { Sort = [ZabbixAlertFields.Clock] }, Cancel)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Problems_page_on_the_same_cursor()
    {
        using Api api = Build(script => script.On("problem.get", parameters => Events(parameters, 5_001)));

        int count = 0;
        await foreach (ZabbixProblem _ in api.Zabbix.Problems.EnumerateAsync(_ => { }, Cancel)) count++;

        Assert.Equal(5_001, count);
        Assert.Equal([null, 5001], api.Script.ParamsOf("problem.get").Select(call => Number(call, "eventid_from")));
    }

    [Fact]
    public async Task The_audit_log_continues_from_the_last_second_and_reads_a_second_cut_by_a_page_edge_whole()
    {
        using Api api = Build(script => script.On("auditlog.get", parameters => Clocked(parameters, 12_500, "auditid", exclusive: false)));

        List<ZabbixAuditLogEntry> rows = [];
        await foreach (ZabbixAuditLogEntry row in api.Zabbix.AuditLogs.EnumerateAsync(_ => { }, Cancel)) rows.Add(row);

        Assert.Equal(12_500, rows.Count);
        Assert.Equal(rows.Count, rows.Select(row => row.AuditId).Distinct().Count());
        Assert.Equal(rows.Select(row => row.Clock), rows.Select(row => row.Clock).Order());
        Assert.All(api.Script.ParamsOf("auditlog.get"), call => Assert.Equal("""["clock"]""", call.GetProperty("sortfield").GetRawText()));
        Assert.Equal(api.Script.ParamsOf("auditlog.get").Select(call => Number(call, "time_from") ?? 0), api.Script.ParamsOf("auditlog.get").Select(call => Number(call, "time_from") ?? 0).Order());
    }

    [Fact]
    public async Task Alerts_page_with_the_bounds_alert_get_reads_as_exclusive()
    {
        using Api api = Build(script => script.On("alert.get", parameters => Clocked(parameters, 10_001, "alertid", exclusive: true)));

        List<ZabbixAlert> rows = [];
        await foreach (ZabbixAlert row in api.Zabbix.Alerts.EnumerateAsync(_ => { }, Cancel)) rows.Add(row);

        Assert.Equal(10_001, rows.Count);
        Assert.Equal(rows.Count, rows.Select(row => row.AlertId).Distinct().Count());
    }

    [Fact]
    public async Task A_caller_s_limit_caps_the_total_and_the_last_page_asks_for_the_rest()
    {
        using Api api = Build(script => script.On("event.get", parameters => Events(parameters, 12_500)));

        int count = 0;
        await foreach (ZabbixEvent _ in api.Zabbix.Events.EnumerateAsync(q => q.Limit = 7_000, Cancel)) count++;

        Assert.Equal(7_000, count);
        Assert.Equal([Page, 2_000], api.Script.ParamsOf("event.get").Select(call => Number(call, "limit")));
    }

    [Fact]
    public async Task Cancelling_between_pages_stops_the_next_request()
    {
        using Api api = Build(script => script.On("event.get", parameters => Events(parameters, 12_500)));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        int count = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (ZabbixEvent _ in api.Zabbix.Events.EnumerateAsync(_ => { }, cancel.Token))
                if (++count == 2 * Page) await cancel.CancelAsync();
        });

        Assert.Equal(2 * Page, count);
        Assert.Equal(2, api.Script.ParamsOf("event.get").Count());
    }

    [Fact]
    public void A_caller_s_sort_is_refused_naming_the_member_before_any_call()
    {
        using Api api = Build(script => script);

        Assert.Contains("Sort", Assert.Throws<ArgumentException>(() => api.Zabbix.Events.EnumerateAsync(q => q.Sort = [ZabbixEventFields.Clock], Cancel)).Message, StringComparison.Ordinal);
        Assert.Contains("Sort", Assert.Throws<ArgumentException>(() => api.Zabbix.Problems.EnumerateAsync(q => q.Sort = [ZabbixProblemFields.EventId], Cancel)).Message, StringComparison.Ordinal);
        Assert.Contains("Sort", Assert.Throws<ArgumentException>(() => api.Zabbix.AuditLogs.EnumerateAsync(q => q.Sort = [ZabbixAuditLogEntryFields.Clock], Cancel)).Message, StringComparison.Ordinal);
        Assert.Contains("Sort", Assert.Throws<ArgumentException>(() => api.Zabbix.Alerts.EnumerateAsync(q => q.Sort = [ZabbixAlertFields.Clock], Cancel)).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => api.Zabbix.Events.EnumerateAsync((Action<ZabbixEventGetParameters>)null!, Cancel));
        Assert.Throws<ArgumentOutOfRangeException>(() => api.Zabbix.Events.EnumerateAsync(q => q.Limit = 0, Cancel));
        Assert.Empty(api.Script.Calls);
    }

    [Fact]
    public async Task A_caller_s_id_bounds_seed_the_cursor_and_end_the_read()
    {
        using Api api = Build(script => script.On("event.get", parameters => Events(parameters, 20_000)));

        List<ulong> ids = [];
        await foreach (ZabbixEvent e in api.Zabbix.Events.EnumerateAsync(q => { q.EventIdFrom = 101; q.EventIdTo = 12_000; }, Cancel)) ids.Add(e.EventId!.Value.Value);

        Assert.Equal(101UL, ids[0]);
        Assert.Equal(12_000UL, ids[^1]);
        Assert.Equal(11_900, ids.Distinct().Count());
        JsonElement[] calls = [.. api.Script.ParamsOf("event.get")];
        Assert.Equal([101, 5101, 10101], calls.Select(call => Number(call, "eventid_from")));
        Assert.All(calls, call => Assert.Equal(12_000, Number(call, "eventid_till")));
    }

    [Fact]
    public async Task A_caller_s_time_bounds_seed_the_cursor_and_end_the_read()
    {
        using Api api = Build(script => script.On("auditlog.get", parameters => Clocked(parameters, 30_000, "auditid", exclusive: false)));
        DateTimeOffset from = DateTimeOffset.FromUnixTimeSeconds(2_000);
        DateTimeOffset till = DateTimeOffset.FromUnixTimeSeconds(7_000);

        List<ZabbixAuditLogEntry> rows = [];
        await foreach (ZabbixAuditLogEntry row in api.Zabbix.AuditLogs.EnumerateAsync(q => { q.TimeFrom = from; q.TimeTo = till; }, Cancel)) rows.Add(row);

        // three rows a second, the first of second 2000 is row 3000 and the last of second 7000 is row 18002
        Assert.Equal(15_003, rows.Count);
        Assert.Equal(rows.Count, rows.Select(row => row.AuditId).Distinct().Count());
        Assert.Equal(from, rows[0].Clock);
        Assert.Equal(till, rows[^1].Clock);
        JsonElement[] calls = [.. api.Script.ParamsOf("auditlog.get")];
        Assert.Equal(2_000, Number(calls[0], "time_from"));
        Assert.All(calls, call => Assert.True(Number(call, "time_from") >= 2_000));
        Assert.All(calls, call => Assert.True(Number(call, "time_till") <= 7_000));
    }

    [Fact]
    public async Task Alerts_after_a_caller_s_time_keep_alert_get_s_exclusive_bound()
    {
        using Api api = Build(script => script.On("alert.get", parameters => Clocked(parameters, 9_000, "alertid", exclusive: true)));

        List<ZabbixAlert> rows = [];
        await foreach (ZabbixAlert row in api.Zabbix.Alerts.EnumerateAsync(q => q.TimeFrom = DateTimeOffset.FromUnixTimeSeconds(2_000), Cancel)) rows.Add(row);

        // alert.get reads time_from as "after": the first row is of second 2001
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(2_001), rows[0].Clock);
        Assert.Equal(2_000, Number(api.Script.ParamsOf("alert.get").First(), "time_from"));
        Assert.Equal(rows.Count, rows.Select(row => row.AlertId).Distinct().Count());
    }

    [Fact]
    public async Task An_output_without_the_cursor_field_gains_it()
    {
        using Api api = Build(script => script.On("event.get", parameters => Events(parameters, 3)));

        await foreach (ZabbixEvent _ in api.Zabbix.Events.EnumerateAsync(q => q.Output = [ZabbixEventFields.Name], Cancel)) { }

        Assert.Equal("""["name","eventid"]""", Assert.Single(api.Script.ParamsOf("event.get")).GetProperty("output").GetRawText());
    }
}
