// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Community.Zabbix.Tests;

/// <summary>One <c>csharp</c> block of a page: where it is, and the exercise solution it is part of, if any.</summary>
/// <param name="Page">The page's path.</param>
/// <param name="Line">The line of the page the block's code starts at.</param>
/// <param name="Code">The block's code.</param>
/// <param name="Solution">Where the solution's <c>details</c> element starts, when the block is part of an exercise's solution.</param>
/// <param name="Exercise">The exercise the block is under, such as <c>7.1</c>.</param>
internal sealed record DocumentSample(string Page, int Line, string Code, int? Solution = null, string? Exercise = null)
{
    public bool IsSolution => Solution is not null;
}

/// <summary>
/// Compiles a page's C# samples as a reader would, by the convention docs/sdk/README.md states ("How each chapter works").
/// <list type="bullet">
/// <item>A sample that creates its own client, agent, proxy or host is a whole <c>Program.cs</c>. It compiles as it stands
/// in a project from <c>dotnet new console</c> (<c>dotnet new web</c> when it builds a <c>WebApplication</c>), with that
/// project's implicit usings and no others, so a <c>using</c> line it leaves out fails here.</item>
/// <item>Every other sample is a fragment that continues the page's first program: it compiles with
/// <c>using Community.Zabbix;</c>, the <c>zabbix</c> client, and that program's <c>using</c> lines and top-level variables.</item>
/// <item>Blocks a page builds one program from ("The sections up to [Run it](#run-it) each add to it") are one sample, the
/// program a reader has at that heading.</item>
/// <item>Both may use a type an earlier sample of the page declares (another file of the reader's project), and a
/// camel-case name they don't declare, which stands for a value of the reader's own. Every other error counts, whatever it
/// names.</item>
/// <item>An exercise's solution assumes nothing of the reader's own: its blocks compile as above, but a block that
/// continues one continues only the solution's earlier blocks, and every error counts.</item>
/// </list>
/// </summary>
internal static partial class DocumentSamples
{
    // What `dotnet new console` gives a program (Learn, "Implicit using directives", Microsoft.NET.Sdk).
    private static readonly string[] s_consoleUsings =
        ["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

    // What Microsoft.NET.Sdk.Web adds to those (the same page).
    private static readonly string[] s_webUsings =
    [
        "System.Net.Http.Json", "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Http",
        "Microsoft.AspNetCore.Routing", "Microsoft.Extensions.Configuration", "Microsoft.Extensions.DependencyInjection",
        "Microsoft.Extensions.Hosting", "Microsoft.Extensions.Logging",
    ];

    // What every fragment continues, whatever the page's first program is: the quickstart's program.
    private const string BaseProgram = """
        using Community.Zabbix;

        await using var zabbix = new ZabbixClient(new Uri("https://zabbix.example/"), "token");
        """;

    // Types the samples name and say are the reader's own, in a comment or in the text beside them ("`Orders` and
    // `Features` stand for your application's own code"). A sample is judged as if they were there.
    private static readonly string[] s_theReadersOwnTypes = ["AuditHandler", "Features", "IQueueReader", "IVault", "Orders", "QueueReader", "Queues"];

    // Exercises whose solution changes a sample's project, so its blocks are parts of that project's files and compile
    // only there: 11.1 adds a provider and an item prototype to samples/CustomProxy.
    private static readonly string[] s_solutionsInASample = ["11.1"];

    private static readonly CSharpParseOptions s_parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>The page's <c>csharp</c> blocks, in order; those the page says make up one program are one sample.</summary>
    public static IReadOnlyList<DocumentSample> Read(string page, string text)
    {
        List<DocumentSample> samples = [];
        (int start, int end) = OneProgram(text);
        foreach (Match fence in CSharpFence().Matches(text))
        {
            string before = text[..fence.Index];
            int line = before.Count(character => character == '\n') + 2;
            if (fence.Index > start && fence.Index < end && samples is [.., { } program] && program.Line > text[..start].Count(character => character == '\n'))
            {
                // Blank lines for the text between the blocks, so a problem is still named by its line of the page.
                int next = program.Line + program.Code.Count(character => character == '\n');
                samples[^1] = program with { Code = program.Code + new string('\n', line - next) + fence.Groups["code"].Value };
                continue;
            }

            int details = before.LastIndexOf("<details>", StringComparison.Ordinal);
            bool solution = details >= 0 && before.IndexOf("</details>", details, StringComparison.Ordinal) < 0
                && before.IndexOf("<summary>Solution</summary>", details, StringComparison.Ordinal) >= 0;
            string? exercise = ExerciseHeading().Matches(before) is { Count: > 0 } headings ? headings[^1].Groups["number"].Value : null;
            samples.Add(new DocumentSample(page, line, fence.Groups["code"].Value, solution ? details : null, exercise));
        }

        return samples;
    }

    // Where the text says "The sections up to [title](#anchor) each add to it", and where that heading is; empty when it doesn't.
    private static (int Start, int End) OneProgram(string text)
    {
        if (AddedTo().Match(text) is not { Success: true } statement) return (0, 0);
        int end = text.IndexOf($"\n## {statement.Groups["title"].Value}", statement.Index, StringComparison.Ordinal);
        return end < 0 ? (0, 0) : (statement.Index, end);
    }

    /// <summary>Whether a sample is a whole program: top-level statements that create a client, an agent, a proxy or a host of their own.</summary>
    public static bool IsProgram(DocumentSample sample, CancellationToken cancellationToken)
        => Root(Parse(sample.Code, cancellationToken), cancellationToken).Members.OfType<GlobalStatementSyntax>().Any(CreatesItsOwn);

    /// <summary>What is wrong with a page's samples, each as <c>line: id message</c>.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<DocumentSample> samples, IReadOnlyList<MetadataReference> references, CancellationToken cancellationToken)
    {
        List<string> problems = [];
        Continued basis = Continued.Of(BaseProgram, references, cancellationToken);
        Continued? page = null;
        Continued solution = basis;
        int? current = null;
        Dictionary<string, (string Usings, string Declaration)> pageTypes = new(StringComparer.Ordinal);
        Dictionary<string, (string Usings, string Declaration)> solutionTypes = new(StringComparer.Ordinal);
        foreach (DocumentSample sample in samples)
        {
            if (sample.IsSolution && s_solutionsInASample.Contains(sample.Exercise)) continue;
            if (sample.Solution != current)
            {
                current = sample.Solution;
                solution = basis;
                solutionTypes.Clear();
            }

            Dictionary<string, (string Usings, string Declaration)> types = sample.IsSolution ? solutionTypes : pageTypes;
            SyntaxTree tree = Parse(sample.Code, cancellationToken);
            bool program = IsProgram(sample, cancellationToken);
            string ambient = program ? Usings(sample.Code) : sample.IsSolution ? solution.Text : (page ?? basis).Text;
            CSharpCompilation compilation = Compile(ambient, tree, Declared(types, tree, cancellationToken), references, cancellationToken);
            problems.AddRange(Judge(compilation, tree, lenient: !sample.IsSolution, cancellationToken).Select(error => Describe(sample, error)));

            if (program && !sample.IsSolution) page ??= basis.With(sample.Code, compilation, tree, cancellationToken);
            if (sample.IsSolution) solution = solution.With(sample.Code, compilation, tree, cancellationToken);
            Remember(types, tree, cancellationToken);
        }

        return problems;
    }

    /// <summary>What is wrong with one fragment that continues the quickstart's program, as a page with no program's does.</summary>
    public static IReadOnlyList<string> FragmentProblems(string code, IReadOnlyList<MetadataReference> references, CancellationToken cancellationToken)
        => Problems([new DocumentSample("sample", 0, code, null)], references, cancellationToken);

    private static bool CreatesItsOwn(GlobalStatementSyntax statement)
        => statement.DescendantNodes().Any(node => node switch
        {
            BaseObjectCreationExpressionSyntax creation => CreatedType(creation) is "ZabbixClient" or "ZabbixWireClient" or "ServiceCollection" or "HostApplicationBuilder",
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CreateApplicationBuilder" or "CreateBuilder" or "CreateDefaultBuilder" or "CreateSlimBuilder" or "CreateEmptyBuilder" } } => true,
            _ => false,
        });

    // `new ZabbixClient(...)`, and `ZabbixClient zabbix = new(...)`.
    private static string? CreatedType(BaseObjectCreationExpressionSyntax creation)
        => creation switch
        {
            ObjectCreationExpressionSyntax { Type: IdentifierNameSyntax named } => named.Identifier.ValueText,
            ImplicitObjectCreationExpressionSyntax { Parent: EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Type: IdentifierNameSyntax declared } } } } => declared.Identifier.ValueText,
            _ => null,
        };

    private static string Usings(string code)
        => string.Concat((code.Contains("WebApplication.Create", StringComparison.Ordinal) ? s_consoleUsings.Concat(s_webUsings) : s_consoleUsings)
            .Select(name => $"global using {name};\n"));

    private static SyntaxTree Parse(string code, CancellationToken cancellationToken) => CSharpSyntaxTree.ParseText(code, s_parse, cancellationToken: cancellationToken);

    private static CompilationUnitSyntax Root(SyntaxTree tree, CancellationToken cancellationToken) => (CompilationUnitSyntax)tree.GetRoot(cancellationToken);

    private static CSharpCompilation Compile(string ambient, SyntaxTree tree, string declared, IReadOnlyList<MetadataReference> references, CancellationToken cancellationToken)
    {
        // A sample of declarations alone is a file of the reader's project, not its Program.cs.
        OutputKind kind = Root(tree, cancellationToken).Members.OfType<GlobalStatementSyntax>().Any() ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary;
        return CSharpCompilation.Create(
            "DocumentSample",
            [Parse(ambient, cancellationToken), Parse(declared, cancellationToken), tree],
            references,
            new CSharpCompilationOptions(kind, nullableContextOptions: NullableContextOptions.Enable));
    }

    // The types the earlier samples declare, as one more file of the project: the newest of each name, less the ones this sample declares itself.
    private static string Declared(Dictionary<string, (string Usings, string Declaration)> types, SyntaxTree tree, CancellationToken cancellationToken)
    {
        HashSet<string> own = [.. Root(tree, cancellationToken).DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Select(type => type.Identifier.ValueText)];
        var kept = types.Where(type => !own.Contains(type.Key)).Select(type => type.Value).ToList();
        return string.Concat(kept.SelectMany(type => type.Usings.Split('\n', StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.Ordinal).Select(line => line + "\n"))
            + string.Concat(kept.Select(type => type.Declaration + "\n"));
    }

    private static void Remember(Dictionary<string, (string Usings, string Declaration)> types, SyntaxTree tree, CancellationToken cancellationToken)
    {
        CompilationUnitSyntax root = Root(tree, cancellationToken);
        string usings = string.Concat(root.Usings.Select(directive => directive.WithoutTrivia().ToString() + "\n"));
        foreach (BaseTypeDeclarationSyntax type in root.Members.OfType<BaseTypeDeclarationSyntax>())
            types[type.Identifier.ValueText] = (usings, type.ToString());
    }

    /// <summary>What a fragment continues: the using lines and the top-level variables of the programs before it.</summary>
    private sealed record Continued(IReadOnlyList<string> Usings, IReadOnlyDictionary<string, string> Variables, string Implicit)
    {
        public static Continued Of(string code, IReadOnlyList<MetadataReference> references, CancellationToken cancellationToken)
        {
            SyntaxTree tree = Parse(code, cancellationToken);
            return new Continued([], new Dictionary<string, string>(StringComparer.Ordinal), DocumentSamples.Usings(code))
                .With(code, Compile(DocumentSamples.Usings(code), tree, string.Empty, references, cancellationToken), tree, cancellationToken);
        }

        public Continued With(string code, CSharpCompilation compilation, SyntaxTree tree, CancellationToken cancellationToken)
        {
            CompilationUnitSyntax root = Root(tree, cancellationToken);
            SemanticModel model = compilation.GetSemanticModel(tree);
            Dictionary<string, string> variables = new(Variables, StringComparer.Ordinal);
            IEnumerable<VariableDeclaratorSyntax> declared = root.Members.OfType<GlobalStatementSyntax>()
                .Select(statement => statement.Statement).OfType<LocalDeclarationStatementSyntax>()
                .SelectMany(declaration => declaration.Declaration.Variables);
            foreach (VariableDeclaratorSyntax variable in declared)
            {
                if (model.GetDeclaredSymbol(variable, cancellationToken) is ILocalSymbol { Type: { TypeKind: not TypeKind.Error, IsAnonymousType: false } type } local)
                    variables[local.Name] = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
                        SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier));
            }

            // A web program's fragments are in a web project.
            string @implicit = Implicit.Length >= DocumentSamples.Usings(code).Length ? Implicit : DocumentSamples.Usings(code);
            return new Continued([.. Usings.Concat(root.Usings.Select(directive => directive.WithoutTrivia().ToString())).Distinct(StringComparer.Ordinal)], variables, @implicit);
        }

        // The variables as static members, which a fragment's own declaration of the same name hides.
        public string Text
        {
            get
            {
                var text = new StringBuilder(Implicit);
                foreach (string directive in Usings) text.Append("global ").Append(directive).Append('\n');
                text.Append("global using static SampleContext;\ninternal static class SampleContext\n{\n");
                foreach ((string name, string type) in Variables) text.Append(CultureInfo.InvariantCulture, $"    public static {type} {name} => throw null!;\n");
                return text.Append("}\n").ToString();
            }
        }
    }

    private static IEnumerable<Diagnostic> Judge(CSharpCompilation compilation, SyntaxTree tree, bool lenient, CancellationToken cancellationToken)
    {
        List<Diagnostic> errors = [.. compilation.GetDiagnostics(cancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Location.SourceTree == tree)];
        if (!lenient) return errors;
        SyntaxNode root = tree.GetRoot(cancellationToken);

        // A camel-case name the sample doesn't declare is a value of the reader's own (`token`, `hostIds`,
        // `cancellationToken`). It has no type, so nothing the compiler says of the statement that uses it can be judged,
        // nor of a statement that uses a variable such a statement declares.
        List<Diagnostic> assumed = [.. errors.Where(IsTheReadersOwn)];
        HashSet<int> unjudged = [.. assumed.SelectMany(error => Lines(Statement(root, error.Location.SourceSpan)))];
        HashSet<string> untyped = [.. root.DescendantNodes().Where(node => node is VariableDeclaratorSyntax or SingleVariableDesignationSyntax or ForEachStatementSyntax)
            .Where(node => assumed.Any(error => Declaring(node).Span.Contains(error.Location.SourceSpan)))
            .Select(node => node switch
            {
                VariableDeclaratorSyntax variable => variable.Identifier.ValueText,
                SingleVariableDesignationSyntax designation => designation.Identifier.ValueText,
                _ => ((ForEachStatementSyntax)node).Identifier.ValueText,
            })];
        unjudged.UnionWith(root.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(name => untyped.Contains(name.Identifier.ValueText))
            .SelectMany(name => Lines(Statement(root, name.Span))));
        // What such a statement can still be judged on: a type or a namespace it names that isn't there, which no value's
        // type decides (a `using` line left out, a renamed type).
        return errors.Where(error => !assumed.Contains(error)
            && (error.Id is "CS0246" or "CS0103" or "CS0234" || !unjudged.Contains(error.Location.GetLineSpan().StartLinePosition.Line)));
    }

    private static bool IsTheReadersOwn(Diagnostic error)
        => error.Id is "CS0103" or "CS0246" && error.Location.SourceTree is { } tree
            && tree.GetText().ToString(error.Location.SourceSpan) is { Length: > 0 } name
            && (s_theReadersOwnTypes.Contains(name) || (error.Id == "CS0103" && (char.IsLower(name[0]) || name[0] == '_')));

    // The whole of what a declaration's value can leave untyped: a foreach's variable takes its type from the collection.
    private static SyntaxNode Declaring(SyntaxNode node)
        => node is SingleVariableDesignationSyntax ? node.FirstAncestorOrSelf<StatementSyntax>() ?? node : node;

    private static SyntaxNode Statement(SyntaxNode root, Microsoft.CodeAnalysis.Text.TextSpan span)
    {
        SyntaxNode node = root.FindNode(span);
        // The smallest statement or member: an error in a lambda's body is judged by that statement, not the call around it.
        return node.AncestorsAndSelf().FirstOrDefault(ancestor => ancestor is StatementSyntax and not BlockSyntax or MemberDeclarationSyntax and not GlobalStatementSyntax) ?? node;
    }

    private static IEnumerable<int> Lines(SyntaxNode node)
    {
        FileLinePositionSpan span = node.GetLocation().GetLineSpan();
        // A statement that holds a block (a foreach, an if) is judged by its head: the block's statements stand on their own.
        int last = node.ChildNodes().OfType<BlockSyntax>().FirstOrDefault() is { } block
            ? block.GetLocation().GetLineSpan().StartLinePosition.Line
            : span.EndLinePosition.Line;
        return Enumerable.Range(span.StartLinePosition.Line, Math.Max(last, span.StartLinePosition.Line) - span.StartLinePosition.Line + 1);
    }

    private static string Describe(DocumentSample sample, Diagnostic error)
        => string.Create(CultureInfo.InvariantCulture, $"{sample.Line + error.Location.GetLineSpan().StartLinePosition.Line}: {error.Id} {error.GetMessage(CultureInfo.InvariantCulture)}");

    [GeneratedRegex(@"The sections up to \[(?<title>[^\]]+)\]\(#[^)]+\) each add to it")]
    private static partial Regex AddedTo();

    [GeneratedRegex(@"^\*\*Exercise (?<number>\d+\.\d+)", RegexOptions.Multiline)]
    private static partial Regex ExerciseHeading();

    [GeneratedRegex(@"```csharp\r?\n(?<code>.*?)```", RegexOptions.Singleline)]
    private static partial Regex CSharpFence();
}
