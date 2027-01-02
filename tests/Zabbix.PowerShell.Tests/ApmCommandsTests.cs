// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary><c>Get-ZbxApmTrace</c>, <c>Get-ZbxApmSpan</c>, <c>Get-ZbxApmLog</c> and <c>Get-ZbxApmMetric</c>: the window the API requires, what narrows it, and the pipeline from a trace.</summary>
public sealed class ApmCommandsTests
{
    private const string TraceId = "0af7651916cd43dd8448eb211c80319c";
    private const string Trace = $$"""[{"traceid":"{{TraceId}}","spanid":"b7ad6b7169203331","service_name":"checkout","span_name":"GET /cart","timestamp":1798003091935045800,"span_attributes":[],"duration":2000000000,"has_root_span":1,"span_count":3}]""";

    private static async Task<FakeZabbix> StartAsync()
    {
        FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("apiinfo.version", "\"8.0.0\"");
        foreach (string method in (string[])["apmtrace.get", "apmspan.get", "apmlog.get", "apmmetric.get"]) server.On(method, "[]");
        return server;
    }

    private static long Seconds(JsonElement request, string field) => long.Parse(request.GetProperty(field).ToString(), System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("Get-ZbxApmTrace", "apmtrace.get", "timestamp")]
    [InlineData("Get-ZbxApmSpan", "apmspan.get", "timestamp")]
    [InlineData("Get-ZbxApmLog", "apmlog.get", "timestamp")]
    [InlineData("Get-ZbxApmMetric", "apmmetric.get", "time_unix")]
    public async Task A_command_reads_the_last_hour_oldest_first(string command, string method, string sort)
    {
        await using FakeZabbix server = await StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        long before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        Run run = shell.Invoke($"{command} -ServiceName checkout, cart -First 5");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf(method));
        Assert.InRange(Seconds(request, "time_till"), before + 1, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1);
        Assert.Equal(3600, Seconds(request, "time_till") - Seconds(request, "time_from"));
        Assert.Equal(["checkout", "cart"], request.GetProperty("filter").GetProperty("service_name").EnumerateArray().Select(name => name.GetString()));
        Assert.Contains(sort, request.GetProperty("sortfield").ToString(), StringComparison.Ordinal);
        Assert.Contains("ASC", request.GetProperty("sortorder").ToString(), StringComparison.Ordinal);
        Assert.Equal(5, request.GetProperty("limit").GetInt32());
    }

    [Fact]
    public async Task A_trace_pipes_to_its_spans_and_its_log_records_whenever_it_was()
    {
        await using FakeZabbix server = await StartAsync();
        server.On("apmtrace.get", Trace);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxApmTrace -MinDuration '2s' -MaxDuration 60 -SpanName 'GET /cart' | Get-ZbxApmSpan; Get-ZbxApmTrace | Get-ZbxApmLog");

        Assert.Empty(run.Errors);
        JsonElement traces = server.ParamsOf("apmtrace.get").First();
        Assert.Equal("2000000000", traces.GetProperty("min_duration").ToString());
        Assert.Equal("60000000000", traces.GetProperty("max_duration").ToString());
        Assert.Equal("GET /cart", traces.GetProperty("filter").GetProperty("span_name").GetString());
        foreach (string method in (string[])["apmspan.get", "apmlog.get"])
        {
            JsonElement request = Assert.Single(server.ParamsOf(method));
            Assert.Equal(TraceId, request.GetProperty("filter").GetProperty("traceid").GetString());
            Assert.Equal(0, Seconds(request, "time_from"));
            Assert.False(request.GetProperty("filter").TryGetProperty("spanid", out _));
        }
    }

    [Fact]
    public async Task A_trace_s_time_compares_with_a_date()
    {
        await using FakeZabbix server = await StartAsync();
        server.On("apmtrace.get", Trace);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxApmTrace | Where-Object Timestamp -gt ([datetime]'2026-12-01') | ForEach-Object HasRootSpan; Get-ZbxApmTrace | Where-Object Timestamp -gt ([datetime]'2027-02-01')");

        Assert.Empty(run.Errors);
        Assert.Equal(true, Assert.Single(run.Output)?.BaseObject);
    }

    // The API's window is of whole seconds and a span's time isn't: a start within a second keeps what came after it there.
    [Fact]
    public async Task A_window_between_two_seconds_reaches_out_to_whole_ones()
    {
        await using FakeZabbix server = await StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxApmSpan -From '1700000000.5' -Till '1700000600.5'");

        Assert.Empty(run.Errors);
        JsonElement spans = Assert.Single(server.ParamsOf("apmspan.get"));
        Assert.Equal((1700000000, 1700000601), (Seconds(spans, "time_from"), Seconds(spans, "time_till")));
    }

    [Fact]
    public async Task The_ids_the_window_and_the_severities_go_as_given()
    {
        await using FakeZabbix server = await StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke($"""
            Get-ZbxApmSpan {TraceId.ToUpperInvariant()} -ParentSpanId B7AD6B7169203331 -From 1700000000 -Till 1700000600
            Get-ZbxApmLog -SpanId b7ad6b7169203331 -SeverityNumber (17..18)
            Get-ZbxApmMetric cpu.time -Type Gauge
            """);

        Assert.Empty(run.Errors);
        JsonElement spans = Assert.Single(server.ParamsOf("apmspan.get"));
        Assert.Equal(TraceId, spans.GetProperty("filter").GetProperty("traceid").GetString());
        Assert.Equal("b7ad6b7169203331", spans.GetProperty("filter").GetProperty("parent_spanid").GetString());
        Assert.Equal((1700000000, 1700000600), (Seconds(spans, "time_from"), Seconds(spans, "time_till")));
        JsonElement logs = Assert.Single(server.ParamsOf("apmlog.get"));
        Assert.Equal("b7ad6b7169203331", logs.GetProperty("filter").GetProperty("spanid").GetString());
        Assert.Equal([17, 18], logs.GetProperty("filter").GetProperty("severity_number").EnumerateArray().Select(number => number.GetInt32()));
        JsonElement metrics = Assert.Single(server.ParamsOf("apmmetric.get"));
        Assert.Equal("cpu.time", metrics.GetProperty("filter").GetProperty("metric_name").GetString());
        Assert.Equal(1, metrics.GetProperty("types").GetArrayLength());
    }

    [Fact]
    public async Task Filter_is_the_whole_selection()
    {
        await using FakeZabbix server = await StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            Get-ZbxApmSpan -Filter @{ TimeFrom = [DateTimeOffset]::FromUnixTimeSeconds(1700000000); TimeTo = [DateTimeOffset]::FromUnixTimeSeconds(1700000600)
                SpanAttributes = @(@{ Key = 'http.response.status_code'; Operator = 'Equal'; Value = '500' }) }
            """);
        Run both = shell.Invoke("Get-ZbxApmSpan -Filter @{ TimeFrom = 0; TimeTo = 1 } -ServiceName checkout");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("apmspan.get"));
        Assert.Equal(1700000000, Seconds(request, "time_from"));
        Assert.Equal("500", Assert.Single(request.GetProperty("span_attributes").EnumerateArray()).GetProperty("value").GetString());
        Assert.Contains("AmbiguousParameterSet", Assert.Single(both.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Get-ZbxApmTrace -TraceId xyz", "'xyz' is not a trace id: 32 hexadecimal digits.")]
    [InlineData("Get-ZbxApmSpan -SpanId 1234", "'1234' is not a span id: 16 hexadecimal digits.")]
    [InlineData("Get-ZbxApmLog -SeverityNumber 25", "SeverityNumber")]
    public async Task A_bad_argument_is_refused_before_a_call(string script, string says)
    {
        await using FakeZabbix server = await StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.Contains(says, Assert.Single(run.Errors).ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(server.Calls, call => call.Method.StartsWith("apm", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_server_before_8_0_is_refused()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxApmTrace");

        Assert.Contains("8.0", Assert.Single(run.Errors).ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(ActivityTraceId))]
    [InlineData(typeof(ActivitySpanId))]
    public void An_id_in_a_variable_is_taken_as_it_is(Type type)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"$id = [{type.FullName}]::CreateRandom(); Get-ZbxApmSpan -{type.Name["Activity".Length..]} $id");

        // Bound, then refused for want of a connection.
        Assert.DoesNotContain("ParameterArgument", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }
}
