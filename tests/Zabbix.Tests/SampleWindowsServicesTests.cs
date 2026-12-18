// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Runtime.Versioning;
using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using WindowsServices;

namespace Community.Zabbix.Tests;

/// <summary>
/// The WindowsServices sample (samples/WindowsServices). Its restart policy on every system, with a restarter and a clock of
/// the test's: off without a list; the two gates, the agent's key rules and the handler's grammar; one restart of a service at a
/// time; the cooldown; the two modes; and a restart that outlives the check's deadline. Its service keys on Windows, and a
/// real restart when the environment names a service.
/// </summary>
public sealed class SampleWindowsServicesTests
{
    private static readonly string[] Listed = ["Spooler", "W3SVC"];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, "127.0.0.1")]
    [InlineData("10.0.0.10", "10.0.0.10")]
    [InlineData("fd00::10", "fd00::10")]
    [InlineData("zbx-server-01", "zbx-server-01")]
    public async Task The_program_s_agent_builds_for_the_server_s_address_or_name_and_for_this_machine_without_one(string? server, string peer)
    {
        // Program.cs's chain with restarts on, built and never run, so nothing listens: ZABBIX_SERVER is the one peer, over
        // the host's key. Off Windows, where the program stops before the chain, it has no service keys.
        RestartPolicy restarts = new Restarts().Policy;
        ZabbixPassiveAgentBuilder builder = ZabbixPassiveAgent.CreateBuilder("web-01").AllowServer(server);
        if (OperatingSystem.IsWindows()) builder.AddItems(new ServiceItems(restarts.Services));
        builder
            .AllowPsk("web-01", new byte[32])
            .AddItem("system.run", restarts.AnswerAsync)
            .Configure(o =>
            {
                foreach (string rule in restarts.KeyRules) o.KeyRules.Add(rule);
            });
        await using ZabbixPassiveAgent agent = builder.Build();

        Assert.Equal([peer], agent.Options.AllowedPeers);
        Assert.Equal(restarts.KeyRules, agent.Options.KeyRules);
    }

    [Fact]
    public void The_rules_allow_each_listed_restart_exactly_and_end_with_the_default_deny()
    {
        RestartPolicy policy = new Restarts().Policy;

        Assert.Equal(["AllowKey=system.run[restart-service Spooler,*]", "AllowKey=system.run[restart-service W3SVC,*]"], policy.KeyRules);
        Assert.Equal([.. policy.KeyRules, "DenyKey=system.run[*]"], ZabbixKeyRules.Parse(policy.KeyRules).Rules);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    public async Task Without_a_list_there_is_no_policy_and_the_agent_answers_no_command(string? list)
    {
        Assert.Null(RestartPolicy.FromList(list, new FakeRestarter(), TimeProvider.System, _ => { }));

        // What the program builds then: no system.run handler and no rule, so Zabbix's default rule denies the command.
        ZabbixAgentAnswer answer = await new ZabbixItemDictionary().AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler,nowait]"), TimeSpan.FromSeconds(3), Cancel);

        Assert.Equal("This agent does not answer the key.", answer.Error);
    }

    [Theory]
    [InlineData("Spool*")]
    [InlineData("Spooler]")]
    [InlineData("Print Spooler")]
    [InlineData("\"Spooler\"")]
    [InlineData("Spooler;calc")]
    [InlineData("")]
    public void A_name_that_could_widen_a_rule_or_change_the_command_is_refused(string name)
        => Assert.Throws<ArgumentException>(() => new RestartPolicy([name], new FakeRestarter(), TimeProvider.System, _ => { }));

    [Theory]
    [InlineData("system.run[restart-service Other,nowait]")]
    [InlineData("system.run[restart-service spooler,nowait]")]
    [InlineData("system.run[restart-service  Spooler,nowait]")]
    [InlineData("system.run[restart-service Spooler & calc.exe,nowait]")]
    [InlineData("system.run[net stop Spooler,nowait]")]
    [InlineData("system.run[cmd /c restart-service Spooler]")]
    [InlineData("system.run[restart-service]")]
    public async Task The_rules_refuse_every_other_command_before_the_handler_runs(string key)
    {
        var restarts = new Restarts();

        ZabbixAgentAnswer answer = await restarts.Agent.AnswerAsync(ZabbixItemKey.Parse(key), TimeSpan.FromSeconds(3), Cancel);

        Assert.Equal("This agent does not answer the key.", answer.Error);
        Assert.Empty(restarts.Restarter.Asked);
        Assert.Empty(restarts.AuditLines);
    }

    [Theory]
    [InlineData("system.run[restart-service Other]", "This agent restarts only Spooler, W3SVC.")]
    [InlineData("system.run[restart-service Spooler & calc.exe]", "This agent restarts only Spooler, W3SVC.")]
    [InlineData("system.run[cmd /c restart-service Spooler,nowait]", "This agent restarts only Spooler, W3SVC.")]
    [InlineData("system.run[restart-service Spooler,nowait,again]", "This agent restarts only Spooler, W3SVC.")]
    [InlineData("system.run", "This agent restarts only Spooler, W3SVC.")]
    [InlineData("system.run[restart-service Spooler,later]", "The mode is wait or nowait.")]
    public async Task The_handler_takes_only_the_grammar_with_a_listed_name(string key, string error)
    {
        // The second gate on its own, as if a rule had let the command through.
        var restarts = new Restarts();

        ZabbixAgentAnswer answer = await restarts.Policy.AnswerAsync(ZabbixItemKey.Parse(key), Cancel);

        Assert.Equal(error, answer.Error);
        Assert.Empty(restarts.Restarter.Asked);
        Assert.Equal([$"refused {key}: {error}"], restarts.AuditLines);
    }

    [Fact]
    public async Task Nowait_answers_1_at_once_and_the_restart_goes_on_alone_with_its_own_budget()
    {
        var restarts = new Restarts();

        // An action's operation: Zabbix reads no result. The rules let the exact command through in either mode.
        ZabbixAgentAnswer answer = await restarts.Agent.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler,nowait]"), TimeSpan.FromSeconds(3), Cancel);

        Assert.Equal("1", answer.Value);
        Assert.Equal([("Spooler", RestartPolicy.Budget)], restarts.Restarter.Asked);
        restarts.Restarter.Finish("Spooler", "Spooler restarted.");
        Assert.Equal("system.run[restart-service Spooler,nowait]: Spooler restarted.", await restarts.NextAuditAsync(2));
        Assert.Equal("accepted system.run[restart-service Spooler,nowait]", restarts.AuditLines[0]);
    }

    [Fact]
    public async Task Wait_answers_the_outcome_and_a_restart_that_failed_answers_why()
    {
        var restarts = new Restarts();

        // A script run by hand: the frontend shows the outcome. Each name is written as the list writes it.
        ValueTask<ZabbixAgentAnswer> restarted = restarts.Agent.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler]"), TimeSpan.FromSeconds(30), Cancel);
        restarts.Restarter.Finish("Spooler", "Spooler restarted.");
        ValueTask<ZabbixAgentAnswer> failed = restarts.Agent.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service W3SVC,wait]"), TimeSpan.FromSeconds(30), Cancel);
        restarts.Restarter.Fail("W3SVC", "W3SVC was not restarted: WAS depend on it and are running.");

        Assert.Equal("Spooler restarted.", (await restarted).Value);
        Assert.Equal("W3SVC was not restarted: WAS depend on it and are running.", (await failed).Error);
    }

    [Fact]
    public async Task A_service_restarts_once_at_a_time_and_another_meanwhile()
    {
        var restarts = new Restarts();
        Assert.Equal("1", (await restarts.Policy.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler,nowait]"), Cancel)).Value);

        ZabbixAgentAnswer again = await restarts.Policy.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler,nowait]"), Cancel);
        ZabbixAgentAnswer other = await restarts.Policy.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service W3SVC,nowait]"), Cancel);

        Assert.Equal("Spooler is restarting already.", again.Error);
        Assert.Equal("1", other.Value);
        Assert.Equal(["Spooler", "W3SVC"], restarts.Restarter.Asked.Select(asked => asked.Service));
    }

    [Fact]
    public async Task A_restart_within_the_cooldown_is_refused_and_one_after_it_is_taken()
    {
        var restarts = new Restarts();
        DateTimeOffset started = restarts.Time.GetUtcNow();
        ValueTask<ZabbixAgentAnswer> first = restarts.Policy.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler,wait]"), Cancel);
        restarts.Restarter.Finish("Spooler", "Spooler restarted.");
        Assert.Equal("Spooler restarted.", (await first).Value);

        restarts.Time.Advance(RestartPolicy.Cooldown - TimeSpan.FromSeconds(1));
        ZabbixAgentAnswer soon = await restarts.Policy.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler,nowait]"), Cancel);
        restarts.Time.Advance(TimeSpan.FromSeconds(1));
        ZabbixAgentAnswer later = await restarts.Policy.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler,nowait]"), Cancel);

        Assert.Equal($"Spooler last restarted at {started:u}; it may restart again from {started + RestartPolicy.Cooldown:u}.", soon.Error);
        Assert.Equal("1", later.Value);
        Assert.Equal(2, restarts.Restarter.Asked.Count);
    }

    [Fact]
    public async Task The_check_s_deadline_ends_the_wait_and_never_the_restart()
    {
        var restarts = new Restarts();

        ValueTask<ZabbixAgentAnswer> answering = restarts.Agent.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler]"), TimeSpan.FromSeconds(3), Cancel);
        restarts.Time.Advance(TimeSpan.FromSeconds(3));
        ZabbixAgentAnswer answer = await answering;

        // The restart has no token to cancel: it goes on, the service stays reserved, and its outcome is audited.
        Assert.Equal("The key did not answer before its deadline.", answer.Error);
        Assert.Equal("Spooler is restarting already.", (await restarts.Policy.AnswerAsync(ZabbixItemKey.Parse("system.run[restart-service Spooler,nowait]"), Cancel)).Error);
        restarts.Restarter.Finish("Spooler", "Spooler restarted.");
        Assert.Equal("system.run[restart-service Spooler]: Spooler restarted.", await restarts.NextAuditAsync(3));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Windows_lists_its_services_and_answers_a_state()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The service control manager is Windows'.");
        var items = new ServiceItems(["EventLog"]);

        ZabbixAgentAnswer discovery = await items.GetValueAsync(ZabbixItemKey.Parse("win.service.discovery"), Cancel);
        ZabbixAgentAnswer state = await items.GetValueAsync(ZabbixItemKey.Parse("win.service.state[Winmgmt]"), Cancel);
        ZabbixAgentAnswer missing = await items.GetValueAsync(ZabbixItemKey.Parse("win.service.state[zbx-no-such-service]"), Cancel);

        IReadOnlyDictionary<string, string> eventLog = Assert.Single(ZabbixDiscovery.Parse(discovery.Value!), row => row["{#SERVICE.NAME}"] == "EventLog");
        Assert.Equal("1", eventLog["{#SERVICE.RESTARTABLE}"]);
        Assert.Equal("4", state.Value);
        Assert.Equal("No service is named zbx-no-such-service.", missing.Error);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task A_real_restart_of_the_service_the_environment_names()
    {
        string? service = Environment.GetEnvironmentVariable("ZABBIX_TEST_RESTART_SERVICE");
        Assert.SkipUnless(OperatingSystem.IsWindows() && service is { Length: > 0 },
            "Set ZABBIX_TEST_RESTART_SERVICE to a service this account may stop and start, on Windows (docs/TESTING.md).");

        string outcome = await new ServiceRestarter().RestartAsync(service!, RestartPolicy.Budget);

        Assert.StartsWith(service!, outcome, StringComparison.Ordinal);
    }

    /// <summary>A policy over Spooler and W3SVC, its fake restarter and clock, its audit, and an agent's table that applies its rules.</summary>
    private sealed class Restarts
    {
        private readonly Channel<string> _audit = Channel.CreateUnbounded<string>();
        private readonly ConcurrentQueue<string> _lines = new();

        public Restarts()
        {
            Policy = new RestartPolicy(Listed, Restarter, Time, line =>
            {
                _lines.Enqueue(line);
                _audit.Writer.TryWrite(line);
            });
            Agent = new ZabbixItemDictionary(Time) { KeyRules = ZabbixKeyRules.Parse(Policy.KeyRules) };
            Agent.Add("system.run", Policy.AnswerAsync);
        }

        public FakeRestarter Restarter { get; } = new();

        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));

        public RestartPolicy Policy { get; }

        public ZabbixItemDictionary Agent { get; }

        public IReadOnlyList<string> AuditLines => [.. _lines];

        /// <summary>Waits for the audit's line number <paramref name="ordinal"/>, counted from 1.</summary>
        public async Task<string> NextAuditAsync(int ordinal)
        {
            string line = string.Empty;
            for (int i = 0; i < ordinal; i++) line = await _audit.Reader.ReadAsync(Cancel);
            return line;
        }
    }

    /// <summary>A restarter whose restarts end when the test says.</summary>
    private sealed class FakeRestarter : IServiceRestarter
    {
        private readonly ConcurrentQueue<(string Service, TimeSpan Budget, TaskCompletionSource<string> Outcome)> _asked = new();

        public IReadOnlyList<(string Service, TimeSpan Budget)> Asked => [.. _asked.Select(asked => (asked.Service, asked.Budget))];

        public Task<string> RestartAsync(string service, TimeSpan budget)
        {
            var outcome = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _asked.Enqueue((service, budget, outcome));
            return outcome.Task;
        }

        public void Finish(string service, string outcome) => Pending(service).SetResult(outcome);

        public void Fail(string service, string reason) => Pending(service).SetException(new InvalidOperationException(reason));

        private TaskCompletionSource<string> Pending(string service)
            => _asked.Single(asked => asked.Service == service && !asked.Outcome.Task.IsCompleted).Outcome;
    }
}
