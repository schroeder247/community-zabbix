// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Community.Zabbix.Items;

namespace Community.Zabbix.Tests;

/// <summary>
/// What a bundled key answers on a system that has no way to answer it (docs/design/decisions.md, "Platform-specific code
/// is annotated, guarded and answered"): not supported, with the systems that answer it and the one the agent runs on,
/// never a kernel build string. The table in docs/reference/bundled-items.md is the behaviour: every key whose cell is empty for
/// the system the tests run on answers so here, so the page and the agent can't drift. Runs on every system, each checking
/// its own column.
/// </summary>
public sealed partial class BundledItemsPlatformTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_key_answered_on_other_systems_says_which_and_what_this_agent_runs_on()
    {
        Assert.Equal($"Answered on Linux only; this agent runs on {ZabbixPlatform.Running}.", ZabbixItemException.NotOnThisSystem("Linux").Message);
        Assert.Equal($"Its netbios type is answered on Windows only; this agent runs on {ZabbixPlatform.Running}.",
            ZabbixItemException.NotOnThisSystem("Windows", "Its netbios type is").Message);
        Assert.Equal($"A named pipe is Windows only; this process runs on {ZabbixPlatform.Running}.", ZabbixPlatform.NotSupported("A named pipe", "Windows").Message);
    }

    [Theory]
    [InlineData("Linux", Architecture.X64, "Linux (x64)")]
    [InlineData("macOS", Architecture.Arm64, "macOS (Arm64)")]
    [InlineData("Windows", Architecture.X86, "Windows (x86)")]
    [InlineData("Linux", Architecture.Arm, "Linux (Arm)")]
    [InlineData("Linux", Architecture.RiscV64, "Linux (RiscV64)")]
    public void A_system_is_named_by_its_operating_system_and_architecture(string system, Architecture architecture, string named)
        => Assert.Equal(named, ZabbixPlatform.Describe(system, architecture));

    [Fact]
    public void The_running_system_is_named_without_its_kernel_build()
    {
        Assert.Matches(@"^(Windows|Linux|macOS|FreeBSD) \([A-Za-z0-9]+\)$", ZabbixPlatform.Running);
        Assert.Equal(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), ZabbixPlatform.IsUnix);
    }

    [Fact]
    public async Task System_uname_answers_what_uname_says_on_linux_and_macos_not_the_distribution_s_name()
    {
        // Zabbix's agent calls uname() and joins sysname, nodename, release, version and machine; the runtime's
        // OSDescription is the distribution's PRETTY_NAME on Linux, which is system.sw.os[name]'s answer, not this one.
        Assert.SkipUnless(ZabbixPlatform.IsUnix, "uname() is Linux's and macOS's; Windows answers its own line.");

        ZabbixAgentAnswer answer = await ZabbixItemDictionary.BuiltIn("edge-01").AnswerAsync(ZabbixItemKey.Parse("system.uname"), TimeSpan.FromSeconds(3), Ct);

        string system = OperatingSystem.IsLinux() ? "Linux" : "Darwin";
        string release = OperatingSystem.IsLinux() ? (await File.ReadAllTextAsync("/proc/sys/kernel/osrelease", Ct)).Trim() + " " : "";
        Assert.StartsWith($"{system} {System.Net.Dns.GetHostName()} {release}", answer.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_key_the_page_lists_as_not_answered_here_answers_where_it_is_and_what_this_agent_runs_on()
    {
        int column = OperatingSystem.IsLinux() ? 1 : OperatingSystem.IsWindows() ? 2 : OperatingSystem.IsMacOS() ? 3 : 0;
        Assert.SkipWhen(column == 0, "The page lists Linux, Windows and macOS.");
        using var system = new ZabbixSystemItems();
        using var processes = new ZabbixProcessItems();
        using var fileSystems = new ZabbixFileSystemItems();
        Dictionary<string, ZabbixItemProvider> families = new(StringComparer.Ordinal)
        {
            [nameof(ZabbixSystemItems)] = system,
            [nameof(ZabbixProcessItems)] = processes,
            [nameof(ZabbixFileSystemItems)] = fileSystems,
            [nameof(ZabbixFileItems)] = new ZabbixFileItems(),
            [nameof(ZabbixNetworkItems)] = new ZabbixNetworkItems(),
            [nameof(ZabbixWebItems)] = new ZabbixWebItems(),
        };
        string expected = $" only; this agent runs on {ZabbixPlatform.Running}.";

        var offenders = new List<string>();
        int asked = 0;
        foreach ((string family, string name) in NotAnswered(column))
        {
            ZabbixItemProvider provider = families[family];
            ZabbixItemDefinition definition = provider.Items.SingleOrDefault(item => item.KeyName == name)
                ?? throw new InvalidOperationException($"{family} doesn't list {name}, which the page names under it");
            string key = definition.TestKey ?? name;                                          // a key whose parameters the agent accepts
            ZabbixAgentAnswer answer = await provider.GetValueAsync(ZabbixItemKey.Parse(key), Ct);
            asked++;
            if (answer.IsSupported || answer.Error is not { } error || !error.StartsWith("Answered on ", StringComparison.Ordinal) || !error.EndsWith(expected, StringComparison.Ordinal))
                offenders.Add($"{key}: {(answer.IsSupported ? $"answered {answer.Value}" : answer.Error)}");
        }

        Assert.True(asked > 0, "the page's tables list no key this system leaves out: the table pattern no longer matches the page");
        Assert.Empty(offenders);
    }

    /// <summary>
    /// The keys whose cell in <paramref name="column"/> (1 Linux, 2 Windows, 3 macOS) is empty, with the family each table
    /// names in its heading (<c>### System (`ZabbixSystemItems`)</c>).
    /// </summary>
    private static IEnumerable<(string Family, string Name)> NotAnswered(int column)
    {
        string? family = null;
        foreach (string line in File.ReadLines(Path.Combine(Repository.Root, "docs", "reference", "bundled-items.md")))
        {
            if (line.StartsWith('#'))
            {
                family = Heading().Match(line) is { Success: true } heading ? heading.Groups["family"].Value : null;
                continue;
            }
            if (family is null || !line.StartsWith("| `", StringComparison.Ordinal)) continue;
            string[] cells = line.Split('|');                                                 // "", key, Linux, Windows, macOS, notes, ""
            if (cells.Length < 6 || cells[column + 1].Trim().Length != 0) continue;
            foreach (Match key in KeyName().Matches(cells[1])) yield return (family, key.Groups["name"].Value);
        }
    }

    [GeneratedRegex(@"\(`(?<family>Zabbix[A-Za-z]+Items)`\)")]
    private static partial Regex Heading();

    [GeneratedRegex(@"`(?<name>[a-z_.]+[a-z])(?:\[[^`]*)?`")]
    private static partial Regex KeyName();
}
