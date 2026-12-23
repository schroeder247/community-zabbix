// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;

namespace Community.Zabbix.Generator;

// The commands of an object whose records have a second id space (cmdlets.objects.<object>.scope: a user macro's global
// macros). The object's New-, Set- and Remove- take the scope's switch in parameter sets of its own, named after it
// (Global on a New-; Global and GlobalById on a Set- or Remove-), in which only the parameters the scope's requests have
// a field for exist; the scope's ids are a parameter of their own type
// (-GlobalMacroId), and a record the scope's get wrote, piped in, is acted on as what it is.
//
// A Set- or Remove- has one set for the switch, in which -Name and the ids are both optional, and not the three an
// object's own selection has (Pipeline, ByName, ById): of three sets that all need the switch PowerShell's binder cannot
// tell which one a piped object is for, as none of them is the default set, and refuses the command
// (AmbiguousParameterSet). The command reads which of the two was given (ZabbixTargetCmdlet.Selector). For the same
// reason a New- has no second -AdditionalProperty set for the scope: its switch is optional in AdditionalProperty, and
// the command refuses the parameters the scope has no field for there (ZabbixParameterOutOfScope).
internal sealed partial class ZabbixCmdletEmitter
{
    // What a scope's commands are emitted from: the scope's id on the read record, and the method and request of one verb.
    private sealed record ScopeInfo(CmdletScope Entry, FieldDescription Id, string IdType, string ShapeClass, MethodDescription Method, TypeDescription? Request, FieldDescription? RequestId,
        List<(FieldDescription Field, ParamInfo Info)> Parameters)
    {
        public string Switch => Entry.Parameter;

        public string IdParameter => Id.Name;

        // The scope's parameter set of a kind: Global for a New-'s Fields and a target's Pipeline and ByName, GlobalById
        // for ById, and none for AdditionalProperty, which the scope shares with the object.
        // The set of the scope's switch, and the set of its ids alone.
        public string SwitchSet => Entry.Parameter;

        public string IdSet => Entry.Parameter + "ById";

        public string? Set(string kind) => kind is "Fields" or "Pipeline" or "ByName" ? SwitchSet : kind == "AdditionalProperty" ? null : Entry.Parameter + kind;

        public bool Takes(FieldDescription field) => Parameters.Any(p => p.Field.Wire == field.Wire);
    }

    // The scope of an object's verb (create, update, delete); null when the object has none, or, with the problem
    // reported, when the model lacks what the scope names.
    private ScopeInfo? ScopeOf(ServiceDescription service, EntityInfo entity, string verb)
    {
        if (CmdletsOf(service.Object)?.Scope is not { } entry) return null;
        string api = service.Object + "." + verb + entry.Methods;
        FieldDescription? id = entity.Read.Fields.FirstOrDefault(f => f.Wire == entry.Id && f.Kind == "id");
        MethodDescription? method = service.Methods.FirstOrDefault(m => m.Api == api);
        string? idType = _ids.ClrType(service.Object, entry.Id);
        if (id is null || method is null || idType is null)
        {
            _problems.Add(new(ZabbixDiagnostics.Malformed, "the scope of " + service.Object + " names an id its read record does not type, or a method the object does not have", service.Object, id is null || idType is null ? entry.Id : api));
            return null;
        }
        TypeDescription? request = verb == "delete" ? null : _byObjectRole[(service.Object, "request")].FirstOrDefault(t => t.Method == api);
        FieldDescription? requestId = verb == "update" ? request?.Fields.FirstOrDefault(f => f.Kind == "id" && f.Wire == entry.Id) : null;
        if (verb != "delete" && (request is null || (verb == "update" && requestId is null)))
        {
            _problems.Add(new(ZabbixDiagnostics.Malformed, "the scope of " + service.Object + " has no request for " + api + ", or one without the scope's id", service.Object, api));
            return null;
        }
        List<(FieldDescription Field, ParamInfo Info)> parameters = request is null ? []
            : [.. request.Fields.Where(f => f != requestId).Select(f => (f, Param(f, request.Name, service.Object))).Where(p => p.Item2 is not null).Select(p => (p.f, p.Item2!))];
        // The scope's request is built on the pipeline thread, from parameters the object's own request declares: a field
        // only the scope has, or one that names another object, would need a parameter and a resolution of its own.
        if (parameters.FirstOrDefault(p => p.Info.Reference is not null || p.Info.Scalar is not null || p.Info.Secret) is { Field: { } unsupported })
        {
            _problems.Add(new(ZabbixDiagnostics.NotGenerated, "the scope of " + service.Object + " has a field the generator gives no parameter in a scope: a reference or a secret", service.Object, unsupported.Wire));
            return null;
        }
        return new(entry, id, idType, "Zabbix" + entity.Noun + entry.Parameter + "Shape", method, request, requestId, parameters);
    }

    private const string ParameterAttribute = "    [global::System.Management.Automation.Parameter";
    private const string NamedSet = "ParameterSetName = ZabbixParameterSets.";

    // One emitted parameter, its [Parameter] attributes held to the parameter sets that take it. A parameter the scope
    // takes too (shared) keeps an attribute of no set, and an attribute of a set is said again for the scope's set of
    // that kind; a parameter the scope has no field for is declared in the object's own sets alone, so the binder
    // refuses it beside the scope's switch.
    private static string InSets(string block, bool shared, ScopeInfo scope, IReadOnlyList<string> ownSets)
    {
        var held = new StringBuilder();
        // two of an object's sets can be one of the scope's (Pipeline and ByName are both Global), which is said once
        var said = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in block.Split('\n'))
        {
            bool bare = line == ParameterAttribute + "]";
            if (!bare && !line.StartsWith(ParameterAttribute + "(", StringComparison.Ordinal))
            {
                held.Append(line).Append('\n');
                continue;
            }
            int named = line.IndexOf(NamedSet, StringComparison.Ordinal);
            if (named >= 0)
            {
                held.Append(line).Append('\n');
                int end = line.IndexOf(')', named);
                if (!shared || scope.Set(line[(named + NamedSet.Length)..end]) is not { } set) continue;
                string scoped = line[..named] + "ParameterSetName = " + Lit(set) + line[end..];
                if (said.Add(scoped)) held.Append(scoped).Append('\n');
            }
            else if (shared)
            {
                held.Append(line).Append('\n');
            }
            else
            {
                foreach (string own in ownSets)
                    held.Append(bare ? ParameterAttribute + "(" : line[..^2] + ", ").Append(NamedSet).Append(own).Append(")]\n");
            }
        }
        // the block ended in a line break, which Split read as one more, empty, line
        held.Length--;
        return held.ToString();
    }

    private static readonly string[] s_newSets = ["Fields", "AdditionalProperty"];
    private static readonly string[] s_targetSets = ["Pipeline", "ByName", "ById"];

    // The parameters of the object's own request that the scope's request has no field for: each as the user types it,
    // and its property.
    private List<(string Typed, string Property)> OutOfScope(string serviceObject, ScopeInfo scope, List<(FieldDescription Field, ParamInfo Info)> parameters, bool update)
    {
        var names = new List<(string Typed, string Property)>();
        foreach ((FieldDescription field, ParamInfo info) in parameters)
        {
            if (scope.Takes(field)) continue;
            string property = CmdletPropertyName(serviceObject, field, update);
            names.Add((info.Scalar is not null ? ReferenceName(serviceObject, field) : property, property));
            if (!update && OwnerTemplate(serviceObject, field) is not null) names.Add((OwnerTemplateProperty, OwnerTemplateProperty));
        }
        return names;
    }

    // The scope's shape: the entity's own, read with the scope's get option and identified by the scope's id.
    private void EmitScopeShape(StringBuilder code, ServiceDescription service, EntityInfo entity, ScopeInfo scope)
    {
        string entityType = Qualified(entity.Read.Name);
        string parametersType = Qualified(entity.GetParameters.Name);
        FieldDescription select = entity.GetParameters.Fields.First(f => f.Wire == scope.Entry.Select);
        FieldDescription ids = entity.GetParameters.Fields.First(f => f.Wire == scope.Entry.Id + "s");
        string nameField = entity.NameField ?? entity.IdField;
        code.Append("/// <summary>The shape the ").Append(Prose(entity.Noun)).Append(" commands read a ").Append(scope.Entry.Noun).Append(" by: <c>").Append(service.Object).Append(".get</c> with <c>")
            .Append(select.Wire).Append("</c>, the object identified by its <c>").Append(scope.Entry.Id).Append("</c>.</summary>\n");
        code.Append(GeneratedCode).Append("internal static class ").Append(scope.ShapeClass).Append("\n{\n");
        code.Append("    /// <summary>The shape.</summary>\n");
        code.Append("    public static global::Community.Zabbix.PowerShell.ZabbixEntityShape<").Append(entityType).Append("> Instance { get; } = global::Community.Zabbix.PowerShell.ZabbixEntityShape.Create<")
            .Append(entityType).Append(", ").Append(parametersType).Append(">(\n");
        code.Append("        ").Append(Lit(entity.Object)).Append(", ").Append(Lit(scope.Entry.Id)).Append(", ").Append(Lit(nameField)).Append(",\n");
        code.Append("        entity => global::Community.Zabbix.PowerShell.ZabbixIdValues.Of(entity.").Append(scope.Id.Name).Append("), ").Append(NameOf(entity)).Append(",\n");
        code.Append("        static (client, parameters, cancellationToken) => client.").Append(entity.Property).Append(".GetAsync(parameters with { ").Append(select.Name).Append(" = true }, cancellationToken),\n");
        code.Append("        ids => new ").Append(parametersType).Append(" { ").Append(ids.Name).Append(" = ids.Count == 0 ? null : [.. ids]").Append(RequiredEmpties(entity)).Append(" },\n");
        code.Append("        ").Append(Materialize(entity, parametersType)).Append(",\n");
        code.Append("        ").Append(parametersType).Append(".FilterableFields.Count == 0 || ").Append(parametersType).Append(".FilterableFields.Contains(").Append(Lit(nameField)).Append("));\n}\n\n");
    }

    // The scope's parameters of a Set- or Remove-: the ids, typed as the scope's own, and the switch.
    private static void EmitScopeSelection(StringBuilder code, EntityInfo entity, ScopeInfo scope, string verb)
    {
        string nouns = scope.Entry.Noun + "s";
        code.Append("    /// <summary>The ").Append(nouns).Append(" to ").Append(verb).Append(", by id: the ").Append(scope.IdParameter).Append(" of what Get-Zbx").Append(entity.Noun).Append(" -").Append(scope.Switch)
            .Append(" writes. It says ").Append(nouns).Append(" by itself, with or without -").Append(scope.Switch).Append(", and is given in place of -Name.</summary>\n");
        code.Append(ParameterAttribute).Append("(Mandatory = true, ParameterSetName = ").Append(Lit(scope.IdSet)).Append(")]\n");
        code.Append(ParameterAttribute).Append("(ParameterSetName = ").Append(Lit(scope.SwitchSet)).Append(")]\n");
        code.Append("    [global::Community.Zabbix.PowerShell.ZabbixId]\n");
        code.Append("    [global::Community.Zabbix.PowerShell.ZabbixPositiveId]\n");
        code.Append("    public ").Append(scope.IdType).Append("[]? ").Append(scope.IdParameter).Append(" { get; set; }\n\n");
        code.Append("    /// <summary>Acts on ").Append(nouns).Append(": -Name names a ").Append(scope.Entry.Noun).Append(", and a name or an id the pipeline brings is one's. ").Append(scope.Entry.Summary)
            .Append(" A ").Append(scope.Entry.Noun).Append(" piped from Get-Zbx").Append(entity.Noun).Append(" -").Append(scope.Switch).Append(" is one without the switch; the parameters a ").Append(scope.Entry.Noun)
            .Append(" has no field for are not in the switch's parameter sets.</summary>\n");
        code.Append(ParameterAttribute).Append("(Mandatory = true, ParameterSetName = ").Append(Lit(scope.SwitchSet)).Append(")]\n");
        code.Append("    public global::System.Management.Automation.SwitchParameter ").Append(scope.Switch).Append(" { get; set; }\n\n");
    }

    // What makes a Set- or Remove- act in the scope: whether it does, the shape it then reads its objects by, the parameter
    // an error names for the ids, and why a record of the other kind is not one of its objects.
    private static void EmitScopeTargeting(StringBuilder code, string entityType, ScopeInfo scope)
    {
        code.Append("    // Whether the command acts on ").Append(scope.Entry.Noun).Append("s: -").Append(scope.Switch).Append(" or -").Append(scope.IdParameter)
            .Append(" says so; else the first object the pipeline\n    // brings does, a record that carries a ").Append(scope.IdParameter).Append(", and the rest of the pipeline is held to it.\n");
        code.Append("    private bool? _inScope;\n\n");
        code.Append("    private bool InScope\n    {\n        get\n        {\n");
        code.Append("            if (_inScope is { } decided) return decided;\n");
        code.Append("            if (").Append(scope.Switch).Append(".IsPresent || ").Append(scope.IdParameter).Append(" is not null) _inScope = true;\n");
        code.Append("            else if (InputObject is [{ } first, ..]) _inScope = first.BaseObject is ").Append(entityType).Append(" record && IsInScope(record);\n");
        code.Append("            return _inScope ?? false;\n        }\n    }\n\n");
        code.Append("    // A record of the scope carries the scope's id. One written with every id it has none of as 0 (a row built by hand) is not one.\n");
        code.Append("    private static bool IsInScope(").Append(entityType).Append(" record) => record.").Append(scope.IdParameter).Append(" is { Value: > 0 };\n\n");
        EmitScopeShapeOf(code, entityType, scope, "InScope");
        code.Append("    /// <inheritdoc/>\n    private protected override string? Selector\n");
        code.Append("        => Written.Contains(nameof(").Append(scope.IdParameter).Append(")) ? nameof(").Append(scope.IdParameter).Append(")\n");
        code.Append("            : ParameterSetName == ").Append(Lit(scope.SwitchSet)).Append(" ? Written.Contains(nameof(Name)) ? nameof(Name) : null\n");
        code.Append("            : base.Selector;\n\n");
        code.Append("    /// <inheritdoc/>\n    private protected override string? WhyNotATarget(").Append(entityType).Append(" entity)\n");
        code.Append("        => InScope == IsInScope(entity) ? null\n");
        code.Append("            : InScope ? ").Append(Lit("it is a " + scope.Entry.Other + ", and the command is acting on " + scope.Entry.Noun + "s: pipe the two kinds to a command each")).Append('\n');
        code.Append("            : ").Append(Lit("it is a " + scope.Entry.Noun + ", and the command is acting on " + scope.Entry.Other + "s: pipe the two kinds to a command each")).Append(";\n\n");
    }

    private static void EmitScopeShapeOf(StringBuilder code, string entityType, ScopeInfo scope, string inScope)
    {
        code.Append("    /// <inheritdoc/>\n    private protected override global::Community.Zabbix.PowerShell.ZabbixEntityShape<TEntity> ShapeOf<TEntity>()\n");
        code.Append("        => ").Append(inScope).Append(" && typeof(TEntity) == typeof(").Append(entityType).Append(") ? (global::Community.Zabbix.PowerShell.ZabbixEntityShape<TEntity>)(object)").Append(scope.ShapeClass)
            .Append(".Instance : base.ShapeOf<TEntity>();\n\n");
    }

    // The scope's request, from the parameters of the object's own request that it has a field for.
    private string ScopeRequest(string serviceObject, ScopeInfo scope, bool update)
    {
        var code = new StringBuilder("new ").Append(Qualified(scope.Request!.Name)).Append(" { ");
        if (scope.RequestId is { } id) code.Append(id.Name).Append(" = id, ");
        foreach ((FieldDescription field, ParamInfo info) in scope.Parameters)
        {
            string property = CmdletPropertyName(serviceObject, field, update);
            string value = !update && IsCreateSwitch(info, creates: true) && SwitchOf(serviceObject, field) is null ? CreateSwitchValue(property) : Assign(serviceObject, field, info, property, update);
            code.Append(field.Name).Append(" = ").Append(value).Append(", ");
        }
        return code.Append('}').ToString();
    }
}
