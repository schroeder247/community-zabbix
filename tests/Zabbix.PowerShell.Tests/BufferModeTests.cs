// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using Community.Zabbix.PowerShell.Commands;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// <c>-BufferMode</c> on the sessions that hold values: its dynamic parameters, the store each mode is, and what a session
/// that ends while the server refuses its values leaves for the next one.
/// </summary>
public sealed class BufferModeTests : IDisposable
{
    private const string Configuration = """
        {"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},"items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[[100,2,10,"app.count",0,"",0]]}}}
        """;
    // The longest timeout up to the guard: a busy runner can take longer than the default 3 seconds to run the handler's first
    // call, and the check's timeout would then be the first value instead of the handler's answer.
    private const string Items = """{"response":"success","data":[{"itemid":"101","key":"app.value","delay":"1s","timeout":"30s"}],"config_revision":"7"}""";
    private const string Success = """{"response":"success","info":"processed: 1; failed: 0; total: 1; seconds spent: 0.000100"}""";
    private const string Refused = """{"response":"failed","info":"the database is down"}""";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"zbx-buffer-{Guid.NewGuid():N}");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Theory]
    [InlineData("Start-ZbxActiveAgent")]
    [InlineData("Start-ZbxActiveProxy")]
    [InlineData("Start-ZbxPassiveProxy")]
    public void A_mode_adds_the_parameters_that_mean_something_beside_it(string command)
    {
        using Shell shell = Shell.Open();

        string Added(string arguments) => string.Join(',', shell.Invoke($$"""
            (Get-Command {{command}} -ArgumentList {{arguments}}).Parameters.Values.Where({ $_.IsDynamic }).ForEach({ $_.Name + ($_.ParameterSets.Values.IsMandatory -contains $true ? '!' : '') }) | Sort-Object
            """).Output.Select(name => name.ToString()));

        Assert.Equal("", Added("'-BufferMode', 'Memory'"));
        Assert.Equal("BufferPath!", Added("'-BufferMode', 'Disk'"));
        Assert.Equal("BufferPath!,MemoryBufferAge,MemoryBufferSize", Added("'-BufferMode', 'Hybrid'"));
    }

    [Theory]
    [InlineData("-BufferPath x", "NamedParameterNotFound")]
    [InlineData("-BufferMode Disk -BufferPath x -MemoryBufferSize 1MB", "NamedParameterNotFound")]
    [InlineData("-BufferMode Hybrid -BufferPath x -MemoryBufferSize 1KB", "ParameterArgumentValidationError")]
    [InlineData("-BufferMode Hybrid -BufferPath x -MemoryBufferAge 5m", "ParameterArgumentTransformationError")]
    [InlineData("-BufferMode Hybrid -BufferPath ' '", "ParameterArgumentValidationError")]
    [InlineData("-OfflineBuffer 5m", "ParameterArgumentTransformationError")]
    public void A_buffer_argument_that_can_t_be_meant_fails_the_binding(string arguments, string error)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false {arguments}");

        Assert.StartsWith(error, Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(shell.Invoke("Get-ZbxSession").Output);
    }

    [Fact]
    public void A_memory_age_longer_than_the_offline_buffer_is_one_error_and_no_session()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -BufferMode Hybrid -BufferPath '{_directory}' -MemoryBufferAge 2h");

        Assert.Contains("MemoryBufferAge", Assert.Single(run.Errors).Exception.Message, StringComparison.Ordinal);
        Assert.Empty(shell.Invoke("Get-ZbxSession").Output);
    }

    [Fact]
    public void The_options_and_the_path_reach_the_sdk_s_proxy_and_the_path_is_the_shell_s()
    {
        using Shell shell = Shell.Open();
        Directory.CreateDirectory(_directory);
        try
        {
            Run started = shell.Invoke($$"""
                Set-Location '{{_directory}}'
                Start-ZbxActiveProxy probe zbx-proxy 127.0.0.1:1 -NoWait -PassThru -Confirm:$false -BufferMode Hybrid -BufferPath ./values -MemoryBufferSize 1MB -MemoryBufferAge 10m -OfflineBuffer 12h
                """);

            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            Assert.IsType<ZabbixHybridStore<ZabbixValue>>(session.Store);
            Assert.Equal((1024 * 1024L, TimeSpan.FromMinutes(10), TimeSpan.FromHours(12)), (session.Store.Policy.MemoryBufferSize, session.Store.Policy.MemoryBufferAge, session.Store.Policy.MaxAge));
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false; Set-Location /");
        }
        Assert.True(Directory.Exists(Path.Combine(_directory, "values")));
    }

    [Trait("Category", "Slow")]                                                          // the first stop waits its drain out
    [Theory]
    [InlineData("Disk")]
    [InlineData("Hybrid")]
    public async Task Values_an_active_proxy_couldn_t_upload_go_with_the_next_session(string mode)
    {
        FakeTrapper server = FakeTrapper.Start();
        bool up = false;
        var values = System.Threading.Channels.Channel.CreateUnbounded<string>();
        server.On("proxy config", Configuration).On("proxy data", request =>
        {
            if (!Volatile.Read(ref up)) return Refused;
            if (request.TryGetProperty("history data", out JsonElement history))
                foreach (JsonElement value in history.EnumerateArray()) values.Writer.TryWrite(value.GetProperty("value").GetString()!);
            return Success;
        });
        using Shell shell = Shell.Open();
        string start = $"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false -BufferMode {mode} -BufferPath '{_directory}'";
        try
        {
            Run written = shell.Invoke(start + """
                ; 1..5 | ForEach-Object { [pscustomobject]@{ Host = 'web-01'; Key = 'app.count'; Value = $_ } } | Write-ZbxProxyHistory probe -Confirm:$false
                Write-ZbxProxyHistory probe web-01 app.other 1 -Confirm:$false
                """);
            Assert.StartsWith("ZabbixProxyValueRefused,", Assert.Single(written.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            Volatile.Write(ref up, true);

            Assert.Empty(shell.Invoke(start).Errors);

            for (int i = 1; i <= 5; i++) Assert.Equal(i.ToString(CultureInfo.InvariantCulture), await values.Reader.ReadAsync(Ct).AsTask().WaitAsync(Guard, Ct));
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("Disk")]
    [InlineData("Hybrid")]
    public async Task Values_an_active_agent_couldn_t_send_go_first_in_the_next_session(string mode)
    {
        FakeTrapper server = FakeTrapper.Start();
        bool up = false;
        var refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var values = System.Threading.Channels.Channel.CreateUnbounded<string>();
        server.On("active checks", Items).On("active check heartbeat", Success).On("agent data", request =>
        {
            if (!Volatile.Read(ref up))
            {
                refused.TrySetResult();
                return Refused;
            }
            foreach (JsonElement value in request.GetProperty("data").EnumerateArray()) values.Writer.TryWrite(value.GetProperty("value").GetString()!);
            return Success;
        });
        using Shell shell = Shell.Open();
        string Start(string answer) => $$"""Start-ZbxActiveAgent probe -HostName web-01 '127.0.0.1:{{server.Port}}' -Confirm:$false -BufferMode {{mode}} -BufferPath '{{_directory}}' -Handler (New-ZbxAgentHandler app.value { '{{answer}}' })""";
        try
        {
            Assert.Empty(shell.Invoke(Start("old")).Errors);
            await refused.Task.WaitAsync(Guard, Ct);
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            Volatile.Write(ref up, true);

            Assert.Empty(shell.Invoke(Start("new")).Errors);

            Assert.Equal("old", await values.Reader.ReadAsync(Ct).AsTask().WaitAsync(Guard, Ct));
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("Start-ZbxActiveAgent -Name s -HostName web-01 -Server 127.0.0.1:1 -NoWait", "Get-ZbxSession")]
    [InlineData("Start-ZbxActiveProxy -Name s -ProxyName p -Server 127.0.0.1:1 -NoWait", "Get-ZbxSession")]
    [InlineData("Start-ZbxPassiveProxy -Name s -AllowedServer 127.0.0.1 -Address 127.0.0.1 -Port 0", "Get-ZbxSession")]
    public void A_buffer_path_that_can_t_be_used_is_the_start_s_error_and_leaves_no_session(string start, string get)
    {
        Directory.CreateDirectory(_directory);
        string file = Path.Combine(_directory, "a-file");
        File.WriteAllText(file, "");
        using Shell shell = Shell.Open();

        foreach (string mode in (string[])["Disk", "Hybrid"])
        {
            Run run = shell.Invoke($"{start} -BufferMode {mode} -BufferPath '{file}'");

            Assert.IsAssignableFrom<IOException>(Assert.Single(run.Errors).Exception);
            Assert.Empty(shell.Invoke(get).Output);
        }
    }
}
