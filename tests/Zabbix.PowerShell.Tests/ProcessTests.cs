// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text.Json;
using Community.Zabbix.Otlp;
using Community.Zabbix.PowerShell.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The module as pwsh loads it: a fresh process importing the built module folder (where assembly conflicts show), and
/// the telemetry decision made at import.
/// </summary>
// Each test starts pwsh (docs/TESTING.md, "Traits").
[Trait("Category", "Process")]
public sealed class ProcessTests
{
    // The first pwsh on PATH, as a shell finds it (Windows names it pwsh.exe); the Linux package's path when PATH has none.
    private static readonly string Pwsh = (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh"))
        .FirstOrDefault(File.Exists) ?? "/usr/bin/pwsh";

    /// <summary>
    /// The three modules staged as they ship (tools/Stage-ZbxModules.ps1, which the release runs): one folder each, the
    /// siblings without the files Community.Zabbix already carries, found by name through PSModulePath — once per test run.
    /// </summary>
    private static readonly Lazy<Task<string>> Staged = new(StageAsync);

    private static async Task<string> StageAsync()
    {
        string destination = Path.Combine(Path.GetTempPath(), $"zbx-modules-{Guid.NewGuid():N}");
        // 83 MB a run: removed when the test process ends, so runs do not fill the temporary file system
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        };
        (int exit, string output) = await PwshAsync($"""
            & '{Path.Combine(ModuleUnderTest.RepositoryRoot, "tools", "Stage-ZbxModules.ps1")}' -Configuration {ModuleUnderTest.Configuration} -Destination '{destination}' | Out-Null
            """, environment: []);
        if (exit != 0) throw new InvalidOperationException("staging the modules failed: " + output);
        return destination;
    }

    // The script's first line: the staged modules first on PSModulePath, so Import-Module <name> finds them.
    private static async Task<string> ModulePathAsync()
        => $"$env:PSModulePath = '{await Staged.Value}' + [IO.Path]::PathSeparator + $env:PSModulePath";

    [Fact]
    public async Task The_module_imports_in_a_fresh_pwsh_process()
    {
        // And, without an OTLP endpoint, never loads the OpenTelemetry SDK: an unrequested dependency cannot conflict.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        (int exit, string output) = await PwshAsync($"""
            $PSStyle.OutputRendering = 'PlainText'
            {await ModulePathAsync()}
            Import-Module Community.Zabbix -ErrorAction Stop
            (Get-Command -Module Community.Zabbix).Count
            [System.Runtime.Loader.AssemblyLoadContext]::GetLoadContext([Community.Zabbix.PowerShell.ZabbixCmdlet].Assembly).Name
            Connect-ZbxServer -Uri '{server.Endpoint}' -ErrorAction Stop
            Get-ZbxApiVersion | ForEach-Object ToString
            @([AppDomain]::CurrentDomain.GetAssemblies().GetName().Name -like 'OpenTelemetry*').Count
            @([AppDomain]::CurrentDomain.GetAssemblies().GetName().Name -match '^Community\.Zabbix\.(Agent|Proxy|PowerShell\.Otlp)$|EntityFrameworkCore').Count
            """, environment: []);

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["273", "Default", "7.0.31", "0", "0"], lines);   // 273 cmdlets, no alias; no host, listener, EF or export assembly
    }

    [Theory]
    [InlineData("Community.Zabbix")]
    [InlineData("Community.Zabbix.Agent")]
    [InlineData("Community.Zabbix.Proxy")]
    public async Task Every_staged_module_folder_carries_the_third_party_notices(string module)
    {
        // Each module is published alone, so each carries its own licence (with its disclaimer of warranty) and the
        // credits and the licences of the assemblies it holds.
        foreach (string file in (string[])["LICENSE", "THIRD-PARTY-NOTICES.md"])
        {
            string staged = Path.Combine(await Staged.Value, module, file);

            Assert.True(File.Exists(staged), staged);
            Assert.Equal(
                await File.ReadAllTextAsync(Path.Combine(ModuleUnderTest.RepositoryRoot, file), TestContext.Current.CancellationToken),
                await File.ReadAllTextAsync(staged, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task The_listener_modules_start_a_session_in_a_fresh_pwsh_process()
    {
        // The agent and proxy modules carry Kestrel's assemblies, which pwsh's own runtime loads: each starts a listener on
        // loopback, the agent answers a key over it, and both stop. CI runs it on every pwsh the modules claim. Each
        // listens on port 0 and the session says which port the system gave it: a port picked here and released for the
        // script to bind can be taken by another process in between.
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            $ErrorActionPreference = 'Stop'
            {{await ModulePathAsync()}}
            Import-Module Community.Zabbix.Agent, Community.Zabbix.Proxy
            Start-ZbxPassiveAgent -Name zbx-agent -AllowedPeer '127.0.0.1' -Address '127.0.0.1' -Port 0 -Confirm:$false
            Start-ZbxPassiveProxy -Name zbx-proxy -AllowedServer '127.0.0.1' -Version '7.0' -Address '127.0.0.1' -Port 0 -Confirm:$false
            $agentPort = (Get-ZbxPassiveAgent -Name zbx-agent).Listener.LocalEndPoints[0].Port
            (Get-ZbxAgentItem -Agent "127.0.0.1:$agentPort" -Key 'agent.ping').Value
            (Get-ZbxPassiveProxy -Name zbx-proxy).Listener.LocalEndPoints[0].Port -gt 0
            Stop-ZbxPassiveAgent -Name zbx-agent -Confirm:$false
            Stop-ZbxPassiveProxy -Name zbx-proxy -Confirm:$false
            "$($PSVersionTable.PSVersion) on .NET $([Environment]::Version)"
            """, environment: []);

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // The last line names the pwsh and runtime it ran on, so a CI log says which one passed or failed.
        Assert.True(lines.Length == 3 && lines[0] == "1" && lines[1] == "True", "pwsh wrote:\n" + output);
    }

    [Theory]
    [InlineData("Community.Zabbix", "about_Community.Zabbix")]
    [InlineData("Community.Zabbix", "about_Community.Zabbix_Examples")]
    [InlineData("Community.Zabbix.Agent", "about_Community.Zabbix.Agent")]
    [InlineData("Community.Zabbix.Proxy", "about_Community.Zabbix.Proxy")]
    public async Task Get_Help_finds_a_staged_module_s_own_about_topic(string module, string topic)
    {
        // Each module ships its own about_ topics in its staged folder's en-US: the agent module's and the proxy module's
        // are not among the Community.Zabbix folder's, so staging keeps them.
        (int exit, string output) = await PwshAsync($"""
            $PSStyle.OutputRendering = 'PlainText'
            $ErrorActionPreference = 'Stop'
            {await ModulePathAsync()}
            Import-Module {module}
            Test-Path (Join-Path (Get-Module {module}).ModuleBase 'en-US/{topic}.help.txt')
            (Get-Help {topic} | Out-String) -match 'SHORT DESCRIPTION'
            """, environment: []);

        Assert.True(exit == 0, output);
        Assert.Equal(["True", "True"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Theory]
    [InlineData("Community.Zabbix.Agent", "Start-ZbxPassiveAgent -AllowedPeer '127.0.0.1' -Name zbx -Port 0 -Confirm:$false; Stop-ZbxPassiveAgent -Name zbx -Confirm:$false", 19)]
    [InlineData("Community.Zabbix.Proxy", "New-ZbxProxyData -History (New-ZbxProxyHistoryItem -ItemId 1 -Value 1) | Out-Null", 33)]
    public async Task A_sibling_module_imports_Zabbix_first_and_runs_from_its_own_folder(string module, string command, int cmdlets)
    {
        // ADR 0003: RequiredModules loads Community.Zabbix; the sibling's folder holds only what Community.Zabbix's does not, and what it
        // references from there resolves (ZabbixModuleDependencies).
        (int exit, string output) = await PwshAsync($"""
            $PSStyle.OutputRendering = 'PlainText'
            $ErrorActionPreference = 'Stop'
            {await ModulePathAsync()}
            Import-Module {module}
            (Get-Module).Name -join ','
            (Get-Command -Module {module} -CommandType Cmdlet).Count
            {command}
            'done'
            """, environment: []);

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Contains("Community.Zabbix", lines[0].Split(','));
        Assert.Contains(module, lines[0].Split(','));
        Assert.Equal([cmdlets.ToString(System.Globalization.CultureInfo.InvariantCulture), "done"], lines[1..]);
    }

    [Fact]
    public async Task A_script_with_two_kinds_of_session_ends_cleanly_on_the_one_SIGTERM_it_gets()
    {
        // R-01, with the real signal: what systemd or a container runtime sends to end the process. The wait takes it, stops
        // the agent and the proxy and returns; the script's second wait finds the request and returns at once, and the
        // process ends by itself with exit code 0, long before a SIGKILL would follow.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no SIGTERM to send a process.");
        string started = Path.Combine(Path.GetTempPath(), $"zbx-wait-{Guid.NewGuid():N}.pid");
        try
        {
            (int exit, string output) = await PwshAsync($$"""
                $PSStyle.OutputRendering = 'PlainText'
                $ErrorActionPreference = 'Stop'
                {{await ModulePathAsync()}}
                Import-Module Community.Zabbix.Agent, Community.Zabbix.Proxy
                Start-ZbxPassiveAgent -Name zbx-agent -AllowedPeer '127.0.0.1' -Address '127.0.0.1' -Port 0 -Confirm:$false
                Start-ZbxPassiveProxy -Name zbx-proxy -AllowedServer '127.0.0.1' -Version '7.0' -Address '127.0.0.1' -Port 0 -Confirm:$false
                $PID | Set-Content -Path '{{started}}'
                Wait-ZbxSession
                "first wait: $(@(Get-ZbxPassiveAgent).Count) agents, $(@(Get-ZbxPassiveProxy).Count) proxies"
                Start-ZbxPassiveAgent -Name late -AllowedPeer '127.0.0.1' -Address '127.0.0.1' -Port 0 -Confirm:$false
                Wait-ZbxSession
                "second wait: $(@(Get-ZbxPassiveAgent).Count) agents"
                """, environment: [], meanwhile: async _ =>
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                    deadline.CancelAfter(TimeSpan.FromMinutes(1));
                    string id;
                    while (!File.Exists(started) || (id = (await File.ReadAllTextAsync(started, deadline.Token)).Trim()).Length == 0)
                        await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
                    await Task.Delay(TimeSpan.FromSeconds(2), deadline.Token);   // the wait is under way
                    using Process kill = Process.Start("kill", ["-TERM", id]);
                    await kill.WaitForExitAsync(deadline.Token);
                });

            Assert.True(exit == 0, output);
            Assert.Equal(["first wait: 0 agents, 0 proxies", "second wait: 0 agents"],
                output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        finally
        {
            File.Delete(started);
        }
    }

    [Theory]
    // The outage the retry is for: the publish fails, and the question that follows it fails too.
    [InlineData("'ok', 'fail', 'fail', 'ok', 'ok'", "True,True,True", 9)]
    // The repository cannot be asked at the first question either.
    [InlineData("'fail', 'fail', 'ok', 'ok'", "True,True,True", 8)]
    // The repository took the package and failed the answer: the next question finds it, and nothing is sent twice.
    [InlineData("'ok', 'taken'", "True,True,True", 7)]
    // Down for every try: the run fails with the last try's error, after the tries and one last question.
    [InlineData("'ok', 'fail', 'ok', 'fail', 'ok', 'fail', 'ok'", "failed: the repository is down", 7)]
    public async Task Publishing_the_modules_tries_again_when_the_repository_fails_the_publish_or_the_question(string plan, string expected, int calls)
    {
        // tools/Publish-ZbxModules.ps1 against a repository double: Find-PSResource and Publish-PSResource are functions
        // here, which a script finds before the cmdlets. Each call takes the next word of the plan: 'ok' answers, 'fail'
        // fails as an outage does, 'taken' keeps the package and then fails; past the plan's end every call answers.
        DirectoryInfo stage = Directory.CreateTempSubdirectory("zbx-publish-");
        try
        {
            foreach (string module in (string[])["Community.Zabbix", "Community.Zabbix.Agent", "Community.Zabbix.Proxy"])
            {
                Directory.CreateDirectory(Path.Combine(stage.FullName, module));
                await File.WriteAllTextAsync(Path.Combine(stage.FullName, module, module + ".psd1"), "@{ ModuleVersion = '1.2.3'; PrivateData = @{ PSData = @{ Prerelease = 'alpha1' } } }", TestContext.Current.CancellationToken);
            }
            (int exit, string output) = await PwshAsync($$"""
                $PSStyle.OutputRendering = 'PlainText'
                $plan = [System.Collections.Generic.Queue[string]]::new([string[]]@({{plan}})); $feed = @{}; $calls = 0
                function Step { $global:calls++; if ($global:plan.Count -gt 0) { $global:plan.Dequeue() } else { 'ok' } }
                function Find-PSResource { [CmdletBinding()] param($Name, $Version, $Repository, [switch]$Prerelease) if ((Step) -ne 'ok') { Write-Error -Message 'the repository is down' -ErrorId 'HttpRequestCallFailure' } elseif ($global:feed["$Name/$Version"]) { "$Name/$Version" } else { Write-Error -Message 'no such package' -ErrorId 'PackageNotFound' } }
                function Publish-PSResource { [CmdletBinding()] param($Path, $Repository, $ApiKey, [switch]$SkipDependenciesCheck) $word = Step; if ($word -ne 'fail') { $global:feed["$(Split-Path $Path -Leaf)/1.2.3-alpha1"] = $true }; if ($word -ne 'ok') { throw 'the repository is down' } }
                try { $done = & '{{Path.Combine(ModuleUnderTest.RepositoryRoot, "tools", "Publish-ZbxModules.ps1")}}' -Stage '{{stage.FullName}}' -Repository double -RetrySeconds 0 -WarningAction SilentlyContinue; $done.Published -join ',' } catch { "failed: $_" }
                $calls
                $feed.Count
                """, environment: []);

            Assert.True(exit == 0, output);
            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.Equal([expected, calls.ToString(CultureInfo.InvariantCulture), expected.StartsWith("failed", StringComparison.Ordinal) ? "0" : "3"], lines);
        }
        finally
        {
            stage.Delete(recursive: true);
        }
    }

    /// <summary>
    /// <c>Microsoft.Extensions.Logging.Abstractions</c> as .NET 8's Microsoft.Extensions shipped it (assembly version
    /// 8.0.0.0): what another module built on .NET 8 carries and may load into the session first.
    /// </summary>
    private static readonly string s_olderLoggingAbstractions = typeof(ProcessTests).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).Cast<System.Reflection.AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "OlderLoggingAbstractions").Value!;

    // The script's first line: whether the runtime pwsh runs on carries Microsoft.Extensions.Logging.Abstractions itself.
    // .NET 11 (pwsh 7.7) has nine Microsoft.Extensions abstractions in its shared framework (Learn, "Some Microsoft.Extensions
    // packages included in shared framework"), and the default context answers every load of one with the runtime's copy.
    private const string RuntimeCarriesAbstractions =
        "[bool](([AppContext]::GetData('TRUSTED_PLATFORM_ASSEMBLIES') -split [IO.Path]::PathSeparator) -match 'Microsoft\\.Extensions\\.Logging\\.Abstractions\\.dll$')";

    [Fact]
    public async Task Import_Module_Zabbix_fails_naming_the_version_when_another_module_loaded_an_older_shared_assembly_first_unless_the_runtime_carries_it()
    {
        // The dependency conflict docs/reference/known-limitations.md names: the session's default load context already holds
        // 8.0.0.0, and the module's reference to 10.0.0.0 cannot bind to it or load beside it. The SDK's public types name
        // Microsoft.Extensions.Logging.Abstractions, and a script names the SDK's types, so the assembly stays in the default
        // context with them and no load context of the module's own can take it (docs/adr/0028-module-load-context.md). The
        // failure is the runtime's: PowerShell's own scan of the module's exported types reaches the reference before the
        // module's initializer runs, and with it the import's own refusal of an older copy (ZabbixModuleDependencies.Verify,
        // which an assembly the scan doesn't reach gets). On .NET 11 the older copy's load is answered with the runtime's
        // own, which the module binds to as well.
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            {{RuntimeCarriesAbstractions}}
            {{await ModulePathAsync()}}
            Add-Type -Path '{{s_olderLoggingAbstractions}}'
            try { Import-Module Community.Zabbix -ErrorAction Stop; 'imported' } catch { $_.Exception.GetType().FullName; $_.Exception.Message }
            """, environment: []);

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines[0] == "True")
        {
            Assert.Equal(["True", "imported"], lines);
            return;
        }
        Assert.Equal("System.IO.FileLoadException", lines[1]);
        Assert.Contains("Microsoft.Extensions.Logging.Abstractions, Version=10.0.0.0", lines[2], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Community.Zabbix.Agent")]
    [InlineData("Community.Zabbix.Proxy")]
    public async Task A_sibling_refuses_a_Community_Zabbix_of_another_build(string module)
    {
        // A sibling compiles against Community.Zabbix's internals, and every build of the family is assembly version 1.0.0.0,
        // so the runtime would bind it to any build; a prerelease's manifest can only name the module. The file version
        // tells the builds apart: here the staged Community.Zabbix carries another build's (a later prerelease's).
        string root = Path.Combine(Path.GetTempPath(), $"zbx-family-{Guid.NewGuid():N}");
        try
        {
            foreach (string folder in (string[])["Community.Zabbix", module])
                CopyFolder(Path.Combine(await Staged.Value, folder), Path.Combine(root, folder));
            string zabbix = Path.Combine(root, "Community.Zabbix", "Community.Zabbix.PowerShell.dll");
            string built = typeof(ZabbixCmdlet).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyFileVersionAttribute), false)
                .Cast<System.Reflection.AssemblyFileVersionAttribute>().Single().Version;
            string other = built[..^1] + (char)('0' + ((built[^1] - '0' + 1) % 10));
            RewriteFileVersion(zabbix, built, other);
            (int exit, string output) = await PwshAsync($$"""
                $PSStyle.OutputRendering = 'PlainText'
                $env:PSModulePath = '{{root}}' + [IO.Path]::PathSeparator + $env:PSModulePath
                try { Import-Module {{module}} -ErrorAction Stop; 'imported' } catch { $_.Exception.GetType().FullName; $_.Exception.Message }
                """, environment: []);

            Assert.True(exit == 0, output);
            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.True(lines.Length == 2, "pwsh wrote:\n" + output);
            Assert.Equal("System.IO.FileLoadException", lines[0]);
            Assert.StartsWith(module + " ", lines[1], StringComparison.Ordinal);
            Assert.Contains($"(file version {built})", lines[1], StringComparison.Ordinal);
            Assert.Contains($"loaded Community.Zabbix file version {other}", lines[1], StringComparison.Ordinal);
            Assert.Contains("Install-PSResource -Name Community.Zabbix -Version ", lines[1], StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }

    // Another build's file version in the assembly's AssemblyFileVersionAttribute, whose value is a length-prefixed UTF-8
    // string in the metadata's blob heap (ECMA-335 II.23.3): the same length, so nothing else in the file moves. The family
    // carries no strong name, so the runtime loads the changed file as it loads any.
    private static void RewriteFileVersion(string assembly, string from, string to)
    {
        static byte[] Blob(string version) => [0x01, 0x00, (byte)version.Length, .. System.Text.Encoding.UTF8.GetBytes(version), 0x00, 0x00];
        byte[] image = File.ReadAllBytes(assembly);
        byte[] old = Blob(from);
        int at = image.AsSpan().IndexOf(old);
        Assert.True(at >= 0 && image.AsSpan(at + 1).IndexOf(old) < 0, $"one file version blob {from} in {assembly}");
        Blob(to).CopyTo(image, at);
        File.WriteAllBytes(assembly, image);
    }

    private static readonly string s_olderBouncyCastle = typeof(ProcessTests).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).Cast<System.Reflection.AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "OlderBouncyCastle").Value!;

    [Fact]
    public async Task Import_Module_Zabbix_refuses_an_older_BouncyCastle_release_loaded_first_under_the_same_assembly_version()
    {
        // BouncyCastle.Cryptography is 2.0.0.0 for every 2.x, so the runtime would bind the module to the older release
        // without a word; the import names both releases instead.
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            {{await ModulePathAsync()}}
            Add-Type -Path '{{s_olderBouncyCastle}}'
            try { Import-Module Community.Zabbix -ErrorAction Stop; 'imported' } catch { $_.Exception.GetType().FullName; $_.Exception.Message }
            """, environment: []);

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal("System.IO.FileLoadException", lines[0]);
        Assert.Contains("BouncyCastle.Cryptography 2.7.0", lines[1], StringComparison.Ordinal);
        Assert.Contains("already loaded BouncyCastle.Cryptography 2.4.0", lines[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>OpenTelemetry.Api</c> as another module carries it, a release older or newer than the module's own; every 1.x
    /// release is assembly version 1.0.0.0.
    /// </summary>
    private static string OtherOpenTelemetryApi(string release) => typeof(ProcessTests).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).Cast<System.Reflection.AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == release + "OpenTelemetryApi").Value!;

    [Theory]
    [InlineData("Older")]
    [InlineData("Newer")]
    public async Task The_OTLP_export_runs_on_the_modules_own_OpenTelemetry_when_another_module_loaded_its_copy_first(string release)
    {
        // The export and the OpenTelemetry SDK load in the module's own load context (docs/adr/0028-module-load-context.md):
        // the copy another module loaded first, under the same assembly version, is neither refused at the import nor used
        // by the module, and the other module keeps its own, which a script's type names still find.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        // As the loaded assembly reports its location: MSBuild writes the package root with the system's separator and the
        // rest with '/', and Windows reports a path with '\' only.
        string other = Path.GetFullPath(OtherOpenTelemetryApi(release));
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            $ErrorActionPreference = 'Stop'
            {{await ModulePathAsync()}}
            Add-Type -Path '{{other}}'
            $null = [OpenTelemetry.Context.Propagation.TraceContextPropagator]::new()
            Import-Module Community.Zabbix
            Connect-ZbxServer -Uri '{{server.Endpoint}}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force)
            Get-ZbxApiVersion | Out-Null
            Disconnect-ZbxServer
            $null = [OpenTelemetry.Context.Propagation.TraceContextPropagator]::new()
            [OpenTelemetry.Context.Propagation.TraceContextPropagator].Assembly.Location
            [AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq 'OpenTelemetry.Api' } | ForEach-Object { [System.Runtime.Loader.AssemblyLoadContext]::GetLoadContext($_).Name + ' ' + $_.Location } | Sort-Object
            """, environment: new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = server.BaseAddress.ToString().TrimEnd('/'),
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
        });

        Assert.True(exit == 0, output);
        Assert.Contains("traces", server.OtlpPaths);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.True(lines.Length == 3, "pwsh wrote:\n" + output);
        Assert.Equal(other, lines[0]);
        Assert.StartsWith("Community.Zabbix ", lines[1], StringComparison.Ordinal);
        Assert.EndsWith(Path.Combine("Community.Zabbix", "dependencies", "OpenTelemetry.Api.dll"), lines[1], StringComparison.Ordinal);
        Assert.Equal("Default " + other, lines[2]);
    }

    [Fact]
    public async Task A_scripts_casts_to_the_SDKs_types_and_the_types_they_take_resolve_in_the_default_context()
    {
        // Only the OTLP export and what it alone references leave the default context (docs/adr/0028-module-load-context.md):
        // the SDK's types, which a script names and the commands' parameters take, and the third-party types their public
        // members take, stay where PowerShell resolves a script's type names. A command runs first, so the SDK has loaded
        // the third-party assemblies it uses.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            $ErrorActionPreference = 'Stop'
            {{await ModulePathAsync()}}
            Import-Module Community.Zabbix
            Connect-ZbxServer -Uri '{{server.Endpoint}}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force)
            Get-ZbxApiVersion | Out-Null
            $parameters = [Community.Zabbix.Requests.ZabbixHostGetParameters]@{ HostIds = @(10084); Limit = 5 }
            $parameters.Limit
            [Community.Zabbix.ZabbixInterval]::Parse('1m').ToString()
            @($parameters.GetType(), [Community.Zabbix.ZabbixInterval], [Microsoft.Extensions.Logging.LogLevel], [Polly.ResiliencePipelineBuilder], [Microsoft.Extensions.Http.Resilience.HttpStandardResilienceOptions]) | ForEach-Object { [System.Runtime.Loader.AssemblyLoadContext]::GetLoadContext($_.Assembly).Name } | Sort-Object -Unique
            Disconnect-ZbxServer
            """, environment: []);

        Assert.True(exit == 0, output);
        Assert.Equal(["5", "1m", "Default"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task A_module_built_against_an_older_shared_assembly_binds_to_the_copy_loaded_when_Zabbix_loaded_first()
    {
        // The reverse order, for a reference: the default context answers a request for 8.0.0.0 with the copy it already
        // holds, the module's 10.0.0.0, or on .NET 11 the runtime's own 11.0.0.0. The consumer is compiled in a process of its
        // own, so that compiling it loads nothing here.
        string consumer = Path.Combine(Path.GetTempPath(), $"zbx-older-consumer-{Guid.NewGuid():N}.dll");
        try
        {
            (int built, string compiler) = await PwshAsync($$"""
                Add-Type -IgnoreWarnings -OutputAssembly '{{consumer}}' -ReferencedAssemblies '{{s_olderLoggingAbstractions}}' -TypeDefinition 'public static class OlderConsumer { public static string Probe() { return typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger).Assembly.GetName().Version.ToString(); } }' 3>$null
                """, environment: []);
            Assert.True(built == 0 && File.Exists(consumer), compiler);

            (int exit, string output) = await PwshAsync($$"""
                $PSStyle.OutputRendering = 'PlainText'
                $ErrorActionPreference = 'Stop'
                {{RuntimeCarriesAbstractions}}
                {{await ModulePathAsync()}}
                Import-Module Community.Zabbix
                Add-Type -Path '{{consumer}}'
                ([OlderConsumer].Assembly.GetReferencedAssemblies() | Where-Object Name -eq 'Microsoft.Extensions.Logging.Abstractions').Version.ToString()
                [OlderConsumer]::Probe()
                """, environment: []);

            Assert.True(exit == 0, output);
            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Assert.Equal([lines[0], "8.0.0.0", lines[0] == "True" ? "11.0.0.0" : "10.0.0.0"], lines);
        }
        finally
        {
            File.Delete(consumer);
        }
    }

    [Fact]
    public async Task Loading_an_older_shared_assembly_by_path_after_Zabbix_fails_as_already_loaded_unless_the_runtime_carries_it()
    {
        // What a module that lists its own copy in RequiredAssemblies does at its import: a load by path, which the default
        // context refuses once a copy of that name is loaded, whatever the versions. The module's copy is loaded first by
        // a command that logs (the getter builds its loggers before it connects; port 1 refuses at once), and the list of
        // loaded assemblies is printed, so the scenario never depends on when the import itself happens to load it.
        // pwsh starts from the startup profile the last pwsh to exit wrote to its cache folder (.NET's ProfileOptimization,
        // StartupProfileData-NonInteractive). One written by a process that loaded the older copy first, as the test
        // before this one does, makes Add-Type answer this load with the 10.0.0.0 already loaded instead of refusing it.
        // The process gets a cache folder of its own, so it starts with no profile; Windows keeps the folder under the
        // user's local application data, which the environment can't move, and there the test still reads the user's.
        DirectoryInfo cache = Directory.CreateTempSubdirectory("zbx-pwsh-cache-");
        int exit;
        string output;
        try
        {
            (exit, output) = await PwshAsync($$"""
                $PSStyle.OutputRendering = 'PlainText'
                {{RuntimeCarriesAbstractions}}
                {{await ModulePathAsync()}}
                Import-Module Community.Zabbix -ErrorAction Stop
                Get-ZbxAgentItem -Agent 127.0.0.1:1 -Key agent.ping -Timeout 1 -ErrorAction SilentlyContinue -WarningAction SilentlyContinue | Out-Null
                ([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq 'Microsoft.Extensions.Logging.Abstractions' } | ForEach-Object { $_.GetName().Version }) -join ','
                try { Add-Type -Path '{{s_olderLoggingAbstractions}}' -ErrorAction Stop; 'loaded' } catch { $_.Exception.GetType().FullName; $_.Exception.Message }
                """, environment: new() { ["XDG_CACHE_HOME"] = cache.FullName });
        }
        finally
        {
            cache.Delete(recursive: true);
        }

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines[0] == "True")
        {
            // .NET 11: the module bound the runtime's own copy, and the load by path is answered with it.
            Assert.Equal(["True", "11.0.0.0", "loaded"], lines);
            return;
        }
        Assert.Equal("10.0.0.0", lines[1]);
        Assert.Equal("System.IO.FileLoadException", lines[2]);
        Assert.Contains("Version=8.0.0.0", lines[3], StringComparison.Ordinal);
        Assert.Contains("Assembly with same name is already loaded", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Both_sibling_modules_import_into_one_session_and_each_runs_its_commands()
    {
        // The agent module's command runs before Community.Zabbix.Proxy is imported, so the agent library is loaded from
        // the agent module's folder when the proxy module's import loads its own copy by path (RequiredAssemblies): the
        // runtime answers that load with the copy already loaded, the same file.
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            $ErrorActionPreference = 'Stop'
            {{await ModulePathAsync()}}
            Import-Module Community.Zabbix.Agent
            Start-ZbxPassiveAgent -AllowedPeer '127.0.0.1' -Name zbx -Port 0 -Confirm:$false | Out-Null; Stop-ZbxPassiveAgent -Name zbx -Confirm:$false
            Import-Module Community.Zabbix.Proxy
            ((Get-Module).Name | Sort-Object) -join ','
            New-ZbxProxyData -History (New-ZbxProxyHistoryItem -ItemId 1 -Value 1) | Out-Null
            'done'
            """, environment: []);

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["Community.Zabbix,Community.Zabbix.Agent,Community.Zabbix.Proxy", "done"], lines.Where(line => !line.StartsWith("Microsoft.PowerShell", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_proxy_librarys_types_resolve_right_after_the_import()
    {
        // samples/PowerShellProxy runs its data provider once before it starts a session, so the page and row types must
        // resolve with only the module imported: no cmdlet has run yet to load the proxy library.
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            $ErrorActionPreference = 'Stop'
            {{await ModulePathAsync()}}
            Import-Module Community.Zabbix.Proxy
            $rows = [System.Collections.Generic.List[Community.Zabbix.ZabbixProxyHistoryItem]]::new()
            $rows.Add([Community.Zabbix.ZabbixProxyHistoryItem]::new(0, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), '1'))
            [Community.Zabbix.ZabbixProxyDataPage]::new($rows).GetType().FullName
            """, environment: []);

        Assert.True(exit == 0, output);
        Assert.Contains("Community.Zabbix.ZabbixProxyDataPage", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_proxy_sessions_data_provider_uses_the_agent_library_without_Add_Type()
    {
        // An active proxy session never loads the agent library itself, and a data provider that keeps each item on its own
        // schedule calls ZabbixIntervalExtensions, as samples/PowerShellProxy does: Community.Zabbix.Proxy loads the library
        // when it is imported, so the provider's runspace finds the type with only that module imported.
        string expected = ZabbixInterval.Parse("1m").GetNextCheck(DateTimeOffset.FromUnixTimeSeconds(1700000000), TimeZoneInfo.Utc)!.Value
            .ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}").On("proxy data", """{"response":"success"}""");
        try
        {
            JsonElement? page = null;
            (int exit, string output) = await PwshAsync($$"""
                $PSStyle.OutputRendering = 'PlainText'
                $ErrorActionPreference = 'Stop'
                {{await ModulePathAsync()}}
                Import-Module Community.Zabbix.Proxy
                Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{{server.Port}}' -RefreshInterval 00:00:00.050 -Confirm:$false | Out-Null
                Register-ZbxActiveProxyDataProvider probe { $value = try { [string][Community.Zabbix.ZabbixIntervalExtensions]::GetNextCheck([Community.Zabbix.ZabbixInterval]::Parse('1m'), [DateTimeOffset]::FromUnixTimeSeconds(1700000000), [TimeZoneInfo]::Utc).ToUnixTimeSeconds() } catch { $_.Exception.Message }; [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new(1, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), $value))) } | Out-Null
                """, environment: [], meanwhile: async input =>
                {
                    page = await FrameAsync(server, "proxy data", static frame => frame.TryGetProperty("history data", out _));
                    await input.WriteLineAsync("Stop-ZbxActiveProxy probe -Confirm:$false");
                });

            Assert.True(exit == 0, output);
            Assert.Equal(expected, page!.Value.GetProperty("history data")[0].GetProperty("value").GetString());
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    // The first frame of a request that matches, waiting on the trapper's signal for each frame that arrives; bounded as
    // the process itself is.
    private static async Task<JsonElement> FrameAsync(FakeTrapper server, string request, Func<JsonElement, bool> matches)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        while (true)
        {
            TaskCompletionSource<string> next = server.ExpectArrival();
            foreach (JsonElement frame in server.FramesOf(request))
                if (matches(frame)) return frame;
            try
            {
                await next.Task.WaitAsync(deadline.Token);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"no '{request}' frame matched within 2 minutes");
            }
        }
    }

    [Fact]
    public async Task Remove_Module_Zabbix_refuses_while_a_sibling_is_imported_and_leaves_both_working()
    {
        // ADR 0003: PowerShell's own rule for a required module; nothing in ZabbixModule.OnRemove runs.
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            {{await ModulePathAsync()}}
            Import-Module Community.Zabbix.Agent -ErrorAction Stop
            Start-ZbxPassiveAgent -AllowedPeer '127.0.0.1' -Name zbx -Port 0 -Confirm:$false -ErrorAction Stop | Out-Null
            try { Remove-Module Community.Zabbix -ErrorAction Stop; 'removed' } catch { $_.FullyQualifiedErrorId }
            ((Get-Module).Name | Where-Object { $_ -like 'Community.Zabbix*' } | Sort-Object) -join ','
            Stop-ZbxPassiveAgent -Name zbx -Confirm:$false -ErrorAction Stop
            'stopped'
            """, environment: []);

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["Modules_ModuleIsRequired,Microsoft.PowerShell.Commands.RemoveModuleCommand", "Community.Zabbix,Community.Zabbix.Agent", "stopped"], lines);
    }

    [Fact]
    public async Task Remove_Module_Zabbix_Force_with_a_sibling_imported_closes_the_context_and_Zabbix_imports_again()
    {
        // -Force overrides the rule: Community.Zabbix's OnRemove closes the whole context, so the sibling's session is stopped with
        // it; the sibling stays imported, and importing Community.Zabbix again gives it a fresh context.
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            {{await ModulePathAsync()}}
            Import-Module Community.Zabbix.Agent -ErrorAction Stop
            Start-ZbxPassiveAgent -AllowedPeer '127.0.0.1' -Name zbx -Port 0 -Confirm:$false -ErrorAction Stop | Out-Null
            Remove-Module Community.Zabbix -Force -ErrorAction Stop
            ((Get-Module).Name | Where-Object { $_ -like 'Community.Zabbix*' } | Sort-Object) -join ','
            try { Stop-ZbxPassiveAgent -Name zbx -Confirm:$false -ErrorAction Stop; 'still running' } catch { $_.Exception.GetType().Name }
            Import-Module Community.Zabbix -ErrorAction Stop
            ((Get-Module).Name | Where-Object { $_ -like 'Community.Zabbix*' } | Sort-Object) -join ','
            """, environment: []);

        Assert.True(exit == 0, output);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["Community.Zabbix.Agent", "ItemNotFoundException", "Community.Zabbix,Community.Zabbix.Agent"], lines);
    }

    [Fact]
    public async Task Otlp_export_follows_the_endpoint_set_at_import()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string script = $"""
            {await ModulePathAsync()}
            Import-Module Community.Zabbix -ErrorAction Stop
            Connect-ZbxServer -Uri '{server.Endpoint}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force) -ErrorAction Stop
            Get-ZbxApiVersion | Out-Null
            Disconnect-ZbxServer
            'done'
            """;

        (int silentExit, string silent) = await PwshAsync(script, environment: []);
        Assert.True(silentExit == 0, silent);
        Assert.Empty(server.OtlpPaths);

        (int exit, string output) = await PwshAsync(script, environment: new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = server.BaseAddress.ToString().TrimEnd('/'),
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
        });

        // Disconnect-ZbxServer disposed the connection's container, which flushes every exporter before the process exits.
        Assert.True(exit == 0, output);
        Assert.Contains("traces", server.OtlpPaths);
        Assert.Contains("metrics", server.OtlpPaths);
        Assert.Contains("logs", server.OtlpPaths);
    }

    [Fact]
    public async Task Enable_ZbxTelemetry_exports_the_connections_opened_after_it_and_Disable_ZbxTelemetry_the_ones_after_it_not()
    {
        // The command, not the environment: nothing is set before Import-Module. A second endpoint is refused while the
        // connection still exports, as the exporters serve the whole process.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string endpoint = server.BaseAddress.ToString().TrimEnd('/');
        (int exit, string output) = await PwshAsync($$"""
            $PSStyle.OutputRendering = 'PlainText'
            $ErrorActionPreference = 'Stop'
            {{await ModulePathAsync()}}
            Import-Module Community.Zabbix
            (Get-ZbxTelemetry).Enabled
            Enable-ZbxTelemetry -Endpoint '{{endpoint}}' -Protocol HttpProtobuf -ServiceName zabbix-scripts -Headers @{ 'api-key' = 'secret' }
            $settings = Get-ZbxTelemetry
            "$($settings.Source)|$($settings.ServiceName)|$($settings.HeaderNames -join ',')|$($settings.Protocol)"
            Connect-ZbxServer -Uri '{{server.Endpoint}}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force)
            (Get-ZbxContext).Current.ExportsTelemetry
            Get-ZbxApiVersion | Out-Null
            try { Enable-ZbxTelemetry -Endpoint 'http://localhost:1' } catch { $_.FullyQualifiedErrorId.Split(',')[0] }
            (Get-ZbxTelemetry).Exporting
            Disconnect-ZbxServer
            Disable-ZbxTelemetry
            Connect-ZbxServer -Uri '{{server.Endpoint}}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force)
            (Get-ZbxContext).Current.ExportsTelemetry
            Disconnect-ZbxServer
            """, environment: []);

        Assert.True(exit == 0, output);
        Assert.Equal(["False", "Enable-ZbxTelemetry|zabbix-scripts|api-key|HttpProtobuf", "True", "ZabbixTelemetryInUse", "1", "False"],
            output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.Contains("traces", server.OtlpPaths);
        Assert.Contains("logs", server.OtlpPaths);
    }

    [Fact]
    public async Task Two_connections_export_each_span_once()
    {
        // A connection must not build its own OpenTelemetry SDK, whose tracer provider listens process-wide: with two
        // connections open every span would be exported twice. One process-wide set of exporters is leased per connection.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string script = $"""
            {await ModulePathAsync()}
            Import-Module Community.Zabbix -ErrorAction Stop
            Connect-ZbxServer -Uri '{server.Endpoint}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force) -Name a -ErrorAction Stop
            Connect-ZbxServer -Uri '{server.Endpoint}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force) -Name b -NoDefault -ErrorAction Stop
            Get-ZbxApiVersion -Connection a | Out-Null
            Disconnect-ZbxServer -Name b
            Disconnect-ZbxServer -Name a
            'done'
            """;

        (int exit, string output) = await PwshAsync(script, environment: new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = server.BaseAddress.ToString().TrimEnd('/'),
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
        });

        Assert.True(exit == 0, output);
        byte[] name = System.Text.Encoding.UTF8.GetBytes("Get-ZbxApiVersion");
        int exported = server.OtlpBodies.Where(entry => entry.Signal == "traces").Sum(entry => Occurrences(entry.Body, name));
        Assert.True(exported >= 1, "the command's span was not exported");
        Assert.True(exported <= 2, $"the command's span name was exported {exported} times");   // the span's name and its command tag, once
    }

    [Fact]
    public async Task Otlp_export_carries_a_command_with_no_connection()
    {
        // A connection-less command (Get-ZbxAgentItem, Send-ZbxData -Server) holds its own lease on the exporters, so its
        // logs and spans are exported with no Connect-ZbxServer in the process. The getter's account of its failure (1201)
        // is Debug, the failure being handed back, so the exported level is Debug here.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string script = $"""
            {await ModulePathAsync()}
            Import-Module Community.Zabbix -ErrorAction Stop
            Get-ZbxAgentItem -Agent 127.0.0.1:1 -Key agent.ping -Timeout 1 -ErrorAction SilentlyContinue
            'done'
            """;

        (int exit, string output) = await PwshAsync(script, environment: new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = server.BaseAddress.ToString().TrimEnd('/'),
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
            ["Logging__LogLevel__Default"] = "Debug",
        });

        Assert.True(exit == 0, output);
        Assert.Contains("traces", server.OtlpPaths);
        byte[] narrative = System.Text.Encoding.UTF8.GetBytes("could not be asked");
        Assert.Contains(server.OtlpBodies, entry => entry.Signal == "logs" && Occurrences(entry.Body, narrative) > 0);
    }

    [Fact]
    public async Task Otlp_log_export_starts_at_information_unless_configured()
    {
        // The exported level is configuration (Logging__LogLevel__Default), not code: the per-call Debug events
        // ("JSON-RPC apiinfo.version #1 ← result in …") stay home by default.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string script = $"""
            {await ModulePathAsync()}
            Import-Module Community.Zabbix -ErrorAction Stop
            Connect-ZbxServer -Uri '{server.Endpoint}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force) -ErrorAction Stop
            Get-ZbxApiVersion | Out-Null
            Disconnect-ZbxServer
            'done'
            """;
        var environment = new Dictionary<string, string>
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = server.BaseAddress.ToString().TrimEnd('/'),
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
        };
        byte[] debug = System.Text.Encoding.UTF8.GetBytes("result in");

        (int exit, string output) = await PwshAsync(script, environment);
        Assert.True(exit == 0, output);
        Assert.DoesNotContain(server.OtlpBodies, entry => entry.Signal == "logs" && Occurrences(entry.Body, debug) > 0);

        environment["Logging__LogLevel__Default"] = "Debug";
        (exit, output) = await PwshAsync(script, environment);
        Assert.True(exit == 0, output);
        Assert.Contains(server.OtlpBodies, entry => entry.Signal == "logs" && Occurrences(entry.Body, debug) > 0);
    }

    private static int Occurrences(byte[] body, byte[] value)
    {
        int count = 0;
        for (int at = body.AsSpan().IndexOf(value); at >= 0; at = body.AsSpan(at + 1).IndexOf(value) is int next and >= 0 ? at + 1 + next : -1) count++;
        return count;
    }

    [Fact]
    public async Task Flushing_a_connections_exporters_ends_when_an_exporter_never_answers()
    {
        // Flush bounds each provider's ForceFlush(): its default timeout is Timeout.Infinite, and it runs on the thread
        // that drops a connection's last lease (the pipeline thread of Disconnect-ZbxServer, or a closing runspace), so
        // an OTLP collector that accepted the connection and never answered would hold the prompt for ever.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOpenTelemetry().WithTracing(tracing => tracing.AddProcessor(new UnansweredExport()));
        using ServiceProvider provider = services.BuildServiceProvider();
        // Not disposed itself: its Dispose flushes once more (another deadline against this exporter); the container it
        // wraps is the test's, disposed above. A short deadline: the production one (s_flushDeadline, 10 s) is what the
        // flush would wait out, and the bound, not its length, is what is tested.
#pragma warning disable CA2000
        var exporters = new ZabbixOtlpExporters(provider, TimeSpan.FromMilliseconds(200));
#pragma warning restore CA2000

        await Task.Run(exporters.Flush, TestContext.Current.CancellationToken)
            .WaitAsync(ZabbixOtlpExporters.s_flushDeadline * 4, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_three_providers_flush_within_one_shared_deadline()
    {
        // The flushes share one deadline: each provider is given what the previous one left, so a collector that never
        // answers holds Disconnect-ZbxServer for one deadline, not three.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddProcessor(new UnansweredExport()))
            .WithMetrics(metrics => metrics.AddReader(new UnansweredReader()))
            .WithLogging(logging => logging.AddProcessor(new UnansweredLogExport()));
        using ServiceProvider provider = services.BuildServiceProvider();
        TimeSpan deadline = TimeSpan.FromSeconds(2);
#pragma warning disable CA2000 // the container it wraps is the test's, disposed above; its own Dispose would flush again
        var exporters = new ZabbixOtlpExporters(provider, deadline);
#pragma warning restore CA2000

        var elapsed = Stopwatch.StartNew();
        await Task.Run(exporters.Flush, TestContext.Current.CancellationToken).WaitAsync(deadline * 4, TestContext.Current.CancellationToken);

        Assert.True(elapsed.Elapsed < deadline * 2, $"the flush took {elapsed.Elapsed}, more than one deadline ({deadline}) and its slack");
    }

    // A metric collection that never completes, as UnansweredExport's flush.
    private sealed class UnansweredReader : MetricReader
    {
        protected override bool OnCollect(int timeoutMilliseconds)
        {
#pragma warning disable RS0030 // the double holds the flush for exactly the time the flush allows: time is what it fakes
            Thread.Sleep(timeoutMilliseconds);
#pragma warning restore RS0030
            return false;
        }
    }

    // A log export that never completes, as UnansweredExport's flush.
    private sealed class UnansweredLogExport : OpenTelemetry.BaseProcessor<LogRecord>
    {
        protected override bool OnForceFlush(int timeoutMilliseconds)
        {
#pragma warning disable RS0030 // the double holds the flush for exactly the time the flush allows: time is what it fakes
            Thread.Sleep(timeoutMilliseconds);
#pragma warning restore RS0030
            return false;
        }
    }

    // An export that never completes: it holds a flush for exactly as long as the flush allows (Infinite: for ever).
    private sealed class UnansweredExport : OpenTelemetry.BaseProcessor<Activity>
    {
        protected override bool OnForceFlush(int timeoutMilliseconds)
        {
#pragma warning disable RS0030 // the double holds the flush for exactly the time the flush allows: time is what it fakes
            Thread.Sleep(timeoutMilliseconds);
#pragma warning restore RS0030
            return false;
        }
    }

    [Fact]
    public async Task A_command_leaves_a_span_and_a_duration_sample()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        ZabbixConnection connection = shell.Context.Current!;
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ZabbixPowerShellTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = span => { lock (spans) spans.Add(span); },
        };
        ActivitySource.AddActivityListener(listener);
        using var durations = new MetricCollector<double>(connection.Services.GetRequiredService<IMeterFactory>(),
            ZabbixPowerShellTelemetry.SourceName, ZabbixPowerShellTelemetry.CommandDuration);

        server.On("host.get", "[]");
        shell.Invoke("Get-ZbxHost");
        server.On("host.get", FakeZabbix.Error(-32602, "Invalid params.", "Incorrect method."));
        shell.Invoke("Get-ZbxHost");

        // The listener is process-wide and tests run in parallel: this test's spans are the ones on its server's port.
        Activity[] mine = [.. spans.ToArray().Where(span => Equals(span.GetTagItem("server.port"), server.Endpoint.Port) && span.OperationName == "Get-ZbxHost")];
        Activity ok = Assert.Single(mine, span => span.Status == ActivityStatusCode.Ok);
        Assert.Equal("Get-ZbxHost", ok.GetTagItem(ZabbixPowerShellTelemetry.CommandTag));
        Assert.NotNull(Assert.Single(mine, span => span.Status == ActivityStatusCode.Error).GetTagItem("error.type"));
        IReadOnlyList<CollectedMeasurement<double>> samples = durations.GetMeasurementSnapshot();
        Assert.Equal(2, samples.Count);
        Assert.False(samples[0].Tags.ContainsKey("error.type"));
        Assert.True(samples[1].Tags.ContainsKey("error.type"));
    }

    [Fact]
    public async Task Otlp_export_fires_around_a_session_s_own_lifecycle_spans()
    {
        // A session (Start-ZbxActiveProxy, an agent/watch/discovery session) owns its own ZabbixPowerShellTelemetry
        // instance rather than the connection's, but StartSessionPhase's span is on the same static, process-wide
        // ActivitySource (ZabbixPowerShellTelemetry.SourceName) all the same, so the module's OTLP export (which
        // subscribes to the "Zabbix.*" wildcard) carries it exactly like a command's own
        // — a fresh process, like the sibling test above, so the OTEL_* env vars this reads are isolated from every
        // other test. The session's target (port 1) never needs to be reachable: StartSessionPhase/FinishSessionPhase
        // run synchronously in Start-ZbxActiveProxy, before the session's own background pull ever gets a reply, and -NoWait
        // has the command return without waiting for one.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        string script = $"""
            {await ModulePathAsync()}
            Import-Module Community.Zabbix.Proxy -ErrorAction Stop
            Connect-ZbxServer -Uri '{server.Endpoint}' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force) -ErrorAction Stop
            Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:1' -Confirm:$false -NoWait -ErrorAction Stop | Out-Null
            Stop-ZbxActiveProxy probe -Confirm:$false
            Disconnect-ZbxServer
            'done'
            """;

        (int exit, string output) = await PwshAsync(script, environment: new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = server.BaseAddress.ToString().TrimEnd('/'),
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
        });

        Assert.True(exit == 0, output);
        Assert.Contains("traces", server.OtlpPaths);
    }

    // pwsh reads its script from standard input and runs each line as it arrives, so a test that drives what the script
    // started (meanwhile) writes the script's next lines once it has seen what it waits for; the script ends when the input
    // closes.
    private static async Task<(int Exit, string Output)> PwshAsync(string script, Dictionary<string, string> environment, Func<TextWriter, Task>? meanwhile = null)
    {
        var start = new ProcessStartInfo(Pwsh, ["-NoProfile", "-NonInteractive", "-Command", "-"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment.Remove("OTEL_EXPORTER_OTLP_ENDPOINT");
        start.Environment.Remove("PSExecutionPolicyPreference");   // pwsh's own default, as a user's session has it
        start.Environment["TERM"] = "dumb";
        foreach ((string name, string value) in environment) start.Environment[name] = value;
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.StandardInput.WriteAsync(script);
        if (meanwhile is not null)
        {
            try
            {
                await process.StandardInput.WriteLineAsync();
                await process.StandardInput.FlushAsync(TestContext.Current.CancellationToken);
                await meanwhile(process.StandardInput);
            }
            catch
            {
                // Not left running past its test: the test fails with what it waited for.
                process.Kill(entireProcessTree: true);
                throw;
            }
        }
        process.StandardInput.Close();
        try
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken);
        }
        catch (TimeoutException)
        {
            // Not left running past its test: the test fails naming the script.
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"pwsh did not exit within 2 minutes: {script}");
        }
        return (process.ExitCode, await output + await error);
    }
}
