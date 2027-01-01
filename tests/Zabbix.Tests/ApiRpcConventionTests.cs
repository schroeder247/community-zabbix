// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The API client's span and duration against the OpenTelemetry JSON-RPC and RPC metrics conventions, v1.45.0: the
/// attribute names here are typed from the convention pages, not read from the SDK's constants, so a rename in one place
/// shows.
/// </summary>
public sealed class ApiRpcConventionTests
{
    [Fact]
    public async Task A_method_the_catalogue_does_not_know_is_other_on_the_span_and_the_duration_and_its_name_is_on_the_span_only()
    {
        using var handler = new CapturingHandler("""{"jsonrpc":"2.0","result":[],"id":1}""");
        using Harness harness = TransportHarness.Build(handler);
        using var capture = new ApiTelemetryCapture(harness.Provider);

        await harness.Transport.SendAsync("widget.frobnicate", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken);

        Activity span = Assert.Single(capture.Spans);
        Assert.Equal("jsonrpc", span.DisplayName);                                  // {rpc.system.name} when the method is _OTHER
        Assert.Equal("_OTHER", span.GetTagItem("rpc.method"));
        Assert.Equal("widget.frobnicate", span.GetTagItem("rpc.method_original"));
        CollectedMeasurement<double> duration = Assert.Single(capture.Durations.GetMeasurementSnapshot());
        Assert.Equal("_OTHER", duration.Tags["rpc.method"]);
        Assert.False(duration.Tags.ContainsKey("rpc.method_original"));
    }

    [Fact]
    public async Task A_method_the_catalogue_knows_is_its_name_on_both_and_no_original_is_set()
    {
        using var handler = new CapturingHandler("""{"jsonrpc":"2.0","result":[],"id":1}""");
        using Harness harness = TransportHarness.Build(handler);
        using var capture = new ApiTelemetryCapture(harness.Provider);

        await harness.Transport.SendAsync("host.get", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken);

        Activity span = Assert.Single(capture.Spans);
        Assert.Equal("host.get", span.DisplayName);
        Assert.Equal("host.get", span.GetTagItem("rpc.method"));
        Assert.Null(span.GetTagItem("rpc.method_original"));
        Assert.Equal("host.get", Assert.Single(capture.Durations.GetMeasurementSnapshot()).Tags["rpc.method"]);
    }

    [Fact]
    public async Task A_known_method_in_another_case_is_its_catalogue_name_and_the_caller_s_spelling_is_the_original()
    {
        using var handler = new CapturingHandler("""{"jsonrpc":"2.0","result":[],"id":1}""");
        using Harness harness = TransportHarness.Build(handler);
        using var capture = new ApiTelemetryCapture(harness.Provider);

        await harness.Transport.SendAsync("HOST.GET", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken);

        Activity span = Assert.Single(capture.Spans);
        Assert.Equal("host.get", span.GetTagItem("rpc.method"));
        Assert.Equal("HOST.GET", span.GetTagItem("rpc.method_original"));
        Assert.Equal("host.get", Assert.Single(capture.Durations.GetMeasurementSnapshot()).Tags["rpc.method"]);
    }

    [Fact]
    public async Task An_error_reply_sets_the_status_code_as_a_string_on_both_and_not_the_withdrawn_name()
    {
        using var handler = new CapturingHandler("""{"jsonrpc":"2.0","error":{"code":-32602,"message":"Invalid params.","data":"Incorrect method."},"id":1}""");
        using Harness harness = TransportHarness.Build(handler);
        using var capture = new ApiTelemetryCapture(harness.Provider);

        await Assert.ThrowsAsync<ZabbixApiException>(async () =>
            await harness.Transport.SendAsync("host.get", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken));

        Activity span = Assert.Single(capture.Spans);
        Assert.Equal("-32602", span.GetTagItem("rpc.status_code"));
        Assert.Null(span.GetTagItem("rpc.response.status_code"));
        CollectedMeasurement<double> duration = Assert.Single(capture.Durations.GetMeasurementSnapshot());
        Assert.Equal("-32602", duration.Tags["rpc.status_code"]);
        Assert.False(duration.Tags.ContainsKey("rpc.response.status_code"));
    }

    [Fact]
    public async Task A_success_sets_no_status_code()
    {
        using var handler = new CapturingHandler("""{"jsonrpc":"2.0","result":[],"id":1}""");
        using Harness harness = TransportHarness.Build(handler);
        using var capture = new ApiTelemetryCapture(harness.Provider);

        await harness.Transport.SendAsync("host.get", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken);

        Assert.Null(Assert.Single(capture.Spans).GetTagItem("rpc.status_code"));
        Assert.False(Assert.Single(capture.Durations.GetMeasurementSnapshot()).Tags.ContainsKey("rpc.status_code"));
    }

    [Fact]
    public async Task The_span_carries_the_protocol_version_and_the_request_id_as_strings_and_the_duration_neither()
    {
        using var handler = new CapturingHandler("""{"jsonrpc":"2.0","result":[],"id":1}""", echoId: true);
        using Harness harness = TransportHarness.Build(handler);
        using var capture = new ApiTelemetryCapture(harness.Provider);

        await harness.Transport.SendAsync("host.get", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken);
        await harness.Transport.SendAsync("host.get", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken);

        Assert.Equal(["1", "2"], capture.Spans.Select(span => span.GetTagItem("jsonrpc.request.id")));
        Assert.All(capture.Spans, span => Assert.Equal("2.0", span.GetTagItem("jsonrpc.protocol.version")));
        Assert.All(capture.Durations.GetMeasurementSnapshot(), duration =>
        {
            Assert.False(duration.Tags.ContainsKey("jsonrpc.request.id"));
            Assert.False(duration.Tags.ContainsKey("jsonrpc.protocol.version"));
        });
    }

    [Fact]
    public async Task The_attributes_a_sampler_reads_are_on_the_span_when_it_starts()
    {
        using var handler = new CapturingHandler("""{"jsonrpc":"2.0","result":[],"id":1}""");
        using Harness harness = TransportHarness.Build(handler);
        var sampled = new List<Dictionary<string, object?>>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ZabbixApiTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
            {
                lock (sampled) sampled.Add(options.Tags?.ToDictionary(tag => tag.Key, tag => tag.Value) ?? []);
                return ActivitySamplingResult.AllDataAndRecorded;
            },
        };
        ActivitySource.AddActivityListener(listener);

        await harness.Transport.SendAsync("widget.frobnicate", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken);

        lock (sampled)
        {
            Assert.Contains(sampled, tags => tags.GetValueOrDefault("rpc.method_original") is "widget.frobnicate"
                && tags.GetValueOrDefault("rpc.method") is "_OTHER" && tags.GetValueOrDefault("rpc.system.name") is "jsonrpc"
                && tags.GetValueOrDefault("server.address") is "zbx.example" && tags.GetValueOrDefault("server.port") is 443);
        }
    }
}
