// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Community.Zabbix.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Community.Zabbix.Tests;

/// <summary>
/// The version analyzer Community.Zabbix.Api ships (ZBX2001-ZBX2003), run over probe compilations as a consumer's build
/// runs it: ZabbixServerVersion arrives as the build property its props make visible.
/// </summary>
public sealed class VersionAnalyzerTests
{
    // The attributes as Community.Zabbix.Api declares them, so a probe names versions of its own.
    private const string Attributes = """
        namespace Community.Zabbix
        {
            [System.AttributeUsage(System.AttributeTargets.All)]
            public sealed class ZabbixSupportedAttribute(string version) : System.Attribute { public string Version { get; } = version; }
            [System.AttributeUsage(System.AttributeTargets.All)]
            public sealed class ZabbixUnsupportedAttribute(string version, string? message = null) : System.Attribute { public string Version { get; } = version; public string? Message { get; } = message; }
        }
        namespace Sdk
        {
            using Community.Zabbix;
            public enum Kind { Old, [ZabbixSupported("8.0")] New }
            public sealed class Record
            {
                public string? Name { get; set; }
                [ZabbixSupported("7.4")] public string? Since74 { get; set; }
                [ZabbixUnsupported("7.4", "use Name")] public string? Gone74 { get; set; }
            }
            [ZabbixSupported("8.0")]
            public sealed class Client80 { public void Run() { } }
            public sealed class Api
            {
                [ZabbixSupported("7.2")] public void Since72() { }
                public void Always() { }
            }
        }
        """;

    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_references = new(() =>
        [.. MetadataReferences.Platform(path => !Path.GetFileName(path).StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(path).StartsWith("Microsoft.Testing", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(path).Contains("Zabbix", StringComparison.Ordinal))]);

    [Fact]
    public void With_no_version_named_nothing_is_reported()
        => Assert.Empty(Run(null, "new Sdk.Record { Since74 = \"a\", Gone74 = \"b\" }; new Sdk.Client80().Run();"));

    [Fact]
    public void A_member_that_arrived_after_the_target_is_ZBX2001_naming_both_versions()
    {
        Diagnostic[] found = Run("7.0", "var r = new Sdk.Record { Name = \"a\", Since74 = \"b\" }; new Sdk.Api().Since72(); new Sdk.Api().Always(); _ = Sdk.Kind.New;");

        Assert.Equal(["ZBX2001", "ZBX2001", "ZBX2001"], found.Select(d => d.Id));
        Assert.Equal("'Record.Since74' needs Zabbix 7.4 or later; this project targets Zabbix 7.0 (ZabbixServerVersion)", found[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains(found, d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).StartsWith("'Api.Since72' needs Zabbix 7.2", StringComparison.Ordinal));
        Assert.Contains(found, d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).StartsWith("'Kind.New' needs Zabbix 8.0", StringComparison.Ordinal));
    }

    [Fact]
    public void A_member_of_a_type_that_arrived_later_is_reported_through_its_type()
    {
        Diagnostic[] found = Run("7.4", "new Sdk.Client80().Run();");

        Assert.All(found, d => Assert.Equal("ZBX2001", d.Id));
        Assert.Contains(found, d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).StartsWith("'Client80' needs Zabbix 8.0", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("7.4")]
    [InlineData("8.0")]
    [InlineData("8.0.3")]
    public void A_member_available_at_the_target_is_not_reported(string target)
        => Assert.DoesNotContain(Run(target, "new Sdk.Record { Since74 = \"b\" }; new Sdk.Api().Since72();"), d => d.Id == "ZBX2001");

    [Fact]
    public void A_member_gone_at_the_target_is_ZBX2002_with_what_to_use_instead()
    {
        Diagnostic gone = Assert.Single(Run("8.0", "_ = new Sdk.Record().Gone74;"));

        Assert.Equal("ZBX2002", gone.Id);
        Assert.Equal("'Record.Gone74' is gone from Zabbix 7.4 on; this project targets Zabbix 8.0 (ZabbixServerVersion): use Name", gone.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Empty(Run("7.0", "_ = new Sdk.Record().Gone74;"));
    }

    [Fact]
    public void A_caller_marked_for_the_same_versions_is_not_reported()
    {
        // As CA1416's guards: code that only runs against newer servers says so with the attribute, on itself or its type;
        // code that only runs against older ones with [ZabbixUnsupported].
        Diagnostic[] found = Run("7.0", "", """
            [Community.Zabbix.ZabbixSupported("8.0")]
            static class Newer { public static void Use() { new Sdk.Client80().Run(); new Sdk.Api().Since72(); } }
            static class Mixed { [Community.Zabbix.ZabbixSupported("7.2")] public static void Use() { new Sdk.Api().Since72(); new Sdk.Record { Since74 = "x" }; } }
            """);

        Assert.Equal("'Record.Since74' needs Zabbix 7.4 or later; this project targets Zabbix 7.0 (ZabbixServerVersion)", Assert.Single(found).GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Empty(Run("8.0", "", """
            static class Older { [Community.Zabbix.ZabbixUnsupported("7.4")] public static string? Use() => new Sdk.Record().Gone74; }
            """));
    }

    [Theory]
    [InlineData("seven")]
    [InlineData("7")]
    [InlineData("7.0.0.1")]
    public void A_version_that_is_not_one_is_ZBX2003_and_nothing_else(string written)
    {
        Diagnostic found = Assert.Single(Run(written, "new Sdk.Record { Since74 = \"b\" };"));

        Assert.Equal("ZBX2003", found.Id);
        Assert.Contains($"'{written}'", found.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void A_real_member_of_the_API_that_arrived_in_8_0_is_reported_against_7_0()
    {
        // The generated surface carries the attribute the analyzer reads: a 7.0 project is warned at the first 8.0 field.
        PropertyInfo since = typeof(ZabbixHost).Assembly.GetExportedTypes()
            .Where(type => type.IsClass && type.Namespace == "Community.Zabbix" && type.GetConstructor(Type.EmptyTypes) is not null)
            .SelectMany(type => type.GetProperties())
            .First(property => property.GetCustomAttribute<ZabbixSupportedAttribute>()?.Version == "8.0" && property.GetIndexParameters().Length == 0);
        string probe = $"_ = new {since.DeclaringType!.FullName}().{since.Name};";

        Diagnostic found = Assert.Single(Run("7.0", probe, references: [MetadataReferences.Shared(typeof(ZabbixHost).Assembly.Location), MetadataReferences.Shared(typeof(ZabbixHostId).Assembly.Location)]));

        Assert.Equal("ZBX2001", found.Id);
        Assert.Contains($"'{since.DeclaringType!.Name}.{since.Name}' needs Zabbix 8.0", found.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_rule_is_in_the_release_table_and_on_the_help_page()
    {
        string root = RepositoryRoot();
        string releases = File.ReadAllText(Path.Combine(root, "src/Zabbix.Analyzers/AnalyzerReleases.Unshipped.md"));
        string help = File.ReadAllText(Path.Combine(root, "docs/analyzer-diagnostics.md"));
        foreach (DiagnosticDescriptor rule in new ZabbixVersionAnalyzer().SupportedDiagnostics)
        {
            Assert.Contains(rule.Id + " | Compatibility | Warning | " + rule.Title, releases, StringComparison.Ordinal);
            Assert.Contains("## " + rule.Id, help, StringComparison.Ordinal);
            Assert.EndsWith("#" + rule.Id, rule.HelpLinkUri, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static Diagnostic[] Run(string? target, string statements, string declarations = "", IReadOnlyList<MetadataReference>? references = null)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string source = references is null ? Attributes + "\n" : string.Empty;
        SyntaxTree tree = CSharpSyntaxTree.ParseText(
            source + "static class Probe { static void Main() { " + statements + " } }\n" + declarations,
            new CSharpParseOptions(LanguageVersion.CSharp14), cancellationToken: cancellation);
        CSharpCompilation compilation = CSharpCompilation.Create("VersionProbe", [tree], [.. s_references.Value, .. references ?? []],
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compilation.GetDiagnostics(cancellation).Where(d => d.Severity == DiagnosticSeverity.Error));

        var options = new AnalyzerOptions([], new Options(target));
        ImmutableArray<Diagnostic> found = compilation.WithAnalyzers([new ZabbixVersionAnalyzer()], options)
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

    private sealed class Options(string? target) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values(target);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Values.Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Values.Empty;
    }

    private sealed class Values(string? target) : AnalyzerConfigOptions
    {
        public static readonly Values Empty = new(null);

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == ZabbixVersionAnalyzer.Property ? target : null;
            return value is not null;
        }
    }
}
