// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Polly;
using Polly.Registry;

namespace Community.Zabbix.Tests;

/// <summary>
/// The agents' connection policies (docs/adr/0014-connection-resilience.md): the active agent's item list backs off a
/// failure and a refusal on its Config pipeline, from 2 seconds and doubling, instead of waiting for its next tick; each
/// agent's uploads wait as its options' Upload says; each destination has its own pipelines, named after it; a batch the
/// retries run out on is dropped and said so; and an agent's own sends never go through a wire client's pipeline. The fake
/// clock only moves once the agent is waiting on it (<see cref="WatchedClock"/>), and a pipeline's delay is the timer it
/// creates, so the backoff here is Polly's without jitter.
/// </summary>
public sealed class AgentResilienceTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(15);
    private const string Refused = """{"response":"failed","info":"host [edge-01] not found"}""";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static int Count(ActiveAgentTests.FakeServer server, string kind) => server.Order.Count(seen => seen == kind);

    private static TimeSpan[] Backoff => [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    // ----- the item list on Config ----------------------------------------------------------------------------------------

    [Fact]
    public async Task A_refused_item_list_is_asked_for_again_with_backoff_not_at_the_next_tick()
    {
        await using ActiveAgentTests.FakeServer server = await ActiveAgentTests.FakeServer.StartAsync((kind, nth) => kind != "active checks" ? ActiveAgentTests.Success : nth < 3 ? Refused : ActiveAgentTests.Items);
        var time = new WatchedClock();
        using var logs = new LogProbe();
        using ServiceProvider provider = ActiveAgentTests.Agent("refused-list", server.Node, time, logs, o =>
        {
            o.RefreshInterval = TimeSpan.FromSeconds(5);
            o.Resilience.Config.Retry.UseJitter = false;                                       // the backoff's own delays: 2, 4 and 8 seconds
        });
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();

        await hosted.StartingAsync(Cancel);                                                    // the first ask: refused
        await hosted.StartAsync(Cancel);
        var asked = new List<int>();
        foreach (TimeSpan delay in Backoff)
        {
            await time.WaitForTimerAsync(delay, Cancel).WaitAsync(Guard, Cancel);
            asked.Add(Count(server, "active checks"));
            time.Advance(delay);
        }
        await logs.WaitForAsync(3200).WaitAsync(Guard, Cancel);                               // the fourth ask: the item list
        await ActiveAgentTests.StopAsync(hosted);

        Assert.Equal([1, 2, 3], asked);                                                        // none before its delay, none at the 5 s tick
        Assert.Equal(3, logs.Events.Count(entry => entry.Id == 3201 && entry.Level == LogLevel.Warning));
    }

    [Theory]
    [InlineData("""{"response":"success","config_revision":1}""")]
    [InlineData("""{"response":"success","config_revision":-1,"data":[]}""")]
    public async Task An_invalid_initial_check_list_backs_off_and_retries_from_revision_zero(string incomplete)
    {
        await using ActiveAgentTests.FakeServer server = await ActiveAgentTests.FakeServer.StartAsync((kind, nth) =>
            kind != "active checks" ? ActiveAgentTests.Success : nth == 0 ? incomplete : ActiveAgentTests.Items);
        var time = new WatchedClock();
        using var logs = new LogProbe();
        using ServiceProvider provider = ActiveAgentTests.Agent("initial-list", server.Node, time, logs,
            o => o.Resilience.Config.Retry.UseJitter = false);
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();

        await hosted.StartingAsync(Cancel);
        await hosted.StartAsync(Cancel);
        try
        {
            var session = provider.GetRequiredKeyedService<ZabbixActiveAgent>("initial-list").Sessions[0];
            await server.NextAsync("active checks").WaitAsync(Guard, Cancel);
            await logs.WaitForAsync(3202).WaitAsync(Guard, Cancel);
            Assert.Null(session.Status.LastConfigured);
            Assert.Empty(session.Assignments);
            await time.WaitForTimerAsync(Backoff[0], Cancel).WaitAsync(Guard, Cancel);
            time.Advance(Backoff[0]);
            var retry = await server.NextAsync("active checks").WaitAsync(Guard, Cancel);
            Assert.Equal(0, retry.GetProperty("config_revision").GetInt64());
            await logs.WaitForAsync(3200).WaitAsync(Guard, Cancel);
            Assert.Equal(4, session.Assignments.Count);
        }
        finally
        {
            await ActiveAgentTests.StopAsync(hosted);
        }
    }

    [Fact]
    public async Task An_item_list_that_cannot_be_fetched_is_asked_for_again_with_backoff()
    {
        var time = new WatchedClock();
        using var logs = new LogProbe();
        using ServiceProvider provider = ActiveAgentTests.Agent("unreachable-list", new ZabbixServerNode("127.0.0.1", ClosedPorts.Next()), time, logs, o =>
        {
            o.RefreshInterval = TimeSpan.FromSeconds(5);
            o.Resilience.Config.Retry.UseJitter = false;
        });
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();

        await hosted.StartingAsync(Cancel);                                                    // the first ask: no node takes it
        await hosted.StartAsync(Cancel);
        var failed = new List<int>();
        foreach (TimeSpan delay in Backoff)
        {
            await time.WaitForTimerAsync(delay, Cancel).WaitAsync(Guard, Cancel);
            failed.Add(logs.Events.Count(entry => entry.Id == 3202));
            time.Advance(delay);
        }
        await ActiveAgentTests.StopAsync(hosted);

        Assert.Equal([1, 2, 3], failed);
    }

    [Fact]
    public async Task An_agent_constructed_without_a_container_backs_off_on_the_pipelines_its_options_describe()
    {
        await using ActiveAgentTests.FakeServer server = await ActiveAgentTests.FakeServer.StartAsync((kind, _) => kind == "active checks" ? Refused : ActiveAgentTests.Success);
        var time = new WatchedClock();
        var options = new ZabbixActiveAgentOptions
        {
            HostName = "edge-01",
            ServerActive = server.Node.ToString(),
            RefreshInterval = TimeSpan.FromDays(1),
            HeartbeatInterval = TimeSpan.Zero,
            IncludeBundledItems = false,
            Connection = { Timeout = TimeSpan.FromDays(1) },
            Resilience = { Config = { Retry = { Delay = TimeSpan.FromSeconds(3), BackoffType = DelayBackoffType.Constant, UseJitter = false } } },
        };
        await using var agent = new ZabbixActiveAgent(options, NullLoggerFactory.Instance, time, null);

        await agent.StartAsync(Cancel);
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(3), Cancel).WaitAsync(Guard, Cancel);
        time.Advance(TimeSpan.FromSeconds(3));
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(3), Cancel).WaitAsync(Guard, Cancel);

        Assert.Equal(2, Count(server, "active checks"));
    }

    // ----- the uploads on Upload ---------------------------------------------------------------------------------------

    [Fact]
    public async Task An_agent_s_upload_waits_as_its_options_and_their_section_say_and_a_reload_reaches_it()
    {
        var time = new WatchedClock();
        IConfigurationRoot section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServerActive"] = "zbx-1",
            ["Resilience:Upload:Retry:Delay"] = "00:00:04",
            ["Resilience:Upload:Retry:BackoffType"] = "Constant",
            ["Resilience:Upload:Retry:UseJitter"] = "false",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(time);
        services.AddZabbixPushAgent("configured").AddServerActive("zbx-1").ConfigureResilience(resilience =>
        {
            resilience.Upload.Retry.Delay = TimeSpan.FromSeconds(3);
            resilience.Upload.Retry.BackoffType = DelayBackoffType.Constant;
            resilience.Upload.Retry.UseJitter = false;
        });
        services.AddZabbixActiveAgent("bound").Bind(section);
        await using ServiceProvider provider = services.BuildValidated();
        ResiliencePipelineProvider<ZabbixPipelineKey> pipelines = provider.GetRequiredService<ResiliencePipelineProvider<ZabbixPipelineKey>>();

        TimeSpan configured = await DelayAsync(pipelines.GetPipeline(new ZabbixPipelineKey(typeof(ZabbixPushAgent), "configured", ZabbixConnectionRole.Upload)), time);
        TimeSpan bound = await DelayAsync(pipelines.GetPipeline(new ZabbixPipelineKey(typeof(ZabbixActiveAgent), "bound", ZabbixConnectionRole.Upload)), time);
        section["Resilience:Upload:Retry:Delay"] = "00:00:02";
        section.Reload();
        TimeSpan reloaded = await DelayAsync(pipelines.GetPipeline(new ZabbixPipelineKey(typeof(ZabbixActiveAgent), "bound", ZabbixConnectionRole.Upload)), time);

        Assert.Equal((TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(2)), (configured, bound, reloaded));
    }

    // How long an Upload pipeline waits before it offers a batch again: a delivery that answers Retried, then Delivered.
    private static async Task<TimeSpan> DelayAsync(ResiliencePipeline pipeline, WatchedClock time)
    {
        int attempts = 0;
        Task<ZabbixSendOutcome> delivering = pipeline.ExecuteAsync(
            _ => ValueTask.FromResult(Interlocked.Increment(ref attempts) == 1 ? ZabbixSendOutcome.Retried : ZabbixSendOutcome.Delivered), Cancel).AsTask();
        TimeSpan delay = await time.Created.ReadAsync(Cancel).AsTask().WaitAsync(Guard, Cancel);   // the retry's timer, the only one
        time.Advance(delay);
        Assert.Equal(ZabbixSendOutcome.Delivered, await delivering.WaitAsync(Guard, Cancel));
        return delay;
    }

    [Fact]
    public async Task A_send_loop_offers_a_batch_again_after_the_delay_its_context_gives()
    {
        var logs = new FakeLogCollector();
        var time = new WatchedClock();
        int attempts = 0;
        await using var store = new ZabbixMemoryStore<int>();
        store.TryWrite(1);
        store.Complete();
        var context = new ZabbixSendLoopContext
        {
            Resilience = new ZabbixResilienceOptions { Upload = { Retry = { Delay = TimeSpan.FromSeconds(3), BackoffType = DelayBackoffType.Constant, UseJitter = false } } },
            Time = time,
            Logger = new FakeLogger(logs),
        };

        Task<long> draining = ZabbixSendLoop.RunAsync<int>(store, (_, _) => ValueTask.FromResult(Interlocked.Increment(ref attempts) < 3 ? ZabbixSendOutcome.Retried : ZabbixSendOutcome.Delivered), context, Cancel);
        for (int retry = 0; retry < 2; retry++)
        {
            await time.WaitForTimerAsync(TimeSpan.FromSeconds(3), Cancel).WaitAsync(Guard, Cancel);
            time.Advance(TimeSpan.FromSeconds(3));
        }
        long taken = await draining.WaitAsync(Guard, Cancel);

        Assert.Equal((1L, 3), (taken, attempts));
        Assert.Equal([3d, 3d], logs.GetSnapshot().Where(record => record.Id.Id == 3104).Select(record => double.Parse(record.GetStructuredStateValue("DelaySeconds")!, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task A_batch_the_upload_s_retries_run_out_on_is_dropped_and_said_so()
    {
        var logs = new FakeLogCollector();
        int attempts = 0;
        await using var store = new ZabbixMemoryStore<int>();
        store.TryWrite(1);
        store.TryWrite(2);
        store.Complete();
        var context = new ZabbixSendLoopContext
        {
            Send = new ZabbixSendOptions { BatchSize = 1 },
            Resilience = new ZabbixResilienceOptions { Upload = { Retry = { MaxRetryAttempts = 2, Delay = TimeSpan.Zero } } },
            Time = new FakeTimeProvider(),
            Logger = new FakeLogger(logs),
        };

        long taken = await ZabbixSendLoop.RunAsync<int>(store, (batch, _) =>
        {
            Interlocked.Increment(ref attempts);
            return batch[0] == 1 ? ValueTask.FromResult(ZabbixSendOutcome.Retried) : ValueTask.FromException<ZabbixSendOutcome>(new IOException("down"));
        }, context, Cancel).WaitAsync(Guard, Cancel);

        Assert.Equal((2L, 6), (taken, attempts));                                             // each batch: the attempt and two retries, then dropped
        FakeLogRecord[] given = [.. logs.GetSnapshot().Where(record => record.Id.Id == 3108)];
        Assert.Equal(2, given.Length);
        Assert.All(given, record => Assert.Equal((LogLevel.Error, "3"), (record.Level, record.GetStructuredStateValue("Attempts"))));   // the batch is lost for good
        Assert.Null(given[0].Exception);                                                       // a delivery that answered Retried
        Assert.IsType<IOException>(given[1].Exception);                                        // a failure the loop would have kept
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_batch_whose_last_attempt_fails_as_the_drain_window_closes_stays_in_the_store(bool throws)
    {
        var logs = new FakeLogCollector();
        using var abandoning = new CancellationTokenSource();
        await using var store = new ListBackedStore<int>();
        await store.WriteAsync(1, Cancel);
        store.Complete();
        var context = new ZabbixSendLoopContext { Time = new FakeTimeProvider(), Logger = new FakeLogger(logs) };

        long taken = await ZabbixSendLoop.RunAsync<int>(store, async (_, _) =>
        {
            await abandoning.CancelAsync();                                                   // the stop's window closes while the attempt fails
            return throws ? throw new IOException("down") : new ZabbixDelivery(ZabbixSendOutcome.Retried);
        }, context, ZabbixSendLoop.PipelineOf(context), operationKey: null, Cancel, abandoning.Token).WaitAsync(Guard, Cancel);

        Assert.Equal((0L, 1), (taken, store.Count));
        Assert.DoesNotContain(logs.GetSnapshot(), record => record.Id.Id == 3108);
    }

    [Fact]
    public async Task A_should_handle_that_narrows_the_upload_to_nothing_tries_a_batch_once()
    {
        var logs = new FakeLogCollector();
        int attempts = 0;
        await using var store = new ZabbixMemoryStore<int>();
        store.TryWrite(1);
        store.Complete();
        var context = new ZabbixSendLoopContext
        {
            Resilience = new ZabbixResilienceOptions { Upload = { Retry = { ShouldHandle = _ => PredicateResult.False() } } },
            Time = new FakeTimeProvider(),
            Logger = new FakeLogger(logs),
        };

        long taken = await ZabbixSendLoop.RunAsync<int>(store, (_, _) =>
        {
            Interlocked.Increment(ref attempts);
            return ValueTask.FromResult(ZabbixSendOutcome.Held);
        }, context, Cancel).WaitAsync(Guard, Cancel);

        Assert.Equal((1L, 1), (taken, attempts));
        Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 3108);
    }

    [Fact]
    public void A_send_loop_refuses_an_upload_polly_refuses_as_its_argument()
    {
        var context = new ZabbixSendLoopContext { Resilience = new ZabbixResilienceOptions { Upload = { Retry = { MaxRetryAttempts = 0 } } } };

        ArgumentException refused = Assert.Throws<ArgumentException>(Run);

        Assert.Equal("context", refused.ParamName);
        Assert.Contains("MaxRetryAttempts", refused.Message, StringComparison.Ordinal);

        // The refusal is the call's, before a task: a usage error is thrown where the loop is started.
        void Run() => _ = ZabbixSendLoop.RunAsync(AsyncEnumerable.Empty<int>(), (_, _) => ValueTask.FromResult(ZabbixSendOutcome.Delivered), context, Cancel);
    }

    // ----- destinations, names, and what never stacks --------------------------------------------------------------------

    [Fact]
    public async Task Each_destination_of_a_running_agent_retries_on_its_own_pipeline_named_after_it()
    {
        using var attempts = new MetricCollector<double>((object?)null, "Polly", "resilience.polly.strategy.attempt.duration");
        await using ActiveAgentTests.FakeServer a = await ActiveAgentTests.FakeServer.StartAsync((kind, _) => kind == "active checks" ? Refused : ActiveAgentTests.Success);
        await using ActiveAgentTests.FakeServer b = await ActiveAgentTests.FakeServer.StartAsync((kind, _) => kind == "active checks" ? Refused : ActiveAgentTests.Success);
        var time = new WatchedClock();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(time);
        services.AddZabbixActiveAgent("two-destinations").AddServerActive(new DnsEndPoint(a.Node.Host, a.Node.Port)).AddServerActive(new DnsEndPoint(b.Node.Host, b.Node.Port))
            .Configure(o =>
            {
                o.RefreshInterval = TimeSpan.FromDays(1);
                o.HeartbeatInterval = TimeSpan.Zero;
                o.IncludeBundledItems = false;
                o.Connection.Timeout = TimeSpan.FromDays(1);
            })
            .ConfigureResilience(resilience => resilience.Config.Retry.UseJitter = false);
        await using ServiceProvider provider = services.BuildValidated();
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();

        await hosted.StartingAsync(Cancel);                                                    // each destination's first ask: refused
        await hosted.StartAsync(Cancel);                                                       // each backs off on its own pipeline
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(2), Cancel).WaitAsync(Guard, Cancel);
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(2), Cancel).WaitAsync(Guard, Cancel);
        ResiliencePipelineProvider<ZabbixPipelineKey> pipelines = provider.GetRequiredService<ResiliencePipelineProvider<ZabbixPipelineKey>>();
        var first = new ZabbixPipelineKey(typeof(ZabbixActiveAgent), "two-destinations", ZabbixConnectionRole.Config, a.Node.ToString());
        var second = new ZabbixPipelineKey(typeof(ZabbixActiveAgent), "two-destinations", ZabbixConnectionRole.Config, b.Node.ToString());
        await ActiveAgentTests.StopAsync(hosted);

        // Both sides sorted: the two ports are the system's, in either order.
        Assert.Equal(
            new[] { $"two-destinations[{a.Node}]", $"two-destinations[{b.Node}]" }.Order(StringComparer.Ordinal),
            attempts.GetMeasurementSnapshot()
                .Where(measurement => "ZabbixActiveAgent.Config".Equals(measurement.Tags.GetValueOrDefault("pipeline.name")) && measurement.Tags.GetValueOrDefault("pipeline.instance") is string instance && instance.StartsWith("two-destinations", StringComparison.Ordinal))
                .Select(measurement => (string)measurement.Tags["pipeline.instance"]!).Distinct().Order(StringComparer.Ordinal));
        Assert.Same(pipelines.GetPipeline(first), pipelines.GetPipeline(first));
        Assert.NotSame(pipelines.GetPipeline(first), pipelines.GetPipeline(second));
    }

    [Fact]
    public async Task An_agent_s_own_sends_never_run_through_a_wire_client_s_request_pipeline()
    {
        await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("unstacked").AddServerActive($"127.0.0.1:{ClosedPorts.Next()}").Build();

        await agent.StartAsync(Cancel);

        Assert.All(agent.Senders, sender => Assert.Null(sender.Pipeline));
    }
}
