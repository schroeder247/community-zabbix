// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Immutable;
using System.Globalization;
using Community.Zabbix.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Community.Zabbix.Tests;

/// <summary>
/// The query analyzer Community.Zabbix.Api ships (ZBX2004), run over probe compilations against the SDK itself: a
/// <c>Where</c> whose tag conditions compile but one get can't send (ADR 0032, section 5) is reported where it is
/// written, with the reason the query gives when it throws, and a shape that sends is never reported.
/// </summary>
public sealed class QueryAnalyzerTests
{
    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_references = new(() =>
        [.. MetadataReferences.Platform(path => !Path.GetFileName(path).StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(path).StartsWith("Microsoft.Testing", StringComparison.OrdinalIgnoreCase))]);

    /// <summary>Each shape the analyzer reports is one the query itself refuses, with the same reason.</summary>
    [Theory]
    [InlineData("""h.Tags["env"] == "prod" || h.Tags["env"] != "x" """, "ORs only what a tag has or matches")]
    [InlineData("""h.Tags["env"] == "prod" || h.Tags["team"].DoesNotExist()""", "ORs only what a tag has or matches")]
    [InlineData("""h.Tags["env"] == "prod" && h.Tags["env"] == "test" """, "'env' can't be ANDed with itself")]
    [InlineData("""h.Tags["env"].Contains("pr") && h.Tags["env"] != "prod" """, "'env' can't be ANDed with itself")]
    [InlineData("""h.Tags["env"] == "prod" && h.Status == ZabbixHostStatus.Enabled && h.Tags["env"] == "test" """, "'env' can't be ANDed with itself")]
    [InlineData("""(h.Tags["env"] == "prod" || h.Tags["team"] == "db") && h.Tags["tier"] == "1" """, "'(a || b) && c' over different tags")]
    [InlineData("""h.Tags["env"] == "prod" || (h.Tags["team"] == "db" && h.Tags["tier"] == "1")""", "ORs only what a tag has or matches")]
    [InlineData("""h.Tags["env"].Exists() || h.Tags["env"] == "prod" """, "Exists() override every other condition")]
    [InlineData("""h.Tags["env"].Contains("") && h.Tags["team"] == "db" """, "Contains(\"\") is what Zabbix reads as Exists(): write Exists()")]
    [InlineData("""h.Tags["env"] == "prod" && h.Tags["team"].DoesNotContain("")""", "DoesNotContain(\"\") is what Zabbix reads as DoesNotExist(): write DoesNotExist()")]
    [InlineData("""h.Tags["env"].DoesNotExist() && h.Tags["env"].DoesNotContain(text)""", "'env' can't be ANDed with itself")]
    [InlineData("""h.Tags["env"].Exists() || h.Tags["env"].Contains(text)""", "Exists() override every other condition")]
    [InlineData("""h.Tags["env"].DoesNotExist() && h.Tags["env"] != "prod" """, "'env' can't be ANDed with itself")]
    public void A_tag_condition_one_get_cannot_send_is_ZBX2004_and_throws_the_same_reason_at_run_time(string condition, string reason)
    {
        Diagnostic found = Assert.Single(Run(condition));

        Assert.Equal("ZBX2004", found.Id);
        Assert.Equal(DiagnosticSeverity.Warning, found.Severity);
        Assert.Contains(reason, found.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>The shapes <c>CApiTagHelper</c> builds, and what the analyzer can't tell, raise nothing.</summary>
    [Theory]
    [InlineData("""h.Tags["env"] == "prod" || h.Tags["env"] == "test" """)]
    [InlineData("""h.Tags["env"] == "prod" || h.Tags["team"].Contains("db")""")]
    [InlineData("""h.Tags["env"] == "prod" && h.Tags["team"] != "db" """)]
    [InlineData("""h.Tags["env"] != "prod" && h.Tags["env"].DoesNotContain("test")""")]
    [InlineData("""(h.Tags["env"] == "prod" || h.Tags["env"] == "test") && h.Tags["team"] == "db" """)]
    [InlineData("""h.Tags["env"] == "prod" && h.Status == ZabbixHostStatus.Enabled && h.Tags["team"].Exists()""")]
    [InlineData("""h.Tags["env"] == "prod" && h.Tags["team"].Contains(text)""")]
    [InlineData("""h.Tags[name] == "prod" && h.Tags[other] == "test" """)]
    [InlineData("""(h.Tags[name] == "prod" || h.Tags[other] == "test") && h.Tags["tier"] == "1" """)]
    [InlineData("""h.Status == ZabbixHostStatus.Enabled || h.Status == ZabbixHostStatus.Disabled""")]
    public void A_tag_condition_Zabbix_takes_or_one_that_depends_on_run_time_values_raises_nothing(string condition)
        => Assert.Empty(Run(condition));

    /// <summary>
    /// The analyzer's rules are the lowering's own: over every pair of conditions on one tag or two, joined either way,
    /// it reports exactly when <c>Where</c> throws.
    /// </summary>
    [Fact]
    public void Over_every_pair_of_conditions_the_analyzer_reports_exactly_when_Where_throws()
    {
        (string Text, Func<ZabbixTagMatch<ZabbixHost>, ZabbixTagCondition<ZabbixHost>> Make)[] operations =
        [
            ("""== "a" """, tag => tag == "a"), ("""!= "a" """, tag => tag != "a"), (""".Contains("a")""", tag => tag.Contains("a")),
            (""".DoesNotContain("a")""", tag => tag.DoesNotContain("a")), (".Exists()", tag => tag.Exists()), (".DoesNotExist()", tag => tag.DoesNotExist()),
            (""".Contains("")""", tag => tag.Contains("")), (""".DoesNotContain("")""", tag => tag.DoesNotContain("")),
        ];
        var conditions = new List<string>();
        var thrown = new List<bool>();
        foreach ((string leftText, Func<ZabbixTagMatch<ZabbixHost>, ZabbixTagCondition<ZabbixHost>> left) in operations)
        {
            foreach ((string rightText, Func<ZabbixTagMatch<ZabbixHost>, ZabbixTagCondition<ZabbixHost>> right) in operations)
            {
                foreach (string second in new[] { "env", "team" })
                {
                    foreach (bool any in new[] { true, false })
                    {
                        conditions.Add($"""h.Tags["env"]{leftText} {(any ? "||" : "&&")} h.Tags["{second}"]{rightText}""");
                        thrown.Add(Throws(view => any ? left(view.Tags["env"]) || right(view.Tags[second]) : left(view.Tags["env"]) && right(view.Tags[second])));
                    }
                }
            }
        }

        Diagnostic[] found = Run([.. conditions]);

        var reported = found.Select(diagnostic => diagnostic.Location.GetLineSpan().StartLinePosition.Line).ToHashSet();
        List<string> wrong = [];
        for (int i = 0; i < conditions.Count; i++)
        {
            if (reported.Contains(i + 1) != thrown[i]) wrong.Add($"{conditions[i]}: {(thrown[i] ? "throws, not reported" : "reported, sends")}");
        }
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.Contains(true, thrown);
        Assert.Contains(false, thrown);
    }

    [Fact]
    public void The_rule_is_in_the_release_table_and_on_the_help_page()
    {
        string root = RepositoryRoot();
        string releases = File.ReadAllText(Path.Combine(root, "src/Zabbix.Analyzers/AnalyzerReleases.Unshipped.md"));
        string help = File.ReadAllText(Path.Combine(root, "docs/analyzer-diagnostics.md"));
        DiagnosticDescriptor rule = Assert.Single(new ZabbixQueryAnalyzer().SupportedDiagnostics);

        Assert.Contains(rule.Id + " | Usage | Warning | " + rule.Title, releases, StringComparison.Ordinal);
        Assert.Contains("## " + rule.Id, help, StringComparison.Ordinal);
        Assert.EndsWith("#" + rule.Id, rule.HelpLinkUri, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Throws(Func<ZabbixHostWhere, ZabbixCondition<ZabbixHost>> condition)
    {
        try
        {
            _ = condition(ZabbixHostWhere.Instance);
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    // Each condition on a line of its own, from line 1 on, so a diagnostic's line names its condition.
    private static Diagnostic[] Run(params string[] conditions)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string source = "using Community.Zabbix; static class Probe { static void Main() { } static void Query(ZabbixClient zabbix, string text, string name, string other) {\n"
            + string.Concat(conditions.Select(condition => "_ = zabbix.Hosts.Where(h => " + condition + ");\n")) + "} }\n";
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14), cancellationToken: cancellation);
        CSharpCompilation compilation = CSharpCompilation.Create("QueryProbe", [tree], s_references.Value,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compilation.GetDiagnostics(cancellation).Where(d => d.Severity == DiagnosticSeverity.Error));

        ImmutableArray<Diagnostic> found = compilation.WithAnalyzers([new ZabbixQueryAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(cancellation).GetAwaiter().GetResult();
        return [.. found.OrderBy(d => d.Location.SourceSpan.Start)];
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Zabbix.slnx"))) return folder.FullName;
        }
        throw new InvalidOperationException("Zabbix.slnx not found above the test output.");
    }
}
