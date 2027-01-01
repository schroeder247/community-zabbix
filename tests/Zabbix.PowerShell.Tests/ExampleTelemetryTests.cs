// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The telemetry examples in the live run of the help (tools/Test-ZbxHelpExamples.ps1). The exporters are the
/// process's, and the run's workers are runspaces of one process, so an example that turns the export on runs alone,
/// turns it off again when it is done, and exports to a loopback port nothing listens on rather than to the placeholder
/// collectors the help shows a reader.
/// </summary>
[Trait("Scope", "Repository")]
public sealed partial class ExampleTelemetryTests
{
    private static readonly string Runner = File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "tools", "Test-ZbxHelpExamples.ps1"));

    [GeneratedRegex(@"-Endpoint\s+'([^']+)'")]
    private static partial Regex Endpoint();

    [Fact]
    public void The_run_keeps_an_example_that_turns_telemetry_on_or_off_to_itself()
    {
        string alone = Regex.Match(Runner, @"\$AloneCommands = @\((.*?)\n\)", RegexOptions.Singleline).Groups[1].Value;

        Assert.Contains("'Enable-ZbxTelemetry'", alone, StringComparison.Ordinal);
        Assert.Contains("'Disable-ZbxTelemetry'", alone, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_collector_an_example_names_is_rewritten_to_the_loopback_port_and_the_export_is_turned_off_after()
    {
        string examples = Path.Combine(ModuleUnderTest.RepositoryRoot, "src", "Zabbix.PowerShell", "Examples");
        string[] exporting = [.. Directory.EnumerateFiles(examples, "*.ps1").Where(file => File.ReadAllText(file).Contains("Enable-ZbxTelemetry -", StringComparison.Ordinal))];

        Assert.NotEmpty(exporting);
        foreach (string file in exporting)
        {
            string text = File.ReadAllText(file);
            Assert.All(Endpoint().Matches(text).Select(match => match.Groups[1].Value),
                endpoint => Assert.Contains(".Replace('" + endpoint + "', $Collector)", Runner, StringComparison.Ordinal));
            // The clean-up is what follows the last region (ExampleSetup.Cleanup), and the last word on the export is "off".
            string cleanup = text[(text.LastIndexOf("#endregion", StringComparison.Ordinal) + "#endregion".Length)..];
            Assert.True(cleanup.Contains("Disable-ZbxTelemetry", StringComparison.Ordinal)
                || text.LastIndexOf("Disable-ZbxTelemetry", StringComparison.Ordinal) > text.LastIndexOf("Enable-ZbxTelemetry", StringComparison.Ordinal), Path.GetFileName(file));
        }
        Assert.Contains("$Collector = 'http://127.0.0.1:'", Runner, StringComparison.Ordinal);
    }
}
