// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Community.Zabbix.PowerShell.Commands;
using Community.Zabbix.PowerShell.Sessions;
using Community.Zabbix.Protocol;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// What the agent and proxy session commands share: one name for the session, handlers that run in their own scope and
/// whose every output and stream is accounted for, a way to take back each registration, a blocking wait, and errors
/// that speak in the commands' parameters.
/// </summary>
public sealed class SessionFamilyCommandsTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private const string Key = "abababababababababababababababababababababababababababababababab";
    private const string EmptyChecks = """{"response":"success","config_revision":1}""";
    private const string EmptyConfiguration = """{"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[]},"items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[]}}}""";

    private static int PortOf(Shell shell, string get)
        => (int)Assert.Single(shell.Invoke($"({get}).Listener.LocalEndPoints[0].Port").Output).BaseObject;

    // What the server does to a passive proxy: asks, reads the answer and, with send, answers it in turn.
    private static async Task<JsonElement> RequestAsync(int port, string request, string? send = null)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
        await using NetworkStream stream = client.GetStream();
        await ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(request), TestContext.Current.CancellationToken);
        JsonElement first = JsonDocument.Parse(await ZabbixHeader.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken)).RootElement.Clone();
        if (send is null) return first;
        await ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(send), TestContext.Current.CancellationToken);
        return first;
    }

    // The server pushing a configuration to a passive proxy: its request, the proxy's revisions, the configuration, the proxy's verdict.
    private static async Task<JsonElement> ConfigureAsync(int port)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
        await using NetworkStream stream = client.GetStream();
        await ZabbixHeader.WriteAsync(stream, """{"request":"proxy config"}"""u8.ToArray(), TestContext.Current.CancellationToken);
        await ZabbixHeader.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
        await ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(EmptyConfiguration), TestContext.Current.CancellationToken);
        return JsonDocument.Parse(await ZabbixHeader.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken)).RootElement.Clone();
    }

    private static async Task<JsonElement> WaitForAsync(FakeTrapper server, string request, Func<JsonElement, bool> matches)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(Guard);
        while (true)
        {
            TaskCompletionSource<string> next = server.ExpectArrival();
            foreach (JsonElement frame in server.FramesOf(request))
                if (matches(frame)) return frame;
            await next.Task.WaitAsync(deadline.Token);
        }
    }

    // A handler's streams are in the log before its answer is on the wire, so the log is read once the answer is here.
    private static string[] Log(Shell shell, string get, string level)
        => [.. shell.Invoke($"{get} -WarningAction SilentlyContinue | Where-Object {{ \"$($_.Level)\" -eq '{level}' }} | ForEach-Object Message").Output.Select(line => (string)line.BaseObject)];

    // ----- one name for the session, arrays and wildcards (PSO-11) ----------------------------------------------------

    [Fact]
    public void Stop_takes_several_names_and_wildcards_and_a_name_no_session_has_is_one_error_that_stops_nothing_else()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("'web-a', 'web-b', 'db-a', 'db-b' | ForEach-Object { Start-ZbxPassiveAgent $_ 127.0.0.1 -HostName $_ -Port 0 -Confirm:$false }");

            Run stopped = shell.Invoke("Stop-ZbxPassiveAgent web-*, nope, db-a -Confirm:$false");

            Assert.Contains("ZabbixAgentNotFound", Assert.Single(stopped.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Equal(ErrorCategory.ObjectNotFound, stopped.Errors[0].CategoryInfo.Category);
            Assert.Equal("db-b", Assert.Single(shell.Invoke("Get-ZbxPassiveAgent").Output).ToString());
            Assert.Empty(shell.Invoke("Stop-ZbxPassiveAgent none-* -Confirm:$false").Errors);          // a pattern that matches none is no error, as Get- has it
        }
        finally
        {
            shell.Invoke("Get-ZbxPassiveAgent | Stop-ZbxPassiveAgent -Confirm:$false");
        }
    }

    [Theory]
    [InlineData("Stop-ZbxActiveAgent")]
    [InlineData("Stop-ZbxPassiveAgent")]
    [InlineData("Stop-ZbxActiveProxy")]
    [InlineData("Stop-ZbxPassiveProxy")]
    [InlineData("Set-ZbxActiveProxy")]
    [InlineData("Wait-ZbxSession")]
    [InlineData("Get-ZbxActiveAgentLog")]
    [InlineData("Clear-ZbxPassiveProxyLog")]
    public void A_command_whose_noun_is_the_session_takes_Name_as_an_array_with_wildcards_from_the_pipeline(string command)
    {
        using Shell shell = Shell.Open();

        Run shape = shell.Invoke($$"""
            $name = (Get-Command {{command}}).Parameters['Name']
            $name.ParameterType.FullName
            [bool]$name.Attributes.Where({ $_ -is [System.Management.Automation.SupportsWildcardsAttribute] })
            [bool]$name.Attributes.Where({ $_ -is [System.Management.Automation.ParameterAttribute] -and $_.ValueFromPipeline -and $_.Position -eq 0 })
            """);

        Assert.Equal(["System.String[]", true, true], shape.Output.Select(value => value.BaseObject));
    }

    [Theory]
    [InlineData("Register-ZbxAgentHandler")]
    [InlineData("Unregister-ZbxAgentHandler")]
    [InlineData("Register-ZbxActiveProxyDataProvider")]
    [InlineData("Register-ZbxPassiveProxyTaskHandler")]
    [InlineData("Unregister-ZbxPassiveProxyConfigHandler")]
    [InlineData("Unregister-ZbxActiveProxyDataProvider")]
    [InlineData("Write-ZbxActiveProxyHistory")]
    [InlineData("Write-ZbxPassiveProxyHistory")]
    public void A_command_that_acts_on_one_session_takes_Session_first_and_answers_to_Name_as_every_other_session_command_does(string command)
    {
        using Shell shell = Shell.Open();

        Run shape = shell.Invoke($$"""
            $session = (Get-Command {{command}}).Parameters['Session']
            $session.Aliases -contains 'Name'
            [bool]$session.Attributes.Where({ $_ -is [System.Management.Automation.ParameterAttribute] -and $_.ValueFromPipeline -and $_.Position -eq 0 })
            """);

        Assert.Equal([true, true], shape.Output.Select(value => value.BaseObject));
    }

    [Fact]
    public void Set_ZbxActiveProxy_refuses_a_zero_interval_as_it_binds_and_a_name_no_session_has_without_ending_the_script()
    {
        using Shell shell = Shell.Open();

        Run zero = shell.Invoke("Set-ZbxActiveProxy nope -RefreshInterval 0 -Confirm:$false");
        Run missing = shell.Invoke("Set-ZbxActiveProxy nope, gone-* -RefreshInterval 5 -Confirm:$false; 'next'");

        Assert.IsAssignableFrom<ParameterBindingException>(Assert.Single(zero.Errors).Exception);
        Assert.Contains("'0' is not a duration greater than zero", zero.Errors[0].Exception.Message, StringComparison.Ordinal);
        Assert.Contains("ZabbixActiveProxyNotFound", Assert.Single(missing.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal("next", Assert.Single(missing.Output).BaseObject);
    }

    [Theory]
    [InlineData("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -PskIdentity web-01 -WhatIf", "ZabbixPskMissing")]
    [InlineData("Start-ZbxActiveAgent probe 127.0.0.1:1 -Tls Psk -WhatIf", "ZabbixPskMissing")]
    [InlineData("Start-ZbxActiveAgent probe 127.0.0.1:1 -Plugin @{ } -WhatIf", "ZabbixPluginPathMissing")]
    [InlineData("Start-ZbxActiveAgent probe 127.0.0.1:1 -HostMetadata a -HostMetadataItem system.uname -WhatIf", "ZabbixHostMetadataAmbiguous")]
    [InlineData("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -PskIdentity probe -WhatIf", "ZabbixPskMissing")]
    [InlineData("Start-ZbxActiveProxy probe zbx-proxy 127.0.0.1:1 -PskIdentity probe -WhatIf", "ZabbixPskMissing")]
    public void An_argument_a_start_cannot_use_ends_the_command_before_it_asks_for_confirmation(string start, string errorId)
    {
        // -WhatIf answers the confirmation with no: an error that still arrives was raised before the question.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"try {{ {start}; 'asked' }} catch {{ $_.FullyQualifiedErrorId }}");

        Assert.StartsWith(errorId, Assert.IsType<string>(Assert.Single(run.Output).BaseObject), StringComparison.Ordinal);
    }

    // ----- positions (PSO-10, PSO-14) ---------------------------------------------------------------------------------

    [Fact]
    public async Task The_starters_take_the_name_then_the_mandatory_peer_by_position_and_the_host_name_only_by_name()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("active checks", EmptyChecks);
        using Shell shell = Shell.Open();
        try
        {
            Run passive = shell.Invoke("Start-ZbxPassiveAgent listener 127.0.0.1 -Port 0 -Confirm:$false -PassThru");
            Run active = shell.Invoke($"Start-ZbxActiveAgent pusher 127.0.0.1:{server.Port} -HostName web-01 -Confirm:$false -PassThru");

            Assert.Empty(passive.Errors);
            Assert.Empty(active.Errors);
            Assert.Equal("listener", Assert.Single(passive.Output).ToString());
            Assert.Equal("web-01", server.FramesOf("active checks").First().GetProperty("host").GetString());
            Assert.Equal(-2147483648, shell.Invoke("(Get-Command Start-ZbxActiveAgent).Parameters['HostName'].Attributes.Where({ $_ -is [System.Management.Automation.ParameterAttribute] }).Position").Output[0].BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent listener -Confirm:$false; Stop-ZbxActiveAgent pusher -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Register_ZbxAgentHandler_takes_the_session_then_a_binding_by_position()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false");

            Run registered = shell.Invoke("Register-ZbxAgentHandler probe (New-ZbxAgentHandler app.bound { 'bound' }); (Test-ZbxAgentItem -Session probe -Key app.bound).Value");

            Assert.Empty(registered.Errors);
            Assert.Equal("bound", Assert.Single(registered.Output).BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    // ----- handlers: scope, output, streams (PSO-02, PSO-07, PSO-08) and several keys (10) ----------------------------

    [Fact]
    public void A_handler_runs_in_a_scope_of_its_own_each_time_and_keeps_state_only_in_script_scope()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false");
            shell.Invoke("""
                Register-ZbxAgentHandler probe app.local { if ($seen) { 'leaked' } else { $seen = $true; 'fresh' } }
                Register-ZbxAgentHandler probe app.other { if ($seen) { 'leaked' } else { 'fresh' } }
                Register-ZbxAgentHandler probe app.count { $script:count++; "$script:count" }
                """);

            Run answers = shell.Invoke("(Test-ZbxAgentItem -Session probe -Key app.local, app.local, app.other, app.count, app.count).Value");

            Assert.Empty(answers.Errors);
            Assert.Equal(["fresh", "fresh", "fresh", "1", "2"], answers.Output.Select(value => (string)value.BaseObject));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task A_handler_s_every_output_is_its_value_and_what_it_writes_to_the_other_streams_is_in_the_session_s_log()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false");
            int port = PortOf(shell, "Get-ZbxPassiveAgent probe");
            shell.Invoke("Register-ZbxAgentHandler probe app.lines { Write-Warning 'disk is slow'; Write-Verbose 'looked twice' -Verbose; Write-Host 'for the record'; 'one'; 'two' }");

            Run answer = shell.Invoke($"(Get-ZbxAgentItem 127.0.0.1:{port} app.lines).Value");
            string[] warnings = Log(shell, "Get-ZbxPassiveAgentLog probe", "Warning");
            string[] information = Log(shell, "Get-ZbxPassiveAgentLog probe", "Information");
            string[] verbose = Log(shell, "Get-ZbxPassiveAgentLog probe", "Trace");

            Assert.Equal("one\ntwo", Assert.Single(answer.Output).BaseObject);
            Assert.Contains(warnings, line => line.Contains("disk is slow", StringComparison.Ordinal));
            Assert.Contains(information, line => line.Contains("for the record", StringComparison.Ordinal));
            Assert.Contains(verbose, line => line.Contains("looked twice", StringComparison.Ordinal));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task A_warning_a_session_logged_in_the_background_is_written_by_the_next_command_of_its_family_whichever_it_is()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false");
            int port = PortOf(shell, "Get-ZbxPassiveAgent probe");
            shell.Invoke("Register-ZbxAgentHandler probe app.warns { Write-Warning 'disk is slow'; 1 }");
            shell.Invoke($"Get-ZbxAgentItem 127.0.0.1:{port} app.warns -WarningAction SilentlyContinue");

            Run next = shell.Invoke("Get-ZbxPassiveAgent");
            Run after = shell.Invoke("Get-ZbxPassiveAgent");

            Assert.Contains(next.Warnings, line => line.Contains("disk is slow", StringComparison.Ordinal));
            Assert.DoesNotContain(after.Warnings, line => line.Contains("disk is slow", StringComparison.Ordinal));   // said once
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Theory]
    [InlineData("Register-ZbxAgentHandler probe 'app.queue[orders]' { 1 }")]
    [InlineData("New-ZbxAgentHandler 'app.queue[orders]' { 1 }")]
    [InlineData("Unregister-ZbxAgentHandler probe 'app.queue[orders]' -Confirm:$false")]
    public void A_key_that_is_not_a_name_is_refused_as_it_binds_with_the_reason_and_registers_nothing(string command)
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false");

            Run refused = shell.Invoke(command);

            ErrorRecord error = Assert.Single(refused.Errors);
            Assert.IsAssignableFrom<ParameterBindingException>(error.Exception);
            Assert.Equal(ErrorCategory.InvalidData, error.CategoryInfo.Category);
            Assert.Contains("'app.queue[orders]' is not an item key name", error.Exception.Message, StringComparison.Ordinal);
            Assert.False((bool)shell.Invoke("(Test-ZbxAgentItem -Session probe -Key app.queue).IsSupported").Output[0].BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    // ----- the parameters the SDK's options had and the commands did not (PSO-06) -------------------------------------

    [Fact]
    public async Task Start_ZbxActiveAgent_HostMetadataItem_sends_the_item_s_answer_as_the_metadata_and_takes_CheckTimeout()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("active checks", EmptyChecks);
        using Shell shell = Shell.Open();
        try
        {
            Run builtIn = shell.Invoke($"Start-ZbxActiveAgent probe 127.0.0.1:{server.Port} -HostName web-01 -CheckTimeout 7 -HostMetadataItem agent.hostname -Confirm:$false");
            Run waits = shell.Invoke($"try {{ Start-ZbxActiveAgent late 127.0.0.1:{server.Port} -HostName web-02 -HostMetadataItem app.role -Handler (New-ZbxAgentHandler app.role {{ 'role=web' }}) -Confirm:$false }} catch {{ $_.FullyQualifiedErrorId }}");
            Run handled = shell.Invoke($"Start-ZbxActiveAgent late 127.0.0.1:{server.Port} -HostName web-02 -HostMetadataItem app.role -Handler (New-ZbxAgentHandler app.role {{ 'role=web' }}) -NoWait -Confirm:$false");

            Assert.Empty(builtIn.Errors);
            Assert.Equal("web-01", server.FramesOf("active checks").First().GetProperty("host_metadata").GetString());
            Assert.StartsWith("ZabbixHostMetadataItemNeedsNoWait", Assert.IsType<string>(Assert.Single(waits.Output).BaseObject), StringComparison.Ordinal);
            Assert.Empty(handled.Errors);
            JsonElement asked = await WaitForAsync(server, "active checks", static frame => frame.GetProperty("host").GetString() == "web-02");
            Assert.Equal("role=web", asked.GetProperty("host_metadata").GetString());
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveAgent probe, late -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0", "Get-ZbxPassiveAgent probe")]
    [InlineData("Start-ZbxPassiveProxy probe 127.0.0.1 -AllowedPeer 127.0.0.1 -Port 0", "Get-ZbxPassiveProxy probe")]
    public void AllowedPsk_admits_each_peer_by_its_own_identity_and_key_and_no_other(string start, string get)
    {
        using Shell shell = Shell.Open();
        var key = new Dictionary<string, object?> { ["key"] = new NetworkCredential(string.Empty, Key).SecurePassword };
        try
        {
            Run started = shell.Invoke($"{start} -AllowedPsk @{{ 'web-07' = $key; 'web-08' = $key }} -Confirm:$false", key);
            Assert.Empty(started.Errors);
            int port = PortOf(shell, get);

            Run known = shell.Invoke($"Get-ZbxAgentItem 127.0.0.1:{port} agent.ping -PskIdentity web-08 -Psk $key -WarningAction SilentlyContinue", key);
            Run unknown = shell.Invoke($"Get-ZbxAgentItem 127.0.0.1:{port} agent.ping -PskIdentity web-09 -Psk $key -WarningAction SilentlyContinue", key);

            Assert.DoesNotContain(known.Errors, error => error.FullyQualifiedErrorId.Contains("TlsHandshakeFailed", StringComparison.Ordinal));
            Assert.Contains("TlsHandshakeFailed", Assert.Single(unknown.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Get-ZbxPassiveAgent | Stop-ZbxPassiveAgent -Confirm:$false; Get-ZbxPassiveProxy | Stop-ZbxPassiveProxy -Confirm:$false");
        }
    }

    [Fact]
    public async Task Start_ZbxActiveProxy_Version_announces_that_version_from_the_first_request()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}").On("proxy data", """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy 127.0.0.1:{server.Port} -Version 7.0 -Confirm:$false -PassThru");

            Assert.Empty(started.Errors);
            Assert.Equal("7.0.0", server.FramesOf("proxy config").First().GetProperty("version").GetString());
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveProxy probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    // ----- the pre-shared key's identity (9) ---------------------------------------------------------------------------

    [Fact]
    public async Task A_key_without_an_identity_goes_by_the_name_the_command_runs_under()
    {
        FakeTrapper server = FakeTrapper.StartPsk("zbx-proxy", Key);
        server.On("proxy data", """{"response":"success"}""").On("proxy config", "{}").On("active checks", EmptyChecks);
        using Shell shell = Shell.Open();
        var key = new Dictionary<string, object?> { ["key"] = new NetworkCredential(string.Empty, Key).SecurePassword };
        try
        {
            Run sent = shell.Invoke($"Send-ZbxProxyData -ProxyName zbx-proxy -Server 127.0.0.1:{server.Port} -History (New-ZbxProxyHistoryItem 1 x) -Psk $key -Confirm:$false", key);
            Run pulled = shell.Invoke($"Receive-ZbxProxyConfig -ProxyName zbx-proxy -Server 127.0.0.1:{server.Port} -Psk $key", key);
            Run proxy = shell.Invoke($"Start-ZbxActiveProxy uplink zbx-proxy 127.0.0.1:{server.Port} -Psk $key -Confirm:$false", key);
            Run agent = shell.Invoke($"Start-ZbxActiveAgent pusher 127.0.0.1:{server.Port} -HostName zbx-proxy -Psk $key -Confirm:$false", key);

            Assert.Empty(sent.Errors);
            Assert.Empty(pulled.Errors);
            Assert.Empty(proxy.Errors);
            Assert.Empty(agent.Errors);
            Assert.Equal(0, server.Refused);
            Assert.NotEmpty(server.FramesOf("active checks"));
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveProxy uplink -Confirm:$false; Stop-ZbxActiveAgent pusher -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void A_listener_s_key_without_an_identity_goes_by_the_host_or_proxy_name_and_a_command_with_no_name_asks_for_one()
    {
        using Shell shell = Shell.Open();
        var key = new Dictionary<string, object?> { ["key"] = new NetworkCredential(string.Empty, Key).SecurePassword };
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Psk $key -Confirm:$false", key);
            int port = PortOf(shell, "Get-ZbxPassiveAgent probe");

            Run named = shell.Invoke($"(Get-ZbxAgentItem 127.0.0.1:{port} agent.ping -PskIdentity web-01 -Psk $key).Value", key);
            Run nameless = shell.Invoke($"Get-ZbxAgentItem 127.0.0.1:{port} agent.ping -Psk $key", key);

            Assert.Equal("1", Assert.Single(named.Output).ToString());
            ErrorRecord error = Assert.Single(nameless.Errors);
            Assert.StartsWith("ZabbixPskIdentityMissing", error.FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Contains("-Psk needs -PskIdentity", error.Exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Theory]
    [InlineData("Start-ZbxPassiveAgent probe 'not a peer!' -HostName web-01 -Port 0 -Confirm:$false", "-AllowedPeer", "AllowedPeers")]
    [InlineData("Start-ZbxActiveAgent probe 127.0.0.1:1 -HostName 'bad host!' -NoWait -Confirm:$false", "-HostName", "Options")]
    [InlineData("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -TlsAccept Certificate -Confirm:$false", "-Certificate and -CertificateKey", "CertificateFile")]
    [InlineData("Start-ZbxPassiveProxy probe 'not a peer!' -Port 0 -Confirm:$false", "-AllowedServer", "AllowedPeer")]
    [InlineData("Start-ZbxPassiveProxy probe 127.0.0.1 -AllowedPeer 'not a peer!' -Port 0 -Confirm:$false", "-AllowedPeer", "AllowedServer")]
    public void What_the_sdk_s_options_refuse_is_said_in_the_command_s_parameters(string start, string says, string never)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke(start);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixParameterInvalid", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains(says, error.Exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(never, error.Exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    // A member the failure is about, and the members of the options object it names, are parameters; the sentence's other
    // words stay, though -Port and -Version are parameters of the command too.
    [InlineData("Tls: Port and Version are words of a sentence about Tls.CertificateFile and KeyFile.", "Tls: Port and Version are words of a sentence about -Certificate and -CertificateKey.")]
    [InlineData("TlsAccept, Tls: TlsAccept includes cert: Tls.CertificateFile is required.", "-TlsAccept, Tls: -TlsAccept includes cert: -Certificate is required.")]
    [InlineData("AllowedPeers: AllowedPeers holds \"x\"; Timeout is not what failed.", "-AllowedPeer: -AllowedPeer holds \"x\"; Timeout is not what failed.")]
    // A failure that names no member is the SDK's sentence, whatever its words.
    [InlineData("Port and Version and Timeout start this sentence, which names no member.", "Port and Version and Timeout start this sentence, which names no member.")]
    [InlineData("The listener can't start: Port is taken.", "The listener can't start: Port is taken.")]
    public void An_options_failure_is_translated_by_the_members_it_names_and_not_by_its_words(string failure, string said)
    {
        // R-07: the mapping is member to parameter. The old one rewrote every capitalised word that was a parameter.
        using Shell shell = Shell.Open();
        var command = (CommandInfo)shell.Invoke("Get-Command Start-ZbxPassiveProxy").Output[0].BaseObject;

        Assert.Equal(said, ZabbixOptionFailures.Translate(failure, typeof(ZabbixListenerOptions), command, ZabbixOptionFailures.NoParameters));
    }

    [Fact]
    public void An_option_a_switch_negates_is_never_written_as_that_switch()
    {
        // IncludeBundledItems is true where -NoBundledItems is absent: a sentence about the option, written with the
        // switch's name, would say the opposite.
        using Shell shell = Shell.Open();
        var command = (CommandInfo)shell.Invoke("Get-Command Start-ZbxPassiveAgent").Output[0].BaseObject;
        const string Failure = "IncludeBundledItems: IncludeBundledItems must be true for this agent.";

        Assert.Equal(Failure, ZabbixOptionFailures.Translate(Failure, typeof(ZabbixPassiveAgentOptions), command, ZabbixOptionFailures.NoParameters));
    }

    // ----- a page of every kind of proxy data (PSO-03, 13) --------------------------------------------------------------

    [Fact]
    public async Task New_ZbxProxyData_gathers_every_kind_of_entry_into_one_page_and_Send_ZbxProxyData_sends_it()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy data", """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run sent = shell.Invoke($$"""
                $page = & {
                    New-ZbxProxyHistoryItem 1 'x'
                    New-ZbxProxyDiscoveryItem 2 3 192.0.2.10 -Port 10050 -Value 'up'
                    New-ZbxProxyAutoregistrationItem web-02 192.0.2.20 -HostMetadata linux
                    New-ZbxProxyAvailabilityItem 7 False -Error 'no route'
                } | New-ZbxProxyData
                $page | Send-ZbxProxyData -ProxyName zbx-proxy -Server 127.0.0.1:{{server.Port}} -ProxyDelay 0 -Confirm:$false
                """);

            Assert.Empty(sent.Errors);
            JsonElement frame = Assert.Single(server.FramesOf("proxy data"));
            Assert.Equal("x", frame.GetProperty("history data")[0].GetProperty("value").GetString());
            Assert.Equal("192.0.2.10", frame.GetProperty("discovery data")[0].GetProperty("ip").GetString());
            Assert.Equal("web-02", frame.GetProperty("auto registration")[0].GetProperty("host").GetString());
            Assert.Equal("no route", frame.GetProperty("interface availability")[0].GetProperty("error").GetString());
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void New_ZbxProxyData_refuses_what_is_no_entry_of_a_page_naming_its_type()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("'text' | New-ZbxProxyData");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixProxyDataItemInvalid", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("System.String", error.Exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_data_provider_writes_bare_entries_with_the_module_s_own_commands_and_another_shape_is_an_error_in_the_log()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false");
            int port = PortOf(shell, "Get-ZbxPassiveProxy probe");
            Run registered = shell.Invoke("""
                Register-ZbxPassiveProxyDataProvider probe -ProviderName entries { New-ZbxProxyHistoryItem 1 'one'; , @((New-ZbxProxyHistoryItem 1 'two'), (New-ZbxProxyAutoregistrationItem web-02 192.0.2.20)) }
                Register-ZbxPassiveProxyDataProvider probe -ProviderName junk { 'not an entry' }
                """);
            Assert.Empty(registered.Errors);

            JsonElement page = await RequestAsync(port, """{"request":"proxy data"}""");
            string[] errors = Log(shell, "Get-ZbxPassiveProxyLog probe", "Error");

            Assert.Equal(["one", "two"], page.GetProperty("history data").EnumerateArray().Select(row => row.GetProperty("value").GetString()));
            Assert.Equal("web-02", page.GetProperty("auto registration")[0].GetProperty("host").GetString());
            Assert.Contains(errors, line => line.Contains("data provider", StringComparison.OrdinalIgnoreCase) && line.Contains("System.String", StringComparison.Ordinal));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    // ----- taking a registration back (PSO-04) and the passive proxy's tasks (PSO-05) ----------------------------------

    [Fact]
    public async Task A_data_provider_has_a_name_registering_it_again_replaces_it_and_Unregister_removes_it()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false");
            int port = PortOf(shell, "Get-ZbxPassiveProxy probe");
            shell.Invoke("""
                Register-ZbxPassiveProxyDataProvider probe { New-ZbxProxyHistoryItem 1 'first' }
                Register-ZbxPassiveProxyDataProvider probe { New-ZbxProxyHistoryItem 1 'second' }
                Register-ZbxPassiveProxyDataProvider probe { New-ZbxProxyHistoryItem 1 'named' } -ProviderName extra
                """);

            JsonElement both = await RequestAsync(port, """{"request":"proxy data"}""", """{"response":"success"}""");
            Run names = shell.Invoke("(Get-ZbxPassiveProxy probe).DataProviders");
            Run removed = shell.Invoke("Unregister-ZbxPassiveProxyDataProvider probe -Confirm:$false; Unregister-ZbxPassiveProxyDataProvider probe extra, absent -Confirm:$false; (Get-ZbxPassiveProxy probe).DataProviders.Count");
            JsonElement none = await RequestAsync(port, """{"request":"proxy data"}""");

            Assert.Equal(["second", "named"], both.GetProperty("history data").EnumerateArray().Select(row => row.GetProperty("value").GetString()).Order(StringComparer.Ordinal).Reverse());
            Assert.Equal(["Default", "extra"], names.Output.Select(name => (string)name.BaseObject).Order(StringComparer.Ordinal));
            Assert.StartsWith("ZabbixProxyHandlerNotFound", Assert.Single(removed.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Equal(ErrorCategory.ObjectNotFound, removed.Errors[0].CategoryInfo.Category);
            Assert.Equal(0, Assert.Single(removed.Output).BaseObject);
            Assert.False(none.TryGetProperty("history data", out _));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Theory]
    [InlineData("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false", "Get-ZbxPassiveProxy probe", "Register-ZbxPassiveProxyTaskHandler probe { 'done' }", "Unregister-ZbxPassiveProxyTaskHandler", "HasTaskHandler")]
    [InlineData("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false", "Get-ZbxPassiveProxy probe", "Register-ZbxPassiveProxyConfigHandler probe { $true }", "Unregister-ZbxPassiveProxyConfigHandler", "HasConfigHandler")]
    [InlineData("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false", "Get-ZbxPassiveProxy probe", "Register-ZbxPassiveProxyStatsProvider probe { 0 }", "Unregister-ZbxPassiveProxyStatsProvider", "HasStatsProvider")]
    [InlineData("Start-ZbxActiveProxy probe zbx-proxy 127.0.0.1:1 -NoWait -Confirm:$false -WarningAction SilentlyContinue", "Get-ZbxActiveProxy probe -WarningAction SilentlyContinue", "Register-ZbxActiveProxyTaskHandler probe { 'done' }", "Unregister-ZbxActiveProxyTaskHandler", "HasTaskHandler")]
    public void Each_single_registration_is_taken_back_by_its_Unregister_command_and_taking_back_nothing_is_an_error(string start, string get, string register, string unregister, string has)
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke(start);
            Run registered = shell.Invoke($"{register}; ({get}).{has}");

            Run whatIf = shell.Invoke($"{unregister} probe -WhatIf; ({get}).{has}");
            Run removed = shell.Invoke($"{get} | {unregister} -Confirm:$false; ({get}).{has}");
            Run again = shell.Invoke($"{unregister} probe -Force -WarningAction SilentlyContinue");

            Assert.Empty(registered.Errors);
            Assert.True((bool)Assert.Single(registered.Output).BaseObject);
            Assert.True((bool)Assert.Single(whatIf.Output).BaseObject);
            Assert.Empty(removed.Errors);
            Assert.False((bool)Assert.Single(removed.Output).BaseObject);
            Assert.StartsWith("ZabbixProxyHandlerNotFound", Assert.Single(again.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Get-ZbxPassiveProxy | Stop-ZbxPassiveProxy -Confirm:$false; Get-ZbxActiveProxy -WarningAction SilentlyContinue | Stop-ZbxActiveProxy -Confirm:$false -WarningAction SilentlyContinue");
        }
    }

    [Fact]
    public async Task Register_ZbxPassiveProxyTaskHandler_runs_the_task_the_server_hands_over_and_the_next_pull_carries_its_result()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false");
            int port = PortOf(shell, "Get-ZbxPassiveProxy probe");
            Run registered = shell.Invoke("Register-ZbxPassiveProxyTaskHandler probe { param($task) 'handled: ' + $task.Command; 'second line' }");
            Assert.Empty(registered.Errors);

            await RequestAsync(port, """{"request":"proxy tasks"}""",
                """{"response":"success","tasks":[{"type":2,"clock":9,"ttl":0,"command_type":0,"command":"ls","execute_on":1,"parent_taskid":3}]}""");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(Guard);
            JsonElement pull;
            while (!(pull = await RequestAsync(port, """{"request":"proxy tasks"}""")).TryGetProperty("tasks", out _))
                await Task.Delay(TimeSpan.FromMilliseconds(50), deadline.Token);

            JsonElement result = Assert.Single(pull.GetProperty("tasks").EnumerateArray());
            Assert.Equal("handled: ls\nsecond line", result.GetProperty("info").GetString());
            Assert.Equal(3, result.GetProperty("parent_taskid").GetInt64());
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    // ----- the configuration handler's verdict (PSO-01) -----------------------------------------------------------------

    [Theory]
    [InlineData("{ $true }", "success", null)]
    [InlineData("{ }", "success", null)]
    [InlineData("{ 42 }", "success", null)]
    [InlineData("{ $null = 1; (Get-Date) }", "success", null)]
    [InlineData("{ $false }", "failed", "the configuration handler refused it")]
    [InlineData("{ 'not today' }", "failed", "not today")]
    [InlineData("{ throw 'broken' }", "failed", "broken")]
    public async Task The_configuration_handler_refuses_with_text_false_or_an_exception_and_nothing_else_it_writes_refuses(string handler, string response, string? info)
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false");
            int port = PortOf(shell, "Get-ZbxPassiveProxy probe");
            Assert.Empty(shell.Invoke($"Register-ZbxPassiveProxyConfigHandler probe {handler}").Errors);

            JsonElement ack = await ConfigureAsync(port);

            Assert.Equal(response, ack.GetProperty("response").GetString());
            if (info is not null) Assert.Contains(info, ack.GetProperty("info").GetString(), StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task What_a_configuration_handler_writes_that_is_no_verdict_is_an_error_in_the_session_s_log()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false");
            int port = PortOf(shell, "Get-ZbxPassiveProxy probe");
            shell.Invoke("Register-ZbxPassiveProxyConfigHandler probe { 42 }");

            await ConfigureAsync(port);
            string[] errors = Log(shell, "Get-ZbxPassiveProxyLog probe", "Error");

            Assert.Contains(errors, line => line.Contains("System.Int32", StringComparison.Ordinal));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    // ----- the protocol version (11) -----------------------------------------------------------------------------------

    [Fact]
    public async Task Send_ZbxProxyData_refused_for_its_version_asks_the_server_for_its_own_and_sends_the_page_again_at_it()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy data", static frame => frame.GetProperty("version").GetString()!.StartsWith("7.0.", StringComparison.Ordinal)
            ? """{"response":"success"}"""
            : """{"response":"failed","info":"current proxy version is not supported by server"}""");
        server.On("proxy config", """{"response":"failed","version":"7.0.22","info":"Proxy \"zbx-proxy\" version 7.4.0 is not supported by server version 7.0.22."}""");
        using Shell shell = Shell.Open();
        try
        {
            Run sent = shell.Invoke($"Send-ZbxProxyData -ProxyName zbx-proxy -Server 127.0.0.1:{server.Port} -History (New-ZbxProxyHistoryItem 1 x) -Confirm:$false");

            Assert.Empty(sent.Errors);
            Assert.Equal("success", Assert.IsType<Community.Zabbix.Proxy.ZabbixProxyResponse>(Assert.Single(sent.Output).BaseObject).Response);
            Assert.Equal(2, server.FramesOf("proxy data").Count());
            Assert.Equal(server.FramesOf("proxy data").First().GetProperty("session").GetString(), server.FramesOf("proxy data").Last().GetProperty("session").GetString());
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Send_ZbxProxyData_Version_is_what_is_announced_and_never_another_when_the_server_refuses_it()
    {
        // R-12: an explicit -Version is the caller's word. The server that would name its own is not asked, the page is not
        // sent again under another version, and the refusal is a warning that names the version asked for.
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy data", static frame => frame.GetProperty("version").GetString()!.StartsWith("7.0.", StringComparison.Ordinal)
            ? """{"response":"success"}"""
            : """{"response":"failed","info":"current proxy version is not supported by server"}""");
        server.On("proxy config", """{"response":"failed","version":"7.0.22","info":"Proxy \"zbx-proxy\" version 7.4.0 is not supported by server version 7.0.22."}""");
        using Shell shell = Shell.Open();
        try
        {
            Run sent = shell.Invoke($"Send-ZbxProxyData -ProxyName zbx-proxy -Server 127.0.0.1:{server.Port} -History (New-ZbxProxyHistoryItem 1 x) -Version 7.4 -Confirm:$false");

            Assert.Empty(sent.Errors);
            Assert.True(Assert.IsType<Community.Zabbix.Proxy.ZabbixProxyResponse>(Assert.Single(sent.Output).BaseObject).IsVersionNotSupported);
            Assert.StartsWith("7.4", Assert.Single(server.FramesOf("proxy data")).GetProperty("version").GetString(), StringComparison.Ordinal);
            Assert.Empty(server.FramesOf("proxy config"));
            Assert.Contains(sent.Warnings, line => line.Contains("does not support proxy version 7.4, which -Version asked for", StringComparison.Ordinal));
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Send_ZbxProxyData_whose_version_the_server_refuses_without_naming_its_own_warns_with_what_to_do()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy data", """{"response":"failed","info":"current proxy version is not supported by server"}""").On("proxy config", "{}");
        using Shell shell = Shell.Open();
        try
        {
            Run sent = shell.Invoke($"Send-ZbxProxyData -ProxyName zbx-proxy -Server 127.0.0.1:{server.Port} -History (New-ZbxProxyHistoryItem 1 x) -Confirm:$false");

            Assert.Single(sent.Output);
            Assert.Contains(sent.Warnings, line => line.Contains("-Version", StringComparison.Ordinal) && line.Contains("does not support proxy version 7.4", StringComparison.Ordinal));
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Start_ZbxPassiveProxy_announces_the_newest_version_the_module_knows_unless_Version_says_another()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run byDefault = shell.Invoke("Start-ZbxPassiveProxy one 127.0.0.1 -Port 0 -Confirm:$false -Verbose");
            Run given = shell.Invoke("Start-ZbxPassiveProxy two 127.0.0.1 -Port 0 -Version 7.0 -Confirm:$false -Verbose");

            Assert.Empty(byDefault.Errors);
            Assert.Contains(byDefault.Verbose, line => line.Contains("Announcing proxy version 7.4", StringComparison.Ordinal) && line.Contains("-Version", StringComparison.Ordinal));
            Assert.DoesNotContain(given.Verbose, line => line.Contains("Announcing proxy version", StringComparison.Ordinal));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy one, two -Confirm:$false");
        }
    }

    // ----- delivered rows (14) ------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_active_proxy_session_counts_the_rows_its_data_provider_delivered()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}").On("proxy data", """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy 127.0.0.1:{server.Port} -RefreshInterval 00:00:00.050 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            shell.Invoke("Register-ZbxActiveProxyDataProvider probe { New-ZbxProxyHistoryItem 1 'a'; New-ZbxProxyHistoryItem 1 'b' }");

            await WaitForAsync(server, "proxy data", static frame => frame.TryGetProperty("history data", out _));
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(Guard);
            while (session.Status.DeliveredCount < 2) await server.ExpectArrival().Task.WaitAsync(deadline.Token);   // the next upload has been answered

            Assert.True(session.Status.DeliveredCount >= 2);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveProxy probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    // ----- waiting (15) ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Wait_with_a_Timeout_returns_when_it_passes_and_leaves_the_sessions_running()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false; Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false");

            Run waited = shell.Invoke("Wait-ZbxSession -Timeout 1; Get-ZbxPassiveAgent probe | Wait-ZbxSession -Timeout 1; 'pro*' | Wait-ZbxSession -Timeout 1; Wait-ZbxSession nope -Timeout 1; Wait-ZbxSession 'none*'");

            Assert.Contains("ZabbixSessionNotFound", Assert.Single(waited.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Empty(waited.Output);
            Assert.Single(shell.Invoke("Get-ZbxPassiveAgent").Output);
            Assert.Single(shell.Invoke("Get-ZbxPassiveProxy").Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false; Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public void Wait_ZbxSession_is_Community_Zabbix_s_command_and_takes_sessions_of_every_kind_as_objects()
    {
        using Shell shell = Shell.Open();

        Run shape = shell.Invoke("""
            $wait = Get-Command Wait-ZbxSession
            $wait.ModuleName
            $wait.Parameters['InputObject'].ParameterType.FullName
            [bool]$wait.Parameters['InputObject'].Attributes.Where({ $_ -is [System.Management.Automation.ParameterAttribute] -and $_.ValueFromPipeline })
            @(Get-Command Wait-Zbx*Agent, Wait-Zbx*Proxy -ErrorAction Ignore).Count
            """);

        Assert.Equal(["Community.Zabbix", "Community.Zabbix.PowerShell.IZabbixSession[]", true, 0], shape.Output.Select(value => value.BaseObject));
    }

    [Theory]
    [InlineData("Wait-ZbxSession")]
    [InlineData("Wait-ZbxSession probe")]
    [InlineData("@(Get-ZbxPassiveAgent; Get-ZbxPassiveProxy) | Wait-ZbxSession")]
    public async Task Stopping_a_Wait_stops_its_sessions_of_every_kind_cleanly_first(string wait)
    {
        using Shell shell = Shell.Open();
        shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false; Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false");
        Assert.Equal(2, shell.Invoke("Get-ZbxPassiveAgent; Get-ZbxPassiveProxy").Output.Count);

        await using (Call call = shell.Start(wait))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(600), TestContext.Current.CancellationToken);   // the wait is under way
            Assert.False(call.Running.IsCompleted);
            await call.StopAsync().WaitAsync(Guard, TestContext.Current.CancellationToken);
        }

        Assert.Empty(shell.Invoke("Get-ZbxPassiveAgent; Get-ZbxPassiveProxy").Output);
    }

    [Fact]
    public async Task One_signal_to_end_the_process_stops_the_sessions_of_every_kind_and_every_later_wait_returns_at_once()
    {
        // R-01: an agent beside a proxy, and the one SIGTERM a service manager sends. The wait takes the signal, stops both
        // kinds and returns; the script's next wait finds the request, stops its own session and returns too.
        using Shell shell = Shell.Open();
        ZabbixEndRequest end = ZabbixContext.Of(shell.Runspace).EndRequest;
        shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false; Start-ZbxPassiveProxy probe 127.0.0.1 -Port 0 -Confirm:$false");
        var signal = new PosixSignalContext(PosixSignal.SIGTERM);

        await using (Call call = shell.Start("Wait-ZbxSession; 'after the wait'"))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(600), TestContext.Current.CancellationToken);   // the wait is under way
            Assert.False(call.Running.IsCompleted);
            end.Raise(signal);

            PSDataCollection<PSObject> output = await call.Running.WaitAsync(Guard, TestContext.Current.CancellationToken);
            Assert.Equal("after the wait", Assert.Single(output).BaseObject);   // the script goes on to its end
        }

        Assert.True(signal.Cancel);                                              // taken: the process does not end under the sessions
        Assert.True(end.IsRequested);
        Assert.Empty(shell.Invoke("Get-ZbxPassiveAgent; Get-ZbxPassiveProxy").Output);

        shell.Invoke("Start-ZbxPassiveAgent late 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Run second = shell.Invoke("Wait-ZbxSession -Verbose 4>&1 | ForEach-Object { \"$_\" }; @(Get-ZbxPassiveAgent).Count");

        Assert.Empty(second.Errors);
        Assert.Equal(["The process was asked to end: stopped 1 session(s).", 0], second.Output.Select(value => value.BaseObject));
        Assert.True(watch.Elapsed < Guard, $"the second wait took {watch.Elapsed}");
    }

    [Fact]
    public void A_signal_that_arrives_when_no_wait_listens_is_not_taken()
    {
        // R-09: a wait whose -Timeout passed no longer listens, so a signal after it ends the process as it does without
        // the module; it is never taken and then lost, with the sessions left running under a process that goes on.
        using Shell shell = Shell.Open();
        ZabbixEndRequest end = ZabbixContext.Of(shell.Runspace).EndRequest;
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false; Wait-ZbxSession -Timeout 1");
            var signal = new PosixSignalContext(PosixSignal.SIGTERM);

            end.Raise(signal);

            Assert.False(signal.Cancel);
            Assert.False(end.IsRequested);
            Assert.Single(shell.Invoke("Get-ZbxPassiveAgent").Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_server_command_writes_what_the_sessions_logged_before_it_asks_for_its_connection()
    {
        // R-14: every command's BeginProcessing writes the sessions' waiting warnings, the server commands' too, which
        // check their connection there: the warning is not kept back by the command that then ends as not connected.
        using Shell shell = Shell.Open();
        try
        {
            var session = (Diagnostics.IZabbixLoggedSession)shell.Invoke("Start-ZbxPassiveAgent probe 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false -PassThru").Output[0].BaseObject;
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(session.Logs.CreateLogger("Community.Zabbix.Test"), "logged between two commands");

            Run run = shell.Invoke("Get-ZbxHost");

            Assert.Contains("ZabbixNotConnected", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Contains("logged between two commands", Assert.Single(run.Warnings), StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }
}
