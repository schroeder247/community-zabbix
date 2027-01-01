// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>
/// One <c>[Parameter(...)]</c> attribute on a property: the set it declares the parameter in (<see cref="string.Empty"/>
/// for every set), how the parameter binds there, and whether it says <c>DontShow</c>.
/// </summary>
internal sealed record ParameterUse(string Set, bool Mandatory, int? Position, bool ValueFromPipeline, bool ValueFromPipelineByPropertyName, bool DontShow = false);

/// <summary>One documented cmdlet parameter, as read from its <c>[Parameter]</c> attributes and doc comment.</summary>
internal sealed record ParameterDoc
{
    /// <summary>The property name (the parameter name PowerShell binds by).</summary>
    public required string Name { get; init; }

    /// <summary>The property's declared type, as written in source (e.g. <c>string[]?</c>, <c>SecureString?</c>).</summary>
    public required string TypeText { get; init; }

    /// <summary>The stripped-to-plain-text doc comment on the property.</summary>
    public required string Description { get; init; }

    /// <summary>True if any <c>[Parameter]</c> occurrence on this property carries <c>Mandatory = true</c>.</summary>
    public bool Mandatory { get; init; }

    /// <summary>The <c>ParameterSetName</c> text on this property's <c>[Parameter]</c> attribute, or <see cref="string.Empty"/>
    /// when the attribute gives none (meaning: valid in every parameter set, never mutually exclusive with another parameter).</summary>
    public string ParameterSet { get; init; } = string.Empty;

    /// <summary>Aliases declared on the property via <c>[Alias(...)]</c>.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>True for a <c>SwitchParameter</c>-typed property (no value in example code, just the flag).</summary>
    public bool IsSwitch => TypeText.Contains("SwitchParameter", StringComparison.Ordinal);

    /// <summary>Every <c>[Parameter(...)]</c> attribute on the property, in source order (one per parameter set it is in).</summary>
    public IReadOnlyList<ParameterUse> Uses { get; init; } = [];

    /// <summary>
    /// True when a <c>[Parameter]</c> on the property says <c>DontShow</c>: a parameter the engine binds and the user is not
    /// shown, in every set, even one whose attribute doesn't say it (Learn, "Parameter Attribute Declaration": it "affects
    /// all parameter sets for the associated parameter"), such as the hidden <c>-InputObject</c> a <c>Get-</c> takes piped
    /// ids and names through. The help documents it nowhere (<see cref="CmdletDoc.Documented"/>).
    /// </summary>
    public bool Hidden => Uses.Any(u => u.DontShow);

    /// <summary>True when the property carries <c>[SupportsWildcards]</c>.</summary>
    public bool Wildcards { get; init; }

    /// <summary>The value the parameter has when it is not given, as its initializer says it; <see langword="null"/> when none says.</summary>
    public string? DefaultValue { get; init; }

    /// <summary>
    /// True for a dynamic parameter: one the command adds at run time (<c>IDynamicParameters</c>), which is in none of
    /// the parameter sets the engine reports and exists only beside the parameters of <see cref="AddedBy"/>.
    /// </summary>
    public bool IsDynamic { get; init; }

    /// <summary>
    /// For a dynamic parameter, every name its condition reads, as the source spells it; <see cref="AddedBy"/> is the
    /// ones that name a parameter of the command, known once the command's base chain is read.
    /// </summary>
    public IReadOnlyList<string> ConditionNames { get; init; } = [];

    /// <summary>The parameters that add this dynamic parameter when they are given; empty for a static parameter.</summary>
    public IReadOnlyList<string> AddedBy { get; init; } = [];

    /// <summary>Any one of the named inputs is sufficient, as for the tag filters on Get-ZbxService.</summary>
    public bool AnyTrigger { get; init; }

    /// <summary>Specific enum values that add the parameter, as for -BufferMode Disk or -BufferMode Hybrid.</summary>
    public IReadOnlyList<string> TriggerValues { get; init; } = [];

    /// <summary>
    /// What the help says of the parameter: <see cref="Description"/>, and for a dynamic parameter when it exists, in
    /// the words Microsoft's own help uses for one ("This is a dynamic parameter ...", Get-Content -Encoding).
    /// </summary>
    public string HelpText
    {
        get
        {
            if (!IsDynamic || AddedBy.Count == 0) return Description;
            string condition = TriggerValues.Count > 0
                ? string.Join(" or ", TriggerValues.Select(value => $"-{AddedBy[0]} {value}"))
                : string.Join(AnyTrigger ? " or " : " and ", AddedBy.Select(name => "-" + name));
            string verb = !AnyTrigger && AddedBy.Count > 1 ? "are" : "is";
            return $"{Description} This is a dynamic parameter: the command has it only when {condition} {verb} given on the command line.";
        }
    }

    /// <summary>The type as a reader should see it: no <c>global::</c>, no namespaces, no nullable marker.</summary>
    public string DisplayType => DisplayTypeOf(TypeText);

    /// <summary>A C# type as written in source, as a reader should see it.</summary>
    /// <param name="typeText">The type as written.</param>
    public static string DisplayTypeOf(string typeText)
        => DisplayTypeRewriter.Instance.Visit(SyntaxFactory.ParseTypeName(typeText)).ToString();

    // Every qualified name becomes its rightmost part (global::System.Security.SecureString → SecureString, inside
    // generic arguments too) and every nullable type its underlying one (string[]? → string[]).
    private sealed class DisplayTypeRewriter : CSharpSyntaxRewriter
    {
        public static readonly DisplayTypeRewriter Instance = new();

        public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node) => Visit(node.Right)!.WithTriviaFrom(node);

        public override SyntaxNode? VisitAliasQualifiedName(AliasQualifiedNameSyntax node) => Visit(node.Name)!.WithTriviaFrom(node);

        public override SyntaxNode? VisitNullableType(NullableTypeSyntax node) => Visit(node.ElementType)!.WithTriviaFrom(node);
    }
}

/// <summary>One <c>Get-Help</c> example: a hand-written one from the module's <c>Examples/&lt;Verb-Noun&gt;.ps1</c>, or one
/// the generator wrote into a generated cmdlet's <c>&lt;example&gt;</c> doc comment.</summary>
/// <param name="Title">What the example does, as a short imperative phrase.</param>
/// <param name="Code">The example's code, exactly as a user would type it.</param>
/// <param name="Remarks">What the example does and what it shows, in sentences.</param>
internal sealed record ExampleDoc(string Title, string Code, string Remarks)
{
    /// <summary>
    /// The statements a help script runs between the example before and this one (it puts back what that example
    /// changed, or creates what this one deletes): the help shows them ahead of the example's code, so the example
    /// works for a reader as it does in the live run. Empty for the first example, whose setup is the page's
    /// (<see cref="HelpScript.Setup"/>), and where the script has none.
    /// </summary>
    public string Setup { get; init; } = string.Empty;
}

/// <summary>
/// A cmdlet's help script, <c>Examples/&lt;Verb-Noun&gt;.ps1</c>: an optional comment-based help block whose
/// <c>.SYNOPSIS</c> and <c>.DESCRIPTION</c> replace the class's own paragraphs, and the <c>#region</c> examples.
/// </summary>
/// <param name="Synopsis">The <c>.SYNOPSIS</c> text, or <see langword="null"/> when the script gives none.</param>
/// <param name="Description">The <c>.DESCRIPTION</c> text, or <see langword="null"/> when the script gives none.</param>
/// <param name="Examples">The examples, in file order.</param>
internal sealed record HelpScript(string? Synopsis, string? Description, IReadOnlyList<ExampleDoc> Examples)
{
    /// <summary>The statements ahead of the first <c>#region</c>: what the examples need beyond the example objects.</summary>
    public string Setup { get; init; } = string.Empty;

    /// <summary>The statements after the last <c>#endregion</c>: what puts the server back.</summary>
    public string Cleanup { get; init; } = string.Empty;
}

/// <summary>One documented cmdlet, as read from its <c>[Cmdlet]</c> attribute and class-level doc comment.</summary>
internal sealed record CmdletDoc
{
    /// <summary>The PowerShell verb (e.g. <c>Get</c>).</summary>
    public required string Verb { get; init; }

    /// <summary>The PowerShell noun (e.g. <c>ZbxHost</c>).</summary>
    public required string Noun { get; init; }

    /// <summary>The full cmdlet name, <c>Verb-Noun</c>.</summary>
    public string Name => $"{Verb}-{Noun}";

    /// <summary>The synopsis text: the short one-line "what this does", from <c>&lt;para type="synopsis"&gt;</c>.</summary>
    public required string Synopsis { get; init; }

    /// <summary>The full description text, from <c>&lt;para type="description"&gt;</c>; falls back to <see cref="Synopsis"/> when the class has none.</summary>
    public required string Description { get; init; }

    /// <summary>Every <c>[Parameter]</c>-decorated property found in the class body, in source order, hidden ones included.</summary>
    public required IReadOnlyList<ParameterDoc> Parameters { get; init; }

    /// <summary>
    /// The parameters the help documents, in source order: <see cref="Parameters"/> without the
    /// <see cref="ParameterDoc.Hidden"/> ones, which are in no syntax line, no parameter entry and no input type.
    /// </summary>
    public IEnumerable<ParameterDoc> Documented => Parameters.Where(p => !p.Hidden);

    /// <summary>The base class's short name (e.g. <c>ZabbixGetCmdlet</c>), stripped of generic arguments and
    /// namespace qualification — which base <c>[Parameter]</c>-decorated properties (<c>-Connection</c>, the CRUD
    /// bases' <c>-Id</c>/<c>-Filter</c>/<c>-Force</c>) this cmdlet inherits and so must also document.</summary>
    public required string BaseType { get; init; }

    /// <summary>The <c>DefaultParameterSetName</c> of the <c>[Cmdlet]</c> attribute, or <see cref="string.Empty"/>.</summary>
    public string DefaultParameterSet { get; init; } = string.Empty;

    /// <summary>Whether the <c>[Cmdlet]</c> attribute says <c>SupportsShouldProcess = true</c> (so <c>-WhatIf</c>/<c>-Confirm</c> apply).</summary>
    public bool SupportsShouldProcess { get; init; }

    /// <summary>Whether the <c>[Cmdlet]</c> attribute says <c>SupportsPaging = true</c> (so <c>-First</c>/<c>-Skip</c>/<c>-IncludeTotalCount</c> apply).</summary>
    public bool SupportsPaging { get; init; }

    /// <summary>Every type named by the class's <c>[OutputType(typeof(...))]</c> attributes, as a reader should see it.</summary>
    public IReadOnlyList<string> OutputTypes { get; init; } = [];

    /// <summary>The namespace the command's class is declared in, where a type its source names without one is looked up first.</summary>
    public string Namespace { get; init; } = string.Empty;

    /// <summary>Each of <see cref="OutputTypes"/> as the source writes it, with the namespace it names, by its displayed form.</summary>
    public IReadOnlyDictionary<string, string> OutputTypeTexts { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The type the help displays as <paramref name="displayType"/>, as the command's source writes it: an output
    /// type's or a parameter's, with the namespace where the source names one, which tells two types of one name apart.
    /// </summary>
    /// <param name="displayType">The type as the help displays it.</param>
    public string Written(string displayType)
        => OutputTypeTexts.GetValueOrDefault(displayType)
            ?? Parameters.FirstOrDefault(p => string.Equals(p.DisplayType, displayType, StringComparison.Ordinal))?.TypeText
            ?? displayType;

    /// <summary>The command's own aliases, from the class's <c>[Alias(...)]</c> attributes (the manifest's <c>AliasesToExport</c>).</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>The examples: the class's <c>&lt;example&gt;</c> doc comments, or the help script's when it has one
    /// (<see cref="With(HelpScript)"/>).</summary>
    public IReadOnlyList<ExampleDoc> Examples { get; init; } = [];

    /// <summary>What the examples assume before the first one runs (<see cref="ExampleSetups"/>); <see langword="null"/> until worked out.</summary>
    public ExampleSetup? Setup { get; init; }

    /// <summary>The task group the reference index lists the command under (<see cref="CommandGroups"/>); empty when the module has none.</summary>
    public string Group { get; init; } = string.Empty;

    /// <summary>Commands whose output fits a visible parameter.</summary>
    public IReadOnlyCollection<string> Builders { get; init; } = [];

    /// <summary>Additional conceptual topics relevant to this command.</summary>
    public IReadOnlyList<string> Topics { get; init; } = [];

    /// <summary>Operational guidance shown in the Notes section of extended help.</summary>
    public string? Notes { get; init; }

    /// <summary>Returns a copy with <paramref name="parameters"/> appended to <see cref="Parameters"/>.</summary>
    public CmdletDoc WithAdditionalParameters(IEnumerable<ParameterDoc> parameters) => this with { Parameters = [.. Parameters, .. parameters] };

    /// <summary>
    /// Returns the help <paramref name="script"/> gives this command: its <c>.SYNOPSIS</c> and <c>.DESCRIPTION</c>
    /// replace the class's, and its examples replace the class's <c>&lt;example&gt;</c> ones when it has any.
    /// </summary>
    /// <param name="script">The command's <c>Examples/&lt;Verb-Noun&gt;.ps1</c>.</param>
    public CmdletDoc With(HelpScript script) => this with
    {
        Synopsis = script.Synopsis ?? Synopsis,
        Description = script.Description ?? Description,
        Examples = script.Examples.Count > 0 ? script.Examples : Examples,
    };

    /// <summary>
    /// The parameter sets, the default first: every set a parameter names, or one unnamed set when none does. A
    /// parameter with no set (<see cref="ParameterUse.Set"/> empty) is in every set, as PowerShell binds it. A set only a
    /// hidden parameter names is a set the engine builds, so it keeps its syntax line.
    /// </summary>
    public IReadOnlyList<string> ParameterSets()
    {
        List<string> sets = [.. Parameters.SelectMany(p => p.Uses).Select(u => u.Set).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal)];
        if (sets.Count == 0) return [string.Empty];
        // The default set exists even when no parameter names it (Connect-ZbxServer's Anonymous: only the parameters
        // that are in every set), as PowerShell builds it.
        if (DefaultParameterSet.Length > 0)
        {
            sets.Remove(DefaultParameterSet);
            sets.Insert(0, DefaultParameterSet);
        }
        return sets;
    }

    /// <summary>The documented parameters of <paramref name="set"/>, each with the attribute that puts it there.</summary>
    /// <param name="set">A set from <see cref="ParameterSets"/>.</param>
    /// <remarks>
    /// A dynamic parameter is in the sets that can activate it, straight after the last available trigger. The
    /// engine's own syntax (<c>Get-Command -Syntax</c>) never shows it, so the help's line is where a reader finds it. The
    /// line shows it as optional, whatever its attribute says: a command line without the trigger doesn't take it. Its own
    /// section says that it's required where it exists.
    /// </remarks>
    public IEnumerable<(ParameterDoc Parameter, ParameterUse Use)> In(string set)
    {
        List<(ParameterDoc Parameter, ParameterUse Use)> members = [];
        foreach (ParameterDoc parameter in Documented.Where(p => !p.IsDynamic))
        {
            ParameterUse? use = parameter.Uses.FirstOrDefault(u => string.Equals(u.Set, set, StringComparison.Ordinal))
                ?? parameter.Uses.FirstOrDefault(u => u.Set.Length == 0);
            if (use is not null) members.Add((parameter, use));
        }
        foreach (ParameterDoc dynamic in Documented.Where(p => p.IsDynamic && p.AddedBy.Count > 0))
        {
            int[] triggers = [.. dynamic.AddedBy.Select(name => members.FindIndex(member => string.Equals(member.Parameter.Name, name, StringComparison.Ordinal)))];
            if (dynamic.AnyTrigger ? triggers.Any(index => index >= 0) : triggers.All(index => index >= 0))
                members.Insert(triggers.Max() + 1, (dynamic, dynamic.Uses[0] with { Mandatory = false }));
        }
        return members;
    }

    /// <summary>
    /// What keeps the help from describing a dynamic parameter of this command: no summary to describe it by, or a
    /// condition that reads no parameter, so the help could not say when the parameter exists.
    /// </summary>
    public IEnumerable<string> DynamicParameterProblems()
    {
        foreach (ParameterDoc dynamic in Parameters.Where(p => p.IsDynamic))
        {
            if (dynamic.Description.Length == 0)
                yield return $"{Name} -{dynamic.Name}: a dynamic parameter is described by the <summary> of the member named {dynamic.Name} in the class that adds it, and there is none.";
            if (dynamic.AddedBy.Count == 0)
                yield return $"{Name} -{dynamic.Name}: the condition that adds the dynamic parameter reads no parameter of the command, so its help cannot say when it exists.";
        }
    }
}
