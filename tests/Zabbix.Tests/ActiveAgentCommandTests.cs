// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static Community.Zabbix.Tests.ActiveAgentTests;

namespace Community.Zabbix.Tests;

/// <summary>
/// The remote commands a server hands an active agent (<c>commands</c> in its <c>active checks</c> answer): run as
/// <c>system.run</c> under the agent's key rules, once for each id, and answered in an <c>agent data</c> of their own.
/// </summary>
public sealed class ActiveAgentCommandTests
{
    private const string Success = """{"response":"success","info":"processed: 1; failed: 0; total: 1; seconds spent: 0.000055"}""";

    private static Func<string, int, string> Commands(string commands)
        => (kind, _) => kind == "active checks" ? $$"""{"response":"success","config_revision":1,"data":[],"commands":[{{commands}}]}""" : Success;

    private static async Task RunAsync(Func<string, int, string> script, Action<IZabbixActiveAgentBuilder> items,
        Func<FakeServer, WatchedClock, LogProbe, ZabbixActiveAgentDestination, Task> test, Action<ZabbixActiveAgentOptions>? configure = null)
    {
        await using FakeServer server = await FakeServer.StartAsync(script);
        using var logs = new LogProbe();
        var time = new WatchedClock();
        await using ServiceProvider provider = Agent("commands", server.Node, time, logs, o => { o.WaitForServerAtStart = true; configure?.Invoke(o); }, items);
        var hosted = (IHostedLifecycleService)provider.GetServices<IHostedService>().Single();
        await hosted.StartingAsync(TestContext.Current.CancellationToken);
        await hosted.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            ZabbixActiveAgentDestination destination = provider.GetRequiredKeyedService<ZabbixActiveAgent>("commands").Sessions[0];
            await test(server, time, logs, destination);
        }
        finally
        {
            await hosted.StoppingAsync(TestContext.Current.CancellationToken);
            await hosted.StopAsync(TestContext.Current.CancellationToken);
            await hosted.StoppedAsync(TestContext.Current.CancellationToken);
        }
    }

    private static async Task<JsonElement> ResultAsync(FakeServer server)
        => Assert.Single((await server.NextAsync("agent data").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)).GetProperty("commands").EnumerateArray());

    [Theory]
    [InlineData(1, "wait")]
    [InlineData(0, "nowait")]
    public Task A_command_runs_as_the_check_system_run_and_its_output_goes_back_under_its_id(int wait, string mode)
        => RunAsync(Commands($$"""{"command":"uptime, please","id":7,"wait":{{wait}},"timeout":"3s"}"""),
            items => items.AllowKey("system.run[*]").AddItem("system.run", key => string.Join('|', key.Parameters)),
            async (server, _, _, _) =>
            {
                JsonElement result = await ResultAsync(server);

                Assert.Equal((7, "uptime, please|" + mode), (result.GetProperty("id").GetInt32(), result.GetProperty("value").GetString()));
                Assert.False(result.TryGetProperty("error", out _));
            });

    [Fact]
    public Task A_command_the_key_rules_do_not_allow_does_not_run_and_is_reported_as_failed_with_the_reason()
        => RunAsync(Commands("""{"command":"uptime","id":7,"wait":1}"""), items => items.AddItem("system.run", _ => "ran"),
            async (server, _, _, _) =>
            {
                JsonElement result = await ResultAsync(server);

                Assert.False(result.TryGetProperty("value", out _));
                Assert.NotEmpty(result.GetProperty("error").GetString()!);
            });

    [Fact]
    public async Task A_command_the_server_repeats_runs_once_and_its_text_is_in_no_log()
    {
        int runs = 0;
        await RunAsync(Commands("""{"command":"echo hunter2","id":7,"wait":1},{"command":"echo hunter2","id":7,"wait":1},{"command":"echo two","id":8,"wait":1}"""),
            items => items.AllowKey("system.run[*]").AddItem("system.run", _ => Interlocked.Increment(ref runs).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            async (server, _, logs, _) =>
            {
                int[] ids = [(await ResultAsync(server)).GetProperty("id").GetInt32(), (await ResultAsync(server)).GetProperty("id").GetInt32()];

                Assert.Equal([7, 8], ids.Order());
                Assert.Equal(2, runs);
                Assert.Equal(2, logs.Events.Count(entry => entry.Id == 3212));
                Assert.DoesNotContain(logs.Messages, message => message.Contains("hunter2", StringComparison.Ordinal));
            });
    }

    [Fact]
    public Task A_result_the_server_never_takes_is_offered_for_an_hour_and_then_logged_as_lost()
        => RunAsync((kind, nth) => kind == "agent data" ? "not json" : Commands("""{"command":"uptime","id":7,"wait":1}""")(kind, nth),
            items => items.AllowKey("system.run[*]").AddItem("system.run", _ => "up"),
            async (server, time, logs, _) =>
            {
                await ResultAsync(server);
                Task lost = logs.WaitForAsync(3213);
                await time.StepUntilAsync(lost, TimeSpan.FromMinutes(5));

                Assert.Equal(LogLevel.Warning, Assert.Single(logs.Events, entry => entry.Id == 3213).Level);
            });

    [Fact]
    public Task A_blocked_command_worker_bounds_the_queue_and_an_excess_command_is_retried()
    {
        string commands = string.Join(',', Enumerable.Range(1, ZabbixActiveAgentDestination.CommandQueueCapacity + 1)
            .Select(id => $$"""{"command":"echo {{id}}","id":{{id}},"wait":1}"""));
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int runs = 0;
        return RunAsync(Commands(commands),
            items => items.AllowKey("system.run[*]").AddItem("system.run", async (ZabbixItemKey _, CancellationToken token) =>
            {
                running.TrySetResult();
                await release.Task.WaitAsync(token);
                Interlocked.Increment(ref runs);
                return "ran";
            }),
            async (server, time, logs, destination) =>
            {
                await server.NextAsync("active checks").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                await running.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                Assert.Equal(LogLevel.Warning, Assert.Single(logs.Events, entry => entry.Id == 3214).Level);

                (int remembered, long bytes) = destination.CommandRetention;
                Assert.Equal(ZabbixActiveAgentDestination.CommandQueueCapacity, remembered);
                Assert.InRange(bytes, 1, ZabbixActiveAgentDestination.CommandQueueBytes);

                release.TrySetResult();
                var ids = new List<int>();
                for (int i = 0; i < ZabbixActiveAgentDestination.CommandQueueCapacity; i++)
                    ids.Add((await ResultAsync(server)).GetProperty("id").GetInt32());
                time.Advance(TimeSpan.FromMinutes(1));
                await server.NextAsync("active checks").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                ids.Add((await ResultAsync(server)).GetProperty("id").GetInt32());

                Assert.Equal(Enumerable.Range(1, ZabbixActiveAgentDestination.CommandQueueCapacity + 1), ids);
                Assert.Equal(ZabbixActiveAgentDestination.CommandQueueCapacity + 1, runs);
            },
            configure: options => { options.MaxConcurrentChecks = 1; options.RefreshInterval = TimeSpan.FromMinutes(1); });
    }

    [Fact]
    public Task Command_text_is_byte_bounded_and_the_server_can_retry_what_did_not_fit()
    {
        int characters = checked((int)(ZabbixActiveAgentDestination.CommandQueueBytes / sizeof(char) / 2 + 1));
        string text = new('x', characters);
        string commands = $$"""{"command":"{{text}}","id":1,"wait":1},{"command":"{{text}}","id":2,"wait":1}""";
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return RunAsync(Commands(commands),
            items => items.AllowKey("system.run[*]").AddItem("system.run", async (ZabbixItemKey _, CancellationToken token) =>
            {
                running.TrySetResult();
                await release.Task.WaitAsync(token);
                return "ran";
            }),
            async (server, time, _, destination) =>
            {
                await server.NextAsync("active checks").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                await running.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

                Assert.Equal((1, (long)characters * sizeof(char)), destination.CommandRetention);

                release.TrySetResult();
                Assert.Equal(1, (await ResultAsync(server)).GetProperty("id").GetInt32());
                using (var guard = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                {
                    while (destination.CommandRetention.Bytes != 0)
                    {
                        guard.Token.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
                time.Advance(TimeSpan.FromMinutes(1));
                await server.NextAsync("active checks").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

                Assert.Equal(2, (await ResultAsync(server)).GetProperty("id").GetInt32());
            },
            configure: options => { options.MaxConcurrentChecks = 1; options.RefreshInterval = TimeSpan.FromMinutes(1); });
    }

    [Fact]
    public Task A_command_id_expires_without_another_active_checks_reply()
    {
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return RunAsync(Commands("""{"command":"uptime","id":7,"wait":1,"timeout":"2h"}"""),
            items => items.AllowKey("system.run[*]").AddItem("system.run", async (ZabbixItemKey _, CancellationToken token) =>
            {
                running.TrySetResult();
                await release.Task.WaitAsync(token);
                return "up";
            }),
            async (server, time, _, destination) =>
            {
                await server.NextAsync("active checks").WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                await running.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                Assert.Equal(1, destination.CommandRetention.Remembered);

                time.Advance(TimeSpan.FromHours(1));
                using (var guard = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                {
                    while (destination.CommandRetention.Remembered != 0)
                    {
                        guard.Token.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
                release.TrySetResult();
                await ResultAsync(server);

                Assert.Single(server.Order, request => request == "active checks");
            });
    }
}
