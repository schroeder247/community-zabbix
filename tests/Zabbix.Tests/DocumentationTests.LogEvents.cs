// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.Tests;

public sealed partial class DocumentationTests
{
    /// <summary>
    /// The page of log events has one row for each event of <c>events.txt</c>, under its package's heading, with its level
    /// and name. <see cref="DesignConformanceTests.The_event_catalogue_matches_its_snapshot"/> holds that file to the
    /// assemblies, so an event added, renamed or given another level fails here until the page says what it means.
    /// </summary>
    [Fact]
    public void The_log_event_page_has_each_event_with_its_package_level_and_name()
    {
        string root = Repository.Root;
        string[] events = [.. File.ReadLines(Path.Combine(root, "tests", "Zabbix.Tests", "events.txt")).Where(line => line.Length > 0 && !line.StartsWith('#'))];
        List<string> documented = [];
        string package = string.Empty;
        foreach (string line in File.ReadLines(Path.Combine(root, "docs", "reference", "log-events.md")))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal)) package = line[3..];
            else if (EventRow().Match(line) is { Success: true } row)
                documented.Add(string.Join('\t', row.Groups[1].Value, package, row.Groups[2].Value, row.Groups[3].Value));
        }

        DesignConformanceTests.AssertNone(
        [
            .. events.Except(documented, StringComparer.Ordinal).Select(entry => $"not on the page as the source has it: {entry}"),
            .. documented.Except(events, StringComparer.Ordinal).Select(entry => $"on the page, and no such event: {entry}"),
            .. documented.GroupBy(entry => entry, StringComparer.Ordinal).Where(entries => entries.Count() > 1).Select(entries => $"on the page twice: {entries.Key}"),
        ]);
    }

    // | 1002 | Warning | `SenderReportedFailures` | What it means | What to do |
    [GeneratedRegex(@"^\| (\d+) \| (\w+) \| `(\w+)` \| [^|]+ \| [^|]+ \|$")]
    private static partial Regex EventRow();
}
