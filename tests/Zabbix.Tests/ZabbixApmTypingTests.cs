// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text.Json;

namespace Community.Zabbix.Tests;

public sealed class ZabbixApmTypingTests
{
    [Fact]
    public void An_apm_instant_keeps_its_nanoseconds_and_writes_them_back()
    {
        ZabbixTimestamp time = ZabbixTimestamp.Parse("2026-12-21 10:15:30.123456789");

        Assert.Equal(123456789, time.Nanosecond);
        Assert.Equal("2026-12-21 10:15:30.123456789", time.ToString());
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 10, 15, 30, TimeSpan.Zero).AddTicks(1234567), time.ToDateTimeOffset());
        Assert.Equal(time, JsonSerializer.Deserialize<ZabbixTimestamp>("\"2026-12-21 10:15:30.123456789\""));
        Assert.Equal("1797848130123456789", JsonSerializer.Serialize(time));
        Assert.Equal(time, JsonSerializer.Deserialize<ZabbixTimestamp>("1797848130123456789"));
        Assert.Equal(time, JsonSerializer.Deserialize<ZabbixTimestamp>("\"1797848130123456789\""));
        Assert.Equal(TimeSpan.FromTicks(1), ZabbixTimestamp.Parse("2026-12-21 10:15:30.123456889") - time);
    }

    [Theory]
    [InlineData("2026-12-21 10:15:30", 0)]
    [InlineData("2026-12-21 10:15:30.5", 500_000_000)]
    [InlineData("1970-01-01 00:00:00.000000001", 1)]
    public void Fewer_digits_after_the_point_are_read_as_written(string text, int nanosecond)
    {
        Assert.Equal(nanosecond, ZabbixTimestamp.Parse(text).Nanosecond);
    }

    [Fact]
    public void An_unwritten_metric_start_is_the_epoch_and_a_date_time_offset_converts()
    {
        Assert.Equal(default, ZabbixTimestamp.Parse("0"));
        Assert.Equal(0, ZabbixTimestamp.FromDateTimeOffset(DateTimeOffset.UnixEpoch).UnixTimeNanoseconds);
        ZabbixTimestamp converted = DateTimeOffset.UnixEpoch.AddSeconds(1);
        Assert.Equal(1_000_000_000, converted.UnixTimeNanoseconds);
        Assert.True(converted > default(ZabbixTimestamp));
        ZabbixTimestamp fromDateTime = DateTime.UnixEpoch.AddSeconds(1);
        Assert.Equal(converted, fromDateTime);
        Assert.Equal(converted, DateTimeOffset.UnixEpoch.AddSeconds(1).LocalDateTime);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-12-21T10:15:30Z")]
    [InlineData("2026-12-21 10:15:30.")]
    [InlineData("2026-12-21 10:15:30.1234567890")]
    public void Anything_else_is_no_apm_instant(string text)
    {
        Assert.False(ZabbixTimestamp.TryParse(text, out _));
    }

    [Fact]
    public void A_span_reads_its_ids_as_the_bcls_activity_ids_and_its_duration_as_a_time_span()
    {
        const string Json = """
            {"timestamp":"2026-12-21 10:15:30.123456789","traceid":"4bf92f3577b34da6a3ce929d0e0e4736","spanid":"00f067aa0ba902b7","parent_spanid":"","duration":"1500"}
            """;

        ZabbixApmSpan span = JsonSerializer.Deserialize<ZabbixApmSpan>(Json)!;

        Assert.Equal(ActivityTraceId.CreateFromString("4bf92f3577b34da6a3ce929d0e0e4736"), span.TraceId);
        Assert.Equal(ActivitySpanId.CreateFromString("00f067aa0ba902b7"), span.SpanId);
        Assert.Null(span.ParentSpanId);
        Assert.Equal(TimeSpan.FromTicks(15), span.Duration);
        Assert.Equal(123456789, span.Timestamp?.Nanosecond);
    }

    [Fact]
    public void A_trace_reads_as_the_server_answers_it()
    {
        // apmtrace.get of a Zabbix 8.0.1 server with a ClickHouse database, cut to two attributes
        const string Json = """
            {"timestamp":1798003091935045800,"traceid":"4bf92f3577b34da6a3ce929d0e0e4736","spanid":"00f067aa0ba902b7","trace_state":"","span_name":"GET /cart","span_kind":"Server","service_name":"checkout",
             "resource_attributes":{"service.name":"checkout","weird key":"a \"quoted\" ünï'code\\"},"scope_name":"shop","scope_version":"1.0","span_attributes":[],"duration":55084200,"status_code":"Error","status_message":"",
             "events":[{"timestamp":1798003091945045801,"name":"exception","attributes":[]}],"links":[{"traceid":"4bf92f3577b34da6a3ce929d0e0e4736","spanid":"00f067aa0ba902b7","trace_state":"","attributes":[]}],"has_root_span":1,"span_count":4,"error_count":1}
            """;

        ZabbixApmTrace trace = JsonSerializer.Deserialize<ZabbixApmTrace>(Json)!;

        Assert.Equal(1798003091935045800, trace.Timestamp?.UnixTimeNanoseconds);
        Assert.Equal("a \"quoted\" ünï'code\\", trace.ResourceAttributes!["weird key"]);
        Assert.Empty(trace.SpanAttributes!);
        Assert.Equal(TimeSpan.FromTicks(550842), trace.Duration);
        Assert.True(trace.HasRootSpan);
        Assert.Equal((4L, 1L), (trace.SpanCount, trace.ErrorCount));
        ZabbixApmTraceEvent recorded = Assert.Single(trace.Events!);
        Assert.Equal(945045801, recorded.Timestamp?.Nanosecond);
        Assert.Empty(recorded.Attributes!);
        Assert.Empty(Assert.Single(trace.Links!).Attributes!);
    }

    [Fact]
    public void Attributes_named_by_numbers_from_0_read_as_the_map_they_were()
    {
        ZabbixApmLog log = JsonSerializer.Deserialize<ZabbixApmLog>("""{"log_attributes":["first","second"],"scope_attributes":{"1":"alone"}}""")!;

        Assert.Equal(new Dictionary<string, string> { ["0"] = "first", ["1"] = "second" }, log.LogAttributes);
        Assert.Equal("alone", log.ScopeAttributes!["1"]);
        Assert.Equal("""{"0":"first","1":"second"}""", JsonSerializer.SerializeToElement(log).GetProperty("log_attributes").GetRawText());
    }

    [Theory]
    [InlineData("""{"log_attributes":"text"}""")]
    [InlineData("""{"log_attributes":[["nested"]]}""")]
    [InlineData("""{"log_attributes":{"a":{"b":"c"}}}""")]
    [InlineData("""{"timestamp":1.5}""")]
    [InlineData("""{"timestamp":true}""")]
    public void What_is_no_attribute_or_instant_is_refused(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ZabbixApmLog>(json));
    }

    [Fact]
    public void A_get_sends_ids_as_hex_and_durations_as_nanoseconds()
    {
        var parameters = new ZabbixApmSpanGetParameters
        {
            TimeFrom = DateTimeOffset.UnixEpoch,
            TimeTo = DateTimeOffset.UnixEpoch.AddHours(1),
            TraceIds = [ActivityTraceId.CreateFromString("4bf92f3577b34da6a3ce929d0e0e4736")],
            SpanIds = [ActivitySpanId.CreateFromString("00f067aa0ba902b7")],
            MinDuration = TimeSpan.FromMilliseconds(2),
        };

        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(parameters));

        Assert.Equal("4bf92f3577b34da6a3ce929d0e0e4736", json.RootElement.GetProperty("traceids")[0].GetString());
        Assert.Equal("00f067aa0ba902b7", json.RootElement.GetProperty("spanids")[0].GetString());
        Assert.Equal(2_000_000, json.RootElement.GetProperty("min_duration").GetInt64());
    }

    [Theory]
    [InlineData(ZabbixItemType.Ssh, 1, ZabbixItemAuthenticationType.PublicKey, null)]
    [InlineData(ZabbixItemType.HttpAgent, 5, null, ZabbixHttpAuthentication.Bearer)]
    [InlineData(ZabbixItemType.Trapper, 0, null, null)]
    public void An_items_authentication_reads_as_the_enum_its_type_means(ZabbixItemType type, int method, ZabbixItemAuthenticationType? ssh, ZabbixHttpAuthentication? http)
    {
        var item = new ZabbixItem { Type = type, AuthenticationType = method };

        Assert.Equal(ssh, item.SshAuthentication);
        Assert.Equal(http, item.HttpAuthentication);
    }

    [Fact]
    public void Setting_a_requests_authentication_sets_the_number_sent()
    {
        var request = new ZabbixItemUpdateRequest { ItemId = 1, Type = ZabbixItemType.HttpAgent, HttpAuthentication = ZabbixHttpAuthentication.Digest };

        Assert.Equal(4, request.AuthenticationType);
        Assert.Equal(ZabbixHttpAuthentication.Digest, request.HttpAuthentication);
        Assert.Null(request.SshAuthentication);
    }
}
