// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Commands;
using Community.Zabbix.PowerShell.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>The active/passive agent sessions: <c>Start-/Get-/Stop-ZbxActiveAgent</c>, <c>Start-/Get-/Stop-ZbxPassiveAgent</c>, <c>Test-ZbxAgentItem</c>.</summary>
public sealed class AgentCommandsTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    private const string EmptyChecks = """{"response":"success","config_revision":1}""";
    private const string Success = """{"response":"success","info":"processed: 0; failed: 0; total: 0; seconds spent: 0.000100"}""";

    [Fact]
    public async Task Start_ZbxActiveAgent_starts_a_session_Get_ZbxActiveAgent_finds_by_name()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("active checks", EmptyChecks).On("agent data", Success);
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false -PassThru");
            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);
            Assert.Equal("probe", session.Name);
            Assert.Equal(ZabbixAgentKind.Active, session.Kind);

            Run found = shell.Invoke("Get-ZbxActiveAgent probe");
            Assert.Empty(found.Errors);
            Assert.Same(session, Assert.Single(found.Output).BaseObject);

            Run listed = shell.Invoke("Get-ZbxActiveAgent");
            Assert.Same(session, Assert.Single(listed.Output).BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveAgent_returns_after_the_first_item_list()
    {
        FakeTrapper server = FakeTrapper.Start();
        using var gate = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int answered = 0;
        server.On("active checks", _ =>
        {
            asked.TrySetResult();
            gate.Wait(Guard);                                                                 // the server holds its answer
            Volatile.Write(ref answered, 1);
            return EmptyChecks;
        }).On("agent data", Success);
        using Shell shell = Shell.Open();
        try
        {
            Task<(Run Run, bool Answered)> starting = Task.Run(() =>
            {
                Run run = shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false");
                return (run, Volatile.Read(ref answered) == 1);
            }, TestContext.Current.CancellationToken);
            await asked.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
            bool waiting = !starting.IsCompleted;
            gate.Set();
            (Run started, bool listed) = await starting.WaitAsync(Guard, TestContext.Current.CancellationToken);

            Assert.Empty(started.Errors);
            Assert.True(waiting);
            Assert.True(listed);
        }
        finally
        {
            gate.Set();
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveAgent_NoWait_returns_before_the_server_answers()
    {
        FakeTrapper server = FakeTrapper.Start();
        using var gate = new ManualResetEventSlim();
        int answered = 0;
        server.On("active checks", _ =>
        {
            gate.Wait(Guard);
            Volatile.Write(ref answered, 1);
            return EmptyChecks;
        }).On("agent data", Success);
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false -NoWait -PassThru");

            Assert.Empty(started.Errors);
            Assert.Equal(0, Volatile.Read(ref answered));
            var session = Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);
            Assert.Null(session.AgentStatus?.LastConfigured);
            Assert.Same(session, Assert.Single(shell.Invoke("Get-ZbxActiveAgent").Output).BaseObject);
        }
        finally
        {
            gate.Set();
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveAgent_ends_at_its_Timeout_with_an_OperationTimeout_error_and_keeps_no_session()
    {
        FakeTrapper server = FakeTrapper.Start();
        using var gate = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.On("active checks", _ =>
        {
            asked.TrySetResult();
            gate.Wait(Guard);                                                                 // never answers while the test runs
            return EmptyChecks;
        }).On("agent data", Success);
        using Shell shell = Shell.Open();
        var time = new FakeTimeProvider();
        shell.Context.Time = time;
        try
        {
            await using Call call = shell.Start($"Start-ZbxActiveAgent probe '127.0.0.1:{server.Port}' -HostName web-01 -Confirm:$false -Timeout 30 -ErrorVariable failed -ErrorAction SilentlyContinue; $failed");
            await asked.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
            time.Advance(TimeSpan.FromSeconds(30));
            PSDataCollection<PSObject> output = await call.Running.WaitAsync(Guard, TestContext.Current.CancellationToken);

            var error = Assert.IsType<ErrorRecord>(Assert.Single(output).BaseObject);         // non-terminating, as every other failure of a start is
            Assert.Equal(ErrorCategory.OperationTimeout, error.CategoryInfo.Category);
            Assert.StartsWith("ZabbixAgentStartTimeout", error.FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Contains($"127.0.0.1:{server.Port}", error.Exception.Message, StringComparison.Ordinal);
            Assert.Contains("30 seconds", error.Exception.Message, StringComparison.Ordinal);
            Assert.Contains("-NoWait", error.Exception.Message, StringComparison.Ordinal);
            Assert.Empty(shell.Invoke("Get-ZbxActiveAgent").Output);
        }
        finally
        {
            gate.Set();
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveAgent_takes_a_refusal_as_the_server_s_first_answer_and_warns_with_the_server_s_words()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("active checks", """{"response":"failed","info":"host [web-01] not found"}""").On("agent data", Success);
        using Shell shell = Shell.Open();
        shell.Context.Time = new FakeTimeProvider();                                            // never advanced: no timeout can fire
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false -PassThru");

            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);
            string warning = Assert.Single(started.Warnings);
            Assert.Contains("first answer", warning, StringComparison.Ordinal);
            Assert.Contains("host [web-01] not found", warning, StringComparison.Ordinal);
            Assert.Contains("Initialize-ZbxAgentHost", warning, StringComparison.Ordinal);
            Assert.Same(session, Assert.Single(shell.Invoke("Get-ZbxActiveAgent").Output).BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveAgent_stopped_while_it_waits_keeps_no_session()
    {
        FakeTrapper server = FakeTrapper.Start();
        using var gate = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.On("active checks", _ =>
        {
            asked.TrySetResult();
            gate.Wait(Guard);
            return EmptyChecks;
        }).On("agent data", Success);
        using Shell shell = Shell.Open();
        shell.Context.Time = new FakeTimeProvider();
        try
        {
            await using (Call call = shell.Start($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false"))
            {
                await asked.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
                await call.StopAsync().WaitAsync(Guard, TestContext.Current.CancellationToken);   // Ctrl+C
                await Assert.ThrowsAsync<PipelineStoppedException>(() => call.Running.WaitAsync(Guard, TestContext.Current.CancellationToken));
            }

            Assert.Empty(shell.Invoke("Get-ZbxActiveAgent").Output);
        }
        finally
        {
            gate.Set();
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveAgent_returns_before_its_Timeout_when_the_server_answers()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("active checks", EmptyChecks).On("agent data", Success);
        using Shell shell = Shell.Open();
        shell.Context.Time = new FakeTimeProvider();                                            // never advanced: no timeout can fire
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false -Timeout 5 -PassThru");

            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);
            Assert.NotNull(session.AgentStatus?.LastConfigured);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Start_ZbxActiveAgent_refuses_Timeout_with_NoWait()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:1' -Confirm:$false -NoWait -Timeout 5");

        Assert.Contains("AmbiguousParameterSet", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(shell.Invoke("Get-ZbxActiveAgent").Output);
    }

    [Fact]
    public async Task A_second_active_agent_of_the_same_name_is_refused_the_first_keeps_running()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("active checks", EmptyChecks).On("agent data", Success);
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false");

            Run again = shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-02 '127.0.0.1:{server.Port}' -Confirm:$false");

            Assert.Contains("ZabbixAgentNameInUse", Assert.Single(again.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Single(shell.Invoke("Get-ZbxActiveAgent").Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Stop_ZbxActiveAgent_removes_the_session_so_Get_ZbxActiveAgent_no_longer_finds_it()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("active checks", EmptyChecks).On("agent data", Success);
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false");

            Run stopped = shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            Assert.Empty(stopped.Errors);

            Run after = shell.Invoke("Get-ZbxActiveAgent probe");
            Assert.Contains("ZabbixAgentNotFound", Assert.Single(after.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Get_ZbxActiveAgent_of_an_unknown_name_is_one_non_terminating_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Get-ZbxActiveAgent nope");

        Assert.Empty(run.Output);
        Assert.Contains("ZabbixAgentNotFound", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public void Stop_ZbxActiveAgent_of_an_unknown_name_is_one_non_terminating_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Stop-ZbxActiveAgent nope -Confirm:$false");

        Assert.Contains("ZabbixAgentNotFound", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public void Start_ZbxPassiveAgent_listens_and_Get_ZbxPassiveAgent_finds_it_by_name()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -PassThru");
            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);
            Assert.Equal(ZabbixAgentKind.Passive, session.Kind);
            Assert.NotNull(session.Listener);

            Run found = shell.Invoke("Get-ZbxPassiveAgent probe");
            Assert.Same(session, Assert.Single(found.Output).BaseObject);

            // The two kinds are kept apart: an active-only lookup does not find a passive session of the same name.
            Run wrongKind = shell.Invoke("Get-ZbxActiveAgent probe");
            Assert.Contains("ZabbixAgentNotFound", Assert.Single(wrongKind.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Theory]
    [InlineData("Start-ZbxPassiveAgent probe -HostName web-01 -Port 0 -Confirm:$false -PassThru", "AllowedPeer")]
    [InlineData("Start-ZbxPassiveProxy probe -Version 7.4 -Port 0 -Confirm:$false -PassThru", "AllowedServer")]
    public void A_listener_started_without_AllowedPeer_starts_nothing(string start, string required)
    {
        // Zabbix's agent and passive proxy don't start without Server=, and the cmdlets have no default for it, loopback
        // included: who may connect is always said, by the passive agent (-AllowedPeer) as by the passive proxy (-AllowedServer).
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke(start);

            Assert.StartsWith("MissingMandatoryParameter,", Assert.Single(started.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Contains(required, started.Errors[0].Exception.Message, StringComparison.Ordinal);
            Assert.Empty(started.Output);
            Assert.Empty(shell.Context.Sessions.OfType<IZabbixSession>());
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false; Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public void Start_ZbxPassiveAgent_takes_a_pre_shared_key()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke(
                "Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -PskIdentity psk1 " +
                "-Psk (ConvertTo-SecureString ('11' * 16) -AsPlainText -Force) -Confirm:$false -PassThru");

            Assert.Empty(started.Errors);
            Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Test_ZbxAgentItem_answers_a_built_in_key()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Test-ZbxAgentItem agent.ping");

        Assert.Empty(run.Errors);
        Assert.Equal("1", Assert.Single(run.Output).Properties["Value"].Value);
    }

    [Fact]
    public void Test_ZbxAgentItem_of_an_unknown_key_answers_unsupported_and_writes_no_error()
    {
        // A Test- writes its finding, not an error: the agent's own answer to a key it has no handler for.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Test-ZbxAgentItem nope.key");

        Assert.Empty(run.Errors);
        var answer = Assert.IsType<Zabbix.ZabbixAgentAnswer>(Assert.Single(run.Output).BaseObject);
        Assert.False(answer.IsSupported);
        Assert.Null(answer.Value);
    }

    [Fact]
    public void Test_ZbxAgentItem_of_a_key_that_does_not_parse_is_a_binding_error_for_that_key_alone()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("'agent.ping', 'bad[', 'agent.version' | Test-ZbxAgentItem -Raw");

        ErrorRecord refused = Assert.Single(run.Errors);
        Assert.StartsWith("ParameterArgumentTransformationError,", refused.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal(ErrorCategory.InvalidData, refused.CategoryInfo.Category);
        Assert.Equal(2, run.Output.Count);
    }

    [Fact]
    public void Test_ZbxAgentItem_Raw_writes_the_bare_value_instead_of_the_whole_answer()
    {
        // -Raw skips the diagnostic ZabbixAgentAnswer wrapper.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Test-ZbxAgentItem agent.ping -Raw");

        Assert.Empty(run.Errors);
        Assert.Equal("1", Assert.Single(run.Output).ToString());
    }

    [Fact]
    public void Register_ZbxAgentHandler_answers_through_Test_ZbxAgentItem_Session()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");

            Run registered = shell.Invoke("Register-ZbxAgentHandler probe custom.echo { param($Key) 'echoed' } -PassThru");
            Assert.Empty(registered.Errors);
            Assert.IsType<ZabbixAgentSession>(Assert.Single(registered.Output).BaseObject);

            Run answered = shell.Invoke("Test-ZbxAgentItem custom.echo -Session probe");
            Assert.Empty(answered.Errors);
            Assert.Equal("echoed", Assert.Single(answered.Output).Properties["Value"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_handler_reads_using_values_taken_when_it_was_registered()
    {
        // As ForEach-Object -Parallel and Start-ThreadJob read them: once, in the caller's scope; a later change is not seen.
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");

            Run registered = shell.Invoke("""
                $answer = 'from-using'; $settings = @{ Port = 8080 }; $list = 1, 2, 3
                Register-ZbxAgentHandler probe custom.using { "$using:answer $($using:settings.Port) $($using:list.Count) $($using:list[1])" }
                $answer = 'changed'
                """);
            Assert.Empty(registered.Errors);

            Run answered = shell.Invoke("Test-ZbxAgentItem custom.using -Session probe");
            Assert.Empty(answered.Errors);
            Assert.Equal("from-using 8080 3 2", Assert.Single(answered.Output).Properties["Value"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_handler_binding_takes_its_using_values_at_New_ZbxAgentHandler_and_starts_with_the_agent()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("""
                $greeting = 'hello'
                $binding = New-ZbxAgentHandler custom.hello { $using:greeting }
                $greeting = 'changed'
                Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Handler $binding -Confirm:$false
                """);
            Assert.Empty(started.Errors);

            Run answered = shell.Invoke("Test-ZbxAgentItem custom.hello -Session probe");
            Assert.Equal("hello", Assert.Single(answered.Output).Properties["Value"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_using_variable_that_is_not_set_is_refused_at_registration()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("New-ZbxAgentHandler custom.unset { $using:neverSet }");

        Assert.Empty(run.Output);
        Assert.Equal("ZabbixUsingVariableNotSet,Community.Zabbix.PowerShell.Commands.NewZbxAgentHandlerCommand", Assert.Single(run.Errors).FullyQualifiedErrorId);
    }

    [Fact]
    public void A_using_expression_in_a_scriptblock_nested_in_the_handler_is_left_to_that_scriptblock()
    {
        // The inner $using: belongs to the Invoke-Command inside the handler; registering does not read it.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("New-ZbxAgentHandler custom.nested { $inner = 1; { $using:inner } } | Select-Object -ExpandProperty KeyName");

        Assert.Empty(run.Errors);
        Assert.Equal("custom.nested", Assert.Single(run.Output).ToString());
    }

    [Fact]
    public void A_handler_runs_in_the_language_mode_of_the_session_that_registered_it()
    {
        // A constrained session's handler is no way out of the mode: the handler's own runspace would start in FullLanguage.
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
            Run constrained = shell.Invoke("""
                $ExecutionContext.SessionState.LanguageMode = 'ConstrainedLanguage'
                Register-ZbxAgentHandler probe custom.mode { $ExecutionContext.SessionState.LanguageMode }
                """);
            Assert.Empty(constrained.Errors);

            Run answered = shell.Invoke("Test-ZbxAgentItem custom.mode -Session probe");
            Assert.Equal("ConstrainedLanguage", Assert.Single(answered.Output).Properties["Value"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Register_ZbxAgentHandler_accepts_a_binding_piped_from_New_ZbxAgentHandler()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");

            Run run = shell.Invoke("New-ZbxAgentHandler custom.echo { 'from-binding' } | Register-ZbxAgentHandler probe");
            Assert.Empty(run.Errors);

            Run answered = shell.Invoke("Test-ZbxAgentItem custom.echo -Session probe");
            Assert.Equal("from-binding", Assert.Single(answered.Output).Properties["Value"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_handler_receives_ArgumentList_after_the_key_registered_directly_or_through_a_binding()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");

            Run direct = shell.Invoke("Register-ZbxAgentHandler probe custom.direct { param($key, $value) \"$($key.Name)=$value\" } -ArgumentList 'direct'");
            Run bound = shell.Invoke("New-ZbxAgentHandler custom.bound { param($key, $value) \"$($key.Name)=$value\" } -ArgumentList 'bound' | Register-ZbxAgentHandler probe");
            Assert.Empty(direct.Errors);
            Assert.Empty(bound.Errors);

            Assert.Equal("custom.direct=direct", Assert.Single(shell.Invoke("Test-ZbxAgentItem custom.direct -Session probe").Output).Properties["Value"].Value);
            Assert.Equal("custom.bound=bound", Assert.Single(shell.Invoke("Test-ZbxAgentItem custom.bound -Session probe").Output).Properties["Value"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_handler_that_throws_answers_with_its_message_not_a_terminating_error()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
            shell.Invoke("Register-ZbxAgentHandler probe custom.fail { throw 'boom' }");

            Run answered = shell.Invoke("Test-ZbxAgentItem custom.fail -Session probe");

            Assert.Empty(answered.Errors);
            var answer = Assert.Single(answered.Output);
            Assert.Null(answer.Properties["Value"].Value);
            Assert.Contains("boom", (string)answer.Properties["Error"].Value, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Test_ZbxAgentItem_Session_of_an_unregistered_key_answers_unsupported_not_a_terminating_error()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");

            Run answered = shell.Invoke("Test-ZbxAgentItem nope.key -Session probe");

            Assert.Empty(answered.Errors);
            var answer = Assert.Single(answered.Output);
            Assert.Null(answer.Properties["Value"].Value);
            Assert.Equal("This agent does not answer the key.", answer.Properties["Error"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Register_ZbxAgentHandler_takes_the_session_object_PassThru_wrote_and_Stop_takes_it_piped()
    {
        // ADR 0023 §3: the object from -PassThru or Get- binds to -Session, where it once looked for a session named after
        // its type, and a piped one binds to Stop-'s -Name.
        using Shell shell = Shell.Open();
        try
        {
            Run run = shell.Invoke("""
                $agent = Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -PassThru
                Register-ZbxAgentHandler -Session $agent -KeyName custom.echo -ScriptBlock { 'x' }
                Test-ZbxAgentItem custom.echo -Session $agent -Raw
                Get-ZbxPassiveAgent probe | Stop-ZbxPassiveAgent -Confirm:$false
                @(Get-ZbxPassiveAgent).Count
                """);

            Assert.Empty(run.Errors);
            Assert.Equal(["x", "0"], run.Output.Select(o => o.ToString()));
        }
        finally
        {
            shell.Invoke("Get-ZbxPassiveAgent | Stop-ZbxPassiveAgent -Confirm:$false");
        }
    }

    [Fact]
    public async Task Register_ZbxAgentHandler_serves_both_kinds()
    {
        using Shell shell = Shell.Open();
        FakeTrapper server = FakeTrapper.Start();
        server.On("active checks", EmptyChecks).On("agent data", Success);
        try
        {
            shell.Invoke($"Start-ZbxActiveAgent active -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false");
            shell.Invoke("Start-ZbxPassiveAgent passive -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");

            Run run = shell.Invoke("Register-ZbxAgentHandler active custom.echo { 'a' }; Register-ZbxAgentHandler passive custom.echo { 'p' }; Test-ZbxAgentItem custom.echo -Session active -Raw; Test-ZbxAgentItem custom.echo -Session passive -Raw");

            Assert.Empty(run.Errors);
            Assert.Equal(["a", "p"], run.Output.Select(o => o.ToString()));
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveAgent active -Confirm:$false; Stop-ZbxPassiveAgent passive -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Get_ZbxPassiveAgent_selects_by_wildcard_and_a_pattern_that_matches_none_is_no_error()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("'alpha', 'alpine', 'beta' | ForEach-Object { Start-ZbxPassiveAgent $_ -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false }");

            Run matched = shell.Invoke("Get-ZbxPassiveAgent a* | ForEach-Object Name");
            Run several = shell.Invoke("Get-ZbxPassiveAgent beta, al* | ForEach-Object Name");
            Run none = shell.Invoke("Get-ZbxPassiveAgent z*");

            Assert.Empty(matched.Errors);
            Assert.Equal(["alpha", "alpine"], matched.Output.Select(o => o.ToString()));
            Assert.Equal(["alpha", "alpine", "beta"], several.Output.Select(o => o.ToString()));
            Assert.Empty(none.Output);
            Assert.Empty(none.Errors);
        }
        finally
        {
            shell.Invoke("Get-ZbxPassiveAgent | Stop-ZbxPassiveAgent -Confirm:$false");
        }
    }

    [Fact]
    public void A_Session_no_agent_has_or_a_stopped_session_fails_the_binding_with_the_running_names()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("$script:stopped = Start-ZbxPassiveAgent gone -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -PassThru; Stop-ZbxPassiveAgent gone -Confirm:$false");
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");

            Run unknown = shell.Invoke("Register-ZbxAgentHandler nope custom.echo { 'x' }");
            Run stopped = shell.Invoke("Register-ZbxAgentHandler $script:stopped custom.echo { 'x' }");

            ErrorRecord error = Assert.Single(unknown.Errors);
            Assert.StartsWith("ParameterArgumentTransformationError,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Contains("no agent session is named 'nope'; running: probe", error.Exception.Message, StringComparison.Ordinal);
            Assert.Contains("'gone' is no longer running", Assert.Single(stopped.Errors).Exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    // The session's agent is the SDK's ZabbixPassiveAgent, whose Items is live: a
    // scriptblock registered after the start is answered on the wire from the next request on.
    [Fact]
    public async Task A_handler_registered_on_a_running_passive_agent_is_answered_on_the_wire()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);
            var bound = (System.Net.IPEndPoint)session.Listener!.LocalEndPoints[0]!;
            using var getter = new ZabbixGetter(new ZabbixServerNode("127.0.0.1", bound.Port));          // it listens on every address

            Assert.Empty(shell.Invoke("Register-ZbxAgentHandler probe custom.echo { 'x' }").Errors);

            Assert.Equal("x", (await getter.GetAsync("custom.echo", TestContext.Current.CancellationToken)).Value);
            Assert.Equal("web-01", (await getter.GetAsync("agent.hostname", TestContext.Current.CancellationToken)).Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Register_and_Unregister_ZbxAgentHandler_take_the_session_Get_ZbxPassiveAgent_writes_from_the_pipeline()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");

            Run registered = shell.Invoke("Get-ZbxPassiveAgent probe | Register-ZbxAgentHandler -KeyName custom.echo -ScriptBlock { 'echoed' } -PassThru");
            Assert.Empty(registered.Errors);
            Assert.IsType<ZabbixAgentSession>(Assert.Single(registered.Output).BaseObject, exactMatch: false);
            Assert.Equal("echoed", Assert.Single(shell.Invoke("Test-ZbxAgentItem custom.echo -Session probe -Raw").Output).BaseObject);

            // A binding from New-ZbxAgentHandler still binds -KeyName by property name.
            Assert.Empty(shell.Invoke("Register-ZbxAgentHandler probe -KeyName custom.other -ScriptBlock { 'x' }").Errors);
            Run byName = shell.Invoke("New-ZbxAgentHandler custom.other { 'x' } | Unregister-ZbxAgentHandler probe -Confirm:$false");
            Assert.Empty(byName.Errors);

            Run unregistered = shell.Invoke("Get-ZbxPassiveAgent probe | Unregister-ZbxAgentHandler -KeyName custom.echo -Confirm:$false");

            Assert.Empty(unregistered.Errors);
            Run answered = shell.Invoke("Test-ZbxAgentItem custom.echo -Session probe");
            Assert.Equal("This agent does not answer the key.", Assert.Single(answered.Output).Properties["Error"].Value);
            Assert.Equal("This agent does not answer the key.", Assert.Single(shell.Invoke("Test-ZbxAgentItem custom.other -Session probe").Output).Properties["Error"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Unregister_ZbxAgentHandler_removes_a_keys_scriptblock_and_the_key_is_no_longer_answered()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
            Assert.Empty(shell.Invoke("Register-ZbxAgentHandler -Session probe -KeyName custom.echo -ScriptBlock { 'echoed' }").Errors);

            Run run = shell.Invoke("Unregister-ZbxAgentHandler -Session probe -KeyName custom.echo");

            Assert.Empty(run.Errors);
            Assert.Empty(run.Output);
            Run answered = shell.Invoke("Test-ZbxAgentItem custom.echo -Session probe");
            Assert.Equal("This agent does not answer the key.", Assert.Single(answered.Output).Properties["Error"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Unregister_ZbxAgentHandler_gives_a_built_in_key_back_its_own_answer_on_the_wire()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);
            var bound = (System.Net.IPEndPoint)session.Listener!.LocalEndPoints[0]!;
            using var getter = new ZabbixGetter(new ZabbixServerNode("127.0.0.1", bound.Port));
            Assert.Empty(shell.Invoke("Register-ZbxAgentHandler probe agent.hostname { 'replaced' }").Errors);
            Assert.Equal("replaced", (await getter.GetAsync("agent.hostname", TestContext.Current.CancellationToken)).Value);

            Run run = shell.Invoke("Unregister-ZbxAgentHandler probe agent.hostname");

            Assert.Empty(run.Errors);
            Assert.Equal("web-01", (await getter.GetAsync("agent.hostname", TestContext.Current.CancellationToken)).Value);
            // The built-in answer is back, not a scriptblock: a second unregistration finds none.
            Assert.Equal("ZabbixAgentHandlerNotFound,Community.Zabbix.PowerShell.Commands.UnregisterZbxAgentHandlerCommand",
                Assert.Single(shell.Invoke("Unregister-ZbxAgentHandler probe agent.hostname").Errors).FullyQualifiedErrorId);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Unregister_ZbxAgentHandler_takes_the_keys_of_the_bindings_that_registered_them()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
            Assert.Empty(shell.Invoke("$catalogue = @(New-ZbxAgentHandler custom.one { '1' }; New-ZbxAgentHandler custom.two { '2' }); $catalogue | Register-ZbxAgentHandler probe").Errors);

            Run run = shell.Invoke("$catalogue | Unregister-ZbxAgentHandler probe; 'custom.one', 'custom.two' | Test-ZbxAgentItem -Session probe | ForEach-Object Error");

            Assert.Empty(run.Errors);
            Assert.Equal(["This agent does not answer the key.", "This agent does not answer the key."], run.Output.Select(o => o.ToString()));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Unregister_ZbxAgentHandler_of_a_key_no_scriptblock_answers_is_ObjectNotFound_and_the_other_keys_go()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
            Assert.Empty(shell.Invoke("Register-ZbxAgentHandler probe custom.echo { 'x' }").Errors);

            Run run = shell.Invoke("Unregister-ZbxAgentHandler -Session probe -KeyName 'agent.ping', 'custom.echo'");

            ErrorRecord error = Assert.Single(run.Errors);
            Assert.Equal(ErrorCategory.ObjectNotFound, error.CategoryInfo.Category);
            Assert.Equal("ZabbixAgentHandlerNotFound,Community.Zabbix.PowerShell.Commands.UnregisterZbxAgentHandlerCommand", error.FullyQualifiedErrorId);
            Assert.Equal("agent.ping", error.TargetObject);
            Run answered = shell.Invoke("'agent.ping', 'custom.echo' | Test-ZbxAgentItem -Session probe | ForEach-Object { [string]$_.IsSupported }");
            Assert.Equal(["True", "False"], answered.Output.Select(o => o.ToString()));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Unregister_ZbxAgentHandler_WhatIf_keeps_the_scriptblock_and_an_unknown_session_is_one_error()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
            Assert.Empty(shell.Invoke("Register-ZbxAgentHandler probe custom.echo { 'kept' }").Errors);

            Assert.Empty(shell.Invoke("Unregister-ZbxAgentHandler probe custom.echo -WhatIf").Errors);
            Run unknown = shell.Invoke("Unregister-ZbxAgentHandler nope custom.echo");

            Assert.Equal("kept", Assert.Single(shell.Invoke("Test-ZbxAgentItem custom.echo -Session probe -Raw").Output).ToString());
            Assert.Contains("ParameterArgumentTransformationError", Assert.Single(unknown.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Register_ZbxAgentHandler_of_an_unknown_session_is_one_binding_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Register-ZbxAgentHandler nope custom.echo { 'x' }");

        Assert.Contains("ParameterArgumentTransformationError", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public void Get_ZbxActiveAgentLog_of_an_unknown_name_is_one_non_terminating_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Get-ZbxActiveAgentLog nope");

        Assert.Empty(run.Output);
        Assert.Contains("ZabbixAgentNotFound", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public void Get_ZbxPassiveAgentLog_of_an_unknown_name_is_one_non_terminating_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Get-ZbxPassiveAgentLog nope");

        Assert.Empty(run.Output);
        Assert.Contains("ZabbixAgentNotFound", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_ZbxActiveAgentLog_returns_the_session_s_own_ring_buffer_after_a_refresh()
    {
        FakeTrapper server = FakeTrapper.Start();
        // A reply that actually changes the held revision with a (possibly empty) "data" array: AgentLog.ActiveChecksReceived
        // (3200) logs only when response.Data is not null — a bare EmptyChecks reply (no "data") logs nothing.
        server.On("active checks", """{"response":"success","config_revision":2,"data":[]}""").On("agent data", Success);
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{server.Port}' -Confirm:$false -RefreshInterval 1s");   // the shortest RefreshActiveChecks

            // The session's own loop runs off any command's pipeline: poll until its log line lands (bounded by Guard).
            DateTime deadline = DateTime.UtcNow + Guard;
            Run log;
            do
            {
                log = shell.Invoke("Get-ZbxActiveAgentLog probe");
            } while (log.Output.Count == 0 && DateTime.UtcNow < deadline);

            Assert.Empty(log.Errors);
            Assert.NotEmpty(log.Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Get_ZbxPassiveAgentLog_reads_and_Clear_ZbxPassiveAgentLog_empties_a_running_sessions_log()
    {
        // Get- reads (-Tail, -Level) and changes nothing; Clear- empties.
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
            ZabbixAgentSession session = Assert.Single(shell.Context.Sessions.OfType<ZabbixAgentSession>());
            session.Logs.CreateLogger("probe").LogWarning("one");
            session.Logs.CreateLogger("probe").LogWarning("two");

            Run read = shell.Invoke("Get-ZbxPassiveAgentLog probe -Tail 1 -Level Warning");
            Run again = shell.Invoke("Get-ZbxPassiveAgentLog probe");
            Run cleared = shell.Invoke("Clear-ZbxPassiveAgentLog probe -Confirm:$false; Get-ZbxPassiveAgentLog probe");

            Assert.Empty(read.Errors);
            Assert.Equal("two", ((ZabbixSessionLogEntry)Assert.Single(read.Output).BaseObject).Message);
            Assert.True(again.Output.Count >= 2);
            Assert.Empty(cleared.Errors);
            Assert.Empty(cleared.Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_handler_given_to_the_start_answers_from_the_first_check_and_is_provisioned_beside_the_four()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -PassThru -Handler (New-ZbxAgentHandler -KeyName app.first -ScriptBlock { param($key, $word) $word } -ArgumentList 'first')");
            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixAgentSession>(Assert.Single(started.Output).BaseObject);

            Run tested = shell.Invoke("Test-ZbxAgentItem -Key app.first -Session probe");

            Assert.Empty(tested.Errors);
            Assert.Equal("first", Assert.Single(tested.Output).Properties["Value"].Value);
            Assert.True(session.HasRegisteredHandler("app.first"));
            Assert.Equal(["agent.hostname", "agent.ping", "agent.version", "app.first", "system.uname"], session.ProvisionedKeys.Order(StringComparer.Ordinal));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_handler_given_to_the_start_under_a_key_that_is_not_a_name_starts_nothing()
    {
        // A key with parameters is not a name. The binding is refused where it is made, before an agent is built, so
        // nothing is left listening under a name no command knows.
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -PassThru -Handler (New-ZbxAgentHandler -KeyName 'app.queue[orders]' -ScriptBlock { 1 })");

            Assert.IsAssignableFrom<ParameterBindingException>(Assert.Single(started.Errors).Exception);   // New-ZbxAgentHandler refuses the name as it binds
            Assert.Contains("'app.queue[orders]' is not an item key name", started.Errors[0].Exception.Message, StringComparison.Ordinal);
            Assert.Empty(started.Output);
            Assert.Empty(shell.Context.Sessions.OfType<ZabbixAgentSession>());
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Unregistering_a_handler_given_to_the_start_leaves_its_key_to_no_one()
    {
        // The agent adds its own answers at its start under the names left free, so a binding for agent.hostname is the
        // only answer that key ever had: once it's unregistered, the key is one nobody answers.
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -Handler (New-ZbxAgentHandler -KeyName agent.hostname -ScriptBlock { 'renamed' })");

            Run answered = shell.Invoke("Test-ZbxAgentItem -Key agent.hostname -Session probe");
            Run unregistered = shell.Invoke("Unregister-ZbxAgentHandler probe -KeyName agent.hostname -Confirm:$false; Test-ZbxAgentItem -Key agent.hostname -Session probe");

            Assert.Equal("renamed", Assert.Single(answered.Output).Properties["Value"].Value);
            Assert.Empty(unregistered.Errors);
            Assert.False((bool)Assert.Single(unregistered.Output).Properties["IsSupported"].Value);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }
}
