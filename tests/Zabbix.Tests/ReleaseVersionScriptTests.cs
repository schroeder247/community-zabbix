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
/// the three manifests and one library's PublicAPI.Shipped.txt. The script reads the version through MSBuild, so these
/// cases also prove the FileVersion mapping in Directory.Build.props.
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

    private static Task<(int Exit, string Output)> RunAsync(string suffix, string baseline, bool shipped)
        => RunAsync(suffix, baseline, shipped, identity: true);

    private static async Task<(int Exit, string Output)> RunAsync(string suffix, string baseline, bool shipped, bool identity)
    {
        string root = Path.Combine(Path.GetTempPath(), $"zbx-release-{Guid.NewGuid():N}");
        try
        {
            string props = await File.ReadAllTextAsync(Path.Combine(Repository.Root, "Directory.Build.props"), TestContext.Current.CancellationToken);
            props = SuffixElement().Replace(props, $"<VersionSuffix>{suffix}</VersionSuffix>");
            props = BaselineElement().Replace(props, $"<ZabbixPackageValidationBaseline>{baseline}</ZabbixPackageValidationBaseline>");
            Write(root, "Directory.Build.props", props);
            Copy(root, "global.json");
            Copy(root, "tools/Test-ZbxReleaseVersion.ps1");
            if (identity) Copy(root, "docs/design/decisions.md");
            Write(root, "src/Zabbix.Sdk/Zabbix.Sdk.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            Write(root, "src/Zabbix.Sdk/PublicAPI.Shipped.txt", shipped ? "#nullable enable\nCommunity.Zabbix.ZabbixClient\n" : "#nullable enable\n");
            string label = suffix.Replace(".", "", StringComparison.Ordinal);
            foreach (string manifest in new[] { "src/Zabbix.PowerShell/Community.Zabbix.psd1", "src/Zabbix.PowerShell.Agent/Community.Zabbix.Agent.psd1", "src/Zabbix.PowerShell.Proxy/Community.Zabbix.Proxy.psd1" })
                Write(root, manifest, $"@{{ ModuleVersion = '1.0.0'; PrivateData = @{{ PSData = @{{ {(label.Length > 0 ? $"Prerelease = '{label}'" : "")} }} }} }}");
            Directory.CreateDirectory(Path.Combine(root, "templates"));

            var start = new ProcessStartInfo(Pwsh) { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string argument in new[] { "-NoProfile", "-Command", "try { $r = & ./tools/Test-ZbxReleaseVersion.ps1; \"FileVersion=$($r.FileVersion)\" } catch { $_.Exception.Message; exit 1 }" })
                start.ArgumentList.Add(argument);
            start.WorkingDirectory = root;
            using Process process = Process.Start(start)!;
            Task<string> output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            Task<string> error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            return (process.ExitCode, await output + await error);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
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
