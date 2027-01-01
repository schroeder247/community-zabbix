// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Community.Zabbix.Analyzers;

/// <summary>
/// Reports a call that a lambda given to <c>ZabbixBatch.Add</c> makes on something else than the client the lambda is given
/// (ZBX2005): it compiles, and is sent at once on its own instead of with the batch.
/// </summary>
/// <remarks>
/// A call counts when it returns a task and its receiver starts at a <c>ZabbixClient</c> from outside the lambda, or, in a
/// lambda that never uses its client, at any other object of the SDK (a service or a node kept in a variable). A call a
/// method of the program's own makes isn't followed.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ZabbixBatchAnalyzer : DiagnosticAnalyzer
{
    private const string Help = "https://github.com/schroeder247/community-zabbix/blob/main/docs/analyzer-diagnostics.md#";

    internal static readonly DiagnosticDescriptor s_callOutsideBatch = new(
        "ZBX2005", "A call added to a batch is made on another client",
        "'{0}' isn't the client the batch gives this lambda, so the call is sent on its own, at once: make it on the lambda's parameter", "Usage", DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "ZabbixBatch.Add gives its lambda a client that holds each request for the batch. A call made on another client, such as the one the batch was created from, compiles and is sent at once in a request of its own. Make the call on the lambda's parameter: batch.Add(z => z.Hosts.ListAsync()).",
        Help + "zbx2005");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [s_callOutsideBatch];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        if (context is null) throw new System.ArgumentNullException(nameof(context));
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            INamedTypeSymbol? batch = start.Compilation.GetTypeByMetadataName("Community.Zabbix.ZabbixBatch");
            INamedTypeSymbol? client = start.Compilation.GetTypeByMetadataName("Community.Zabbix.ZabbixClient");
            if (batch is null || client is null) return;
            start.RegisterOperationAction(operation => Analyze(operation, batch, client), OperationKind.Invocation);
        });
    }

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol batch, INamedTypeSymbol client)
    {
        var add = (IInvocationOperation)context.Operation;
        if (add.TargetMethod.Name != "Add" || !Derives(add.TargetMethod.ContainingType, batch) || add.Arguments.Length != 1) return;
        IOperation argument = add.Arguments[0].Value;
        while (argument is IConversionOperation conversion) argument = conversion.Operand;
        if (argument is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda } || lambda.Symbol.Parameters.Length != 1) return;

        IParameterSymbol given = lambda.Symbol.Parameters[0];
        bool used = lambda.Body.Descendants().Any(operation => operation is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, given));
        foreach (IInvocationOperation call in lambda.Body.Descendants().OfType<IInvocationOperation>())
        {
            if (!ReturnsTask(call.TargetMethod)) continue;
            IOperation? root = Receiver(call);
            while (root is not null && !IsClient(root.Type, client) && Receiver(root) is { } next) root = next;
            // what the lambda declares itself may be the batch's client under another name
            if (root is null || Origin(root) is not { } origin || SymbolEqualityComparer.Default.Equals(origin, given) || DeclaredIn(origin, lambda)) continue;
            if (IsClient(root.Type, client) || (!used && InSdk(root.Type, client)))
                context.ReportDiagnostic(Diagnostic.Create(s_callOutsideBatch, root.Syntax.GetLocation(), root.Syntax.ToString()));
        }
    }

    // What a member is read from or called on; an extension method's receiver is its first argument.
    private static IOperation? Receiver(IOperation operation)
    {
        IOperation? receiver = operation switch
        {
            IInvocationOperation { Instance: { } instance } => instance,
            IInvocationOperation { TargetMethod.IsExtensionMethod: true, Arguments.Length: > 0 } extension => extension.Arguments[0].Value,
            IMemberReferenceOperation { Instance: { } instance } => instance,
            _ => null,
        };
        while (receiver is IConversionOperation or IParenthesizedOperation)
            receiver = receiver is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)receiver).Operand;
        return receiver is IInstanceReferenceOperation ? null : receiver;
    }

    private static ISymbol? Origin(IOperation operation) => operation switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        IFieldReferenceOperation field => field.Field,
        IPropertyReferenceOperation property => property.Property,
        _ => null,
    };

    private static bool DeclaredIn(ISymbol symbol, IAnonymousFunctionOperation lambda)
        => symbol is ILocalSymbol or IParameterSymbol
            && symbol.DeclaringSyntaxReferences.Any(declared => declared.SyntaxTree == lambda.Syntax.SyntaxTree && lambda.Syntax.Span.Contains(declared.Span));

    private static bool ReturnsTask(IMethodSymbol method)
        => method.ReturnType is INamedTypeSymbol { Name: "Task" or "ValueTask", ContainingNamespace: { Name: "Tasks", ContainingNamespace.Name: "Threading" } };

    private static bool IsClient(ITypeSymbol? type, INamedTypeSymbol client) => type is not null && Derives(type, client);

    private static bool InSdk(ITypeSymbol? type, INamedTypeSymbol client)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
            if (SymbolEqualityComparer.Default.Equals(current.ContainingNamespace, client.ContainingNamespace)) return true;
        return false;
    }

    private static bool Derives(ITypeSymbol type, INamedTypeSymbol from)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, from)) return true;
        return false;
    }
}
