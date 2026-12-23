// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// An example a reader pastes runs against their server, so no example creates, changes, renames or removes an object a
/// new Zabbix installation comes with: <c>Set-ZbxTemplateGroup -Name 'Templates/Databases' -NewName …</c> renames the
/// group every stock database template is in, and <c>New-ZbxNetworkDiscoveryRule -Name 'Local network'</c> fails on the
/// name the stock rule has. Reading a stock object, or naming one as a member (a host in <c>Linux servers</c>), is fine.
/// </summary>
[Trait("Scope", "Repository")]
public sealed partial class ExampleStockObjectTests
{
    // What a 7.0, 7.4 or 8.0 installation holds before anyone configures it (the frontend's data.sql).
    private static readonly HashSet<string> Stock = new(StringComparer.OrdinalIgnoreCase)
    {
        "Templates", "Templates/Applications", "Templates/Cloud", "Templates/Databases", "Templates/Network devices", "Templates/Operating systems",
        "Templates/Power", "Templates/SAN", "Templates/Server hardware", "Templates/Telephony", "Templates/Video surveillance", "Templates/Virtualization",
        "Applications", "Databases", "Discovered hosts", "Hypervisors", "Linux servers", "Virtual machines", "Zabbix servers",
        "Zabbix server", "Local network", "Ping", "Traceroute", "Detect operating system", "Admin", "guest",
        "Zabbix administrators", "Guests", "Disabled", "Internal", "No access to the frontend", "Enabled debug mode",
        "User role", "Admin role", "Super admin role", "Guest role", "Email", "Email (HTML)", "SMS", "Global view", "Zabbix server health",
        "Report problems to Zabbix administrators", "Auto discovery. Linux servers.",
    };

    [GeneratedRegex(@"\b(?:New|Set|Remove|Rename)-Zbx\w+\s+(?:-(?:Name|Host|HostName|UserName|InputObject)\s+)?'([^']+)'")]
    private static partial Regex Targeted();

    [GeneratedRegex(@"\bGet-Zbx\w+\s+(?:-Name\s+)?'([^']+)'\s*\|\s*(?:Set|Remove|Rename)-Zbx")]
    private static partial Regex PipedTarget();

    [Fact]
    public void No_generated_example_names_a_stock_object_as_the_one_it_creates_changes_or_removes()
    {
        using JsonDocument overlay = JsonDocument.Parse(File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "schema", "overlay.json")));
        var samples = new List<string>();
        Collect(overlay.RootElement, samples);

        Assert.True(samples.Count > 40, "the overlay's samples were not found");
        Assert.DoesNotContain(samples, Stock.Contains);
    }

    [Fact]
    public void No_written_example_creates_changes_or_removes_a_stock_object()
    {
        string source = Path.Combine(ModuleUnderTest.RepositoryRoot, "src");
        string[] examples = [.. Directory.EnumerateDirectories(source, "Zabbix.PowerShell*").Select(module => Path.Combine(module, "Examples"))
            .Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFiles(folder, "*.ps1"))];
        var offenders = new List<string>();
        foreach (string file in examples)
        {
            string text = File.ReadAllText(file);
            foreach (Match match in Targeted().Matches(text).Concat(PipedTarget().Matches(text)))
                if (Stock.Contains(match.Groups[1].Value)) offenders.Add(Path.GetFileName(file) + ": " + match.Value);
        }

        Assert.True(examples.Length > 150, "the example files were not found");
        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("Set-ZbxTemplateGroup -Name 'Templates/Databases' -NewName 'x'", true)]
    [InlineData("Remove-ZbxNetworkDiscoveryRule 'Local network' -Confirm:$false", true)]
    [InlineData("Get-ZbxScript -Name 'Ping' | Remove-ZbxScript", true)]
    [InlineData("New-ZbxHost -Host 'web-02' -Group 'Web servers', 'Linux servers'", false)]
    [InlineData("Get-ZbxHostGroup -Name 'Linux servers'", false)]
    public void The_check_tells_a_stock_object_that_is_the_target_from_one_that_is_only_named(string line, bool offends)
        => Assert.Equal(offends, Targeted().Matches(line).Concat(PipedTarget().Matches(line)).Any(match => Stock.Contains(match.Groups[1].Value)));

    private static void Collect(JsonElement element, List<string> samples)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.Name == "sample" && property.Value.ValueKind == JsonValueKind.String) samples.Add(property.Value.GetString()!);
                else Collect(property.Value, samples);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray()) Collect(item, samples);
        }
    }
}
