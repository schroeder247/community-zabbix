// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Commands;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// <c>Start-ZbxActiveProxy</c> waits for the server's first answer to <c>proxy config</c>, up to <c>-Timeout</c>: a
/// configuration or a refusal ends the wait, a server that never answers ends the command with an OperationTimeout error
/// and keeps no session, and <c>-NoWait</c> returns as soon as the proxy runs.
/// </summary>
public sealed class ActiveProxyStartCommandTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private const string Configuration = """
        {"full_sync":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]}},"config_revision":1}
        """;
    private const string Refused = """{"response":"failed","info":"proxy \"zbx-proxy\" not found"}""";
    private const string Success = """{"response":"success"}""";

    [Fact]
    public async Task Start_ZbxActiveProxy_returns_after_the_first_configuration()
    {
        FakeTrapper server = FakeTrapper.Start();
        using var gate = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.On("proxy config", _ =>
        {
            asked.TrySetResult();
            gate.Wait(Guard);                                                                 // the server holds its answer
            return Configuration;
        }).On("proxy data", Success);
        using Shell shell = Shell.Open();
        try
        {
            Task<Run> starting = Task.Run(() => shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false -PassThru"), TestContext.Current.CancellationToken);
            await asked.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
            bool waiting = !starting.IsCompleted;
            gate.Set();
            Run started = await starting.WaitAsync(Guard, TestContext.Current.CancellationToken);

            Assert.Empty(started.Errors);
            Assert.True(waiting);
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            Assert.Equal(1, session.Configuration.ConfigurationRevision);
            Assert.NotNull(session.Status.LastConfigured);
        }
        finally
        {
            gate.Set();
            shell.Invoke("Stop-ZbxActiveProxy probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveProxy_NoWait_returns_before_the_server_answers()
    {
        FakeTrapper server = FakeTrapper.Start();
        using var gate = new ManualResetEventSlim();
        int answered = 0;
        server.On("proxy config", _ =>
        {
            gate.Wait(Guard);
            Volatile.Write(ref answered, 1);
            return Configuration;
        }).On("proxy data", Success);
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false -NoWait -PassThru");

            Assert.Empty(started.Errors);
            Assert.Equal(0, Volatile.Read(ref answered));
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            Assert.Null(session.Status.LastConfigured);
            Assert.Same(session, Assert.Single(shell.Invoke("Get-ZbxActiveProxy probe").Output).BaseObject);
        }
        finally
        {
            gate.Set();
            shell.Invoke("Stop-ZbxActiveProxy probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveProxy_refused_returns_the_session_with_one_warning_that_carries_the_server_s_words()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", Refused).On("proxy data", Success);
        using Shell shell = Shell.Open();
        shell.Context.Time = new FakeTimeProvider();                                            // never advanced: no timeout, no second pull
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false -PassThru");

            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            Assert.Equal(0, session.Configuration.ConfigurationRevision);
            string warning = Assert.Single(started.Warnings);
            Assert.Contains($"127.0.0.1:{server.Port}", warning, StringComparison.Ordinal);
            Assert.Contains("proxy \"zbx-proxy\" not found", warning, StringComparison.Ordinal);   // the server's words
            Assert.Equal("proxy \"zbx-proxy\" not found", session.Status.LastRefusal);            // which the status keeps
            Assert.Same(session, Assert.Single(shell.Invoke("Get-ZbxActiveProxy probe").Output).BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveProxy probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveProxy_ends_at_its_Timeout_with_an_OperationTimeout_error_and_keeps_no_session()
    {
        FakeTrapper server = FakeTrapper.Start();
        using var gate = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.On("proxy config", _ =>
        {
            asked.TrySetResult();
            gate.Wait(Guard);                                                                 // never answers while the test runs
            return Configuration;
        }).On("proxy data", Success);
        using Shell shell = Shell.Open();
        var time = new FakeTimeProvider();
        shell.Context.Time = time;
        try
        {
            await using Call call = shell.Start($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false -Timeout 30 -ErrorVariable failed -ErrorAction SilentlyContinue; $failed");
            await asked.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
            time.Advance(TimeSpan.FromSeconds(30));
            PSDataCollection<PSObject> output = await call.Running.WaitAsync(Guard, TestContext.Current.CancellationToken);

            var error = Assert.IsType<ErrorRecord>(Assert.Single(output).BaseObject);         // non-terminating, as every other failure of a start is
            Assert.Equal(ErrorCategory.OperationTimeout, error.CategoryInfo.Category);
            Assert.StartsWith("ZabbixActiveProxyStartTimeout", error.FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Contains($"127.0.0.1:{server.Port}", error.Exception.Message, StringComparison.Ordinal);
            Assert.Contains("30 seconds", error.Exception.Message, StringComparison.Ordinal);
            Assert.Contains("-NoWait", error.Exception.Message, StringComparison.Ordinal);
            Assert.Empty(shell.Invoke("Get-ZbxActiveProxy").Output);
        }
        finally
        {
            gate.Set();
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Start_ZbxActiveProxy_stopped_while_it_waits_keeps_no_session()
    {
        FakeTrapper server = FakeTrapper.Start();
        using var gate = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.On("proxy config", _ =>
        {
            asked.TrySetResult();
            gate.Wait(Guard);
            return Configuration;
        }).On("proxy data", Success);
        using Shell shell = Shell.Open();
        shell.Context.Time = new FakeTimeProvider();
        try
        {
            await using (Call call = shell.Start($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false"))
            {
                await asked.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
                await call.StopAsync().WaitAsync(Guard, TestContext.Current.CancellationToken);   // Ctrl+C
                await Assert.ThrowsAsync<PipelineStoppedException>(() => call.Running.WaitAsync(Guard, TestContext.Current.CancellationToken));
            }

            Assert.Empty(shell.Invoke("Get-ZbxActiveProxy").Output);
        }
        finally
        {
            gate.Set();
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Start_ZbxActiveProxy_refuses_Timeout_with_NoWait()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:1' -Confirm:$false -NoWait -Timeout 5");

        Assert.Contains("AmbiguousParameterSet", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(shell.Invoke("Get-ZbxActiveProxy").Output);
    }
}
