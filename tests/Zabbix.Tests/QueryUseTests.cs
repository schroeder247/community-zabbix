// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.Tests;

/// <summary>
/// The packages and the PowerShell modules read the API as their users are shown to: with the typed query
/// (<c>zabbix.Hosts.Where(h =&gt; ...)</c>, ADR 0032, section 8). A get's parameters written by hand, or set through the
/// lambda of <c>ListAsync(q =&gt; ...)</c>, carry the traps the query closes: an option and a filter field that say the
/// same thing differently, an empty list that selects everything.
/// </summary>
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Collection(nameof(ChannelsProbeTests))]
[Trait("Scope", "Repository")]
public sealed partial class QueryUseTests
{
    [Fact]
    public void No_package_or_module_writes_a_gets_parameters_by_hand()
    {
        string src = Path.Combine(Repository.Root, "src");
        string[] read = [.. Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(file => Path.GetRelativePath(src, file).Split(Path.DirectorySeparatorChar) is [var project, .. var rest]
                // the generator writes the lambda form's own documentation
                && project != "Zabbix.Generator" && !rest.Contains("obj") && !rest.Contains("bin"))];

        DesignConformanceTests.AssertNone(read.SelectMany(file => ByHand(File.ReadAllLines(file)).Select(line => $"{Path.GetRelativePath(src, file)}:{line}")));
        Assert.Contains(read, file => file.EndsWith("ZabbixHostResource.cs", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("await client.Hosts.ListAsync(new ZabbixHostGetParameters { HostIds = [id] }, token);", true)]
    [InlineData("await client.Hosts.ListAsync(q => q.HostIds = [id], token);", true)]
    [InlineData("await foreach (var host in client.Hosts.EnumerateAsync(static q => q.Limit = 5))", true)]
    [InlineData("ZabbixHostGetParameters parameters = new() { HostIds = [id] };", true)]
    [InlineData("await client.Hosts.Where(h => h.HostId == id).Configure(q => q.Output = output).ToListAsync(token);", false)]
    [InlineData("/// await zabbix.Hosts.ListAsync(q => q.Limit = 5);", false)]
    public void The_scan_tells_the_two_apart(string line, bool byHand) => Assert.Equal(byHand, ByHand([line]).Any());

    private static IEnumerable<int> ByHand(string[] lines) => lines.Index()
        .Where(line => !line.Item.TrimStart().StartsWith("//", StringComparison.Ordinal) && Parameters().IsMatch(line.Item))
        .Select(line => line.Index + 1);

    [GeneratedRegex(@"\bnew\s+(global::)?([\w.]+\.)?Zabbix\w+GetParameters\b|\bZabbix\w+GetParameters\s+\w+\s*=\s*new\b|\.(List|Enumerate|Count)Async\((static\s+)?\w+\s*=>", RegexOptions.CultureInvariant)]
    private static partial Regex Parameters();
}
