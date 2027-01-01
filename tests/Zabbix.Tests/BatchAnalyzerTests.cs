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
/// The batch analyzer Community.Zabbix.Api ships (ZBX2005), run over probe compilations against the SDK itself: a call
/// added to a batch but made on another client is reported, and a call the batch holds never is.
/// </summary>
public sealed class BatchAnalyzerTests
{
    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_references = new(() =>
        [.. MetadataReferences.Platform(path => !Path.GetFileName(path).StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(path).StartsWith("Microsoft.Testing", StringComparison.OrdinalIgnoreCase))]);

    [Theory]
    [InlineData("_ => zabbix.Hosts.ListAsync()", "zabbix")]
    [InlineData("z => zabbix.Hosts.ListAsync()", "zabbix")]
    [InlineData("async z => { await z.Hosts.ListAsync(); await zabbix.Hosts.ListAsync(); }", "zabbix")]
    [InlineData("_ => Field.Hosts.ListAsync()", "Field")]
    [InlineData("_ => hosts.ListAsync()", "hosts")]
    [InlineData("_ => zabbix.Hosts.ListAsync(q => q.Filter.HostName = [name])", "zabbix")]
    [InlineData("_ => zabbix.Hosts.Where(h => h.HostName == name).ToListAsync()", "zabbix")]
    public void A_call_made_on_another_client_is_ZBX2005_where_the_client_is_written(string lambda, string client)
    {
        Diagnostic found = Assert.Single(Run(lambda));

        Assert.Equal("ZBX2005", found.Id);
        Assert.StartsWith("'" + client + "' isn't the client", found.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("z => z.Hosts.ListAsync()")]
    [InlineData("z => { ZabbixClient inner = z; return inner.Hosts.ListAsync(); }")]
    [InlineData("z => z.Hosts.ListAsync(q => q.Filter.HostName = [name])")]
    [InlineData("z => z.Hosts.Where(h => h.HostName == name).ToListAsync()")]
    [InlineData("z => Own(z, name)")]
    [InlineData("_ => System.Threading.Tasks.Task.CompletedTask")]
    [InlineData("_ => System.Threading.Tasks.Task.FromResult(zabbix.ToString())")]
    [InlineData("z => z.Hosts.ListAsync(q => q.Filter.HostName = [zabbix.ToString()!])")]
    public void A_call_the_batch_holds_or_one_that_sends_nothing_raises_nothing(string lambda) => Assert.Empty(Run(lambda));

    [Fact]
    public void The_rule_is_in_the_release_table_and_on_the_help_page()
    {
        string root = RepositoryRoot();
        string releases = File.ReadAllText(Path.Combine(root, "src/Zabbix.Analyzers/AnalyzerReleases.Unshipped.md"));
        string help = File.ReadAllText(Path.Combine(root, "docs/analyzer-diagnostics.md"));
        DiagnosticDescriptor rule = Assert.Single(new ZabbixBatchAnalyzer().SupportedDiagnostics);

        Assert.Contains(rule.Id + " | Usage | Warning | " + rule.Title, releases, StringComparison.Ordinal);
        Assert.Contains("## " + rule.Id, help, StringComparison.Ordinal);
        Assert.EndsWith("#" + rule.Id, rule.HelpLinkUri, StringComparison.OrdinalIgnoreCase);
    }

    private static Diagnostic[] Run(string lambda)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string source = "using Community.Zabbix; static class Probe { static ZabbixClient Field = null!; static void Main() { }\n"
            + "static System.Threading.Tasks.Task Own(ZabbixClient client, string name) => client.Hosts.ListAsync();\n"
            + "static void Add(ZabbixBatch batch, ZabbixClient zabbix, string name) { var hosts = zabbix.Hosts; batch.Add(" + lambda + "); } }\n";
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14), cancellationToken: cancellation);
        CSharpCompilation compilation = CSharpCompilation.Create("BatchProbe", [tree], s_references.Value,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compilation.GetDiagnostics(cancellation).Where(d => d.Severity == DiagnosticSeverity.Error));

        ImmutableArray<Diagnostic> found = compilation.WithAnalyzers([new ZabbixBatchAnalyzer()])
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
