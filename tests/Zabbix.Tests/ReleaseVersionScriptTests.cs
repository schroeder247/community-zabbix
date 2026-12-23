// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Community.Zabbix.Tests;

/// <summary>
/// tools/Test-ZbxReleaseVersion.ps1, which CI and the release run, on a fixture tree: the repository's own
/// Directory.Build.props and global.json with the version properties set per case, a project for MSBuild to evaluate,
/// the three manifest templates, a changelog and one library's PublicAPI.Shipped.txt. The script reads the version through MSBuild, so these
/// cases also prove the FileVersion mapping in Directory.Build.props, and the cases that pass hold the script's support
/// table to the repository's own targets.
/// </summary>
// Each case starts pwsh, which starts dotnet msbuild; it reads only the repository, so CI runs it once, on Linux.
[Trait("Category", "Process")]
[Trait("Scope", "Repository")]
public sealed partial class ReleaseVersionScriptTests
{
    private static readonly string Pwsh = (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh"))
        .FirstOrDefault(File.Exists) ?? "/usr/bin/pwsh";

    [Theory]
    [InlineData("alpha.3", "", false, "1.0.0.3")]
    [InlineData("beta.2", "", false, "1.0.0.1002")]
    [InlineData("rc.1", "", false, "1.0.0.2001")]
    [InlineData("", "", true, "1.0.0.9999")]
    [InlineData("beta.1", "1.0.0", true, "1.0.0.1001")]
    public async Task A_consistent_tree_passes_with_the_file_version_that_rises_within_the_prefix(string suffix, string baseline, bool shipped, string fileVersion)
    {
        (int exit, string output) = await RunAsync(suffix, baseline, shipped);

        Assert.True(exit == 0, output);
        Assert.Contains($"FileVersion={fileVersion}", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("alpha.1", "", true, "nothing is released yet")]
    [InlineData("beta.1", "1.0.0", false, "1.0.0 is released")]
    [InlineData("", "", false, "is a release")]
    [InlineData("preview.1", "", false, "is not alpha.N, beta.N or rc.N")]
    // The modules' label is the suffix without its dots, and the PowerShell Gallery orders labels as strings: rc10 would
    // sort below rc2 there, while nuget.org puts rc.10 above rc.2.
    [InlineData("rc.10", "", false, "with N from 0 to 9")]
    [InlineData("beta.123", "", false, "with N from 0 to 9")]
    public async Task A_tree_that_breaks_the_freeze_or_the_suffix_shape_is_refused(string suffix, string baseline, bool shipped, string reason)
    {
        (int exit, string output) = await RunAsync(suffix, baseline, shipped);

        Assert.NotEqual(0, exit);
        Assert.Contains(reason, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_release_without_the_package_identity_section_is_refused()
    {
        (int exit, string output) = await RunAsync("", "", true, identity: false);

        Assert.NotEqual(0, exit);
        Assert.Contains("no '### Package identity' section", output, StringComparison.Ordinal);
    }

    // The tree as committed: its version, changelog, manifest templates and Zabbix templates tell one story, so a change
    // that breaks it fails here and not only in CI's own run of the script.
    [Fact]
    public async Task The_repository_itself_passes()
    {
        (int exit, string output) = await RunScriptAsync(Repository.Root, "");

        Assert.True(exit == 0, output);
    }

    // The build writes each manifest's version from Directory.Build.props (src/Zabbix.PowerShell.Module.targets), so a
    // version in a template would be a second source the build ignores.
    [Theory]
    [InlineData("ModuleVersion = '0.0.0'", "ModuleVersion = '1.0.0'", "a manifest template carries the placeholder '0.0.0'")]
    [InlineData("PSData = @{ ", "PSData = @{ Prerelease = 'rc1' ", "a manifest template carries none")]
    public async Task A_version_written_in_a_manifest_template_is_refused(string from, string to, string reason)
    {
        (int exit, string output) = await RunAsync("rc.1", root =>
        {
            string manifest = Path.Combine(root, "src/Zabbix.PowerShell.Agent/Community.Zabbix.Agent.psd1");
            File.WriteAllText(manifest, File.ReadAllText(manifest).Replace(from, to, StringComparison.Ordinal));
        });

        Assert.NotEqual(0, exit);
        Assert.Contains(reason, output, StringComparison.Ordinal);
    }

    // A dated heading says the version is released, so nothing is unreleased under it: the change after a release raises
    // the version first, and no later build carries the released version.
    [Theory]
    [InlineData("## [Unreleased]\n\n### Fixed\n\n- A fix after the release.\n\n## [1.0.0-rc.1] - 2026-12-01\n", "so it is released, but [Unreleased] holds 2 lines")]
    [InlineData("## [Unreleased]\n\n## [1.0.0-rc.1] - 2026-12-01\n\n### Fixed\n\n- A fix.\n", "")]
    [InlineData("## [Unreleased]\n\n### Fixed\n\n- A fix before the release.\n\n## [1.0.0-rc.1] - Unreleased\n\n## [1.0.0-alpha.1] - 2026-11-01\n", "")]
    public async Task Unreleased_entries_under_a_version_whose_heading_is_dated_are_refused(string changelog, string reason)
    {
        (int exit, string output) = await RunAsync("rc.1", root => File.WriteAllText(Path.Combine(root, "CHANGELOG.md"), changelog));

        if (reason.Length == 0)
        {
            Assert.True(exit == 0, output);
        }
        else
        {
            Assert.NotEqual(0, exit);
            Assert.Contains(reason, output, StringComparison.Ordinal);
        }
    }

    // The targets follow .NET's support policy (docs/adr/0029-target-frameworks.md, amendment): every target has a row in the
    // script's support table, its end of support and the PowerShell built on it, and the manifests ask for the PowerShell
    // the modules' target is the runtime of.
    [Fact]
    public async Task A_target_with_no_row_in_the_support_table_is_refused()
    {
        (int exit, string output) = await RunAsync(props => props.Replace("<ZabbixStsTargetFramework>net11.0<", "<ZabbixStsTargetFramework>net12.0<", StringComparison.Ordinal), "");

        Assert.NotEqual(0, exit);
        Assert.Contains("net12.0 has no row in the support table", output, StringComparison.Ordinal);
    }

    // A release builds for exactly the .NET releases in support on its day, and its modules for the runtime of the oldest
    // PowerShell in support: a target joins when its release ships and leaves after its end of support, never before.
    [Theory]
    [InlineData("2027-06-01", "", "", "")]
    [InlineData("2027-06-01", "<ZabbixTargetFrameworks>$(ZabbixLtsTargetFramework);$(ZabbixStsTargetFramework)<", "<ZabbixTargetFrameworks>$(ZabbixStsTargetFramework)<", "net10.0 is supported until 2028-11-14")]
    [InlineData("2028-11-15", "", "", "net10.0 left support on 2028-11-14")]
    [InlineData("2027-06-01", "<ZabbixModuleTargetFramework>net10.0<", "<ZabbixModuleTargetFramework>net11.0<", "the oldest PowerShell in support on 2027-06-01, 7.6, runs on net10.0")]
    public async Task A_release_builds_for_the_dotnet_releases_in_support_on_its_day_and_the_modules_for_the_oldest_powershell(string day, string from, string to, string reason)
    {
        (int exit, string output) = await RunAsync(
            props => from.Length > 0 ? props.Replace(from, to, StringComparison.Ordinal) : props,
            $"-Tag v1.0.0-alpha.3 -ReleaseDate {day}");

        if (reason.Length == 0)
        {
            Assert.True(exit == 0, output);
        }
        else
        {
            Assert.NotEqual(0, exit);
            Assert.Contains(reason, output, StringComparison.Ordinal);
        }
    }

    private static Task<(int Exit, string Output)> RunAsync(string suffix, string baseline, bool shipped)
        => RunAsync(suffix, baseline, shipped, identity: true);

    private static Task<(int Exit, string Output)> RunAsync(string suffix, string baseline, bool shipped, bool identity)
        => RunAsync(suffix, baseline, shipped, identity, props => props, "");

    // A release of 1.0.0-alpha.3 on the repository's own targets, its changelog heading dated.
    private static Task<(int Exit, string Output)> RunAsync(Func<string, string> edit, string arguments)
        => RunAsync("alpha.3", "", shipped: false, identity: true, edit, arguments);

    // A consistent prerelease tree, then changed by the case before the script runs.
    private static Task<(int Exit, string Output)> RunAsync(string suffix, Action<string> arrange)
        => RunAsync(suffix, "", shipped: false, identity: true, props => props, "", arrange);

    private static async Task<(int Exit, string Output)> RunAsync(string suffix, string baseline, bool shipped, bool identity, Func<string, string> edit, string arguments, Action<string>? arrange = null)
    {
        string root = Path.Combine(Path.GetTempPath(), $"zbx-release-{Guid.NewGuid():N}");
        try
        {
            string props = await File.ReadAllTextAsync(Path.Combine(Repository.Root, "Directory.Build.props"), TestContext.Current.CancellationToken);
            props = SuffixElement().Replace(props, $"<VersionSuffix>{suffix}</VersionSuffix>");
            props = BaselineElement().Replace(props, $"<ZabbixPackageValidationBaseline>{baseline}</ZabbixPackageValidationBaseline>");
            Write(root, "Directory.Build.props", edit(props));
            Copy(root, "global.json");
            Copy(root, "tools/Test-ZbxReleaseVersion.ps1");
            if (identity) Copy(root, "docs/design/decisions.md");
            Write(root, "src/Zabbix.Sdk/Zabbix.Sdk.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            Write(root, "src/Zabbix.Sdk/PublicAPI.Shipped.txt", shipped ? "#nullable enable\nCommunity.Zabbix.ZabbixClient\n" : "#nullable enable\n");
            // A manifest template names no version: the build writes it (src/Zabbix.PowerShell.Module.targets).
            foreach (string manifest in new[] { "src/Zabbix.PowerShell/Community.Zabbix.psd1", "src/Zabbix.PowerShell.Agent/Community.Zabbix.Agent.psd1", "src/Zabbix.PowerShell.Proxy/Community.Zabbix.Proxy.psd1" })
                Write(root, manifest, "@{ ModuleVersion = '0.0.0'; PowerShellVersion = '7.6'; PrivateData = @{ PSData = @{ } } }");
            Directory.CreateDirectory(Path.Combine(root, "templates"));
            Write(root, "CHANGELOG.md", $"## [{(suffix.Length > 0 ? $"1.0.0-{suffix}" : "1.0.0")}] - 2026-12-01\n");
            arrange?.Invoke(root);

            return await RunScriptAsync(root, arguments);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<(int Exit, string Output)> RunScriptAsync(string root, string arguments)
    {
        var start = new ProcessStartInfo(Pwsh) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[] { "-NoProfile", "-Command", $"try {{ $r = & ./tools/Test-ZbxReleaseVersion.ps1 {arguments}; \"FileVersion=$($r.FileVersion)\" }} catch {{ $_.Exception.Message; exit 1 }}" })
            start.ArgumentList.Add(argument);
        start.WorkingDirectory = root;
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, await output + await error);
    }

    private static void Copy(string root, string relative)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(Repository.Root, relative), path);
    }

    private static void Write(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [GeneratedRegex("<VersionSuffix>[^<]*</VersionSuffix>")]
    private static partial Regex SuffixElement();

    [GeneratedRegex("<ZabbixPackageValidationBaseline>[^<]*</ZabbixPackageValidationBaseline>")]
    private static partial Regex BaselineElement();
}
