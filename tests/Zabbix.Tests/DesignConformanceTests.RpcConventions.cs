// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Tests.Conformance;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Community.Zabbix.Tests;

/// <summary>
/// The OpenTelemetry RPC and JSON-RPC names are written once, in <c>ZabbixRpcConventions</c>, so a later version of the
/// conventions is one class to change (ADR 0024 §4).
/// </summary>
public sealed partial class DesignConformanceTests
{
    private const string RpcConventionsFile = "ZabbixRpcConventions.cs";

    /// <summary>
    /// No library or module source outside the constants class holds a string literal that starts with <c>rpc.</c> or
    /// <c>jsonrpc.</c>. It reads the sources, not the IL, because a constant is copied into the IL of every reader.
    /// </summary>
    [Fact]
    public void No_rpc_or_jsonrpc_name_is_written_outside_the_conventions_class()
        => AssertNone(RpcNameLiterals(Sources.Library.Concat(Sources.Modules)));

    [Fact]
    public void The_rpc_name_rule_finds_a_literal_and_leaves_the_conventions_class_alone()
    {
        SyntaxTree outside = Sources.ParseText("class A { string M() => \"rpc.method\"; string N() => \"jsonrpc.request.id\"; string O() => \"jsonrpc\"; }", "A.cs");
        SyntaxTree inside = Sources.ParseText("class B { const string M = \"rpc.method\"; }", RpcConventionsFile);
        Assert.Equal(["A.cs:1 \"rpc.method\"", "A.cs:1 \"jsonrpc.request.id\""], RpcNameLiterals([outside, inside]));
    }

    internal static List<string> RpcNameLiterals(IEnumerable<SyntaxTree> trees)
        => [.. trees
            .Where(tree => Path.GetFileName(tree.FilePath) != RpcConventionsFile)
            .SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<LiteralExpressionSyntax>())
            .Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression)
                && (literal.Token.ValueText.StartsWith("rpc.", StringComparison.Ordinal) || literal.Token.ValueText.StartsWith("jsonrpc.", StringComparison.Ordinal)))
            .Select(literal => $"{Path.GetFileName(literal.SyntaxTree.FilePath)}:{literal.GetLocation().GetLineSpan().StartLinePosition.Line + 1} \"{literal.Token.ValueText}\"")];
}
