// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.PowerShell.Commands;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary><c>Start-ZbxActiveAgent -Path</c> and <c>Start-ZbxPassiveAgent -Path</c>: an agent's settings from its configuration file, and the parameters that win over them.</summary>
public sealed class AgentFileCommandsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("zbx-agent-file-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Write(params string[] lines)
    {
        string path = Path.Combine(_directory, "agent.conf");
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public async Task An_active_agent_takes_its_server_host_and_metadata_from_the_file()
    {
        await using FakeTrapper server = FakeTrapper.Start();
        var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
        server.On("active checks", request =>
        {
            asked.Enqueue(request.ToString()!);
            return """{"response":"success","config_revision":1}""";
        });
        string path = Write($"ServerActive=127.0.0.1:{server.Port}", "Hostname=file-host", "HostMetadata=from the file");
        using Shell shell = Shell.Open();
        try
        {
            Run run = shell.Invoke($"Set-Location '{_directory}'; Start-ZbxActiveAgent probe -Path ./agent.conf -Confirm:$false -PassThru");
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
            Run over = shell.Invoke($"Start-ZbxActiveAgent probe -Path '{path}' -HostName given -HostMetadata 'as given' -Confirm:$false");

            Assert.Empty(run.Errors);
            Assert.Empty(over.Errors);
            Assert.IsType<ZabbixAgentSession>(Assert.Single(run.Output).BaseObject);
            string first = asked.First(), last = asked.Last();
            Assert.Contains("file-host", first, StringComparison.Ordinal);
            Assert.Contains("from the file", first, StringComparison.Ordinal);
            Assert.Contains("given", last, StringComparison.Ordinal);
            Assert.Contains("as given", last, StringComparison.Ordinal);
            Assert.DoesNotContain("file", last, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_passive_agent_takes_its_peers_and_key_rules_from_the_file_and_a_parameter_wins()
    {
        string path = Write("Server=192.0.2.1", "Hostname=file-host", "ListenIP=127.0.0.1", "ListenPort=10049", "DenyKey=agent.ping");
        using Shell shell = Shell.Open();
        try
        {
            // The file's peer isn't this machine, its port can't be bound and its rule denies the key; each parameter puts one aside.
            Run run = shell.Invoke($$"""
                function Ask([string[]]$Key) { $port = (Get-ZbxPassiveAgent probe).Listener.LocalEndPoints[0].Port; Get-ZbxAgentItem "127.0.0.1:$port" $Key -Timeout 5 }
                Start-ZbxPassiveAgent probe -Path '{{path}}' -Port 0 -AllowedPeer 127.0.0.1 -Confirm:$false
                Ask agent.hostname, agent.ping | ForEach-Object { "$($_.IsSupported) $($_.Value)" }
                Stop-ZbxPassiveAgent probe -Confirm:$false
                Start-ZbxPassiveAgent probe -Path '{{path}}' -Port 0 -AllowedPeer 127.0.0.1 -HostName given -KeyRule 'AllowKey=agent.*', 'DenyKey=vfs.*' -Confirm:$false
                Ask agent.hostname, agent.ping | ForEach-Object { "$($_.IsSupported) $($_.Value)" }
                Stop-ZbxPassiveAgent probe -Confirm:$false
                """);
            shell.Invoke($"Start-ZbxPassiveAgent probe -Path '{path}' -Port 0 -Confirm:$false");
            Run stranger = shell.Invoke("Ask agent.hostname");

            Assert.Empty(run.Errors);
            Assert.Equal(["True file-host", "False ", "True given", "True 1"], run.Output.Select(line => (string)line.BaseObject));
            Assert.NotEmpty(stranger.Errors);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_passive_agent_accepts_the_file_s_key_unless_TLS_is_given()
    {
        const string Key = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff";
        File.WriteAllText(Path.Combine(_directory, "agent.psk"), Key);
        string path = Write("Server=127.0.0.1", "Hostname=web-01", "ListenIP=127.0.0.1", "TLSAccept=psk", "TLSPSKIdentity=file", $"TLSPSKFile={Path.Combine(_directory, "agent.psk")}");
        using Shell shell = Shell.Open();
        try
        {
            Run run = shell.Invoke($$"""
                Start-ZbxPassiveAgent probe -Path '{{path}}' -Port 0 -Confirm:$false
                $port = (Get-ZbxPassiveAgent probe).Listener.LocalEndPoints[0].Port
                (Get-ZbxAgentItem "127.0.0.1:$port" agent.ping -PskIdentity file -Psk '{{Path.Combine(_directory, "agent.psk")}}').Value
                Stop-ZbxPassiveAgent probe -Confirm:$false
                Start-ZbxPassiveAgent probe -Path '{{path}}' -Port 0 -TlsAccept Unencrypted -Confirm:$false
                $port = (Get-ZbxPassiveAgent probe).Listener.LocalEndPoints[0].Port
                (Get-ZbxAgentItem "127.0.0.1:$port" agent.ping).Value
                """);

            Assert.Empty(run.Errors);
            Assert.Equal(["1", "1"], run.Output.Select(line => (string)line.BaseObject));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Theory]
    [InlineData("Start-ZbxActiveAgent", "Hostname=web-01", "sets no ServerActive")]
    [InlineData("Start-ZbxPassiveAgent", "Hostname=web-01", "sets no Server,")]
    [InlineData("Start-ZbxPassiveAgent", "Server=127.0.0.1\nNoSuchParameter=1", "NoSuchParameter")]
    public void A_file_the_agent_can_t_run_by_is_refused_and_nothing_starts(string command, string text, string says)
    {
        string path = Write(text);
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"{command} probe -Path '{path}' -Confirm:$false");

        System.Management.Automation.ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixAgentFileInvalid", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains(says, error.ToString(), StringComparison.Ordinal);
        Assert.Empty(shell.Invoke("Get-ZbxActiveAgent; Get-ZbxPassiveAgent").Output);
    }

    [Fact]
    public void A_file_that_isn_t_there_is_refused()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"Start-ZbxPassiveAgent probe -Path '{Path.Combine(_directory, "none.conf")}' -Confirm:$false");

        Assert.Equal(System.Management.Automation.ErrorCategory.ReadError, Assert.Single(run.Errors).CategoryInfo.Category);
    }
}
