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
/// Reports a query's tag conditions that compile but that one Zabbix get can't send (ZBX2004): the shapes
/// <c>Where</c> refuses at run time with an <c>ArgumentException</c> (docs/adr/0032-typed-linq-query.md, section 5), found
/// where they are written.
/// </summary>
/// <remarks>
/// <para>
/// The analyzer follows the same rules the query's own lowering does (<c>ZabbixTagGroup.Join</c> in
/// Community.Zabbix.Abstractions), over one expression: the tag conditions joined by <c>&amp;&amp;</c> and <c>||</c>, with
/// any other condition ANDed between them. A tag's name is compared only when it is a constant, and a condition whose
/// shape depends on a run-time value (a <c>Contains</c> of a text that may be empty, which Zabbix reads as "exists")
/// counts as whichever shape sends, so a report is always a query that throws.
/// </para>
/// <para>
/// What it doesn't follow stays a run-time refusal: a condition held in a variable or returned by a method, and
/// conditions of separate <c>Where</c> calls on one query, which are ANDed too.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ZabbixQueryAnalyzer : DiagnosticAnalyzer
{
    private const string Help = "https://github.com/schroeder247/community-zabbix/blob/main/docs/analyzer-diagnostics.md#";

    internal static readonly DiagnosticDescriptor s_unsendableTagCondition = new(
        "ZBX2004", "A query's tag conditions can't be sent in one Zabbix get",
        "{0}", "Usage", DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "Zabbix's tag filter has one evaluation type for the whole get: tags ANDed with each other, one tag's conditions ORed, or everything ORed. A condition outside those shapes compiles, and Where throws ArgumentException when it runs. Write a shape the message names, or read with the wider condition and filter the records in .NET.",
        Help + "zbx2004");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [s_unsendableTagCondition];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        if (context is null) throw new System.ArgumentNullException(nameof(context));
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            INamedTypeSymbol? condition = start.Compilation.GetTypeByMetadataName("Community.Zabbix.ZabbixCondition`1");
            INamedTypeSymbol? tagCondition = start.Compilation.GetTypeByMetadataName("Community.Zabbix.ZabbixTagCondition`1");
            INamedTypeSymbol? tagMatch = start.Compilation.GetTypeByMetadataName("Community.Zabbix.ZabbixTagMatch`1");
            INamedTypeSymbol? tagsField = start.Compilation.GetTypeByMetadataName("Community.Zabbix.ZabbixTagsField`1");
            if (condition is null || tagCondition is null || tagMatch is null || tagsField is null) return;
            var check = new Check(condition, tagCondition, tagMatch, tagsField);
            start.RegisterOperationAction(check.Analyze, OperationKind.Binary);
        });
    }

    // What one condition does to a tag, as the lowering numbers it; the two last are a Contains or DoesNotContain of a
    // text that isn't a constant, which Zabbix reads as Exists or DoesNotExist when the text is empty.
    private enum Operation
    {
        Equal,
        NotEqual,
        Like,
        NotLike,
        Exists,
        NotExists,
    }

    // How a filter's conditions are joined: one condition or one tag's ORed; ORed across tags (evaltype Or); ANDed
    // (evaltype And/Or); or ORed over tags whose names aren't constants, which is the first or the second.
    private enum Glue
    {
        None,
        Any,
        All,
        NoneOrAny,
    }

    // One condition: the tag's name, null when it isn't a constant, and what the condition does.
    private readonly struct Term(string? tag, Operation operation)
    {
        public string? Tag { get; } = tag;

        public Operation Operation { get; } = operation;

        public bool Negative => Operation is Operation.NotEqual or Operation.NotLike or Operation.NotExists;
    }

    // One tag filter of the get: the conditions on it and how they are joined.
    private sealed class Group(ImmutableArray<Term> items, Glue glue)
    {
        public ImmutableArray<Term> Items { get; } = items;

        public Glue Glue { get; } = glue;
    }

    private sealed class Check(INamedTypeSymbol condition, INamedTypeSymbol tagCondition, INamedTypeSymbol tagMatch, INamedTypeSymbol tagsField)
    {
        public void Analyze(OperationAnalysisContext context)
        {
            var binary = (IBinaryOperation)context.Operation;
            if (!Joins(binary, out _)) return;
            // the whole expression is read once, from its outermost join
            IOperation? parent = binary.Parent;
            while (parent is IConversionOperation or IParenthesizedOperation) parent = parent.Parent;
            if (parent is IBinaryOperation outer && Joins(outer, out _)) return;

            string? refusal = null;
            IOperation? at = null;
            Evaluate(binary, ref refusal, ref at);
            if (refusal is not null && at is not null)
                context.ReportDiagnostic(Diagnostic.Create(s_unsendableTagCondition, at.Syntax.GetLocation(), refusal));
        }

        // Whether the operation is a join the lowering runs: '&&' or '||' of two tag conditions, or the '&&' of any two
        // conditions, which ANDs the tag filters each side holds.
        private bool Joins(IBinaryOperation binary, out bool tags)
        {
            tags = false;
            if (binary.OperatorMethod is not { ContainingType: { } declaring } method) return false;
            if (binary.OperatorKind is not (BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr or BinaryOperatorKind.And or BinaryOperatorKind.Or)) return false;
            if (SymbolEqualityComparer.Default.Equals(declaring.OriginalDefinition, tagCondition))
            {
                tags = true;
                return true;
            }
            return SymbolEqualityComparer.Default.Equals(declaring.OriginalDefinition, condition) && method.Name == "op_BitwiseAnd";
        }

        // The tag filters the expression holds, by the Where view's property that names each (Tags, InheritedTags), or
        // null when it can't be told: a condition from a variable or a call, or a join already reported.
        private Dictionary<ISymbol, Group>? Evaluate(IOperation operation, ref string? refusal, ref IOperation? at)
        {
            while (operation is IConversionOperation { IsImplicit: true } conversion) operation = conversion.Operand;
            while (operation is IParenthesizedOperation parenthesized) operation = parenthesized.Operand;

            if (operation is IBinaryOperation binary && Joins(binary, out bool tags))
            {
                Dictionary<ISymbol, Group>? left = Evaluate(binary.LeftOperand, ref refusal, ref at);
                Dictionary<ISymbol, Group>? right = Evaluate(binary.RightOperand, ref refusal, ref at);
                if (left is null || right is null) return null;
                bool any = binary.OperatorKind is BinaryOperatorKind.ConditionalOr or BinaryOperatorKind.Or;
                Dictionary<ISymbol, Group>? joined;
                string? reason;
                if (tags && left.Count == 1 && right.Count == 1 && SymbolEqualityComparer.Default.Equals(left.Keys.First(), right.Keys.First()))
                {
                    Group? group = Join(left.Values.First(), right.Values.First(), any, out reason);
                    joined = group is null ? null : new Dictionary<ISymbol, Group>(SymbolEqualityComparer.Default) { [left.Keys.First()] = group };
                }
                else if (any)
                {
                    joined = null;
                    reason = "'" + string.Join("' and '", left.Keys.Concat(right.Keys).Select(static key => key.Name).Distinct()) + "' are separate tag filters, which Zabbix ANDs: they can't be joined with '||'";
                }
                else
                {
                    joined = And(left, right, out reason);
                }
                if (joined is null && refusal is null)
                {
                    refusal = reason;
                    at = binary;
                }
                return joined;
            }

            if (Leaf(operation, out string? empty) is { } leaf)
            {
                if (empty is not null && refusal is null)
                {
                    refusal = empty;
                    at = operation;
                }
                return new Dictionary<ISymbol, Group>(SymbolEqualityComparer.Default) { [leaf.Filter] = new Group([leaf.Term], Glue.None) };
            }

            // a filter or a search holds no tag condition; anything else typed as a condition may
            return operation.Type is INamedTypeSymbol type
                && !SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, condition)
                && !SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, tagCondition)
                && Derives(type)
                ? new Dictionary<ISymbol, Group>(SymbolEqualityComparer.Default)
                : null;
        }

        private bool Derives(INamedTypeSymbol type)
        {
            for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
                if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, condition)) return true;
            return false;
        }

        // One tag condition written in place: view.Tags["name"] == value, or a method of the tag.
        // A Contains or DoesNotContain of a constant "" is refused where it is written, whatever it is joined to: empty says why.
        private (ISymbol Filter, Term Term)? Leaf(IOperation operation, out string? empty)
        {
            empty = null;
            IOperation? match;
            Operation made;
            if (operation is IBinaryOperation { OperatorMethod: { ContainingType: { } declaring } compare } comparison
                && SymbolEqualityComparer.Default.Equals(declaring.OriginalDefinition, tagMatch))
            {
                match = comparison.LeftOperand;
                if (compare.Name == "op_Equality") made = Operation.Equal;
                else if (compare.Name == "op_Inequality") made = Operation.NotEqual;
                else return null;
            }
            else if (operation is IInvocationOperation { Instance: { } instance, TargetMethod: { ContainingType: { } owner } called } call
                && SymbolEqualityComparer.Default.Equals(owner.OriginalDefinition, tagMatch))
            {
                match = instance;
                // An empty text throws when the condition is made (Zabbix would read it as Exists); only a constant is known here.
                bool blank = call.Arguments.Length == 1 && call.Arguments[0].Value.ConstantValue is { HasValue: true, Value: string { Length: 0 } };
                switch (called.Name)
                {
                    case "Equal": made = Operation.Equal; break;
                    case "NotEqual": made = Operation.NotEqual; break;
                    case "Exists": made = Operation.Exists; break;
                    case "DoesNotExist": made = Operation.NotExists; break;
                    case "Contains":
                        made = Operation.Like;
                        if (blank) empty = "Contains(\"\") is what Zabbix reads as Exists(): write Exists()";
                        break;
                    case "DoesNotContain":
                        made = Operation.NotLike;
                        if (blank) empty = "DoesNotContain(\"\") is what Zabbix reads as DoesNotExist(): write DoesNotExist()";
                        break;
                    default: return null;
                }
            }
            else
            {
                return null;
            }

            while (match is IConversionOperation { IsImplicit: true } converted) match = converted.Operand;
            if (match is not IPropertyReferenceOperation { Property: { IsIndexer: true, ContainingType: { } indexed }, Instance: { } field, Arguments: { Length: 1 } arguments }
                || !SymbolEqualityComparer.Default.Equals(indexed.OriginalDefinition, tagsField)
                || field is not IPropertyReferenceOperation { Property: { } filter })
            {
                return null;
            }
            string? tag = arguments[0].Value.ConstantValue is { HasValue: true, Value: string name } ? name : null;
            return (filter.OriginalDefinition, new Term(tag, made));
        }

        // ZabbixConditionState.And over the tag filters: each filter both sides hold is ANDed.
        private static Dictionary<ISymbol, Group>? And(Dictionary<ISymbol, Group> left, Dictionary<ISymbol, Group> right, out string? reason)
        {
            reason = null;
            var joined = new Dictionary<ISymbol, Group>(left, SymbolEqualityComparer.Default);
            foreach (KeyValuePair<ISymbol, Group> pair in right)
            {
                if (!joined.TryGetValue(pair.Key, out Group? had))
                {
                    joined[pair.Key] = pair.Value;
                    continue;
                }
                if (Join(had, pair.Value, any: false, out reason) is not { } group) return null;
                joined[pair.Key] = group;
            }
            return joined;
        }

        // ZabbixTagGroup.Join: the group two groups of one filter make, or null and why Zabbix can't take it. A refusal
        // is given only when it holds whatever the values that aren't constants turn out to be.
        private static Group? Join(Group left, Group right, bool any, out string? reason)
        {
            reason = null;
            ImmutableArray<Term> items = left.Items.AddRange(right.Items);
            foreach (Term exists in items)
            {
                if (exists.Operation != Operation.Exists || exists.Tag is null) continue;
                foreach (Term other in items)
                {
                    if (other.Tag == exists.Tag && other.Operation is not Operation.Exists)
                    {
                        reason = "Zabbix lets Exists() override every other condition on the same tag ('" + exists.Tag + "'): drop one of them";
                        return null;
                    }
                }
            }
            if (any)
            {
                if (items.Any(static item => item.Negative) || left.Glue == Glue.All || right.Glue == Glue.All)
                {
                    reason = "Zabbix's tag filter ORs only what a tag has or matches: '||' with '!=', DoesNotContain, DoesNotExist or an '&&' inside can't be sent";
                    return null;
                }
                bool named = items.All(static item => item.Tag is not null);
                bool oneTag = items.Select(static item => item.Tag).Distinct(System.StringComparer.Ordinal).Count() == 1;
                return new Group(items, !named ? Glue.NoneOrAny : oneTag ? Glue.None : Glue.Any);
            }
            if (left.Glue == Glue.Any || right.Glue == Glue.Any)
            {
                reason = "Zabbix's tag filter is And/Or or Or for the whole get: '(a || b) && c' over different tags can't be sent";
                return null;
            }
            foreach (string? tag in left.Items.Select(static item => item.Tag).Intersect(right.Items.Select(static item => item.Tag), System.StringComparer.Ordinal))
            {
                if (tag is null) continue;
                bool positive = items.Any(item => item.Tag == tag && !item.Negative);
                bool mixedAbsence = items.Any(item => item.Tag == tag && item.Operation == Operation.NotExists)
                    && items.Any(item => item.Tag == tag && item.Operation is not Operation.NotExists);
                if (positive || mixedAbsence)
                {
                    reason = "Zabbix ORs what one tag has or matches: '" + tag + "' can't be ANDed with itself, except '!=' and DoesNotContain with each other";
                    return null;
                }
            }
            return new Group(items, Glue.All);
        }
    }
}
