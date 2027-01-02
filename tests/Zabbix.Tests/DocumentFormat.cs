// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Community.Zabbix.Tests;

/// <summary>
/// How a C# sample in the documentation is laid out: Microsoft's C# coding conventions (Learn, "Common C# code
/// conventions", Layout and Style), as CONTRIBUTING.md states them. <c>dotnet format</c> doesn't read a page's samples, and
/// wouldn't break a long line if it did.
/// <list type="bullet">
/// <item>A line has at most <see cref="Width"/> characters, so it is read without scrolling. A text that is longer stands on
/// a line of its own.</item>
/// <item>A line has one statement, and a brace that opens a block that isn't empty has a line of its own, as has the one that closes it.</item>
/// <item>A chain of calls is on one line, or has each call after the first on its own, and so are a list of arguments and
/// an initializer.</item>
/// </list>
/// </summary>
internal static class DocumentFormat
{
    /// <summary>The characters a line of a sample has room for.</summary>
    public const int Width = 100;

    // The feature is what lets a program of one file, which "dotnet run" takes, name its packages with "#:".
    private static readonly CSharpParseOptions s_program = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview)
        .WithFeatures([new("FileBasedProgram", "true")]);

    // A sample may show a member on its own, which only a script allows outside a type.
    private static readonly CSharpParseOptions s_members = s_program.WithKind(SourceCodeKind.Script);

    /// <summary>What is wrong with a sample's layout, each as <c>line: what</c>.</summary>
    /// <param name="code">The sample.</param>
    /// <param name="first">The line of the page the sample starts at.</param>
    /// <param name="cancellationToken">The test's.</param>
    public static IReadOnlyList<string> Problems(string code, int first, CancellationToken cancellationToken)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(code, s_program, cancellationToken: cancellationToken);
        if (HasErrors(tree, cancellationToken)) tree = CSharpSyntaxTree.ParseText(code, s_members, cancellationToken: cancellationToken);
        var layout = new Layout(tree, cancellationToken);
        IEnumerable<(int Line, string Problem)> problems = layout.LongLines();
        // A part of a program, which begins or ends inside a block, and a sketch with an ellipsis in it, have lines but no shape.
        if (!HasErrors(tree, cancellationToken)) problems = problems.Concat(layout.Shapes());
        return [.. problems.Distinct().OrderBy(problem => problem.Line)
            .Select(problem => string.Create(CultureInfo.InvariantCulture, $"{first + problem.Line}: {problem.Problem}"))];
    }

    private static bool HasErrors(SyntaxTree tree, CancellationToken cancellationToken)
        => tree.GetDiagnostics(cancellationToken).Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    private sealed class Layout(SyntaxTree tree, CancellationToken cancellationToken)
    {
        private readonly SourceText _text = tree.GetText(cancellationToken);
        private readonly SyntaxNode _root = tree.GetRoot(cancellationToken);

        public IEnumerable<(int Line, string Problem)> LongLines()
            => _text.Lines.Where(line => line.Span.Length > Width && !IsText(line))
                .Select(line => (line.LineNumber, string.Create(CultureInfo.InvariantCulture, $"{line.Span.Length} characters, more than {Width}")));

        public IEnumerable<(int Line, string Problem)> Shapes()
            => _root.DescendantNodes(node => node is not InterpolatedStringExpressionSyntax).SelectMany(node => Shape(node).Select(problem => (Line(node.SpanStart), problem)));

        private IEnumerable<string> Shape(SyntaxNode node)
        {
            if (node is StatementSyntax { Parent: BlockSyntax or GlobalStatementSyntax or SwitchSectionSyntax } or MemberDeclarationSyntax and not GlobalStatementSyntax
                && !StartsLine(node.GetFirstToken()) && node.Parent is not EnumDeclarationSyntax)
                yield return "a statement or a member shares its line";
            if (Body(node) is { } body)
            {
                if (body is not BlockSyntax && !StartsLine(body.GetFirstToken())) yield return "what a statement runs shares its line";
                if (body is not BlockSyntax && Line(node.SpanStart) != Line(body.GetFirstToken().GetPreviousToken().SpanStart))
                    yield return "a statement whose head has several lines runs something without braces";
            }

            if (Braces(node) is var (open, close) && (Line(open.SpanStart) != Line(close.SpanStart) || IsExpanded(node)) && !(StartsLine(open) && StartsLine(close)))
                yield return "a brace shares its line";
            if (Calls(node) is { Count: > 1 } calls && calls.Exists(StartsLine) && !calls.TrueForAll(StartsLine))
                yield return "some of a chain's calls have a line each, and some share one";
            if (Arguments(node) is { Count: > 1 } arguments && arguments.Any(argument => StartsLine(argument.GetFirstToken())) && !arguments.All(argument => StartsLine(argument.GetFirstToken())))
                yield return "some of a list's arguments have a line each, and some share one";
        }

        private int Line(int position) => _text.Lines.GetLineFromPosition(position).LineNumber;

        private bool StartsLine(SyntaxToken token)
            => string.IsNullOrWhiteSpace(_text.ToString(TextSpan.FromBounds(_text.Lines.GetLineFromPosition(token.SpanStart).Start, token.SpanStart)));

        // A line that is a text, or is inside one: there is nowhere to break it. And a comment that is an address.
        private bool IsText(TextLine line)
        {
            string content = line.ToString();
            int start = line.Start + content.Length - content.TrimStart().Length;
            SyntaxToken token = _root.FindToken(start);
            return content.Contains("://", StringComparison.Ordinal) && content.TrimStart().StartsWith("//", StringComparison.Ordinal)
                || (token.Span.Contains(start) && token.Parent?.AncestorsAndSelf().Any(node => node is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax) == true)
                || token.Parent is ReturnStatementSyntax { Expression: LiteralExpressionSyntax or InterpolatedStringExpressionSyntax }
                // ": text" and "? text", a conditional's half
                || (token.Parent is ConditionalExpressionSyntax && token.GetNextToken().Parent is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax);
        }

        private static StatementSyntax? Body(SyntaxNode node)
            => node switch
            {
                IfStatementSyntax statement => statement.Statement,
                ElseClauseSyntax { Statement: not IfStatementSyntax } clause => clause.Statement,
                CommonForEachStatementSyntax statement => statement.Statement,
                ForStatementSyntax statement => statement.Statement,
                WhileStatementSyntax statement => statement.Statement,
                UsingStatementSyntax { Statement: not UsingStatementSyntax } statement => statement.Statement,
                _ => null,
            };

        private static (SyntaxToken Open, SyntaxToken Close)? Braces(SyntaxNode node)
            => node switch
            {
                BlockSyntax block => (block.OpenBraceToken, block.CloseBraceToken),
                BaseTypeDeclarationSyntax { OpenBraceToken.RawKind: not 0 } type => (type.OpenBraceToken, type.CloseBraceToken),
                InitializerExpressionSyntax initializer => (initializer.OpenBraceToken, initializer.CloseBraceToken),
                SwitchExpressionSyntax expression => (expression.OpenBraceToken, expression.CloseBraceToken),
                _ => null,
            };

        // What takes several lines however short it is.
        private static bool IsExpanded(SyntaxNode node)
            => node is BlockSyntax { Statements.Count: > 0 } or TypeDeclarationSyntax { Members.Count: > 0 }
                || (node is InitializerExpressionSyntax { Expressions.Count: > 2 } && node.IsKind(SyntaxKind.ObjectInitializerExpression));

        // The dot before each call of a chain but the first, outermost call only.
        private static List<SyntaxToken> Calls(SyntaxNode node)
        {
            List<SyntaxToken> dots = [];
            if (node is not InvocationExpressionSyntax || node.Parent is MemberAccessExpressionSyntax) return dots;
            SyntaxToken dot = default;
            for (SyntaxNode? next = node; next is not null; next = Inner(next))
            {
                if (next is MemberAccessExpressionSyntax access) dot = access.OperatorToken;
                else if (next is InvocationExpressionSyntax && dot != default)
                {
                    dots.Add(dot);
                    dot = default;
                }
            }

            return dots;
        }

        private static ExpressionSyntax? Inner(SyntaxNode node)
            => node switch
            {
                MemberAccessExpressionSyntax access => access.Expression,
                InvocationExpressionSyntax call => call.Expression,
                ElementAccessExpressionSyntax element => element.Expression,
                PostfixUnaryExpressionSyntax postfix => postfix.Operand,
                _ => null,
            };

        private static IReadOnlyList<SyntaxNode>? Arguments(SyntaxNode node)
            => node switch
            {
                BaseArgumentListSyntax list => list.Arguments,
                AttributeArgumentListSyntax list => list.Arguments,
                ParameterListSyntax list => list.Parameters,
                _ => null,
            };
    }
}
