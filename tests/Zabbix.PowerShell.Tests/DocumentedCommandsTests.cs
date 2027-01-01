// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The commands the documents a developer meets name are the modules' commands: the changelog and the pages under
/// <c>docs/</c> describe the commands as they are, and the guide's command counts are the modules'.
/// </summary>
public sealed partial class DocumentedCommandsTests
{
    // A command's name (Get-ZbxHost), not a script's (tools/Stage-ZbxModules.ps1) nor a part of a longer word.
    [GeneratedRegex(@"(?<![\w/.-])([A-Z][a-z]+-Zbx[A-Za-z0-9]+)(?![\w.-])")]
    private static partial Regex CommandName();

    // A paragraph that says a command was renamed or removed names the old one on purpose.
    [GeneratedRegex(@"\bremoved\b|\bis `|\bare `|\bspelled\b|\bwas `|old names?\b|\bno alias\b|\breplaced\b|\brenamed\b|\bgone\b", RegexOptions.IgnoreCase)]
    private static partial Regex SaysRenamedOrRemoved();

    // A paragraph: a bullet, a heading, or text up to a blank line.
    [GeneratedRegex(@"\n(?=[ \t]*(?:[-*] |#|\n))")]
    private static partial Regex ParagraphBreak();

    [Fact]
    public void Every_command_the_changelog_and_the_docs_name_is_one_of_the_modules_commands()
    {
        HashSet<string> commands = [.. ModuleUnderTest.AllCmdlets.Select(type => type.GetCustomAttribute<CmdletAttribute>()!).Select(cmdlet => $"{cmdlet.VerbName}-{cmdlet.NounName}")];
        string docs = Path.Combine(ModuleUnderTest.RepositoryRoot, "docs");
        // The records keep the history of each decision, and the reference pages are generated from the modules.
        IEnumerable<string> files = Directory.EnumerateFiles(docs, "*.md", SearchOption.AllDirectories)
            .Where(file => !file.StartsWith(Path.Combine(docs, "adr"), StringComparison.Ordinal) && !file.StartsWith(Path.Combine(docs, "reference"), StringComparison.Ordinal))
            .Prepend(Path.Combine(ModuleUnderTest.RepositoryRoot, "CHANGELOG.md"));
        var stale = new List<string>();
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            if (Path.GetFileName(file) == "CHANGELOG.md") text = Unreleased(text);
            foreach (string paragraph in ParagraphBreak().Split(text.ReplaceLineEndings("\n")))
            {
                if (SaysRenamedOrRemoved().IsMatch(paragraph)) continue;
                foreach (string name in CommandName().Matches(paragraph).Select(match => match.Groups[1].Value).Distinct())
                {
                    if (!commands.Contains(name)) stale.Add($"{Path.GetRelativePath(ModuleUnderTest.RepositoryRoot, file)}: {name}");
                }
            }
        }

        Assert.True(commands.Count > 250, $"{commands.Count} commands");
        Assert.Empty(stale);
    }

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void The_guide_and_the_changelog_count_each_module_s_commands_as_it_has_them(string module)
    {
        int count = ModuleUnderTest.Named(module).Cmdlets.Count();
        string guide = File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "docs", "powershell", "02-connect-and-read.md"));
        string changelog = Unreleased(File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "CHANGELOG.md")));

        Match row = Regex.Match(guide, $@"^\| `{Regex.Escape(module)}` \| (\d+) \|", RegexOptions.Multiline);
        Assert.True(row.Success, $"the guide's module table has no row for {module}");
        Assert.Equal(count, int.Parse(row.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        foreach (Match said in Regex.Matches(changelog, $@"The `{Regex.Escape(module)}` module\.\*\* (\d+) cmdlets"))
            Assert.Equal(count, int.Parse(said.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    // A released section is history: it keeps the commands and the counts of its day, as the records do. Only what is
    // unreleased is held to the modules as they are.
    private static string Unreleased(string changelog)
    {
        int start = changelog.IndexOf("## [Unreleased]", StringComparison.Ordinal);
        int end = changelog.IndexOf("\n## [", start + 1, StringComparison.Ordinal);
        return end < 0 ? changelog[start..] : changelog[start..end];
    }
}
