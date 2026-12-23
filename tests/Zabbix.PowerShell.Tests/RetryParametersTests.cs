// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using Community.Zabbix.PowerShell.Commands;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The retry words of <c>Invoke-RestMethod</c> on every command that calls a server once: <c>-MaximumRetryCount</c> (none
/// by default) and <c>-RetryIntervalSec</c> (5 seconds), in one shape on <c>Connect-ZbxServer</c> and each wire command, and on
/// no session that keeps running. A call is tried once unless a count is given, and then that many times more, at the
/// interval; the SDK's gates still decide what may go again, so a write the server may have taken never goes twice. Each
/// retry here waits the shortest interval, a second, on the real clock.
/// </summary>
public sealed class RetryParametersTests
{
    private static readonly Type[] s_callingOnce =
    [
        typeof(ConnectZbxServerCommand), typeof(SendZbxDataCommand), typeof(GetZbxAgentItemCommand), typeof(GetZbxQueueCommand),
        typeof(GetZbxServerStatusCommand), typeof(TestZbxItemCommand), typeof(TestZbxExpressionCommand), typeof(TestZbxMediaTypeCommand),
        typeof(SendZbxProxyDataCommand), typeof(ReceiveZbxProxyConfigCommand),
    ];

    private static readonly Type[] s_sessions =
        [typeof(StartZbxActiveAgentCommand), typeof(StartZbxPassiveAgentCommand), typeof(StartZbxActiveProxyCommand), typeof(StartZbxPassiveProxyCommand)];

    public static TheoryData<Type> CallingOnce => [.. s_callingOnce];

    public static TheoryData<Type> Sessions => [.. s_sessions];

    // A connection-cut peer: the request was written, then the connection broke, so a read may go again and a write may not.
    private static string Cut(System.Text.Json.JsonElement _) => throw new IOException("the trapper cut the connection after the request");

    [Theory, MemberData(nameof(CallingOnce))]
    public void Every_command_that_calls_a_server_once_takes_Invoke_RestMethod_s_retry_words(Type command)
    {
        PropertyInfo count = command.GetProperty("MaximumRetryCount") ?? throw new Xunit.Sdk.XunitException($"{command.Name} has no -MaximumRetryCount");
        PropertyInfo interval = command.GetProperty("RetryIntervalSec") ?? throw new Xunit.Sdk.XunitException($"{command.Name} has no -RetryIntervalSec");
        object instance = Activator.CreateInstance(command)!;

        Assert.Equal((typeof(int), 0), (count.PropertyType, (int)count.GetValue(instance)!));
        Assert.Equal((typeof(int), 5), (interval.PropertyType, (int)interval.GetValue(instance)!));
        Assert.Equal((0, int.MaxValue), Range(count));
        Assert.Equal((1, 86400), Range(interval));                                           // a day, the longest delay Polly's retry takes
    }

    [Theory, MemberData(nameof(Sessions))]
    public void A_session_that_keeps_running_keeps_the_SDK_s_pipelines_and_takes_no_retry_words(Type command)
    {
        Assert.Null(command.GetProperty("MaximumRetryCount"));
        Assert.Null(command.GetProperty("RetryIntervalSec"));
    }

    // Optional, named, in every set, never from the pipeline, and the range it validates.
    private static (object Minimum, object Maximum) Range(PropertyInfo property)
    {
        ParameterAttribute parameter = Assert.Single(property.GetCustomAttributes<ParameterAttribute>());
        Assert.False(parameter.Mandatory || parameter.ValueFromPipeline || parameter.ValueFromPipelineByPropertyName, property.Name);
        Assert.Equal((int.MinValue, ParameterAttribute.AllParameterSets), (parameter.Position, parameter.ParameterSetName));
        ValidateRangeAttribute range = Assert.Single(property.GetCustomAttributes<ValidateRangeAttribute>());
        return (range.MinRange, range.MaxRange);
    }

    // Each retry waits the shortest interval, a second, on the real clock.
    [Trait("Category", "Slow")]
    [Fact]
    public async Task A_wire_command_tries_once_unless_a_count_is_given_and_then_retries_that_many_times()
    {
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("queue.get", Cut);
        using Shell shell = Shell.Open();
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run once = shell.Invoke("Get-ZbxQueue");
        int tried = trapper.FramesOf("queue.get").Count();
        Run retried = shell.Invoke("Get-ZbxQueue -MaximumRetryCount 2 -RetryIntervalSec 1 -Verbose");

        Assert.Single(once.Errors);
        Assert.Equal(1, tried);
        Assert.Single(retried.Errors);
        Assert.Equal(1 + 3, trapper.FramesOf("queue.get").Count());                          // a read: the try and two retries
        Assert.Equal(2, retried.Verbose.Count(line => line.Contains("'OnRetry'", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Values_the_trapper_may_have_taken_are_never_sent_twice_whatever_the_count()
    {
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", Cut);
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"Send-ZbxData web-01 app.requests 1 -Server 127.0.0.1:{trapper.Port} -MaximumRetryCount 3 -RetryIntervalSec 1 -Confirm:$false");

        Assert.Single(run.Errors);
        Assert.Single(trapper.FramesOf("sender data"));
    }

    // Each retry waits the shortest interval, a second, on the real clock.
    [Trait("Category", "Slow")]
    [Fact]
    public async Task Connect_ZbxServer_s_requests_are_tried_once_unless_a_count_is_given_and_a_change_never_twice()
    {
        // -32603: the frontend could not start, the API's own transient answer, which the SDK's gate retries for a read.
        string transient = FakeZabbix.Error(-32603, "Internal error.", "The frontend could not start.");
        await using FakeZabbix down = await FakeZabbix.StartAsync();
        down.On("apiinfo.version", transient);
        await using FakeZabbix starting = await FakeZabbix.StartAsync();
        starting.On("hostgroup.create", transient);
        using Shell shell = Shell.Open();

        Run once = shell.Invoke($"Connect-ZbxServer -Uri '{down.Endpoint}'");
        int tried = down.Calls.Count(call => call.Method == "apiinfo.version");
        Run retried = shell.Invoke($"Connect-ZbxServer -Uri '{down.Endpoint}' -MaximumRetryCount 1 -RetryIntervalSec 1");
        shell.Connect(starting, "-MaximumRetryCount 3 -RetryIntervalSec 1");
        Run change = shell.Invoke("New-ZbxHostGroup -Name 'Linux servers'");

        Assert.Single(once.Errors);
        Assert.Equal(1, tried);
        Assert.Single(retried.Errors);
        Assert.Equal(1 + 2, down.Calls.Count(call => call.Method == "apiinfo.version"));
        Assert.Single(change.Errors);
        Assert.Single(starting.Calls, call => call.Method == "hostgroup.create");          // it reached the server: never sent again
    }

    // Each retry waits the shortest interval, a second, on the real clock.
    [Trait("Category", "Slow")]
    [Fact]
    public async Task A_proxy_s_pull_is_tried_once_unless_a_count_is_given()
    {
        // A connection closed without an answer is the server's refusal of a proxy it doesn't know; a reset is a failure.
        await using FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", FakeTrapper.Reset);
        using Shell shell = Shell.Open();

        Run once = shell.Invoke($"Receive-ZbxProxyConfig -ProxyName proxy-01 -Server 127.0.0.1:{server.Port}");
        int tried = server.FramesOf("proxy config").Count();
        Run retried = shell.Invoke($"Receive-ZbxProxyConfig -ProxyName proxy-01 -Server 127.0.0.1:{server.Port} -MaximumRetryCount 1 -RetryIntervalSec 1 -Verbose");

        Assert.Single(once.Errors);
        Assert.Equal(1, tried);
        Assert.Single(retried.Errors);
        Assert.Equal(1 + 2, server.FramesOf("proxy config").Count());                       // a configuration is a read
        Assert.Single(retried.Verbose, line => line.Contains("'OnRetry'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_count_grows_the_API_s_total_to_hold_every_try_and_wait_and_no_count_narrows_the_retry_to_nothing()
    {
        var retrying = new HttpStandardResilienceOptions();
        var once = new HttpStandardResilienceOptions();

        ZabbixRetryParameters.Api(retrying, count: 3, intervalSec: 7);
        ZabbixRetryParameters.Api(once, count: 0, intervalSec: 7);

        Assert.Equal((3, TimeSpan.FromSeconds(7), DelayBackoffType.Constant, false), (retrying.Retry.MaxRetryAttempts, retrying.Retry.Delay, retrying.Retry.BackoffType, retrying.Retry.UseJitter));
        Assert.Equal(TimeSpan.FromSeconds((4 * 10) + (3 * 7)), retrying.TotalRequestTimeout.Timeout);   // four tries of 10 s and three waits
        Assert.Equal(TimeSpan.FromSeconds(30), once.TotalRequestTimeout.Timeout);
        ResilienceContext context = ResilienceContextPool.Shared.Get(TestContext.Current.CancellationToken);
        Outcome<HttpResponseMessage> refused = Outcome.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.ConnectionError, "refused"));
        Assert.False(await once.Retry.ShouldHandle(new Polly.Retry.RetryPredicateArguments<HttpResponseMessage>(context, refused, 0)));
        ResilienceContextPool.Shared.Return(context);
    }

    [Fact]
    public void A_wire_command_s_pipeline_has_no_total_of_its_own_so_each_try_keeps_its_connection_s_deadline()
    {
        ZabbixResilienceOptions once = ZabbixRetryParameters.Wire(new Words(0, 5));
        ZabbixResilienceOptions retrying = ZabbixRetryParameters.Wire(new Words(4, 9));

        Assert.Null(once.Request.TotalTimeout);
        Assert.Null(retrying.Request.TotalTimeout);
        Assert.Equal((4, TimeSpan.FromSeconds(9), DelayBackoffType.Constant, false), (retrying.Request.Retry.MaxRetryAttempts, retrying.Request.Retry.Delay, retrying.Request.Retry.BackoffType, retrying.Request.Retry.UseJitter));
    }

    private sealed record Words(int MaximumRetryCount, int RetryIntervalSec) : IZabbixRetryParameters;
}
