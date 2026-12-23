// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Polly;
using Polly.Retry;
using Polly.Simmy;
using Polly.Timeout;

namespace Community.Zabbix.Tests;

/// <summary>
/// The wire client's connection policy (docs/adr/0014-connection-resilience.md): an attempt is one walk of the nodes plus
/// the exchange, and the client's Request pipeline sends again a request no node received, and one the server may have
/// received only when it's a read; a committed write is never sent twice, whatever a caller's <c>ShouldHandle</c> says.
/// Each trapper here reads the request before it answers or breaks the connection, so every attempt that wrote a frame is
/// counted, and counted before the call returns.
/// </summary>
public sealed class WireResilienceTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);
    private static readonly ZabbixValue Value = new("web-01", "app.requests", 1, DateTimeOffset.UnixEpoch);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // A client of `peer` whose request retries at once, as `configure` changes it.
    private static ZabbixWireClient Client(ZabbixServerNode peer, Action<ZabbixResilienceOptions>? configure = null)
    {
        ZabbixWireClientOptions options = new ZabbixWireClientOptions { Server = peer.ToString() }.RetryingAtOnce();
        configure?.Invoke(options.Resilience);
        return new ZabbixWireClient(options);
    }

    // The frames a peer read since it was last asked.
    private static int Take(FramesTests.Peer peer)
    {
        int frames = 0;
        while (peer.Frames.Reader.TryRead(out _)) frames++;
        return frames;
    }

    private static Task Ask(ZabbixWireClient wire, string request, ZabbixServerNode agent) => request switch
    {
        "status.get" => wire.GetStatusAsync(Cancel),
        "queue.get" => wire.GetQueueAsync(cancellationToken: Cancel),
        "zabbix.stats" => wire.GetStatisticsAsync(Cancel),
        "expressions.evaluate" => wire.EvaluateExpressionsAsync(["1=1"], Cancel),
        ZabbixRequestTable.PassiveChecks => wire.GetAgentItemAsync(agent.ToString(), "agent.ping", Cancel),
        "sender data" => wire.SendAsync([Value], Cancel),
        "alert.send" => wire.SendAlertAsync(1, "ops", "subject", "message", cancellationToken: Cancel),
        "item.test" => wire.TestItemAsync(new ZabbixItemTestRequest(new ZabbixItemTestItem { Key = ZabbixItemKey.Parse("agent.ping"), ValueType = ZabbixItemValueType.Unsigned }), Cancel),
        "report.test" => wire.TestReportAsync(new ZabbixReportTestRequest("report", 1, 1), Cancel),
        _ => wire.SendRequestAsync(request, JsonElement.Parse("{}"), Cancel),
    };

    public static TheoryData<string> Reads => ["status.get", "queue.get", "zabbix.stats", "expressions.evaluate", ZabbixRequestTable.PassiveChecks];

    public static TheoryData<string> Writes => ["sender data", "alert.send", "item.test", "report.test", "history.push", "a request the client does not model"];

    // ----- unsent or committed --------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_committed_sender_data_frame_is_never_sent_again_and_an_unsent_one_is()
    {
        // Committed: the trapper read the frame, then the connection broke, so the server may have the values.
        await using var cut = new FramesTests.Peer(FramesTests.Peer.Reset);
        using (ZabbixWireClient wire = Client(cut.Node))
        {
            Exception? broken = await Record.ExceptionAsync(() => wire.SendAsync([Value], Cancel));
            Assert.True(broken is not null && ZabbixFrames.IsExchangeFailure(broken) && !ZabbixUnsent.IsUnsent(broken), broken?.ToString());
        }
        Assert.Equal(1, Take(cut));

        // Unsent: no node took the connection, so the frame went nowhere; it goes again, to the trapper that answers.
        await using var answering = new FramesTests.Peer(FramesTests.Peer.Answer);
        using var down = new ZabbixWireLink([new DnsEndPoint("127.0.0.1", FramesTests.ClosedPort())]);
        using var up = new ZabbixWireLink([answering.Node.ToDnsEndPoint()]);
        var failures = new List<Exception>();
        int calls = 0;
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> recovering = async (request, token) =>
        {
            try
            {
                return await (Interlocked.Increment(ref calls) == 1 ? down.AsExchange() : up.AsExchange())(request, token);
            }
            catch (Exception failure)
            {
                failures.Add(failure);
                throw;
            }
        };
        using var client = new ZabbixWireClient(recovering, new ZabbixWireClientOptions().RetryingAtOnce(), null, null, null);

        ZabbixSenderResponse sent = await client.SendAsync([Value], Cancel);

        Assert.Equal((1, 2, 1), (sent.Processed, calls, Take(answering)));
        Assert.True(ZabbixUnsent.IsUnsent(Assert.IsType<SocketException>(Assert.Single(failures))));   // the link's mark, the same type as ever
    }

    [Theory]
    [MemberData(nameof(Reads))]
    public async Task A_read_is_sent_again_after_the_server_may_have_received_it(string request)
    {
        await using var cut = new FramesTests.Peer(FramesTests.Peer.Reset);
        using ZabbixWireClient wire = Client(cut.Node);

        Exception? failure = await Record.ExceptionAsync(() => Ask(wire, request, cut.Node));

        Assert.True(failure is not null && ZabbixFrames.IsExchangeFailure(failure), failure?.ToString());
        Assert.Equal(4, Take(cut));                                                           // the attempt and the role's three retries
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task A_write_is_never_sent_again_once_the_server_may_have_received_it(string request)
    {
        await using var cut = new FramesTests.Peer(FramesTests.Peer.Reset);
        using ZabbixWireClient wire = Client(cut.Node);

        Exception? failure = await Record.ExceptionAsync(() => Ask(wire, request, cut.Node));

        Assert.NotNull(failure);
        Assert.Equal(1, Take(cut));
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task A_write_no_node_received_is_sent_again(string request)
    {
        await using var answering = new FramesTests.Peer(FramesTests.Peer.Answer);
        using var down = new ZabbixWireLink([new DnsEndPoint("127.0.0.1", FramesTests.ClosedPort())]);
        using var up = new ZabbixWireLink([answering.Node.ToDnsEndPoint()]);
        int calls = 0;
        using var wire = new ZabbixWireClient((payload, token) => (Interlocked.Increment(ref calls) == 1 ? down.AsExchange() : up.AsExchange())(payload, token),
            new ZabbixWireClientOptions().RetryingAtOnce(), null, null, null);

        await Record.ExceptionAsync(() => Ask(wire, request, answering.Node));               // the answer is a sender's, which a test reads as it can

        Assert.Equal((2, 1), (calls, Take(answering)));
    }

    [Fact]
    public async Task A_decorator_s_own_failure_counts_as_committed()
    {
        await using var answering = new FramesTests.Peer(FramesTests.Peer.Answer);
        using var link = new ZabbixWireLink([answering.Node.ToDnsEndPoint()]);
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> real = link.AsExchange();
        int calls = 0;
        using var wire = new ZabbixWireClient(async (payload, token) =>
        {
            Interlocked.Increment(ref calls);
            await real(payload, token);
            throw new IOException("the decorator lost the reply");                            // after the write: no mark
        }, new ZabbixWireClientOptions().RetryingAtOnce(), null, null, null);

        await Assert.ThrowsAsync<IOException>(() => wire.SendAsync([Value], Cancel));

        Assert.Equal((1, 1), (calls, Take(answering)));
    }

    // ----- the gate and the caller's ShouldHandle ----------------------------------------------------------------------

    [Fact]
    public async Task A_caller_s_should_handle_narrows_the_gate_and_never_widens_it()
    {
        await using var cut = new FramesTests.Peer(FramesTests.Peer.Reset);
        using ZabbixWireClient narrowed = Client(cut.Node, resilience => resilience.Request.Retry.ShouldHandle = _ => PredicateResult.False());
        using ZabbixWireClient widened = Client(cut.Node, resilience => resilience.Request.Retry.ShouldHandle = _ => PredicateResult.True());

        await Record.ExceptionAsync(() => narrowed.GetStatusAsync(Cancel));                   // a read, which the gate alone would send again
        int read = Take(cut);
        await Record.ExceptionAsync(() => widened.SendAsync([Value], Cancel));                // a committed write, which the gate never sends again
        int write = Take(cut);

        Assert.Equal((1, 1), (read, write));
    }

    [Fact]
    public async Task A_strategy_added_runs_inside_the_retry_once_for_each_attempt_and_adds_to_the_gate()
    {
        int faults = 0;
        var keys = new List<ZabbixPipelineKey>();
        using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder().WithServer("127.0.0.1:1")
            .ConfigureResilience(resilience => resilience.Request.Retry.Delay = TimeSpan.Zero)
            .AddResilience((pipeline, context) =>
            {
                keys.Add(context.PipelineKey);
                pipeline.AddChaosFault(1.0, () =>
                {
                    Interlocked.Increment(ref faults);
                    return new IOException("injected");
                });
            })
            .Build();

        await Assert.ThrowsAsync<IOException>(() => wire.GetStatusAsync(Cancel));            // a read: each attempt faults
        int read = Interlocked.Exchange(ref faults, 0);
        await Assert.ThrowsAsync<IOException>(() => wire.SendAsync([Value], Cancel));         // a write: the strategy's failure is committed
        int write = faults;

        Assert.Equal((4, 1), (read, write));
        Assert.Equal(new ZabbixPipelineKey(typeof(ZabbixWireClient), Options.DefaultName, ZabbixConnectionRole.Request), Assert.Single(keys));
    }

    [Fact]
    public async Task A_send_loop_s_delivery_through_a_client_is_one_attempt_never_the_request_pipeline_s()
    {
        int calls = 0;
        using var wire = new ZabbixWireClient((_, _) =>
        {
            Interlocked.Increment(ref calls);
            var refused = new SocketException((int)SocketError.ConnectionRefused);
            ZabbixUnsent.Mark(refused);                                                       // what the gate would send again
            return ValueTask.FromException<ReadOnlyMemory<byte>>(refused);
        }, new ZabbixWireClientOptions().RetryingAtOnce(), null, null, null);

        ZabbixSendOutcome outcome = await wire.DeliverAsync([Value], Cancel);

        Assert.Equal((ZabbixSendOutcome.Retried, 1), (outcome, calls));                       // the loop retries on its Upload, alone
    }

    // ----- deadlines ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_call_that_outlasts_the_request_total_fails_as_a_timeout()
    {
        var time = new FakeTimeProvider();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var wire = new ZabbixWireClient((_, token) =>
        {
            asked.TrySetResult();
            return new ValueTask<ReadOnlyMemory<byte>>(new TaskCompletionSource<ReadOnlyMemory<byte>>().Task.WaitAsync(token));
        }, new ZabbixWireClientOptions(), null, time, null);

        Task call = wire.GetStatusAsync(Cancel);
        await asked.Task.WaitAsync(Guard, Cancel);
        time.Advance(TimeSpan.FromSeconds(30));

        TimeoutException timedOut = await Assert.ThrowsAsync<TimeoutException>(() => call.WaitAsync(Guard, Cancel));
        Assert.IsType<TimeoutRejectedException>(timedOut.InnerException);
    }

    [Fact]
    public async Task A_read_from_an_agent_whose_check_timeout_outlasts_the_request_total_is_not_cut_short()
    {
        // The agent is told 40 s, longer than the request's 30 s total. The check timeout promises the read is not cut short,
        // so the total gives a read from an agent at least what one attempt may take (the connect, the check's timeout and
        // a second): 33 s in, the call still waits and the agent's answer counts.
        var time = new FakeTimeProvider();
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var agent = new FramesTests.Peer(async (stream, _, stopping) =>
        {
            await answer.Task.WaitAsync(stopping);
            await ZabbixHeader.WriteAsync(stream, """{"version":"7.0.0","variant":1,"data":[{"value":"42"}]}"""u8.ToArray(), stopping);
        });
        using var wire = new ZabbixWireClient(new ZabbixWireClientOptions { CheckTimeout = TimeSpan.FromSeconds(40) }, null, time, null);

        Task<ZabbixAgentAnswer> reading = wire.GetAgentItemAsync(agent.Node.ToString(), "slow.check", Cancel);
        await agent.Frames.Reader.ReadAsync(Cancel).AsTask().WaitAsync(Guard, Cancel);     // the agent has the request
        time.Advance(TimeSpan.FromSeconds(33));
        answer.SetResult();

        Assert.Equal("42", (await reading.WaitAsync(Guard, Cancel)).Value);
    }

    [Fact]
    public async Task A_configuration_exchange_has_600_seconds_once_connected_and_any_other_exchange_its_timeout()
    {
        var time = new FakeTimeProvider();
        Channel<TaskCompletionSource> asked = Channel.CreateUnbounded<TaskCompletionSource>();
        await using var slow = new FramesTests.Peer(async (stream, _, stopping) =>
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await asked.Writer.WriteAsync(release, stopping);
            await release.Task.WaitAsync(stopping);
            await ZabbixHeader.WriteAsync(stream, "{}"u8.ToArray(), stopping);
        });
        using var link = new ZabbixNodeLink([slow.Node], new ZabbixConnectionOptions { Timeout = TimeSpan.FromSeconds(10) }, time, null, null);

        // proxy config: 30 seconds pass, more than the timeout, and the reply still counts.
        Task<ReadOnlyMemory<byte>> config = link.Exchange(followRedirects: false, allowLarge: true, ZabbixActiveProxy.ConfigExchangeTimeout)("""{"request":"proxy config"}"""u8.ToArray(), Cancel).AsTask();
        TaskCompletionSource first = await asked.Reader.ReadAsync(Cancel).AsTask().WaitAsync(Guard, Cancel);
        time.Advance(TimeSpan.FromSeconds(30));
        first.SetResult();
        ReadOnlyMemory<byte> configured = await config.WaitAsync(Guard, Cancel);

        // Any other exchange: the timeout bounds it, the connect and the reply together.
        Task<ReadOnlyMemory<byte>> data = link.Exchange(followRedirects: false)("""{"request":"proxy data"}"""u8.ToArray(), Cancel).AsTask();
        TaskCompletionSource second = await asked.Reader.ReadAsync(Cancel).AsTask().WaitAsync(Guard, Cancel);
        time.Advance(TimeSpan.FromSeconds(30));
        await Assert.ThrowsAsync<TimeoutException>(() => data.WaitAsync(Guard, Cancel));
        second.SetResult();

        Assert.Equal("{}", Encoding.UTF8.GetString(configured.Span));
        Assert.Equal(TimeSpan.FromSeconds(600), ZabbixActiveProxy.ConfigExchangeTimeout);
    }

    // ----- where the policy comes from --------------------------------------------------------------------------------

    [Fact]
    public async Task A_built_a_constructed_and_a_registered_client_each_retry_as_their_options_say_and_a_reload_reaches_the_registered_one()
    {
        await using var cut = new FramesTests.Peer(FramesTests.Peer.Reset);
        using ZabbixWireClient built = ZabbixWireClient.CreateBuilder().WithServer(cut.Node.ToString())
            .ConfigureResilience(resilience =>
            {
                resilience.Request.Retry.MaxRetryAttempts = 1;
                resilience.Request.Retry.Delay = TimeSpan.Zero;
            })
            .Build();
        ZabbixWireClientOptions options = new ZabbixWireClientOptions { Server = cut.Node.ToString() }.RetryingAtOnce();
        options.Resilience.Request.Retry.MaxRetryAttempts = 2;
        using var constructed = new ZabbixWireClient(options);
        IConfigurationRoot section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Server"] = cut.Node.ToString(),
            ["Resilience:Request:Retry:MaxRetryAttempts"] = "4",
            ["Resilience:Request:Retry:Delay"] = "00:00:00",
        }).Build();
        var services = new ServiceCollection();
        services.AddZabbixWireClient("bound").Bind(section);
        await using ServiceProvider provider = services.BuildValidated();
        ZabbixWireClient registered = provider.GetRequiredService<IZabbixWireClientFactory>().CreateClient("bound");

        await Record.ExceptionAsync(() => built.GetStatusAsync(Cancel));
        int fromTheBuilder = Take(cut);
        await Record.ExceptionAsync(() => constructed.GetStatusAsync(Cancel));
        int fromTheConstructor = Take(cut);
        await Record.ExceptionAsync(() => registered.GetStatusAsync(Cancel));
        int fromTheSection = Take(cut);
        section["Resilience:Request:Retry:MaxRetryAttempts"] = "1";
        section.Reload();
        await Record.ExceptionAsync(() => registered.GetStatusAsync(Cancel));
        int afterTheReload = Take(cut);

        Assert.Equal((2, 3, 5, 2), (fromTheBuilder, fromTheConstructor, fromTheSection, afterTheReload));
    }

    [Fact]
    public async Task A_pipeline_polly_refuses_fails_the_build_and_the_first_request_with_polly_s_reason()
    {
        InvalidOperationException built = Assert.Throws<InvalidOperationException>(() => ZabbixWireClient.CreateBuilder().WithServer("127.0.0.1")
            .ConfigureResilience(resilience => resilience.Request.Retry.MaxRetryAttempts = 0).Build());
        using var constructed = new ZabbixWireClient(new ZabbixWireClientOptions { Server = "127.0.0.1", Resilience = { Request = { TotalTimeout = TimeSpan.FromMilliseconds(1) } } });

        InvalidOperationException asked = await Assert.ThrowsAsync<InvalidOperationException>(() => constructed.PingAsync(Cancel));

        Assert.Contains("Request", built.Message, StringComparison.Ordinal);
        Assert.Contains("MaxRetryAttempts", built.Message, StringComparison.Ordinal);
        Assert.Contains("Request: TotalTimeout must be from 10 milliseconds to a day", asked.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_role_starts_with_the_decision_s_defaults()
    {
        var resilience = new ZabbixResilienceOptions();

        Assert.Equal((3, TimeSpan.FromSeconds(2), (TimeSpan?)null, DelayBackoffType.Exponential, true, (TimeSpan?)TimeSpan.FromSeconds(30)), Shape(resilience.Request));
        Assert.Equal((int.MaxValue, TimeSpan.FromSeconds(2), (TimeSpan?)TimeSpan.FromSeconds(60), DelayBackoffType.Exponential, true, (TimeSpan?)null), Shape(resilience.Config));
        Assert.Equal((int.MaxValue, TimeSpan.FromMilliseconds(500), (TimeSpan?)TimeSpan.FromSeconds(5), DelayBackoffType.Exponential, true, (TimeSpan?)null), Shape(resilience.Upload));

        static (int, TimeSpan, TimeSpan?, DelayBackoffType, bool, TimeSpan?) Shape(ZabbixPipelineOptions role)
            => (role.Retry.MaxRetryAttempts, role.Retry.Delay, role.Retry.MaxDelay, role.Retry.BackoffType, role.Retry.UseJitter, role.TotalTimeout);
    }

    // ----- telemetry -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_registered_client_s_pipeline_reports_under_its_role_its_name_and_its_request()
    {
        using var attempts = new MetricCollector<double>((object?)null, "Polly", "resilience.polly.strategy.attempt.duration");
        await using var answering = new FramesTests.Peer((stream, _, stopping) => ZabbixHeader.WriteAsync(stream, """{"response":"success"}"""u8.ToArray(), stopping));
        var services = new ServiceCollection();
        services.AddZabbixWireClient("telemetry-names").WithServer(answering.Node.ToString());
        await using ServiceProvider provider = services.BuildValidated();

        await provider.GetRequiredService<IZabbixWireClientFactory>().CreateClient("telemetry-names").PingAsync(Cancel);

        CollectedMeasurement<double> attempt = Assert.Single(attempts.GetMeasurementSnapshot(), measurement => "telemetry-names".Equals(measurement.Tags.GetValueOrDefault("pipeline.instance")));
        Assert.Equal(("ZabbixWireClient.Request", "status.get"), (attempt.Tags["pipeline.name"], attempt.Tags["operation.key"]));
    }

    [Fact]
    public async Task Polly_logs_a_zabbix_pipeline_s_retries_at_debug_and_leaves_the_application_s_other_pipelines_as_they_are()
    {
        var logs = new FakeLogCollector();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(logs)).SetMinimumLevel(LogLevel.Trace));
        services.AddZabbixWireClient("quiet").WithServer("127.0.0.1:1").ConfigureResilience(resilience => resilience.Request.Retry.Delay = TimeSpan.Zero);
        services.AddResiliencePipeline("the-application-s", pipeline => pipeline.AddRetry(new RetryStrategyOptions { Delay = TimeSpan.Zero, MaxRetryAttempts = 1 }));
        await using ServiceProvider provider = services.BuildValidated();

        await Record.ExceptionAsync(() => provider.GetRequiredService<IZabbixWireClientFactory>().CreateClient("quiet").GetStatusAsync(Cancel));
        await Record.ExceptionAsync(async () => await provider.GetRequiredService<Polly.Registry.ResiliencePipelineProvider<string>>().GetPipeline("the-application-s")
            .ExecuteAsync(static _ => ValueTask.FromException(new IOException("down")), Cancel));

        IReadOnlyList<FakeLogRecord> retries = [.. logs.GetSnapshot().Where(record => record.Category == "Polly" && record.Message.Contains("OnRetry", StringComparison.Ordinal))];
        Assert.All(retries.Where(record => record.Message.Contains("ZabbixWireClient.Request", StringComparison.Ordinal)), record => Assert.Equal(LogLevel.Debug, record.Level));
        Assert.Contains(retries, record => record.Message.Contains("ZabbixWireClient.Request", StringComparison.Ordinal));
        Assert.Contains(retries, record => record.Message.Contains("the-application-s", StringComparison.Ordinal) && record.Level == LogLevel.Warning);
    }
}
