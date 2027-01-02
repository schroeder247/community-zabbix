// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;

namespace Community.Zabbix.Generator;

/// <summary>
/// Emits the PowerShell module's CRUD cmdlets from the API description, beside
/// <see cref="ZabbixApiEmitter"/> (which it does not change): every API object with a <c>read</c> model and a
/// <c>get</c> parameters record becomes an entry in the generated <c>ZabbixEntities</c> table; every object whose
/// service has <c>GetAsync</c>/<c>CreateAsync</c>/<c>UpdateAsync</c>/<c>DeleteAsync</c> becomes
/// <c>Get</c>/<c>New</c>/<c>Set</c>/<c>Remove</c>-<c>Zbx&lt;Entity&gt;</c> on the bases in
/// <c>Zabbix.PowerShell/ZabbixGetCmdlet.cs</c> and its siblings; each nested request record the description's
/// <c>cmdlets.builders</c> names becomes <c>New-Zbx&lt;Concept&gt;</c>, returning a <see cref="System.Collections.Hashtable"/>
/// keyed by the record's own member names, so it casts onto any owner's differently-typed nested record (host, item,
/// trigger, … each has its own <c>*TagRequest</c> with the same shape), which a typed record could not do. No field is
/// guessed: an unresolvable field kind is a diagnostic, not a silent <c>JsonElement</c>.
/// </summary>
/// <param name="api">The description.</param>
internal sealed partial class ZabbixCmdletEmitter(ApiDescription api)
{
    private readonly Dictionary<string, TypeDescription> _types = api.Types.ToDictionary(t => t.Name, StringComparer.Ordinal);
    private readonly ZabbixApiEmitter _clients = new(api);
    private readonly ZabbixIdTypes _ids = new(api);
    private readonly HashSet<string> _sent = ZabbixNames.Sent(api);
    private readonly ILookup<(string? Object, string Role), TypeDescription> _byObjectRole = api.Types.ToLookup(t => (t.Object, t.Role));
    private readonly Dictionary<string, EnumDescription> _enums = api.Enums.ToDictionary(e => e.Name, StringComparer.Ordinal);
    private readonly List<EmitProblem> _problems = [];

    // Entities keyed by object name, filled once in Emit() before any command is
    // generated, so Param() can recognize a nested single-id request record as "the id of an entity we already know
    // how to Get-/complete" and emit it as ZabbixReference<TEntity>[] instead of the raw nested-record array.
    private Dictionary<string, EntityInfo> _entityByObject = new(StringComparer.Ordinal);

    // The description's reviewed facts and the cmdlets' reviewed shape (schema/overlay.json's references, objects and
    // cmdlets sections, carried into schema/zabbix-api.json), as lookups.
    private readonly Dictionary<string, string> _idObjects = api.References.Where(r => r.Owner is null).ToDictionary(r => r.Wire, r => r.Object, StringComparer.Ordinal);
    private readonly Dictionary<(string Owner, string Wire), string> _ownedIdObjects = api.References.Where(r => r.Owner is not null).ToDictionary(r => (r.Owner!, r.Wire), r => r.Object);
    private readonly Dictionary<(string Object, string Wire), string> _requiredWhen = api.Services.SelectMany(s => s.RequiredWhen.Select(c => (s.Object, c.Wire, c.Text))).ToDictionary(c => (c.Object, c.Wire), c => "required when " + c.Text);
    private readonly Dictionary<string, CmdletObject> _cmdletObjects = api.CmdletShape.Objects.ToDictionary(o => o.Object, StringComparer.Ordinal);
    private readonly Dictionary<string, BuilderDescription> _builders = api.CmdletShape.Builders.ToDictionary(b => b.Concept, StringComparer.Ordinal);
    private readonly HashSet<string> _globalNames = new(api.CmdletShape.GlobalNames, StringComparer.Ordinal);
    private Dictionary<string, HashSet<string>>? _requestOwners;

    // An id field's object: the one its owner's requests name it by (a template's groupid is a template group's), else the
    // one every other object's do (references in the description); null when the description names none. The owner of a
    // nested request record is every API object whose request reaches it.
    private string? EntityObjectFor(string recordName, string idWire)
    {
        HashSet<string>? owners = RequestOwners().TryGetValue(recordName, out HashSet<string>? found) ? found : null;
        string? owned = null;
        if (owners is { Count: > 0 } && owners.All(owner => _ownedIdObjects.TryGetValue((owner, idWire), out owned)) && owners.Select(owner => _ownedIdObjects[(owner, idWire)]).Distinct(StringComparer.Ordinal).Count() == 1)
            return owned;
        return _idObjects.TryGetValue(idWire, out string? general) ? general : null;
    }

    // Every record each API object's requests reach, through their object and list-of-object fields.
    private Dictionary<string, HashSet<string>> RequestOwners()
    {
        if (_requestOwners is not null) return _requestOwners;
        var owners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (TypeDescription request in api.Types.Where(t => t.Object is not null && t.Role == "request"))
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>([request.Name]);
            while (pending.Count > 0)
            {
                string name = pending.Pop();
                if (!seen.Add(name) || !_types.TryGetValue(name, out TypeDescription? record)) continue;
                if (!owners.TryGetValue(name, out HashSet<string>? of)) owners[name] = of = new HashSet<string>(StringComparer.Ordinal);
                of.Add(request.Object!);
                foreach (FieldDescription field in record.Fields)
                {
                    string kind = field.Kind.StartsWith("list:", StringComparison.Ordinal) ? field.Kind.Substring(5) : field.Kind;
                    if (kind.StartsWith("object:", StringComparison.Ordinal)) pending.Push(kind.Substring(7));
                }
            }
        }
        return _requestOwners = owners;
    }

    private CmdletObject? CmdletsOf(string? apiObject) => apiObject is not null && _cmdletObjects.TryGetValue(apiObject, out CmdletObject? found) ? found : null;

    // An object left out on purpose (a hand-written command or a singleton covers it, cmdlets.objects.<object>.skip):
    // it raises no diagnostic. An object with no read record, no queryable .get or no numeric id of its own (the APM logs,
    // metrics, spans and traces, whose rows are keyed by trace and span ids) gets no generated Get- either, silently
    // (EntityOf answers null): the APM ones have hand-written commands (ZabbixApmGetCmdlet), and a view is still generated for them.
    private bool IsSkipped(string apiObject) => CmdletsOf(apiObject)?.Skip is not null;

    // Whether a field holds a secret (ZabbixSecretNames, the rule the SDK's configuration redaction shares): what a
    // parameter takes as a SecureString and a builder never takes.
    private static bool IsSecretName(FieldDescription field) => ZabbixSecretNames.IsSecret(field);

    /// <summary>The generated files (<c>ZabbixEntities.g.cs</c>, one file per entity's CRUD cmdlets, and the nested-record
    /// builders), and what could not be turned into a cmdlet or a builder.</summary>
    /// <param name="cancellationToken">Stops between files.</param>
    public EmitResult Emit(CancellationToken cancellationToken = default)
    {
        _problems.Clear();
        var files = new List<GeneratedSource>();
        List<EntityInfo> entities = [.. api.Services.Select(BuildEntity).Where(e => e is not null).Select(e => e!)];
        _entityByObject = entities.ToDictionary(e => e.Object, StringComparer.Ordinal);
        CheckReferenceNames();
        files.Add(new("ZabbixEntities.g.cs", EmitEntities(entities)));
        FindReadParts();
        files.Add(new("ZabbixParts.g.cs", EmitParts()));

        foreach (ServiceDescription service in api.Services)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsSkipped(service.Object) || !_entityByObject.TryGetValue(service.Object, out EntityInfo? entity)) continue;
            string? code = EmitCommands(service, entity);
            if (code is not null) files.Add(new(entity.Noun + "Commands.g.cs", code));
        }

        cancellationToken.ThrowIfCancellationRequested();
        files.Add(new("ZabbixNestedBuilders.g.cs", EmitNestedBuilders()));
        files.Add(new("ZabbixWireNames.g.cs", EmitWireNames()));
        return new([.. files], [.. _problems]);
    }

    // Every wire field name the description models anywhere, with the member name the records give it (the most common
    // one where records differ), so a field a read record does not model is shown by the name the others give it
    // (ZabbixAdditionalFieldsAdapter): a host's unmodelled templateid reads TemplateId, as a template's does.
    private string EmitWireNames()
    {
        var code = new StringBuilder(Header("The member name every modelled wire field has, for the fields a read record carries unmodelled."));
        code.Append("namespace Community.Zabbix.PowerShell;\n\n");
        code.Append("internal static partial class ZabbixWireNames\n{\n");
        code.Append("    private static partial global::System.Collections.Generic.Dictionary<string, string> Build() => new(global::System.StringComparer.Ordinal)\n    {\n");
        foreach (IGrouping<string, FieldDescription> wire in api.Types.SelectMany(t => t.Fields).GroupBy(f => f.Wire, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            string member = wire.GroupBy(f => f.Name, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
            code.Append("        [").Append(Lit(wire.Key)).Append("] = ").Append(Lit(member)).Append(",\n");
        }
        code.Append("    };\n}\n");
        return code.ToString();
    }

    // ----- entities ------------------------------------------------------------------------------------------

    // The entity's own top-level *ids option (property name, e.g. "TemplateIds") on its
    // *GetParameters, when it carries one — the field whose wire name is exactly the id field's wire plus "s" (the
    // same field EmitGet's idOptions loop already excludes from the reference-filter sweep for the identical reason:
    // "its plural already equals entity.IdField + 's' — -Id already covers it"). Some objects' .get rejects
    // filter.<idfield> outright (template.get: [] for a real id) but accepts this option; EmitEntities uses it,
    // when present, to build Get-Zbx<Entity> -Id's and New-/Set-'s post-write readback's selection instead of Filter.
    private sealed record EntityInfo(string Object, string Noun, TypeDescription Read, TypeDescription GetParameters, string IdField, string IdMember, string IdKind, string? NameField, string? NameMember, string? IdsMember, string Property);

    private EntityInfo? BuildEntity(ServiceDescription service)
    {
        if (IsSkipped(service.Object)) return null;
        TypeDescription? read = _byObjectRole[(service.Object, "read")].FirstOrDefault();
        TypeDescription? getParameters = _byObjectRole[(service.Object, "get")].FirstOrDefault();
        // ZabbixEntityShape.Create<TEntity, TParameters> requires TParameters : IZabbixGetParameters, which
        // ZabbixApiEmitter only implements when the record's own "getParameters" flag is set; a handful of get-list
        // methods (graphitem, hanode, task, trend) reuse a plain request shape that is not queryable that
        // way, and are left for a hand-written Get- (as they already partly are).
        if (read is null || getParameters is null || !getParameters.GetParameters) return null;

        FieldDescription? id = EntityIdField(service, read);
        if (id is null) return null;
        FieldDescription? nameField = EntityNameField(service.Object, read);
        FieldDescription? idsField = getParameters.Fields.FirstOrDefault(f => f.Kind == "list:id" && f.Wire == id.Wire + "s");
        return new EntityInfo(service.Object, service.CmdletNoun ?? Noun(service.Client), read, getParameters, id.Wire, id.Name, id.Kind, nameField?.Wire, nameField?.Name, idsField?.Name, service.Property);
    }

    /// <summary>
    /// The read model's own id field: the description's <c>idField</c> when it names one (a host dashboard leads with its
    /// host's id and is itself the dashboard its <c>dashboardid</c> names). Some objects carry a legacy alias id first (Template's first <c>id</c>-kind field
    /// is <c>HostId</c>, not <c>TemplateId</c>: templates share the host table); <c>DeleteAsync</c>'s result names the
    /// field authoritatively (<c>ids:templateids</c>, the API's own plural of the record's own id wire), so it is tried
    /// first. Otherwise the record's leading field, which is the table's primary key in Zabbix's column order; a key the
    /// table keeps as a CUID (<c>auditid</c>, <c>ha_nodeid</c>) is a <c>string</c>, so the kind alone cannot pick it:
    /// picking "the first <c>id</c>-kind field" would make an audit record's user its key. Shared with
    /// <see cref="ZabbixTypesEmitter.GenerateFormat"/>, so a view leads with the same id the cmdlets select by.
    /// </summary>
    public static FieldDescription? EntityIdField(ServiceDescription service, TypeDescription read)
    {
        if (service is null) throw new ArgumentNullException(nameof(service));
        if (read is null) throw new ArgumentNullException(nameof(read));
        if (service.IdField is { } named && read.Fields.FirstOrDefault(f => f.Wire == named) is { } known) return known;
        MethodDescription? delete = service.Methods.FirstOrDefault(m => m.Name == "DeleteAsync");
        FieldDescription? id = null;
        if (delete is not null && delete.Result.StartsWith("ids:", StringComparison.Ordinal))
        {
            string plural = delete.Result[4..];
            if (plural.EndsWith("s", StringComparison.Ordinal))
                id = read.Fields.FirstOrDefault(f => f.Wire == plural[..^1]);
        }
        if (id is not null) return id;
        FieldDescription? leading = read.Fields.Count > 0 ? read.Fields[0] : null;
        return leading is { Kind: "id" } || (leading is { Kind: "string" } && leading.Wire.EndsWith("id", StringComparison.Ordinal)) ? leading : read.Fields.FirstOrDefault(f => f.Kind == "id");
    }

    /// <summary>
    /// The field a user names the object by: <c>host</c> (the technical, unique name of an object in the hosts table)
    /// before <c>name</c> (a display name that need not be unique; Host and Template carry both). <c>username</c> only names a user:
    /// the user object itself, and a record of no object of its own that carries a user's <c>surname</c>
    /// beside it (who a login or a user directory test found), whose <c>name</c> is the first name. Many unrelated records
    /// (an item's HTTP auth, a media type's SMTP account, a script's run-as account) also carry a <c>username</c> field. A user macro is named by its <c>macro</c> (<c>{$NAME}</c>), not its free-text
    /// <c>description</c>, as <c>Get-ZbxUserMacro -Name</c> takes it. Shared with <see cref="ZabbixTypesEmitter.GenerateFormat"/>.
    /// </summary>
    public static FieldDescription? EntityNameField(string apiObject, TypeDescription read)
    {
        if (read is null) throw new ArgumentNullException(nameof(read));
        // A user's record beside an object's: its "surname" says so, which a configuration import's missing-object row
        // (name, host, key, username) lacks: that row is named by its object's name.
        bool aUser = apiObject == "user" || (apiObject.Length == 0 && read.Fields.Any(f => f.Wire == "surname"));
        FieldDescription? nameField = aUser ? read.Fields.FirstOrDefault(f => f.Wire == "username") : null;
        // "host" is the technical name only of the objects in the hosts table (host, template, host prototype); a user
        // directory's "host" is its LDAP server, and userdirectory.get refuses a search on it ('Invalid parameter
        // "/search": unexpected parameter "host"').
        return nameField
            ?? (apiObject is "host" or "template" or "hostprototype" ? read.Fields.FirstOrDefault(f => f.Wire == "host") : null)
            ?? read.Fields.FirstOrDefault(f => f.Wire == "name")
            ?? read.Fields.FirstOrDefault(f => f.Wire == "macro")
            ?? read.Fields.FirstOrDefault(f => f.Wire == "description");
    }

    // The factory the generic Get- path builds the entity's *GetParameters through (ZabbixEntityShape.Materialize): the
    // common options the selection carries, plus every option the record requires, at its empty value; a required
    // option always has a mandatory parameter (EmitGetFilterParameter) whose value replaces it
    // before the request is sent.
    // The selection names its output's fields by the API's names, and the factory makes them the entity's fields.
    private string Materialize(EntityInfo e, string parametersType)
        => "selection => new " + parametersType + " { Output = selection.Output is { } output ? [.. global::System.Linq.Enumerable.Select(output, static name => new global::Community.Zabbix.ZabbixField<" + Qualified(e.Read.Name) + ">(name))] : null, Filter = new(selection.Filter), Search = new(selection.Search), SearchByAny = selection.SearchByAny, StartSearch = selection.StartSearch, SearchWildcardsEnabled = selection.SearchWildcardsEnabled, Limit = selection.Limit" + RequiredEmpties(e) + " }";

    // Every option the entity's *GetParameters requires, at its empty value, as object-initializer members (", HostIds = []"):
    // what every generated construction of the record must carry to compile; the mandatory parameter's value replaces it.
    private static string RequiredEmpties(EntityInfo e)
    {
        var code = new StringBuilder();
        foreach (FieldDescription field in e.GetParameters.Fields.Where(f => f.Required))
        {
            string empty = field.Kind.StartsWith("list:", StringComparison.Ordinal) ? "[]" : field.Kind == "string" ? "\"\"" : "default!";
            code.Append(", ").Append(field.Name).Append(" = ").Append(empty);
        }
        return code.ToString();
    }

    private string EmitEntities(IReadOnlyList<EntityInfo> entities)
    {
        var code = new StringBuilder(Header("The generated half of <see cref=\"global::Community.Zabbix.PowerShell.ZabbixEntities\"/>: one shape per API object with a <c>read</c> model and a <c>get</c> parameters record."));
        code.Append("namespace Community.Zabbix.PowerShell;\n\ninternal static partial class ZabbixEntities\n{\n");
        code.Append("    private static partial global::System.Collections.Generic.Dictionary<global::System.Type, object> Build()\n    {\n");
        code.Append("        var shapes = new global::System.Collections.Generic.Dictionary<global::System.Type, object>();\n");
        foreach (EntityInfo e in entities)
        {
            string entityType = Qualified(e.Read.Name);
            string parametersType = Qualified(e.GetParameters.Name);
            string nameField = e.NameField ?? e.IdField;
            // The entity's own top-level *ids option (e.parametersType's IdsMember, e.g. TemplateIds) when it has
            // one, else the typed filter's member for the id field (the audit log's, whose key is a CUID the filter
            // types as text).
            string idSelection = e.IdsMember is not null
                ? "ids => new " + parametersType + " { " + e.IdsMember + " = ids.Count == 0 ? null : [.. ids]" + RequiredEmpties(e) + " }"
                : "ids => new " + parametersType + " { Filter = ids.Count == 0 ? null : new() { " + e.IdMember + " = "
                    + (e.IdKind == "id" ? "[.. ids]" : "[.. global::System.Linq.Enumerable.Select(ids, static id => id.ToString(global::System.Globalization.CultureInfo.InvariantCulture))]")
                    + " }" + RequiredEmpties(e) + " }";
            code.Append("        shapes[typeof(").Append(entityType).Append(")] = global::Community.Zabbix.PowerShell.ZabbixEntityShape.Create<").Append(entityType).Append(", ").Append(parametersType).Append(">(\n");
            code.Append("            ").Append(Lit(e.Object)).Append(", ").Append(Lit(e.IdField)).Append(", ").Append(Lit(nameField)).Append(",\n");
            // A CUID key is a string: the shape has no numeric id to read off a piped record (the command has no -Id set).
            string idOf = e.IdKind == "id" ? "entity => global::Community.Zabbix.PowerShell.ZabbixIdValues.Of(entity." + e.IdMember + ")" : "entity => (ulong?)null";
            code.Append("            ").Append(idOf).Append(", ").Append(NameOf(e)).Append(",\n");
            // The entity's typed read, so every selection the module makes passes the SDK's version gate.
            code.Append("            static (client, parameters, cancellationToken) => client.").Append(e.Property).Append(".ListAsync(parameters, cancellationToken),\n");
            code.Append("            ").Append(idSelection).Append(",\n");
            code.Append("            ").Append(Materialize(e, parametersType)).Append(",\n");
            // Whether the get's filter takes the name field, from the record's own FilterableFields, which is empty where
            // the API names no list (any column): mfa.get and userdirectory.get list theirs without the name, so their
            // names are selected by search and matched exactly.
            code.Append("            ").Append(parametersType).Append(".FilterableFields.Count == 0 || ")
                .Append(parametersType).Append(".FilterableFields.Contains(").Append(Lit(nameField)).Append(')').Append(ForView(e)).Append(");\n");
        }
        code.Append("        return shapes;\n    }\n}\n");
        return code.ToString();
    }

    // What the shape asks for beside the object's own fields so that its view can name the objects it belongs to
    // (cmdlets.objects.<object>.view lists hosts, templates, parentHost, role or dservices): each select option that fills
    // such a column, with the id and the names only, and a host's status, which tells a template from a host (a template's
    // item lists the template among its hosts, and Show-ZbxPage opens it in the template's context). Nothing for an object whose view shows its own fields alone.
    private string ForView(EntityInfo e)
    {
        var selects = new List<string>();
        foreach (string wire in CmdletsOf(e.Object)?.View ?? default)
        {
            if (e.Read.Fields.FirstOrDefault(f => f.Wire == wire) is not { } column) continue;
            string kind = column.Kind.StartsWith("list:", StringComparison.Ordinal) ? column.Kind["list:".Length..] : column.Kind;
            if (!kind.StartsWith("object:", StringComparison.Ordinal)) continue;
            string record = kind["object:".Length..];
            FieldDescription select = e.GetParameters.Fields.First(f => f.Wire.StartsWith("select", StringComparison.Ordinal)
                && string.Equals(f.Wire["select".Length..], wire, StringComparison.OrdinalIgnoreCase));
            TypeDescription nested = api.Types.First(t => t.Name == record);
            IEnumerable<string> fields = nested.Fields.Where(f => f.Wire is "host" or "name" or "ip" or "dns" or "port" || (record == "Host" && f.Wire == "status")).Select(f => f.Name)
                .Prepend(nested.Fields.First(f => f.Kind == "id").Name);
            selects.Add(select.Name + " = parameters." + select.Name + " ?? [" + string.Join(", ", fields.Select(name => Qualified(record) + "Fields." + name)) + "]");
        }
        return selects.Count == 0 ? string.Empty : ",\n            parameters => parameters with { " + string.Join(", ", selects) + " }";
    }

    // How a shape reads the name off a record: the name field, or the id where the object has no name.
    private static string NameOf(EntityInfo e)
    {
        string nameField = e.NameField ?? e.IdField;
        // a name the record types (a user macro's) is shown and matched as Zabbix writes it
        bool typedName = e.NameMember is not null && e.Read.Fields.Any(f => f.Wire == nameField && f.Kind is ZabbixTypedFields.UserMacro or ZabbixTypedFields.LldMacro);
        return "entity => entity." + (e.NameMember ?? e.IdMember) + (e.NameMember is null ? "?.ToString(global::System.Globalization.CultureInfo.InvariantCulture)" : typedName ? ".ToString()" : string.Empty);
    }

    // ----- CRUD cmdlets ----------------------------------------------------------------------------------------

    private string? EmitCommands(ServiceDescription service, EntityInfo entity)
    {
        HashSet<string> methods = [.. service.Methods.Select(m => m.Name)];
        // ZabbixGetCmdlet<TEntity, TParameters> requires TParameters : IZabbixGetParameters, which ZabbixApiEmitter
        // only implements on a "get" record whose own "getParameters" flag is set (the description's own signal that
        // the record is queryable, not just a request shape reused for a get-object call).
        bool emitGet = methods.Contains("GetAsync") && CmdletsOf(service.Object)?.HandWrittenGet is null && entity.GetParameters.GetParameters;
        // The writes a hand-written command covers (cmdlets.objects.<object>.handWrittenWrites: a web scenario's, whose
        // -Step is a different record on a create and on an update) are left to it; the Get- is still generated.
        bool writes = CmdletsOf(service.Object)?.HandWrittenWrites is null;
        bool emitNew = writes && methods.Contains("CreateAsync");
        bool emitSet = writes && methods.Contains("UpdateAsync");
        bool emitRemove = writes && methods.Contains("DeleteAsync");
        if (!emitGet && !emitNew && !emitSet && !emitRemove) return null;

        var code = new StringBuilder(Header("Generated <c>Get</c>/<c>New</c>/<c>Set</c>/<c>Remove</c> for <c>" + service.Object + "</c>."));
        code.Append("namespace Community.Zabbix.PowerShell.Commands;\n\n");
        code.Append("using global::Community.Zabbix.PowerShell;\n\n");

        if ((emitNew || emitSet || emitRemove) && ScopeOf(service, entity, "delete") is { } scope) EmitScopeShape(code, service, entity, scope);
        if (emitGet) EmitGet(code, service, entity);
        if (emitNew) EmitNew(code, service, entity);
        if (emitSet) EmitSet(code, service, entity);
        if (emitRemove) EmitRemove(code, service, entity);
        return code.ToString();
    }

    // What a generated Get- is made of, read once from the entity's .get parameters: the record types, the options that
    // select by another object (the help partial's GetFilters), -Include (the select options), the get switches, the time window
    // and the value type.
    private sealed record GetShape(
        ServiceDescription Service,
        EntityInfo Entity,
        string EntityType,
        string ParametersType,
        List<(FieldDescription Field, string Concept, EntityInfo? Target)> Filters,
        List<FieldDescription> Selects,
        List<(GetSwitch Switch, FieldDescription Field)> Switches,
        List<(GetList List, FieldDescription Field)> Lists,
        List<(GetFilter Filter, FieldDescription Field, bool Option)> Conditions,
        FieldDescription? From,
        FieldDescription? Till,
        FieldDescription? ValueType,
        FieldDescription? Key,
        List<FieldDescription> TagFilters,
        FieldDescription? TagEvaluation);

    private GetShape GetShapeOf(ServiceDescription service, EntityInfo entity)
    {
        IReadOnlyList<FieldDescription> fields = entity.GetParameters.Fields;
        return new(
            service,
            entity,
            Qualified(entity.Read.Name),
            Qualified(entity.GetParameters.Name),
            GetFilters(entity),
            // Every selectX option (an output kind, wire "select...").
            [.. fields.Where(f => f.Kind.StartsWith(ZabbixTypedFields.Output, StringComparison.Ordinal) && f.Wire != "output")],
            // The get options taken as switches (cmdlets.getSwitches: -Editable, usermacro.get's -Global, problem.get's
            // -Recent), each where the entity's .get parameters carry it: not every .get has them, so they are not among
            // the common options IZabbixGetParameters carries.
            [.. api.CmdletShape.GetSwitches
                .Select(option => (option, fields.FirstOrDefault(f => f.Wire == option.Wire && f.Kind == "apibool")))
                .Where(option => option.Item2 is not null)
                .Select(option => (option.option, option.Item2!))],
            // The get options taken as enum arrays (cmdlets.getLists: problem.get's and event.get's -Severity), each
            // where the entity's .get parameters carry it as a list of enum values.
            [.. api.CmdletShape.GetLists
                .Select(option => (option, fields.FirstOrDefault(f => f.Wire == option.Wire && f.Kind.StartsWith("list:enum:", StringComparison.Ordinal))))
                .Where(option => option.Item2 is not null)
                .Select(option => (option.option, option.Item2!))],
            // The fields of the object taken as enum arrays (cmdlets.getFilters: -Status, -State), each where the .get's
            // filter compares it, or as one value where the .get has an option of its own by that name (usergroup.get's status).
            [.. api.CmdletShape.GetFilters
                .Select(filter => (Filter: filter, Option: fields.FirstOrDefault(f => f.Wire == filter.Wire && f.Kind.StartsWith("enum:", StringComparison.Ordinal))))
                .Select(filter => (filter.Filter, Field: filter.Option ?? ConditionField(entity, filter.Filter.Wire), filter.Option is not null))
                .Where(filter => filter.Field is not null)
                .Select(filter => (filter.Filter, filter.Field!, filter.Item3))],
            fields.FirstOrDefault(f => f.Wire == "time_from" && f.Kind == "clock"),
            fields.FirstOrDefault(f => f.Wire == "time_till" && f.Kind == "clock"),
            fields.FirstOrDefault(f => f.Wire == "history" && f.Kind.StartsWith("enum:", StringComparison.Ordinal)),
            // An object keyed by an item key (an item, a discovery rule and their prototypes) is selected by it, exactly:
            // its read record's key field, which its get's filter carries under the same member.
            entity.Read.Fields.FirstOrDefault(f => f.Kind == ZabbixTypedFields.ItemKey),
            // The conditions on tags a .get takes (tags, a service's problem_tags, an SLA's service_tags), and how several
            // of them combine (evaltype).
            [.. fields.Where(f => f.Kind == "list:object:" + TagFilterRecord)],
            fields.FirstOrDefault(f => f.Wire == "evaltype" && f.Kind == "enum:TagEvaluationType"));
    }

    // The object's own field the .get's filter compares, when it is an enum; a column the server's filter skips (Unfilterable)
    // would be dropped without an error and every object returned, so it is none.
    private static FieldDescription? ConditionField(EntityInfo entity, string wire)
        => (entity.GetParameters.Filterable.Length == 0 || entity.GetParameters.Filterable.Contains(wire)) && !entity.GetParameters.Unfilterable.Contains(wire)
            && entity.GetParameters.Fields.Any(f => f.Wire == "filter" && f.Kind == "filter")
            ? entity.Read.Fields.FirstOrDefault(f => f.Wire == wire && f.Kind.StartsWith("enum:", StringComparison.Ordinal))
            : null;

    // Get-Zbx<Entity> on ZabbixGetCmdlet<TEntity, TParameters>: its help, then each part of the class in order.
    private void EmitGet(StringBuilder code, ServiceDescription service, EntityInfo entity)
    {
        GetShape get = GetShapeOf(service, entity);
        EmitGetHelp(code, service, entity, get.Filters, hasSelect: get.Selects.Count > 0);
        code.Append("[global::System.Management.Automation.Cmdlet(global::System.Management.Automation.VerbsCommon.Get, \"Zbx").Append(entity.Noun).Append("\", DefaultParameterSetName = ZabbixParameterSets.All, SupportsPaging = true)]\n");
        code.Append("[global::System.Management.Automation.OutputType(typeof(").Append(get.EntityType).Append("))]\n");
        code.Append(GeneratedCode).Append("public sealed class GetZbx").Append(entity.Noun).Append("Command : ZabbixGetCmdlet<").Append(get.EntityType).Append(", ").Append(get.ParametersType).Append('>')
            .Append(HasTagEvaluation(get) ? ", global::System.Management.Automation.IDynamicParameters" : string.Empty).Append("\n{\n");
        int classStart = code.Length;
        EmitGetSelection(code, get);
        // Every *ids option the .get parameters carry becomes a filter parameter here, except the entity's own id (its
        // plural already equals entity.IdField + "s" — -Id already covers it). One that names a known entity becomes a
        // ZabbixReference<TEntity>[] (ids, names, or objects, resolved in one .get, same as New-/Set-'s nested reference
        // fields); one that does not (an option like alert.objectids whose target type varies with another field) is
        // left as a plain raw-id string[]? so the option is still reachable, just without name resolution.
        foreach ((FieldDescription field, string concept, EntityInfo? target) in get.Filters)
            EmitGetFilterParameter(code, field, concept, target, field.Required, _ids.ClrType(entity.Object, field.Wire, entity.GetParameters.Name) ?? "ulong");
        EmitGetSwitches(code, get);
        EmitGetTags(code, get);
        EmitGetWindow(code, get);
        EmitGetKey(code, get);
        List<SearchParameter> search = SearchParametersOf(get, code.ToString(classStart, code.Length - classStart));
        EmitGetSearch(code, get, search);
        EmitApplyEntityFilters(code, get, search);
        EmitGetQuery(code, get, _clients.Paging(service));
        EmitApplyReferenceFilters(code, get);
        code.Append("}\n\n");
    }

    // -Name, -Id and -Filter: the three ways the base selects (-First and -Skip, the engine's paging, bound the read).
    private void EmitGetSelection(StringBuilder code, GetShape get)
    {
        EntityInfo entity = get.Entity;
        if (entity.NameField is not null)
        {
            code.Append("    /// <summary>The objects' names, each matched exactly, as Zabbix stores it; <c>*</c> and <c>?</c> are wildcards, and a pattern ignores case; brackets are literal. A piped name selects the same way.</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]\n");
            code.Append("    [global::System.Management.Automation.SupportsWildcards]\n");
            // A number or an object is not a name (Get-ZbxHost 10084 is an id written where a name goes): refused at binding.
            code.Append("    [global::Community.Zabbix.PowerShell.ZabbixName]\n");
            // The name in the form the shell writes it, as New-/Set- take the same field (a user macro's backup_dir is
            // {$BACKUP_DIR}).
            code.Append(ValueFormAttributes(CmdletsOf(entity.Object)?.ValueForms, entity.NameField));
            code.Append("    [ZabbixCompleter<").Append(get.EntityType).Append(">]\n");
            code.Append("    public override string[]? Name { get; set; }\n\n");
        }
        else
        {
            code.Append("    /// <summary>Not used: a ").Append(Prose(entity.Noun)).Append(" has no name field; use -Id or -Filter.</summary>\n");
            code.Append("    public override string[]? Name { get; set; }\n\n");
        }
        // -SortField names the fields the .get sorts by (its sortfield rule, else the service's $sortColumns, carried into
        // the description as the get record's "sortable") by the read record's property names, as Sort-Object -Property
        // does, validated and completed (ValidateSet); SortWireName maps each to the wire name the server sorts by.
        // The visible name sorts under both of its names: DisplayName, the parameter every command takes it by and the
        // alias the record shows it under, and the record's own member (VisibleName).
        string? displayWire = CmdletsOf(entity.Object)?.Names?.Display;
        (string Property, string Wire)[] sortable = [.. entity.GetParameters.Sortable
            .Select(wire => (Property: entity.Read.Fields.FirstOrDefault(f => f.Wire == wire)?.Name ?? wire, Wire: wire))
            .SelectMany(f => f.Wire == displayWire && f.Property != DisplayNameParameter ? new[] { (Property: DisplayNameParameter, f.Wire), f } : [f])
            .OrderBy(f => f.Property, StringComparer.Ordinal)];
        code.Append("    /// <summary>Sort by these properties, in order (<c>sortfield</c>): the ones ").Append(entity.Object).Append(".get sorts by, which Tab completes.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter]\n");
        if (sortable.Length > 0)
            code.Append("    [global::System.Management.Automation.ValidateSet(").Append(string.Join(", ", sortable.Select(f => Lit(f.Property)))).Append(")]\n");
        code.Append("    public override string[]? SortField { get; set; }\n\n");
        if (sortable.Any(f => f.Property != f.Wire))
        {
            code.Append("    /// <inheritdoc/>\n    private protected override string SortWireName(string property)\n    {\n");
            foreach ((string property, string wire) in sortable.Where(f => f.Property != f.Wire))
                code.Append("        if (string.Equals(property, ").Append(Lit(property)).Append(", global::System.StringComparison.OrdinalIgnoreCase)) return ").Append(Lit(wire)).Append(";\n");
            code.Append("        return property;\n    }\n\n");
        }

        // -Id: abstract on the base so each entity names its own id member as the alias: piped objects carrying the id
        // (HostId, NetworkDiscoveryRuleId...) bind by property name.
        // A piped id or name is the base's InputObject, not a by-value binding here: with conversion the binder would bind
        // any piped record to a by-value parameter as its text before trying its properties.
        if (entity.IdKind != "id")
        {
            // A CUID key (a 25-character string) is not a ulong: -Id takes the text and goes into the get's own filter
            // (EmitApplyEntityFilters), so the base, which reads numbers, neither reads nor names it.
            code.Append("    /// <summary>The ids of the ").Append(Prose(entity.Noun)).Append("s: CUIDs, 25-character strings, not numbers; piped objects carrying <c>").Append(entity.IdMember).Append("</c> bind here.</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter(ParameterSetName = ZabbixParameterSets.All, ValueFromPipelineByPropertyName = true)]\n");
            if (entity.IdMember != "Id") code.Append("    [global::System.Management.Automation.Alias(").Append(Lit(entity.IdMember)).Append(")]\n");
            code.Append("    [global::System.Management.Automation.ValidateNotNullOrEmpty]\n");
            code.Append("    public string[]? Id { get; set; }\n\n");
            code.Append("    /// <inheritdoc/>\n    private protected override ulong[]? IdValues\n    {\n        get => null;\n        set { }\n    }\n\n");
            code.Append("    /// <inheritdoc/>\n    private protected override string IdParameter => string.Empty;\n\n");
            code.Append("    /// <inheritdoc/>\n    private protected override bool SelectsByTextId => Id is { Length: > 0 };\n\n");
        }
        else if (ManyOwner(get.Service.Object, entity) is { } owner)
        {
            EmitOwnerSelection(code, entity, owner);
        }
        else
        {
            string ids = "The objects' ids";
            code.Append("    /// <summary>").Append(ids).Append("; piped objects carrying <c>").Append(entity.IdMember).Append("</c> bind here, and a piped id selects the same way.</summary>\n");
            // Only the default set needs the id. PowerShell binds a piped record in the default set first, so without
            // the id bound there a reference filter takes the record's HostId and the record's own id is never bound (Get-ZbxItem -Id 23 |
            // Get-ZbxItem would read every item of the host; Get-ZbxItem | Get-ZbxHistory every item's history). Bound
            // there, the id selects, the filter narrows (ZabbixGetCmdlet.Selection).
            code.Append("    [global::System.Management.Automation.Parameter(ParameterSetName = ZabbixParameterSets.All, ValueFromPipelineByPropertyName = true)]\n");
            if (entity.IdMember != "Id") code.Append("    [global::System.Management.Automation.Alias(").Append(Lit(entity.IdMember)).Append(")]\n");
            string idType = IdParameterType(entity);
            code.Append(IdCompleter(entity.Object));
            code.Append("    [global::Community.Zabbix.PowerShell.ZabbixId]\n    public ").Append(idType).Append("[]? Id { get; set; }\n\n");
            EmitIdValues(code, idType);
        }

        // -Filter is abstract on the base for the same "an attribute cannot take a type parameter" reason -Name is
        // (ZabbixGetCmdlet.cs). No attribute is needed to wire-remap a bare -Filter @{ hostid = '1' } hashtable:
        // ZabbixRecordConverter is registered as parametersType's own <TypeConverter> in the generated
        // Community.Zabbix.types.ps1xml, so PowerShell's own parameter binder does it.
        code.Append("    /// <summary>The full selection, as ").Append(get.Service.Object).Append(".get's own parameters: a typed record, or a hashtable that casts to it, its keys the record's property names or the API's own field names. A key that names a property of the object instead is a condition of the filter, and an enum is written by its member's name or its number.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ByFilter)]\n");
        code.Append("    public override ").Append(get.ParametersType).Append("? Filter { get; set; }\n\n");
    }

    // -Include, one parameter for every select option (Graph's $expand, Az's -Expand): each name it takes sends that
    // option as extend, the related objects with every field. A field list goes through the typed -Filter object
    // (-Filter @{ SelectHosts = @('hostid','host') }), where the SDK checks it against the option's list. Then the get
    // switches.
    private static void EmitGetSwitches(StringBuilder code, GetShape get)
    {
        if (get.Selects.Count > 0)
        {
            string[] names = [.. get.Selects.Select(IncludeName)];
            // In the reader's words: the names are the properties the reply then fills, never the API's select options.
            code.Append("    /// <summary>The related objects to return with each object, with every field of theirs: each name fills the property of that name (-Include ")
                .Append(names[0]).Append(" fills ").Append(names[0]).Append("). Tab completes the names.</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter]\n");
            code.Append("    [global::System.Management.Automation.ValidateSet(").Append(string.Join(", ", names.Select(Lit))).Append(")]\n");
            code.Append("    public string[]? Include { get; set; }\n\n");
        }
        foreach ((GetSwitch option, _) in get.Switches)
        {
            code.Append("    /// <summary>").Append(Doc(option.Summary + " Wire field " + option.Wire + ".", option.Wire)).Append("</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter]\n    public global::System.Management.Automation.SwitchParameter ").Append(option.Parameter).Append(" { get; set; }\n\n");
        }
        foreach ((GetList option, FieldDescription field) in get.Lists)
        {
            // The field's own summary where it has one: -Severity filters problems and events, but a host by its problems'.
            string summary = field.Summary is { Length: > 0 } own ? own : option.Summary;
            code.Append("    /// <summary>").Append(Doc(summary + " Wire field " + option.Wire + ".", option.Wire)).Append("</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter]\n    public global::Community.Zabbix.").Append(Prefixed(field.Kind["list:enum:".Length..])).Append("[]? ").Append(option.Parameter).Append(" { get; set; }\n\n");
        }
        foreach ((GetFilter filter, FieldDescription field, bool option) in get.Conditions)
        {
            code.Append("    /// <summary>").Append(Doc(filter.Summary + (option ? " One value." : string.Empty) + " Wire field " + filter.Wire + ".", filter.Wire)).Append("</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter]\n");
            if (!option) code.Append("    [global::System.Management.Automation.ValidateNotNullOrEmpty]\n");
            code.Append("    public global::Community.Zabbix.").Append(Prefixed(field.Kind["enum:".Length..])).Append(option ? "? " : "[]? ").Append(filter.Parameter).Append(" { get; set; }\n\n");
        }
    }

    // The record of a condition on a tag, in every .get that selects by tags.
    private const string TagFilterRecord = "TagFilter";

    private static bool HasTagEvaluation(GetShape get) => get.TagFilters.Count > 0 && get.TagEvaluation is not null;

    // -Tag (a service's -ProblemTag, an SLA's -ServiceTag): the .get's conditions on tags, each written as the shell writes
    // a tag (ZabbixTagConditionAttribute). -TagEvaluationType says how several combine, so it is there only beside one.
    private void EmitGetTags(StringBuilder code, GetShape get)
    {
        foreach (FieldDescription field in get.TagFilters)
        {
            string tags = field.Wire == "tags" ? "tags" : field.Wire.Replace('_', ' ');
            code.Append("    /// <summary>Only the objects whose ").Append(tags).Append(" match: a hashtable of tag names to values (<c>@{ env = 'prod' }</c>, equal to the value), a tag's name (the tag exists), or <c>New-ZbxTagFilter</c>'s output for the other operators. Several are combined as <c>-TagEvaluationType</c> says. Wire field ")
                .Append(field.Wire).Append(".</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter]\n    [global::System.Management.Automation.ValidateNotNullOrEmpty]\n    [ZabbixTagCondition<").Append(Qualified(TagFilterRecord)).Append(">]\n");
            code.Append("    public ").Append(Qualified(TagFilterRecord)).Append("[]? ").Append(Singular(field)).Append(" { get; set; }\n\n");
        }
        if (!HasTagEvaluation(get)) return;
        const string Evaluation = "global::Community.Zabbix.ZabbixTagEvaluationType";
        code.Append("    /// <summary>How several tag conditions combine: <c>AndOr</c>, the default, takes an object that matches a condition of each tag named; <c>Or</c> one that matches any condition. Wire field evaltype.</summary>\n");
        code.Append("    private ").Append(Evaluation).Append("? TagEvaluationType => DynamicValue(nameof(TagEvaluationType)) as ").Append(Evaluation).Append("?;\n\n");
        code.Append("    /// <summary>The dynamic parameters: <c>-TagEvaluationType</c> beside a condition on tags.</summary>\n    /// <returns>The parameters, or <see langword=\"null\"/> when there are none.</returns>\n");
        code.Append("    public object? GetDynamicParameters() => DynamicParameters();\n\n");
        code.Append("    /// <inheritdoc/>\n    private protected override void AddDynamicParameters(global::System.Management.Automation.RuntimeDefinedParameterDictionary dynamic)\n    {\n        base.AddDynamicParameters(dynamic);\n        if (")
            .Append(string.Join(" || ", get.TagFilters.Select(f => Singular(f) + " is not null")))
            .Append(") dynamic.Add(nameof(TagEvaluationType), DynamicParameter(nameof(TagEvaluationType), typeof(").Append(Evaluation).Append(")));\n    }\n\n");
    }

    // -From/-Till: a .get that takes a time window (time_from/time_till: history, problem, event, alert, auditlog) takes
    // it as Get-ZbxTrend does, a clock, rather than only through -Filter. -ValueType: history.get reads one value type per
    // call (history, default unsigned), so a text or float item's values would come back empty; bound by property name,
    // a piped item's own ValueType picks its table.
    private static void EmitGetWindow(StringBuilder code, GetShape get)
    {
        if (get.From is not null)
        {
            code.Append("    /// <summary>The window's start (a date, Unix seconds, or a clock). Wire field time_from.</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter]\n    [global::Community.Zabbix.PowerShell.ZabbixClock]\n    public global::System.DateTimeOffset? From { get; set; }\n\n");
        }
        if (get.Till is not null)
        {
            code.Append("    /// <summary>The window's end (a date, Unix seconds, or a clock). Wire field time_till.</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter]\n    [global::Community.Zabbix.PowerShell.ZabbixClock]\n    public global::System.DateTimeOffset? Till { get; set; }\n\n");
        }
        if (get.ValueType is not null)
        {
            code.Append("    /// <summary>The value type to read (the history table); a piped item's own <c>ValueType</c> binds here. Wire field history.</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter(ValueFromPipelineByPropertyName = true)]\n");
            code.Append("    public global::Community.Zabbix.").Append(Prefixed(get.ValueType.Kind["enum:".Length..])).Append("? ValueType { get; set; }\n\n");
        }
    }

    // A search parameter of a Get-: the property it is, the field it searches, the read record's member (or the list's
    // element member) that holds the field's text, and the list and its select option when the field is an element's.
    private sealed record SearchParameter(string Property, string Wire, FieldDescription Field, string Value, string? List, bool ListIsList, string? Select, string? Alias = null);

    // The parameters every Get- has besides the ones it declares itself: the base's, the engine's paging and the
    // common parameters, which a search parameter's name must not repeat.
    private static readonly HashSet<string> s_getReserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "Name", "Id", "Filter", "SortField", "SortOrder", "Include", "Connection", "InputObject", "First", "Skip", "IncludeTotalCount",
        "Verbose", "Debug", "ErrorAction", "WarningAction", "InformationAction", "ProgressAction", "ErrorVariable", "WarningVariable",
        "InformationVariable", "OutVariable", "OutBuffer", "PipelineVariable", "WhatIf", "Confirm",
    };

    // Each searchable field of the get (its record's searchable list, else every field of its read record) as a
    // parameter: a field the read record holds, or one of the elements of a list it holds (host.get searches its
    // interfaces' ip, dns, port and error), never a secret (the reply does not carry it) and never the name -Name
    // already selects by. A name the class already declares, as a parameter or an alias, or that hides a PSCmdlet member,
    // is not taken: the field stays reachable through -Filter.
    private List<SearchParameter> SearchParametersOf(GetShape get, string declared)
    {
        EntityInfo entity = get.Entity;
        HashSet<string> taken = new(s_getReserved, StringComparer.OrdinalIgnoreCase);
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(declared, @"public (?:override )?\S+ (\w+) \{ get; set; \}|Alias\(([^)]*)\)"))
        {
            if (match.Groups[1].Success) taken.Add(match.Groups[1].Value);
            else foreach (string alias in match.Groups[2].Value.Split(',')) taken.Add(alias.Trim().Trim('"'));
        }
        IEnumerable<string> wires = entity.GetParameters.Searchable is { Length: > 0 } listed ? listed : entity.Read.Fields.Select(f => f.Wire);
        var search = new List<SearchParameter>();
        foreach (string wire in wires)
        {
            if (wire == entity.NameField) continue;
            (FieldDescription? field, FieldDescription? list) = SearchFieldOf(entity, wire);
            // Plain text only: a typed field (a duration, a port, a key) is the SDK's type wherever else a command takes it,
            // and a parameter name keeps one type across the modules (SD03); a secret or a community is never a parameter
            // the user writes in clear.
            if (field is null || field.Secret || ZabbixTypesEmitter.IsCommunity(field) || field.Kind != "string") continue;
            string? select = null;
            if (list is not null)
            {
                string option = "select" + char.ToUpperInvariant(list.Wire[0]) + list.Wire[1..];
                select = entity.GetParameters.Fields.FirstOrDefault(f => f.Wire == option && f.Kind.StartsWith(ZabbixTypedFields.Output, StringComparison.Ordinal))?.Name;
                if (select is null) continue;
            }
            // The visible name is -DisplayName here as on New- and Set- (CmdletPropertyName), so one name finds what the other
            // commands wrote; the record's own member name (VisibleName) stays as an alias.
            bool display = list is null && CmdletsOf(entity.Object)?.Names is { } names && wire == names.Display;
            string property = display ? DisplayNameParameter : field.Name;
            if (HidesCmdletMember(property) || !taken.Add(property)) continue;
            string? alias = display && field.Name != property && taken.Add(field.Name) ? field.Name : null;
            string text = "." + field.Name;
            search.Add(new(property, wire, field, text, list?.Name, list?.Kind.StartsWith("list:", StringComparison.Ordinal) == true, select, alias));
        }
        return search;
    }

    // The field a get searches under a wire name: the read record's own, else the one record (or list of records) it holds
    // that has the field, as the SDK's search conditions read it (ZabbixApiEmitter.FieldOf): a wire two of them have is
    // not taken.
    private (FieldDescription? Field, FieldDescription? List) SearchFieldOf(EntityInfo entity, string wire)
    {
        if (entity.Read.Fields.FirstOrDefault(f => f.Wire == wire) is { } own) return (own, null);
        (FieldDescription Field, FieldDescription List)[] nested = [.. entity.Read.Fields
            .Select(f => (Holder: f, Element: f.Kind.StartsWith("list:object:", StringComparison.Ordinal) ? f.Kind["list:object:".Length..] : f.Kind.StartsWith("object:", StringComparison.Ordinal) ? f.Kind["object:".Length..] : null))
            .Where(f => f.Element is not null)
            .SelectMany(f => api.Types.FirstOrDefault(t => t.Name == f.Element) is { } type ? type.Fields.Where(n => n.Wire == wire).Select(n => (n, f.Holder)) : [])];
        return nested.Length == 1 ? nested[0] : (null, null);
    }

    // The search parameters and SearchTerms, which hands the bound ones to the base.
    private static void EmitGetSearch(StringBuilder code, GetShape get, List<SearchParameter> search)
    {
        if (search.Count == 0 && get.Key is null) return;
        string entityType = get.EntityType;
        foreach (SearchParameter parameter in search)
        {
            // The field by the property the objects show it under (ResourceName), never by its wire name (resourcename).
            code.Append("    /// <summary>Selects the objects whose <c>").Append(parameter.Field.Name).Append("</c>")
                .Append(parameter.List is null ? string.Empty : " (on one of their " + Prose(parameter.List) + ")")
                .Append(" matches one of these patterns, as -like matches text: the whole value, ignoring case; * and ? are wildcards.");
            if (get.Service.Object == "image" && parameter.Wire == "image")
                code.Append(" Requests the Base64 image data and matches it locally before paging. Use -Id to limit the download. -IncludeTotalCount counts the matches.");
            else
            {
                if (parameter.Field.Summary is { Length: > 0 } summary) code.Append(' ').Append(Doc(summary, parameter.Wire));
                if (get.Service.Object == "item" && parameter.Wire is "lastvalue" or "prevvalue")
                    code.Append(" Matches returned values locally before paging. Limit the request by host or item ID. -IncludeTotalCount counts the matches.");
            }
            code.Append("</summary>\n");
            Obsolete(code, parameter.Field);
            code.Append("    [global::System.Management.Automation.Parameter]\n");
            if (parameter.Alias is not null) code.Append("    [global::System.Management.Automation.Alias(").Append(Lit(parameter.Alias)).Append(")]\n");
            code.Append("    [global::System.Management.Automation.SupportsWildcards]\n");
            code.Append("    public string[]? ").Append(parameter.Property).Append(" { get; set; }\n").Append(Restored(parameter.Field)).Append('\n');
        }
        code.Append("    /// <inheritdoc/>\n");
        code.Append("    private protected override global::System.Collections.Generic.IReadOnlyList<ZabbixSearchTerm<").Append(entityType).Append(">> SearchTerms()\n    {\n");
        code.Append("        var terms = new global::System.Collections.Generic.List<ZabbixSearchTerm<").Append(entityType).Append(">>();\n");
        foreach (SearchParameter parameter in search)
        {
            string values = parameter.List is null
                ? "static entity => [entity" + parameter.Value + "]"
                : parameter.ListIsList
                    ? "static entity => entity." + parameter.List + " is { } list ? global::System.Linq.Enumerable.Select(list, static element => element" + parameter.Value + ") : []"
                    : "static entity => entity." + parameter.List + " is { } held ? [held" + parameter.Value + "] : []";
            Obsolete(code, parameter.Field).Append("        if (").Append(parameter.Property).Append(" is { Length: > 0 } @").Append(Local(parameter.Property)).Append(") terms.Add(new(")
                .Append(Lit(parameter.Wire)).Append(", @").Append(Local(parameter.Property)).Append(", ").Append(values).Append("));\n").Append(Restored(parameter.Field));
        }
        if (get.Key is not null)
            code.Append("        if (Key is { Length: > 0 } key && AnyWildcard(key)) terms.Add(new(").Append(Lit(get.Key.Wire)).Append(", key, static entity => [entity.").Append(get.Key.Name).Append("?.ToString()]));\n");
        code.Append("        return terms;\n    }\n\n");
    }

    // -Key: the keys an item, a discovery rule or a prototype of either has, in every set, so it narrows -Host, -Name and
    // the rest. Keys with no wildcard are matched exactly (filter.key_), each checked against the SDK's key grammar as
    // Send-ZbxData's and Start-ZbxWatch's -Key are; a key with * or ? is a pattern, searched as the other search
    // parameters are (SearchTerms), its brackets literal. Not from the pipeline: a piped item's own Key would narrow a
    // read that its ItemId already selects.
    private static void EmitGetKey(StringBuilder code, GetShape get)
    {
        if (get.Key is null) return;
        code.Append("    /// <summary>The keys to select (<c>system.cpu.load[all,avg1]</c>): a key is matched exactly, as Zabbix stores it, and a key with <c>*</c> or <c>?</c> is a pattern matched as -like matches text, its brackets literal (<c>system.cpu.*</c>); combines with the other parameters. Wire field ")
            .Append(get.Key.Wire).Append(".</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter]\n");
        code.Append("    [global::System.Management.Automation.SupportsWildcards]\n");
        // An exact key is read by the item key grammar at binding; a pattern binds as written.
        code.Append("    [global::Community.Zabbix.PowerShell.ZabbixItemKeyPattern]\n");
        // An item's keys complete from the server's items, on -Host when it is given (ZabbixItemKeyCompleterAttribute, item.get).
        if (get.Service.Object == "item") code.Append("    [global::Community.Zabbix.PowerShell.ZabbixItemKeyCompleter(HostParameter = \"HostReference\")]\n");
        code.Append("    public string[]? Key { get; set; }\n\n");
    }

    // ApplyEntityFilters always overrides (not just when the entity has its own -Include/-Editable): folding
    // the sort (-SortField and -SortOrder) and the search parameters onto an existing parameters instance needs `with`,
    // which only compiles against the concrete record type this generated class knows (TParameters is generic in the
    // base — see ZabbixGetCmdlet's doc comment on ApplyEntityFilters). SortWire()/SearchDictionary() are the base's plain
    // helpers.
    private void EmitApplyEntityFilters(StringBuilder code, GetShape get, List<SearchParameter> search)
    {
        string parametersType = get.ParametersType;
        code.Append("    /// <inheritdoc/>\n    private protected override ").Append(parametersType).Append(" ApplyEntityFilters(").Append(parametersType).Append(" parameters)\n    {\n");
        code.Append("        if (SortWire(parameters.Sort) is { } sort) parameters = parameters with { Sort = sort };\n");
        if (get.Entity.IdKind != "id")
            code.Append("        if (Id is { Length: > 0 } ids) parameters = parameters with { Filter = parameters.Filter with { ").Append(get.Entity.IdMember).Append(" = ids } };\n");
        if (search.Count > 0 || get.Key is not null)
        {
            code.Append("        if (parameters.Search.Count == 0 && SearchDictionary() is { } search) parameters = parameters with { Search = new(search), SearchWildcardsEnabled = true };\n");
            if (get.Service.Object == "image" && search.Any(s => s.Property == "ImageData"))
                code.Append("        if (ImageData is { Length: > 0 }) parameters = parameters with { SelectImage = global::Community.Zabbix.ZabbixOutput.Extend };\n");
            // A field of a list the object holds (a host's interfaces' ip) is matched on the list, which the reply then carries.
            foreach (IGrouping<string, SearchParameter> nested in search.Where(s => s.Select is not null).GroupBy(s => s.Select!, StringComparer.Ordinal))
            {
                code.Append("        if (").Append(string.Join(" || ", nested.Select(s => s.Property + " is { Length: > 0 }"))).Append(") parameters = parameters with { ")
                    .Append(nested.Key).Append(" = parameters.").Append(nested.Key).Append(" ?? global::Community.Zabbix.ZabbixOutput.Extend };\n");
            }
        }
        foreach (FieldDescription field in get.Selects)
            Obsolete(code, field).Append("        if (Includes(Include, ").Append(Lit(IncludeName(field))).Append(")) parameters = parameters with { ").Append(field.Name).Append(" = global::Community.Zabbix.ZabbixOutput.Extend };\n").Append(Restored(field));
        foreach ((GetSwitch option, FieldDescription field) in get.Switches)
        {
            // The ids of a scope's records say the scope too: the get reads them only with its option (usermacro.get
            // ignores globalmacroids without globalmacro, and would answer every host's macros).
            string scoped = CmdletsOf(get.Service.Object)?.Scope is { } scope && scope.Select == field.Wire && get.Filters.FirstOrDefault(f => f.Field.Wire == scope.Id + "s").Field is { } scopeIds
                ? " || " + Singular(scopeIds) + " is not null" : string.Empty;
            // A switch whose false asks for something of its own is sent as written; any other only when it is on.
            if (option.TakesFalse)
            {
                code.Append("        if (MyInvocation.BoundParameters.ContainsKey(nameof(").Append(option.Parameter).Append("))) parameters = parameters with { ").Append(field.Name).Append(" = ").Append(option.Parameter).Append(".IsPresent };\n");
                continue;
            }
            code.Append("        if (").Append(option.Parameter).Append(".IsPresent").Append(scoped).Append(") parameters = parameters with { ").Append(field.Name).Append(" = true };\n");
        }
        foreach ((GetList option, FieldDescription field) in get.Lists)
            Obsolete(code, field).Append("        if (").Append(option.Parameter).Append(" is { Length: > 0 }) parameters = parameters with { ").Append(field.Name).Append(" = ").Append(option.Parameter).Append(" };\n").Append(Restored(field));
        foreach ((GetFilter filter, FieldDescription field, bool option) in get.Conditions)
        {
            code.Append("        if (").Append(filter.Parameter).Append(" is { } @").Append(Local(filter.Parameter)).Append(") parameters = parameters with { ");
            if (option) code.Append(field.Name).Append(" = @").Append(Local(filter.Parameter)).Append(" };\n");
            else code.Append("Filter = parameters.Filter with { ").Append(field.Name).Append(" = @").Append(Local(filter.Parameter)).Append(" } };\n");
        }
        foreach (FieldDescription field in get.TagFilters)
            code.Append("        if (").Append(Singular(field)).Append(" is not null) parameters = parameters with { ").Append(field.Name).Append(" = ").Append(Singular(field)).Append(" };\n");
        if (HasTagEvaluation(get))
            code.Append("        if (TagEvaluationType is { } evaluation) parameters = parameters with { ").Append(get.TagEvaluation!.Name).Append(" = evaluation };\n");
        if (get.From is not null)
            code.Append("        if (From is { } from) parameters = parameters with { ").Append(get.From.Name).Append(" = from };\n");
        if (get.Till is not null)
            code.Append("        if (Till is { } till) parameters = parameters with { ").Append(get.Till.Name).Append(" = till };\n");
        if (get.ValueType is not null)
            code.Append("        if (ValueType is { } valueType) parameters = parameters with { ").Append(get.ValueType.Name).Append(" = valueType };\n");
        if (get.Key is not null)
            code.Append("        if (Key is { Length: > 0 } key && !AnyWildcard(key)) parameters = parameters with { Filter = parameters.Filter with { ").Append(get.Key.Name).Append(" = ExactKeys(key) } };\n");
        if (LimitsById(get.Service.Object, get.Entity))
            code.Append("        if (parameters.Limit is null && ServerLimit is { } limit) parameters = parameters with { Limit = limit };\n");
        code.Append("        return parameters;\n    }\n\n");
    }

    // Query: the objects, written to the pipeline as each page arrives where
    // the client pages the get (ADR 0033), so Select-Object -First stops the read at the wire; a cursor get whose sort
    // the caller set, which its EnumerateAsync refuses, and a get that doesn't page read one reply.
    private static void EmitGetQuery(StringBuilder code, GetShape get, ZabbixPaging paging)
    {
        string parametersType = get.ParametersType;
        ServiceDescription service = get.Service;
        code.Append("    /// <inheritdoc/>\n");
        code.Append("    private protected override void Query(ZabbixClient client, ").Append(parametersType).Append(" parameters)\n    {\n");
        if (paging == ZabbixPaging.Cursor)
            code.Append("        if (parameters.Sort is null) { WriteAll(cancellationToken => client.").Append(service.Property).Append(".EnumerateAsync(parameters, cancellationToken), parameters); return; }\n");
        if (paging == ZabbixPaging.ByIds)
            code.Append("        WriteAll(cancellationToken => client.").Append(service.Property).Append(".EnumerateAsync(parameters, cancellationToken), parameters);\n    }\n\n");
        else
            code.Append("        WriteAll(cancellationToken => client.").Append(service.Property).Append(".ListAsync(parameters, cancellationToken), parameters);\n    }\n\n");
        code.Append("    /// <inheritdoc/>\n");
        code.Append("    private protected override global::System.Threading.Tasks.Task<long> CountAsync(ZabbixClient client, ").Append(parametersType)
            .Append(" parameters, global::System.Threading.CancellationToken cancellationToken)\n    {\n        global::System.ArgumentNullException.ThrowIfNull(client);\n        return client.")
            .Append(service.Property).Append(".LongCountAsync(parameters, cancellationToken);\n    }\n");
    }

    // The reference filters, resolved to ids in one .get each before the selection is sent.
    private void EmitApplyReferenceFilters(StringBuilder code, GetShape get)
    {
        string parametersType = get.ParametersType;
        List<(FieldDescription Field, string Concept, EntityInfo? Target)> idOptions = get.Filters;
        if (idOptions.Count == 0) return;
        code.Append("\n    /// <inheritdoc/>\n    private protected override bool HasReferenceFilters => ")
            .Append(string.Join(" || ", idOptions.Select(o => (o.Target is not null ? FilterProperty(o.Concept) : Singular(o.Field)) + " is not null"))).Append(";\n\n");
        code.Append("    /// <inheritdoc/>\n    private protected override async global::System.Threading.Tasks.Task<").Append(parametersType)
            .Append("> ApplyReferenceFiltersAsync(").Append(parametersType).Append(" parameters, global::System.Threading.CancellationToken cancellationToken)\n    {\n");
        foreach ((FieldDescription field, string concept, EntityInfo? target) in idOptions)
        {
            if (target is not null)
            {
                string referenceEntityType = Qualified(target.Read.Name);
                code.Append("        if (").Append(FilterProperty(concept)).Append(" is not null) parameters = parameters with { ").Append(field.Name)
                    .Append(" = [.. await ResolveAsync<").Append(referenceEntityType).Append(">(").Append(FilterProperty(concept))
                    .Append(", cancellationToken).ConfigureAwait(false)] };\n");
            }
            else
            {
                code.Append("        if (").Append(Singular(field)).Append(" is not null) parameters = parameters with { ").Append(field.Name).Append(" = [.. ").Append(Singular(field)).Append("] };\n");
            }
        }
        code.Append("        return parameters;\n    }\n");
    }

    // The entity a Get- filter selects by: the object its option's id refers to (the option's wire less its "s": hostids
    // is a hostid, references in the description, a template's groupids its template groups), else the entity the
    // concept spells but for case (Graph -> graph, MediaType -> mediatype); null when neither names one (alert.get's
    // objectids, whose object varies with another field), and the filter takes raw ids. The concept is the option's name
    // less "Ids" (GetFilters).
    private EntityInfo? TryGetFilterEntity(string ownerObject, string concept)
    {
        FieldDescription? option = _entityByObject.TryGetValue(ownerObject, out EntityInfo? owner)
            ? owner.GetParameters.Fields.FirstOrDefault(f => f.Kind == "list:id" && (f.Name == concept + "Ids" || f.Name == concept))
            : null;
        if (option is not null)
        {
            string id = option.Wire.EndsWith("s", StringComparison.Ordinal) ? option.Wire.Substring(0, option.Wire.Length - 1) : option.Wire;
            if (_ownedIdObjects.TryGetValue((ownerObject, id), out string? owned) || _idObjects.TryGetValue(id, out owned))
                return _entityByObject.GetValueOrDefault(owned);
        }
        // A case-insensitive key scan rather than lower-casing the concept (CA1308: a culture-sensitive transform is the
        // wrong tool for an ASCII object-name comparison; the entity table is small).
        foreach (KeyValuePair<string, EntityInfo> candidate in _entityByObject)
        {
            if (string.Equals(candidate.Key, concept, StringComparison.OrdinalIgnoreCase)) return candidate.Value;
        }
        return null;
    }

    private void EmitGetFilterParameter(StringBuilder code, FieldDescription field, string concept, EntityInfo? target, bool required, string idType)
    {
        if (target is not null)
        {
            string entityType = Qualified(target.Read.Name);
            // The object in the reader's words (network discovery rule), never the API's (drule).
            string noun = HelpOf(target.Object)?.Noun ?? Prose(target.Noun);
            code.Append("    /// <summary>Filters by ").Append(noun).Append(": ids, names, or objects (e.g. from Get-Zbx").Append(target.Noun)
                .Append(").").Append(required ? " Required." : string.Empty)
                .Append(" From the pipeline it takes a piped ").Append(noun).Append(" itself, or the ").Append(concept)
                .Append("Id of an object that is not a Zabbix record; another Zabbix record's ").Append(concept).Append("Id is ignored.")
                .Append(" Wire field ").Append(field.Wire).Append(".</summary>\n");
            // What the help says binds is what ZabbixGetCmdlet.DropForeignReferences keeps: the binder matches the property
            // name alone, and the command unbinds a reference another Zabbix record carried and gives a record of the
            // filter's own object to the filter whatever its id property is called (Route: a discovery rule's ItemId).
            // Piped from Get-Zbx<Target> (e.g. Get-ZbxHost | Get-ZbxItem) binds by property name, not by position/value: the
            // <Concept>Id alias below is the property the piped object itself carries (Get-ZbxHost's own HostId), and
            // ValueFromPipelineByPropertyName has to be present too or PowerShell never even looks (an alias alone only
            // helps a named argument).
            // Mandatory in every set, -Filter's included: one [Parameter] in no set is what PowerShell's binder defers to
            // the pipeline (per-set Mandatory makes a piped Get-ZbxHost | Get-ZbxHostDashboard fail).
            code.Append(required ? "    [global::System.Management.Automation.Parameter(Mandatory = true, ValueFromPipelineByPropertyName = true)]\n" : "    [global::System.Management.Automation.Parameter(ValueFromPipelineByPropertyName = true)]\n");
            List<string> aliases = [concept + "Id"];
            // A concept that would hide a PSCmdlet member (-Host) is the property <Concept>Reference and keeps its spelling.
            string property = FilterProperty(concept);
            if (property != concept) aliases.Insert(0, concept);
            aliases.RemoveAll(alias => string.Equals(alias, property, StringComparison.OrdinalIgnoreCase));
            code.Append("    [global::System.Management.Automation.Alias(").Append(string.Join(", ", aliases.Distinct(StringComparer.OrdinalIgnoreCase).Select(Lit))).Append(")]\n");
            code.Append("    [ZabbixReference<").Append(entityType).Append(">]\n");
            code.Append("    [ZabbixCompleter<").Append(entityType).Append(">]\n");
            code.Append("    public global::Community.Zabbix.PowerShell.ZabbixReference<").Append(entityType).Append(">[]? ").Append(property).Append(" { get; set; }\n\n");
        }
        else
        {
            code.Append("    /// <summary>Filters by ").Append(Prose(Singular(field)))
                .Append(idType == "ulong" ? " (ids only: the object type these ids refer to varies, so names cannot be resolved). Wire field " : " (ids only: no command reads the object by name). Wire field ")
                .Append(field.Wire).Append(".</summary>\n");
            code.Append(required ? "    [global::System.Management.Automation.Parameter(Mandatory = true)]\n" : "    [global::System.Management.Automation.Parameter]\n");
            code.Append(IdCompleterOfType(idType));
            code.Append("    public ").Append(idType).Append("[]? ").Append(Singular(field)).Append(" { get; set; }\n\n");
        }
    }

    // New-ZbxHost's single-interface shorthand: -InterfaceType/-InterfaceIP/-InterfaceDns/
    // -InterfacePort/-UseIP build exactly one interface, the most common way scripts create a host in one line, which
    // -Interface (a typed ZabbixHostInterfaceRequest[], the "list:object" shape Param() emits) cannot express. The
    // shorthand is additive, not exclusive: passing both -Interface and the shorthand appends the shorthand-built
    // interface to whatever -Interface already carries. The object and its list field are the description's
    // cmdlets.objects.<object>.interfaceShorthand.

    private void EmitNew(StringBuilder code, ServiceDescription service, EntityInfo entity)
    {
        TypeDescription? request = _byObjectRole[(service.Object, "request")].FirstOrDefault(t => t.Method == service.Object + ".create");
        if (request is null) { _problems.Add(new(ZabbixDiagnostics.NotGenerated, "create is a method of " + service.Object + " but no *CreateRequest is described", service.Object, null)); return; }
        string entityType = Qualified(entity.Read.Name);
        string requestType = Qualified(request.Name);
        List<(FieldDescription Field, ParamInfo Info)> parameters = Superseding([.. request.Fields.Select(f => (f, Param(f, request.Name, service.Object))).Where(p => p.Item2 is not null).Select(p => (p.f, p.Item2!))]);
        HashSet<string> siblingNames = [.. parameters.Select(p => p.Field.Name)];
        List<NestedSecrets> nested = NestedSecretsOf(service.Object, parameters, siblingNames, update: false, report: true);
        FieldDescription? shorthandField = CmdletsOf(service.Object)?.InterfaceShorthand is { } shorthand ? parameters.Select(p => p.Field).FirstOrDefault(f => f.Wire == shorthand) : null;
        List<(FieldDescription Field, ParamInfo Info)> escapableRequired = [.. parameters.Where(p => IsEscapableRequired(service.Object, p.Field))];
        ScopeInfo? scope = ScopeOf(service, entity, "create");

        EmitNewHelp(code, service, entity, parameters, siblingNames, scope);
        code.Append("[global::System.Management.Automation.Cmdlet(global::System.Management.Automation.VerbsCommon.New, \"Zbx").Append(entity.Noun).Append("\", DefaultParameterSetName = ZabbixParameterSets.Fields, SupportsShouldProcess = true, ConfirmImpact = global::System.Management.Automation.ConfirmImpact.Medium)]\n");
        code.Append("[global::System.Management.Automation.OutputType(typeof(").Append(entityType).Append("))]\n");
        // Partial: a hand-written part may add to a generated New- (Commands/NewZbxTokenCommand.Generate.cs).
        code.Append(GeneratedCode).Append("public sealed partial class NewZbx").Append(entity.Noun).Append("Command : ZabbixNewCmdlet<").Append(entityType).Append(">\n{\n");
        Dictionary<FieldDescription, int> positions = CreatePositions(entity, parameters);
        FieldDescription? severalNames = SeveralNames(entity, parameters);
        foreach ((FieldDescription field, ParamInfo info) in parameters)
        {
            var parameter = new StringBuilder();
            EmitParameter(parameter, service.Object, field, info, siblingNames, create: true, position: positions.TryGetValue(field, out int at) ? at : null, several: field == severalNames);
            code.Append(scope is null ? parameter.ToString() : InSets(parameter.ToString(), scope.Takes(field), scope, s_newSets));
        }
        if (severalNames is not null)
            code.Append("    /// <inheritdoc/>\n    private protected override string[]? CreatedNames => ").Append(CmdletPropertyName(service.Object, severalNames)).Append(";\n\n");
        EmitCredentialParameters(code, service.Object, parameters);
        EmitNestedSecretParameters(code, nested);
        var properties = new StringBuilder();
        EmitPropertiesParameter(properties, create: true, scoped: scope is not null);
        code.Append(properties);
        if (scope is not null)
        {
            List<(string Typed, string Property)> outOfScope = OutOfScope(service.Object, scope, parameters, update: false);
            code.Append("    /// <summary>Creates a ").Append(scope.Entry.Noun).Append(" instead, with ").Append(scope.Method.Api).Append(". ").Append(scope.Entry.Summary).Append(" The parameters a ").Append(scope.Entry.Noun)
                .Append(" has no field for (").Append(string.Join(", ", outOfScope.Select(name => "-" + name.Typed))).Append(") are not in the switch's parameter set, and are refused beside it with -AdditionalProperty.</summary>\n");
            code.Append(ParameterAttribute).Append("(Mandatory = true, ParameterSetName = ").Append(Lit(scope.SwitchSet)).Append(")]\n");
            code.Append("    public global::System.Management.Automation.SwitchParameter ").Append(scope.Switch).Append(" { get; set; }\n\n");
            EmitScopeShapeOf(code, entityType, scope, scope.Switch + ".IsPresent");
            code.Append("    // The request of -").Append(scope.Switch).Append(": ").Append(scope.Method.Api).Append("'s, from the parameters it has a field for.\n");
            code.Append("    private object BuildScopedRequest()\n    {\n");
            // Guard the request against out-of-scope fields.
            foreach ((string typed, string property) in outOfScope)
            {
                code.Append("        if (MyInvocation.BoundParameters.ContainsKey(nameof(").Append(property).Append("))) throw new global::Community.Zabbix.PowerShell.ZabbixParameterException(\"ZabbixParameterOutOfScope\", nameof(").Append(property).Append("), ")
                    .Append(Lit("-" + typed + " is a field of a " + scope.Entry.Other + ", and a " + scope.Entry.Noun + " has none: leave it out.")).Append(");\n");
            }
            EmitRequiredFieldValidation(code, "        ", service.Object, Qualified(scope.Request!.Name), [.. scope.Parameters.Where(p => IsEscapableRequired(service.Object, p.Field))]);
            code.Append("        return global::Community.Zabbix.PowerShell.ZabbixPropertyOverrides.Apply(").Append(ScopeRequest(service.Object, scope, update: false)).Append(", AdditionalProperty);\n    }\n\n");
        }
        if (shorthandField is not null) EmitHostInterfaceShorthandParameters(code);
        bool hasReference = parameters.Any(p => p.Info.Reference is not null || p.Info.Scalar is not null);
        if (hasReference)
        {
            code.Append("    /// <inheritdoc/>\n    private protected override async global::System.Threading.Tasks.Task<object> BuildRequestAsync(global::System.Threading.CancellationToken cancellationToken)\n    {\n");
            if (scope is not null) code.Append("        if (").Append(scope.Switch).Append(".IsPresent) return BuildScopedRequest();\n");
            EmitRequiredFieldValidation(code, "        ", service.Object, requestType, escapableRequired);
            EmitCredentialCheck(code, "        ", service.Object, parameters);
            code.Append("        var request = new ").Append(requestType).Append("\n        {\n");
            foreach ((FieldDescription field, ParamInfo info) in parameters) Obsolete(code, field).Append("            ").Append(field.Name).Append(" = ").Append(field == severalNames ? "CurrentName ?? string.Empty" : NestedSecretsAware(nested, field, AssignWithShorthand(service.Object, field, info, shorthandField))).Append(",\n").Append(Restored(field));
            code.Append("        };\n");
            if (MainInterfaceOf(service.Object, parameters) is { } polled)
            {
                // An item polled through an interface and created on a host without -Interface is polled through the host's
                // main interface of the type the item's type needs (ZabbixMainInterface), read once per host; a host
                // without one is that host's error, and the next piped host is still created.
                code.Append("        request = global::Community.Zabbix.PowerShell.ZabbixPropertyOverrides.Apply(request, AdditionalProperty);\n");
                code.Append("        if (").Append(polled.Interface).Append(" is null && !IsBound(nameof(").Append(polled.Interface).Append(")) && ").Append(polled.Host)
                    .Append(" is not null && request.").Append(polled.Field.Name).Append(" is null && global::Community.Zabbix.PowerShell.ZabbixMainInterface.TypeFor(request.").Append(polled.Type.Name).Append(") is { } interfaceType)\n");
                code.Append("            request.").Append(polled.Field.Name).Append(" = await global::Community.Zabbix.PowerShell.ZabbixMainInterface.FindAsync(ZabbixClient, request.").Append(polled.HostField.Name)
                    .Append(", interfaceType, cancellationToken).ConfigureAwait(false);\n");
                code.Append("        return request;\n    }\n");
            }
            else
            {
                code.Append("        return global::Community.Zabbix.PowerShell.ZabbixPropertyOverrides.Apply(request, AdditionalProperty);\n    }\n");
            }
        }
        else
        {
            code.Append("    /// <inheritdoc/>\n    private protected override global::System.Threading.Tasks.Task<object> BuildRequestAsync(global::System.Threading.CancellationToken cancellationToken)\n    {\n        try\n        {\n");
            if (scope is not null) code.Append("            if (").Append(scope.Switch).Append(".IsPresent) return global::System.Threading.Tasks.Task.FromResult(BuildScopedRequest());\n");
            EmitRequiredFieldValidation(code, "            ", service.Object, requestType, escapableRequired);
            EmitCredentialCheck(code, "            ", service.Object, parameters);
            code.Append("            return global::System.Threading.Tasks.Task.FromResult<object>(global::Community.Zabbix.PowerShell.ZabbixPropertyOverrides.Apply(new ").Append(requestType).Append("\n            {\n");
            foreach ((FieldDescription field, ParamInfo info) in parameters) Obsolete(code, field).Append("                ").Append(field.Name).Append(" = ").Append(field == severalNames ? "CurrentName ?? string.Empty" : NestedSecretsAware(nested, field, AssignWithShorthand(service.Object, field, info, shorthandField))).Append(",\n").Append(Restored(field));
            code.Append("            }, AdditionalProperty));\n        }\n");
            // A record that cannot make a request (a required field missing) is that record's error, as an awaited throw is.
            code.Append("        catch (global::Community.Zabbix.PowerShell.ZabbixParameterException refused)\n        {\n            return global::System.Threading.Tasks.Task.FromException<object>(refused);\n        }\n    }\n");
        }
        // The held requests go to the client's batched create (ZabbixBatchOptions), one id per request
        code.Append("\n    /// <inheritdoc/>\n    private protected override global::System.Threading.Tasks.Task<ZabbixCreateOutcome> CreateAsync(global::System.Collections.Generic.IReadOnlyList<object> requests, global::Community.Zabbix.ZabbixBatchOptions options, global::System.Threading.CancellationToken cancellationToken)\n");
        if (scope is not null)
        {
            code.Append("        => ").Append(scope.Switch).Append(".IsPresent\n");
            code.Append("            ? CreatedAsync<").Append(Qualified(scope.Request!.Name)).Append(">(requests, batch => global::Community.Zabbix.PowerShell.ZabbixIdValues.OfAsync(ZabbixClient.").Append(service.Property).Append('.').Append(scope.Method.Name).Append("(batch, options, cancellationToken)),\n");
            code.Append("                async one => global::Community.Zabbix.PowerShell.ZabbixIdValues.Of(await ZabbixClient.").Append(service.Property).Append('.').Append(scope.Method.Name).Append("(one, cancellationToken).ConfigureAwait(false)))\n");
            code.Append("            : CreatedAsync<").Append(requestType).Append(">(requests, batch => global::Community.Zabbix.PowerShell.ZabbixIdValues.OfAsync(ZabbixClient.").Append(service.Property).Append(".CreateAsync(batch, options, cancellationToken)),\n");
            code.Append("                async one => global::Community.Zabbix.PowerShell.ZabbixIdValues.Of(await ZabbixClient.").Append(service.Property).Append(".CreateAsync(one, cancellationToken).ConfigureAwait(false)));\n");
        }
        else
        {
            code.Append("        => CreatedAsync<").Append(requestType).Append(">(requests, batch => global::Community.Zabbix.PowerShell.ZabbixIdValues.OfAsync(ZabbixClient.").Append(service.Property).Append(".CreateAsync(batch, options, cancellationToken)),\n");
            code.Append("            async one => global::Community.Zabbix.PowerShell.ZabbixIdValues.Of(await ZabbixClient.").Append(service.Property).Append(".CreateAsync(one, cancellationToken).ConfigureAwait(false)));\n");
        }
        if (shorthandField is not null) EmitHostInterfaceShorthandMerge(code);
        EmitNestedSecretsMethods(code, nested);
        // -WhatIf and the prompt name the object to create (host 'web-01'), so a piped row shows what it binds.
        if (parameters.Select(p => p.Field).FirstOrDefault(f => f.Wire == entity.NameField && IsNameText(f)) is { } nameField)
        {
            code.Append("\n    /// <inheritdoc/>\n    private protected override string? CreatedName => ").Append(nameField == severalNames ? "CurrentName" : CmdletPropertyName(service.Object, nameField)).Append(nameField.Kind == "string" ? string.Empty : "?.ToString()")
                .Append(" ?? AdditionalProperty?[").Append(Lit(nameField.Wire)).Append("]?.ToString();\n");
        }
        code.Append("}\n\n");
    }

    // What a New- needs to poll through the host's main interface when -Interface is not given: the interface field
    // (InterfaceReference), the host it is created on (a host reference a template can take the place of: an item on a
    // template has no interface) and the item type that says which interface it needs. Null for any other New-.
    private sealed record MainInterface(FieldDescription Field, string Interface, FieldDescription HostField, string Host, FieldDescription Type);

    private MainInterface? MainInterfaceOf(string serviceObject, List<(FieldDescription Field, ParamInfo Info)> parameters)
    {
        FieldDescription? polled = parameters.FirstOrDefault(p => p.Info.IdReference is not null).Field;
        FieldDescription? host = parameters.FirstOrDefault(p => p.Field.Wire == "hostid" && p.Info.Scalar is not null && OwnerTemplate(serviceObject, p.Field) is not null).Field;
        FieldDescription? type = parameters.FirstOrDefault(p => p.Field.Wire == "type" && p.Field.Kind == "enum:ItemType").Field;
        return polled is null || host is null || type is null ? null
            : new(polled, CmdletPropertyName(serviceObject, polled), host, CmdletPropertyName(serviceObject, host), type);
    }

    // The name parameter of a New- whose object needs nothing but its name (a host group, a template group, a user group):
    // one command line says all there is to say about several of them, so -Name takes several and creates one object
    // each, as Remove- and Get- take several names (New-Item -Path's rule). A New- with another required field takes one
    // name: what must differ between two objects is more than the name, and a pipeline of rows says it.
    private FieldDescription? SeveralNames(EntityInfo entity, List<(FieldDescription Field, ParamInfo Info)> parameters)
    {
        FieldDescription? name = parameters.Select(p => p.Field).FirstOrDefault(f => f.Wire == entity.NameField && f.Kind == "string" && f.Required);
        if (name is null || CmdletsOf(entity.Object)?.Names is not null) return null;
        return parameters.Any(p => p.Field != name && (p.Field.Required || _requiredWhen.ContainsKey((entity.Object, p.Field.Wire)))) ? null : name;
    }

    // New-Zbx* takes the object's name first and its next required scalar second
    // (New-ZbxHostGroup Databases, New-ZbxTrigger 'CPU high' 'last(/h/k)>90', New-ZbxAction a Triggers). A rule over
    // the create request: position 0 is the entity's own name field, position
    // 1 the first other required field that is a plain value (not an id, a reference, a list or a record).
    private Dictionary<FieldDescription, int> CreatePositions(EntityInfo entity, List<(FieldDescription Field, ParamInfo Info)> parameters)
    {
        var positions = new Dictionary<FieldDescription, int>();
        FieldDescription? name = parameters.Select(p => p.Field).FirstOrDefault(f => f.Wire == entity.NameField && IsNameText(f));
        if (name is null)
        {
            // An object with no name of its own (a host interface) is created on its host: that comes first.
            if (parameters.FirstOrDefault(p => p.Field.Wire == "hostid" && (p.Info.IsId || p.Info.Scalar is not null) && p.Info.Reference is null) is { Field: { } owner }) positions[owner] = 0;
            return positions;
        }
        positions[name] = 0;
        FieldDescription? second = parameters
            .Where(p => p.Field != name && p.Field.Required && p.Info.Reference is null && !p.Info.IsId && !p.Info.Secret)
            .Select(p => p.Field)
            .FirstOrDefault(f => f.Kind is "string" or "int" or "long" or "double" || f.Kind.StartsWith("enum:", StringComparison.Ordinal));
        if (second is not null && !_requiredWhen.ContainsKey((entity.Object, second.Wire))) positions[second] = 1;
        return positions;
    }

    // A raw-id list the API removed in a later version (maintenance hostids/groupids and
    // usergroup userids, removed in 7.4 — ZabbixApiEmitter's own [ZabbixUnsupported], refused before sending) beside
    // the reference list that replaced it (hosts/groups/users: [{hostid}], accepted by every version). The removed
    // field gets no parameter of its own: the reference parameter (-Host) takes ids too, and sends hosts: [{hostid}]
    // on every version.
    private static List<(FieldDescription Field, ParamInfo Info)> Superseding(List<(FieldDescription Field, ParamInfo Info)> parameters)
    {
        HashSet<string> replacedBy = [.. parameters.Where(p => p.Info.Reference is not null).Select(p => ReferenceAlias(p.Field.Name))];
        return [.. parameters.Where(p => !(p.Field.Kind == "list:id" && p.Field.Removed is not null && replacedBy.Contains(p.Field.Name)))];
    }

    private string AssignWithShorthand(string? serviceObject, FieldDescription field, ParamInfo info, FieldDescription? shorthandField)
    {
        string cmdletProperty = CmdletPropertyName(serviceObject, field);
        // A reference to one object: resolved in the create's own operation, all or nothing (ResolveFieldAsync); unbound, a
        // required one is the placeholder -AdditionalProperty overwrites (EmitRequiredFieldValidation has checked it is there).
        if (info.Scalar is not null)
        {
            string unbound = IsEscapableRequired(serviceObject!, field) ? "0UL" : "(ulong?)null";
            // An owner a template can take the place of is the host, else the template.
            if (OwnerTemplate(serviceObject, field) is { } template)
                unbound = OwnerTemplateProperty + " is null ? " + unbound + " : " + ScalarResolution(template, OwnerTemplateProperty);
            return cmdletProperty + " is null ? " + unbound + " : " + ScalarResolution(info.Scalar, cmdletProperty);
        }
        if (IsCreateSwitch(info, creates: true) && SwitchOf(serviceObject, field) is null) return CreateSwitchValue(cmdletProperty);
        return field == shorthandField
            ? "MergeInterfaces(" + Assign(serviceObject, field, info, cmdletProperty) + ")"
            : CredentialAware(serviceObject, field, Assign(serviceObject, field, info, cmdletProperty));
    }

    // The one id a scalar reference parameter names, resolved as a request field's references are: all of it, or the request
    // is not sent (ResolveFieldAsync names the parameter).
    private string ScalarResolution(EntityInfo referred, string property)
        => "(await ResolveFieldAsync<" + Qualified(referred.Read.Name) + ">([" + property + "], nameof(" + property
            + "), cancellationToken).ConfigureAwait(false))[0]";

    // The object's credential pairs whose two fields the request has, each as (credential parameter, user parameter,
    // password parameter); a pair that names a field the request lacks is reported once, where its parameter would be
    // declared.
    private List<(CredentialPair Pair, string User, string Password)> Credentials(string? serviceObject, List<(FieldDescription Field, ParamInfo Info)> parameters, bool update, bool report = false)
    {
        var found = new List<(CredentialPair, string, string)>();
        foreach (CredentialPair pair in CmdletsOf(serviceObject)?.Credentials ?? [])
        {
            FieldDescription? user = parameters.Select(p => p.Field).FirstOrDefault(f => f.Wire == pair.User);
            FieldDescription? password = parameters.Select(p => p.Field).FirstOrDefault(f => f.Wire == pair.Password);
            if (user is null || password is null)
            {
                if (report) _problems.Add(new(ZabbixDiagnostics.Malformed, "the credential " + pair.Parameter + " names " + pair.User + " and " + pair.Password + ", which are not both fields of the request", serviceObject!, pair.User));
                continue;
            }
            found.Add((pair, CmdletPropertyName(serviceObject, user, update), CmdletPropertyName(serviceObject, password, update)));
        }
        return found;
    }

    // Learn, "Advisory Development Guidelines", AD03: a user name and a password are a Credential parameter, PSCredential with
    // [Credential] (which prompts for what is missing and takes Get-Credential's object). Beside the pair, which stays for
    // a change of one of the two (a password alone) and for a user name with no password (key-based SSH); never bound from
    // a piped object, as no secret is.
    private void EmitCredentialParameters(StringBuilder code, string serviceObject, List<(FieldDescription Field, ParamInfo Info)> parameters, bool update = false)
    {
        foreach ((CredentialPair pair, string user, string password) in Credentials(serviceObject, parameters, update, report: true))
        {
            code.Append("    /// <summary>The user name and the password as one credential (<c>Get-Credential</c>), for -").Append(user).Append(" and -").Append(password)
                .Append(" together: it is given instead of them, never with either.</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter]\n");
            code.Append("    [global::System.Management.Automation.Credential]\n");
            code.Append("    public global::System.Management.Automation.PSCredential? ").Append(pair.Parameter).Append(" { get; set; }\n\n");
        }
    }

    // A credential given with either half of its pair says two things: one ZabbixParameterException, before the request is built.
    private void EmitCredentialCheck(StringBuilder code, string indent, string serviceObject, List<(FieldDescription Field, ParamInfo Info)> parameters, bool update = false)
    {
        foreach ((CredentialPair pair, string user, string password) in Credentials(serviceObject, parameters, update))
        {
            code.Append(indent).Append("if (").Append(pair.Parameter).Append(" is not null && (").Append(user).Append(" is not null || ").Append(password).Append(" is not null))\n");
            code.Append(indent).Append("    throw new global::Community.Zabbix.PowerShell.ZabbixParameterException(\"ZabbixCredentialConflict\", nameof(").Append(pair.Parameter).Append("), ")
                .Append(Lit("-" + pair.Parameter + " gives the user name and the password: leave out -" + user + " and -" + password + ".")).Append(");\n");
        }
    }

    // A credential pair's field from its credential when one is given: the user name, or the password in plain text at the
    // point of use, as a SecureString parameter is decoded.
    private string CredentialAware(string? serviceObject, FieldDescription field, string assigned)
    {
        foreach (CredentialPair pair in CmdletsOf(serviceObject)?.Credentials ?? [])
        {
            if (field.Wire == pair.User) return pair.Parameter + " is not null ? " + pair.Parameter + ".UserName : " + assigned;
            if (field.Wire == pair.Password) return pair.Parameter + " is not null ? " + pair.Parameter + ".GetNetworkCredential().Password : " + assigned;
        }
        return assigned;
    }

    // A list of records whose secrets the owner's New- and Set- take (cmdlets.objects.<object>.nestedSecrets): the list's
    // field and parameter, its element record, each of the element's secret fields (IsSecretName, the rule every
    // SecureString parameter follows) with the enum members that pick the elements which take it (none: every element).
    private sealed record NestedSecrets(FieldDescription List, string ListParameter, TypeDescription Element, List<NestedSecret> Secrets, FieldDescription? WhenField, string? WhenType);

    // One secret of a list's elements, and the members of the list's WhenField enum whose elements take it.
    private sealed record NestedSecret(FieldDescription Field, List<string> Members);

    // The object's nested secret lists its request carries; an entry that names no list of records, a record with no secret,
    // an enum member the element's field does not have, a secret the element does not have or a secret no element takes is
    // reported once, where the parameters would be declared.
    private List<NestedSecrets> NestedSecretsOf(string serviceObject, List<(FieldDescription Field, ParamInfo Info)> parameters, HashSet<string> siblingNames, bool update, bool report = false)
    {
        var found = new List<NestedSecrets>();
        foreach (NestedSecretList entry in CmdletsOf(serviceObject)?.NestedSecrets ?? [])
        {
            FieldDescription? list = parameters.Select(p => p.Field).FirstOrDefault(f => f.Wire == entry.Wire);
            if (list is null || !list.Kind.StartsWith("list:object:", StringComparison.Ordinal) || !_types.TryGetValue(list.Kind[12..], out TypeDescription? element))
            {
                if (report) _problems.Add(new(ZabbixDiagnostics.Malformed, "the nested secrets name " + entry.Wire + ", which is not a list of records of the request", serviceObject, entry.Wire));
                continue;
            }
            List<FieldDescription> fields = [.. element.Fields.Where(f => IsSecretName(f) && f.Kind == "string")];
            if (fields.Count == 0 || fields.Any(secret => siblingNames.Contains(secret.Name)))
            {
                if (report) _problems.Add(new(ZabbixDiagnostics.Malformed, "the nested secrets of " + entry.Wire + " name a record with no secret field, or with one a field of the request is named as", serviceObject, entry.Wire));
                continue;
            }
            FieldDescription? when = null;
            string? whenType = null;
            if (entry.WhenField is { } whenWire)
            {
                when = element.Fields.FirstOrDefault(f => f.Wire == whenWire);
                string? enumName = when is not null && when.Kind.StartsWith("enum:", StringComparison.Ordinal) ? when.Kind[5..] : null;
                EnumDescription? choices = enumName is null ? null : api.Enums.FirstOrDefault(e => e.Name == enumName);
                NestedSecretTaker? stray = entry.Takers.FirstOrDefault(taker => choices is null || !choices.Members.Any(m => m.Name == taker.Member) || (taker.Secret is { } wire && !fields.Exists(f => f.Wire == wire)));
                if (choices is null || entry.Takers.IsEmpty || stray is not null)
                {
                    if (report) _problems.Add(new(ZabbixDiagnostics.Malformed, "the nested secrets of " + entry.Wire + " go to the elements whose " + whenWire + " is " + (stray?.Member ?? "unnamed") + (stray?.Secret is { } named ? " (" + named + ")" : string.Empty) + ", which is not a member of that field's enum or a secret of the element", serviceObject, entry.Wire));
                    continue;
                }
                whenType = Qualified(enumName!);
            }
            List<NestedSecret> secrets = [.. fields.Select(field => new NestedSecret(field, [.. entry.Takers.Where(taker => taker.Secret is null || taker.Secret == field.Wire).Select(taker => taker.Member).Distinct(StringComparer.Ordinal)]))];
            if (when is not null && secrets.FirstOrDefault(secret => secret.Members.Count == 0) is { } untaken)
            {
                if (report) _problems.Add(new(ZabbixDiagnostics.Malformed, "the nested secrets of " + entry.Wire + " give " + untaken.Field.Wire + " to no element", serviceObject, entry.Wire));
                continue;
            }
            found.Add(new(list, CmdletPropertyName(serviceObject, list, update), element, secrets, when, whenType));
        }
        return found;
    }

    // Which elements of the list take a secret, as the help says it: " whose Type is SnmpV1 or SnmpV2c", or nothing for
    // every element.
    private static string Takers(NestedSecrets list, NestedSecret secret)
        => list.WhenField is null ? string.Empty : " whose " + list.WhenField.Name + " is " + string.Join(" or ", secret.Members);

    // Whether an element takes a secret, as the code tests it: element.Type == T.SnmpV1 || element.Type == T.SnmpV2c; true
    // for every element.
    private static string TakesTest(NestedSecrets list, NestedSecret secret)
        => list.WhenField is null ? "true" : string.Join(" || ", secret.Members.Select(member => "element." + list.WhenField.Name + " == " + list.WhenType + "." + member));

    // Each secret of a list's elements as the owner's SecureString parameter, never positional and never taken from a piped
    // object, as no secret is (decisions.md, "secrets are SecureString").
    private static void EmitNestedSecretParameters(StringBuilder code, List<NestedSecrets> nested)
    {
        foreach (NestedSecrets list in nested)
        {
            foreach (NestedSecret secret in list.Secrets)
            {
                code.Append("    /// <summary>").Append(Doc(secret.Field.Summary, secret.Field.Wire)).Append(" Set on every element of -").Append(list.ListParameter).Append(Takers(list, secret))
                    .Append(" that sets none of its own, and decoded only when the request is built: no builder's output carries it.</summary>\n");
                code.Append("    [global::System.Management.Automation.Parameter]\n");
                code.Append("    public global::System.Security.SecureString? ").Append(secret.Field.Name).Append(" { get; set; }\n\n");
            }
        }
    }

    // The list's elements with its secrets set, decoded here, as the request is built, on every element that takes each and
    // sets none of its own. A secret given when the list holds no element that takes it is refused rather than dropped.
    // Each method follows the member before it after a blank line.
    private void EmitNestedSecretsMethods(StringBuilder code, List<NestedSecrets> nested)
    {
        foreach (NestedSecrets list in nested)
        {
            string elementType = Qualified(list.Element.Name);
            string names = string.Join(" and ", list.Secrets.Select(secret => "-" + secret.Field.Name));
            code.Append("\n    // ").Append(names).Append(" on the elements of -").Append(list.ListParameter)
                .Append(" that take them, decoded here, as the request is built; an element that sets its own keeps it.\n");
            code.Append("    private ").Append(elementType).Append("[]? With").Append(list.ListParameter).Append("Secrets(").Append(elementType).Append("[]? elements)\n    {\n");
            code.Append("        if (").Append(string.Join(" && ", list.Secrets.Select(secret => secret.Field.Name + " is null"))).Append(") return elements;\n");
            foreach (NestedSecret secret in list.Secrets)
            {
                code.Append("        if (").Append(secret.Field.Name).Append(" is not null && (elements is null").Append(list.WhenField is null ? string.Empty : " || !global::System.Linq.Enumerable.Any(elements, element => " + TakesTest(list, secret) + ")").Append("))\n");
                code.Append("            throw new global::Community.Zabbix.PowerShell.ZabbixParameterException(\"ZabbixSecretUnused\", nameof(").Append(secret.Field.Name).Append("), ")
                    .Append(Lit("-" + secret.Field.Name + " sets the secret of the elements of -" + list.ListParameter + Takers(list, secret) + ", and -" + list.ListParameter + " gives none: give those elements with -" + list.ListParameter + " too."))
                    .Append(");\n");
            }
            code.Append("        if (elements is null) return elements;\n");
            foreach (NestedSecret secret in list.Secrets)
            {
                code.Append("        string? ").Append(Local(secret.Field.Name)).Append(" = ").Append(secret.Field.Name).Append(" is null ? null : new global::System.Net.NetworkCredential(string.Empty, ")
                    .Append(secret.Field.Name).Append(").Password;\n");
            }
            code.Append("        return [.. global::System.Linq.Enumerable.Select(elements, element => element with\n        {\n");
            foreach (NestedSecret secret in list.Secrets)
            {
                string taken = "element." + secret.Field.Name + " ?? " + Local(secret.Field.Name);
                code.Append("            ").Append(secret.Field.Name).Append(" = ")
                    .Append(list.WhenField is null ? taken : "(" + TakesTest(list, secret) + ") ? " + taken + " : element." + secret.Field.Name).Append(",\n");
            }
            code.Append("        })];\n    }\n");
        }
    }

    // The list's elements with its secrets, where the request takes the list (CreateAsync, BuildRequest). The helper
    // passes null through; a list the request requires (a discovery rule's checks) is checked for before the request is
    // built, or -AdditionalProperty carries it, so the result is asserted as the parameter itself is.
    private static string NestedSecretsAware(List<NestedSecrets> nested, FieldDescription field, string assigned)
        => nested.FirstOrDefault(list => list.List == field) is { } owner
            ? "With" + owner.ListParameter + "Secrets(" + assigned + ")" + (field.Required ? "!" : string.Empty)
            : assigned;

    // A parameter's name as a local variable's: its first letter in lower case.
    private static string Local(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static void EmitHostInterfaceShorthandParameters(StringBuilder code)
    {
        code.Append("    /// <summary>The type of the one interface this shorthand adds to -Interface. Default\n");
        code.Append("    /// Agent when any of -InterfaceIP/-InterfaceDns/-InterfacePort/-UseIP is bound but -InterfaceType is not.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(ValueFromPipelineByPropertyName = true)]\n    public global::Community.Zabbix.ZabbixInterfaceType? InterfaceType { get; set; }\n\n");
        code.Append("    /// <summary>The shorthand interface's IP address. Default 127.0.0.1.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(ValueFromPipelineByPropertyName = true)]\n    public string? InterfaceIP { get; set; }\n\n");
        code.Append("    /// <summary>The shorthand interface's DNS name.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(ValueFromPipelineByPropertyName = true)]\n    public string? InterfaceDns { get; set; }\n\n");
        code.Append("    /// <summary>The shorthand interface's port. Default 10050, or the port Zabbix fills in for the type: 161 for Snmp, 623 for Ipmi, 12345 for Jmx. An Snmp interface is SNMPv2c with the community <c>{$SNMP_COMMUNITY}</c>, as Zabbix's frontend fills it in; pass -Interface with its details for another.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(ValueFromPipelineByPropertyName = true)]\n").Append(ZabbixValueAttribute("global::Community.Zabbix.ZabbixPort")).Append("    public global::Community.Zabbix.ZabbixPort? InterfacePort { get; set; }\n\n");
        code.Append("    /// <summary>Connect by IP instead of DNS for the shorthand interface. Default: by IP, or by DNS when only -InterfaceDns is given.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(ValueFromPipelineByPropertyName = true)]\n    [global::Community.Zabbix.PowerShell.ZabbixSwitchText]\n    public global::System.Management.Automation.SwitchParameter UseIP { get; set; }\n\n");
    }

    private static void EmitHostInterfaceShorthandMerge(StringBuilder code)
    {
        code.Append('\n');
        code.Append("    // New-ZbxHost's single-interface shorthand: builds exactly one\n");
        code.Append("    // ZabbixHostInterfaceRequest from the shorthand parameters above and appends it to -Interface. Gated on\n");
        code.Append("    // MyInvocation.BoundParameters, not a null check: -UseIP is a switch, whose false is also its default, so a\n");
        code.Append("    // null check cannot tell \"not given\" from \"given -UseIP:$false\".\n");
        code.Append("    private global::Community.Zabbix.Requests.ZabbixHostInterfaceRequest[]? MergeInterfaces(global::Community.Zabbix.Requests.ZabbixHostInterfaceRequest[]? interfaces)\n    {\n");
        code.Append("        if (!MyInvocation.BoundParameters.ContainsKey(nameof(InterfaceType)) && !MyInvocation.BoundParameters.ContainsKey(nameof(InterfaceIP))\n");
        code.Append("            && !MyInvocation.BoundParameters.ContainsKey(nameof(InterfaceDns)) && !MyInvocation.BoundParameters.ContainsKey(nameof(InterfacePort))\n");
        code.Append("            && !MyInvocation.BoundParameters.ContainsKey(nameof(UseIP)))\n");
        code.Append("            return interfaces;\n");
        // What the shorthand leaves out is what New-ZbxInterface fills in too: the frontend's own defaults.
        code.Append("        var shorthand = ZabbixBuilderDefaults.Complete(new global::Community.Zabbix.Requests.ZabbixHostInterfaceRequest\n        {\n");
        code.Append("            Type = InterfaceType,\n            IP = InterfaceIP,\n            Dns = InterfaceDns,\n            Port = InterfacePort,\n");
        code.Append("            UseIP = !MyInvocation.BoundParameters.ContainsKey(nameof(UseIP)) ? null : UseIP.IsPresent ? global::Community.Zabbix.ZabbixHostInterfaceUseIP.IP : global::Community.Zabbix.ZabbixHostInterfaceUseIP.Dns,\n");
        code.Append("        });\n");
        code.Append("        return interfaces is null ? [shorthand] : [.. interfaces, shorthand];\n    }\n");
    }

    private void EmitSet(StringBuilder code, ServiceDescription service, EntityInfo entity)
    {
        TypeDescription? request = _byObjectRole[(service.Object, "request")].FirstOrDefault(t => t.Method == service.Object + ".update");
        if (request is null) { _problems.Add(new(ZabbixDiagnostics.NotGenerated, "update is a method of " + service.Object + " but no *UpdateRequest is described", service.Object, null)); return; }
        FieldDescription? ownId = request.Fields.FirstOrDefault(f => f.Kind == "id" && f.Wire == entity.IdField) ?? request.Fields.FirstOrDefault(f => f.Kind == "id");
        if (ownId is null) { _problems.Add(new(ZabbixDiagnostics.NotGenerated, "the update request of " + service.Object + " carries no id field", service.Object, null)); return; }

        string entityType = Qualified(entity.Read.Name);
        string requestType = Qualified(request.Name);
        (TemplateUnlink Entry, TypeDescription Mass, FieldDescription Targets, FieldDescription Unlink, FieldDescription Clear)? unlink = UnlinkOf(service.Object);
        List<(FieldDescription Field, ParamInfo Info)> parameters = Superseding([.. request.Fields.Where(f => f != ownId && f.Wire != unlink?.Entry.Replaces).Select(f => (f, Param(f, request.Name, service.Object))).Where(p => p.Item2 is not null).Select(p => (p.f, p.Item2!))]);
        HashSet<string> siblingNames = [.. parameters.Select(p => p.Field.Name), ownId.Name];
        List<(FieldDescription Field, ParamInfo Info)> escapableRequired = [.. parameters.Where(p => IsEscapableRequired(service.Object, p.Field))];
        List<NestedSecrets> nested = NestedSecretsOf(service.Object, parameters, siblingNames, update: true);
        ScopeInfo? scope = ScopeOf(service, entity, "update");
        // A scope's update takes a request of its own, so the command's requests are either: an object each.
        string requestOrEither = scope is null ? requestType : "object";

        EmitSetHelp(code, service, entity, parameters, siblingNames, scope);
        code.Append("[global::System.Management.Automation.Cmdlet(global::System.Management.Automation.VerbsCommon.Set, \"Zbx").Append(entity.Noun).Append("\", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = global::System.Management.Automation.ConfirmImpact.Medium)]\n");
        code.Append("[global::System.Management.Automation.OutputType(typeof(").Append(entityType).Append("))]\n");
        code.Append(GeneratedCode).Append("public sealed class SetZbx").Append(entity.Noun).Append("Command : ZabbixSetCmdlet<").Append(entityType).Append(", ").Append(requestOrEither).Append(">\n{\n");
        EmitTargetSelection(code, service, entity, entityType, "change", "changed", scope);
        // The object's own name field is -NewName, named only (a second positional argument that renames is what Set-
        // took before; Rename-Item's -NewName is PowerShell's word for it): -Name selects, as on Get-.
        foreach ((FieldDescription field, ParamInfo info) in parameters)
        {
            var parameter = new StringBuilder();
            EmitParameter(parameter, service.Object, field, info, siblingNames, update: true);
            code.Append(scope is null ? parameter.ToString() : InSets(parameter.ToString(), scope.Takes(field), scope, s_targetSets));
        }
        EmitCredentialParameters(code, service.Object, parameters, update: true);
        EmitNestedSecretParameters(code, nested);
        EmitPropertiesParameter(code);
        if (unlink is { } u) EmitUnlinkTemplate(code, service, entity, u.Mass, u.Targets, u.Unlink, u.Clear);
        List<(FieldDescription Field, ParamInfo Info)> references = [.. parameters.Where(p => p.Info.Reference is not null || p.Info.Scalar is not null)];
        if (references.Count > 0 || unlink is not null)
        {
            foreach ((FieldDescription field, ParamInfo info) in references)
            {
                code.Append(info.Reference is { } list
                    ? "    private " + Qualified(list.RecordType) + "[]? _resolved"
                    : "    private ulong? _resolved").Append(field.Name).Append(";\n");
            }
            code.Append('\n');
            // Resolved per run of records, each field set again: a record that names none sends none, never the run before's.
            code.Append("    /// <inheritdoc/>\n    private protected override async global::System.Threading.Tasks.Task PrepareRequestAsync(global::System.Threading.CancellationToken cancellationToken)\n    {\n");
            foreach ((FieldDescription field, ParamInfo info) in references)
            {
                string property = CmdletPropertyName(service.Object, field, update: true);
                if (info.Reference is { } r)
                {
                    string referenceEntityType = Qualified(r.EntityReadType);
                    string referenceRecordType = Qualified(r.RecordType);
                    code.Append("        _resolved").Append(field.Name).Append(" = ").Append(property).Append(" is null ? null")
                        .Append(" : [.. global::System.Linq.Enumerable.Select(await ResolveFieldAsync<").Append(referenceEntityType).Append(">(").Append(property)
                        .Append(", nameof(").Append(property).Append("), cancellationToken).ConfigureAwait(false), id => new ").Append(referenceRecordType).Append(" { ").Append(r.RecordIdMember).Append(" = id })];\n");
                }
                else
                {
                    // A scalar reference given 0 (Zabbix's "none", which the reference drops: -ProxyGroup 0, -Proxy 0 for the
                    // server, -IconMap 0) is still sent, as -Interface 0 is: it is how the field is cleared.
                    code.Append("        _resolved").Append(field.Name).Append(" = ").Append(property).Append(" is null ? (IsBound(nameof(").Append(property)
                        .Append(")) ? 0UL : null) : ").Append(ScalarResolution(info.Scalar!, property)).Append(";\n");
                }
            }
            if (unlink is not null)
                code.Append("        _unlinked = UnlinkTemplate is null ? null : await ResolveFieldAsync<global::Community.Zabbix.ZabbixTemplate>(UnlinkTemplate, nameof(UnlinkTemplate), cancellationToken).ConfigureAwait(false);\n");
            code.Append("    }\n\n");
        }
        if (scope is not null)
        {
            // A parameter the scope has no field for can still be written beside a piped record of the scope, in the
            // default set: it is refused for that object, as a request these values cannot make is.
            code.Append("    // The request of a ").Append(scope.Entry.Noun).Append(": ").Append(scope.Method.Api).Append("'s, from the parameters it has a field for.\n");
            code.Append("    private object BuildScopedRequest(ulong id)\n    {\n");
            foreach ((_, string name) in OutOfScope(service.Object, scope, parameters, update: true))
            {
                code.Append("        if (Written.Contains(nameof(").Append(name).Append("))) throw new global::Community.Zabbix.PowerShell.ZabbixParameterException(\"ZabbixParameterOutOfScope\", nameof(").Append(name).Append("), ")
                    .Append(Lit("-" + name + " is a field of a " + scope.Entry.Other + ", and a " + scope.Entry.Noun + " has none: leave it out.")).Append(");\n");
            }
            code.Append("        return global::Community.Zabbix.PowerShell.ZabbixPropertyOverrides.Apply(").Append(ScopeRequest(service.Object, scope, update: true)).Append(", AdditionalProperty);\n    }\n\n");
        }
        code.Append("    /// <inheritdoc/>\n    private protected override ").Append(requestOrEither).Append(" BuildRequest(ulong id)\n    {\n");
        if (scope is not null) code.Append("        if (InScope) return BuildScopedRequest(id);\n");
        EmitRequiredFieldValidation(code, "        ", service.Object, requestType, escapableRequired, update: true);
        EmitCredentialCheck(code, "        ", service.Object, parameters, update: true);
        code.Append("        return global::Community.Zabbix.PowerShell.ZabbixPropertyOverrides.Apply(new ").Append(requestType).Append("\n        {\n");
        code.Append("            ").Append(ownId.Name).Append(" = id,\n");
        foreach ((FieldDescription field, ParamInfo info) in parameters)
            Obsolete(code, field).Append("            ").Append(field.Name).Append(" = ").Append(info.Reference is not null || info.Scalar is not null ? "_resolved" + field.Name : NestedSecretsAware(nested, field, CredentialAware(service.Object, field, Assign(service.Object, field, info, CmdletPropertyName(service.Object, field, update: true), update: true)))).Append(",\n").Append(Restored(field));
        code.Append("        }, AdditionalProperty);\n    }\n");
        EmitNestedSecretsMethods(code, nested);
        code.Append("\n    /// <inheritdoc/>\n    private protected override global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<ulong>> UpdateAsync(ZabbixClient client, global::System.Collections.Generic.IReadOnlyList<").Append(requestOrEither).Append("> requests, global::Community.Zabbix.ZabbixBatchOptions options, global::System.Threading.CancellationToken cancellationToken)\n");
        if (scope is null)
        {
            code.Append("        => global::Community.Zabbix.PowerShell.ZabbixIdValues.OfAsync(client.").Append(service.Property).Append(".UpdateAsync(requests, options, cancellationToken));\n}\n\n");
            return;
        }
        string scopeRequest = Qualified(scope.Request!.Name);
        code.Append("        => InScope\n");
        code.Append("            ? global::Community.Zabbix.PowerShell.ZabbixIdValues.OfAsync(client.").Append(service.Property).Append('.').Append(scope.Method.Name).Append("(global::System.Linq.Enumerable.Cast<").Append(scopeRequest).Append(">(requests), options, cancellationToken))\n");
        code.Append("            : global::Community.Zabbix.PowerShell.ZabbixIdValues.OfAsync(client.").Append(service.Property).Append(".UpdateAsync(global::System.Linq.Enumerable.Cast<").Append(requestType).Append(">(requests), options, cancellationToken));\n\n");
        // The SDK's batch failure is typed by the request the call took.
        code.Append("    /// <inheritdoc/>\n    private protected override global::System.Threading.Tasks.Task<global::Community.Zabbix.PowerShell.ZabbixServerCmdlet.ZabbixBatchIds?> OutcomeAsync(global::System.Threading.Tasks.Task update, global::System.Func<object, ulong> idOf)\n");
        code.Append("        => InScope ? global::Community.Zabbix.PowerShell.ZabbixServerCmdlet.ZabbixBatchIds.OfAsync<").Append(scopeRequest).Append(">(update, idOf) : global::Community.Zabbix.PowerShell.ZabbixServerCmdlet.ZabbixBatchIds.OfAsync<").Append(requestType).Append(">(update, idOf);\n\n");
        EmitScopeTargeting(code, entityType, scope);
        code.Length--;
        code.Append("}\n\n");
    }

    // The object's templateUnlink entry (cmdlets.objects.<object>.templateUnlink) with its massremove request and fields;
    // null, with a problem reported, where the model does not have them.
    private (TemplateUnlink Entry, TypeDescription Mass, FieldDescription Targets, FieldDescription Unlink, FieldDescription Clear)? UnlinkOf(string serviceObject)
    {
        if (CmdletsOf(serviceObject)?.TemplateUnlink is not { } entry) return null;
        TypeDescription? mass = _byObjectRole[(serviceObject, "request")].FirstOrDefault(t => t.Method == serviceObject + ".massremove");
        FieldDescription? Field(string wire) => mass?.Fields.FirstOrDefault(f => f.Wire == wire);
        if (mass is not null && Field(entry.Targets) is { } targets && Field(entry.Unlink) is { } unlinks && Field(entry.Clear) is { } clears)
            return (entry, mass, targets, unlinks, clears);
        _problems.Add(new(ZabbixDiagnostics.Malformed, "the template unlink of " + serviceObject + " names fields its massremove request does not have", serviceObject, entry.Replaces));
        return null;
    }

    // -UnlinkTemplate, and -Clear as a dynamic parameter beside it (ZabbixServerCmdlet.AddDynamicParameters): the update's own
    // unlink-and-clear field would offer one of the two outcomes and name it backwards. Both go in one massremove after
    // the update (AfterChangeAsync), batched as the update is; -Clear asks first (Consequence).
    private void EmitUnlinkTemplate(StringBuilder code, ServiceDescription service, EntityInfo entity, TypeDescription mass, FieldDescription targets, FieldDescription unlinks, FieldDescription clears)
    {
        string noun = Prose(entity.Noun);
        code.Append("    /// <summary>Templates to unlink from the ").Append(noun).Append(": ids, names, or objects (e.g. from Get-ZbxTemplate). What they created stays on the ").Append(noun)
            .Append(" unless -Clear, which this parameter adds, is given too.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter]\n");
        code.Append("    [ZabbixReference<global::Community.Zabbix.ZabbixTemplate>]\n");
        code.Append("    [ZabbixCompleter<global::Community.Zabbix.ZabbixTemplate>]\n");
        code.Append("    public global::Community.Zabbix.PowerShell.ZabbixReference<global::Community.Zabbix.ZabbixTemplate>[]? UnlinkTemplate { get; set; }\n\n");
        code.Append("    private global::System.Collections.Generic.IReadOnlyList<ulong>? _unlinked;\n\n");
        // The summary is the help text of the dynamic parameter -Clear (Zabbix.PowerShell.HelpGen reads it from the member of the parameter's name).
        code.Append("    /// <summary>Also deletes what the unlinked templates created on the ").Append(noun)
            .Append(": the items, triggers, graphs and discovery rules it inherited from them. The command asks before it deletes them, unless -Force or -Confirm:$false is given.</summary>\n");
        code.Append("    private bool Clear => DynamicValue(\"Clear\") is global::System.Management.Automation.SwitchParameter clear && clear.IsPresent;\n\n");
        code.Append("    /// <inheritdoc/>\n");
        code.Append("    private protected override void AddDynamicParameters(global::System.Management.Automation.RuntimeDefinedParameterDictionary dynamic)\n    {\n");
        code.Append("        base.AddDynamicParameters(dynamic);\n");
        code.Append("        if (UnlinkTemplate is not null) dynamic.Add(\"Clear\", DynamicParameter(\"Clear\", typeof(global::System.Management.Automation.SwitchParameter)));\n    }\n\n");
        code.Append("    /// <inheritdoc/>\n");
        code.Append("    private protected override string? Consequence => Clear && UnlinkTemplate is not null ? \"delete what the unlinked templates created\" : null;\n\n");
        code.Append("    /// <inheritdoc/>\n");
        code.Append("    private protected override async global::System.Threading.Tasks.Task AfterChangeAsync(global::System.Collections.Generic.IReadOnlyList<ulong> changed, global::System.Threading.CancellationToken cancellationToken)\n    {\n");
        code.Append("        if (_unlinked is not { Count: > 0 } templates) return;\n");
        code.Append("        bool clear = Clear;\n");
        code.Append("        await ZabbixClient.").Append(service.Property).Append(".MassRemoveAsync(new ").Append(Qualified(mass.Name)).Append("\n        {\n");
        code.Append("            ").Append(targets.Name).Append(" = [.. changed],\n");
        code.Append("            ").Append(unlinks.Name).Append(" = clear ? null : [.. templates],\n");
        code.Append("            ").Append(clears.Name).Append(" = clear ? [.. templates] : null,\n");
        code.Append("        }, BatchOptions(Batch, ThrottleLimit, Policy), cancellationToken).ConfigureAwait(false);\n    }\n\n");
    }

    private void EmitRemove(StringBuilder code, ServiceDescription service, EntityInfo entity)
    {
        string entityType = Qualified(entity.Read.Name);
        EmitRemoveHelp(code, service, entity);
        code.Append("[global::System.Management.Automation.Cmdlet(global::System.Management.Automation.VerbsCommon.Remove, \"Zbx").Append(entity.Noun).Append("\", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = global::System.Management.Automation.ConfirmImpact.High)]\n");
        string id = _ids.Of(service.Object) ?? "ulong";
        ScopeInfo? scope = ScopeOf(service, entity, "delete");
        // -PassThru writes the removed objects' ids (ZabbixRemoveCmdlet.RemovedId).
        code.Append("[global::System.Management.Automation.OutputType(typeof(").Append(id).Append(scope is null ? string.Empty : "), typeof(" + scope.IdType).Append("))]\n");
        code.Append(GeneratedCode).Append("public sealed class RemoveZbx").Append(entity.Noun).Append("Command : ZabbixRemoveCmdlet<").Append(entityType).Append(">\n{\n");
        EmitTargetSelection(code, service, entity, entityType, "delete", "deleted", scope);
        string own = id == "ulong" ? "id" : "(" + id + ")id";
        code.Append("    /// <inheritdoc/>\n    private protected override object RemovedId(ulong id) => ").Append(scope is null ? own : "InScope ? (" + scope.IdType + ")id : " + own).Append(";\n\n");
        code.Append("    /// <inheritdoc/>\n    private protected override global::System.Threading.Tasks.Task<global::Community.Zabbix.PowerShell.ZabbixServerCmdlet.ZabbixBatchIds?> DeleteAsync(ZabbixClient client, global::System.Collections.Generic.IReadOnlyList<ulong> ids, global::Community.Zabbix.ZabbixBatchOptions options, global::System.Threading.CancellationToken cancellationToken)\n");
        string delete = "global::Community.Zabbix.PowerShell.ZabbixServerCmdlet.ZabbixBatchIds.OfAsync<" + id + ">(client." + service.Property + ".DeleteAsync([.. ids], options, cancellationToken), id => id" + (id == "ulong" ? "" : ".Value") + ")";
        if (scope is null)
        {
            code.Append("        => ").Append(delete).Append(";\n}\n\n");
            return;
        }
        code.Append("        => InScope\n");
        code.Append("            ? global::Community.Zabbix.PowerShell.ZabbixServerCmdlet.ZabbixBatchIds.OfAsync<").Append(scope.IdType).Append(">(client.").Append(service.Property).Append('.').Append(scope.Method.Name).Append("([.. ids], options, cancellationToken), id => id.Value)\n");
        code.Append("            : ").Append(delete).Append(";\n\n");
        EmitScopeTargeting(code, entityType, scope);
        code.Length--;
        code.Append("}\n\n");
    }

    // -Name and -Id, the two ways besides the pipeline a Set- or Remove- is told which objects to act on
    // (ZabbixTargetCmdlet, which holds the hidden -InputObject the pipeline binds): -Name in ByName at position 0, exact
    // (a pattern goes through Get- ... |, so a change never lands on what a wildcard happened to match), refusing a
    // number or an object at binding; -Id in ById, the type Get-'s -Id has. An object no name identifies (a host
    // interface, a frontend module) has no ByName set, and -Id takes position 0.
    private void EmitTargetSelection(StringBuilder code, ServiceDescription service, EntityInfo entity, string entityType, string verb, string done, ScopeInfo? scope = null)
    {
        ServiceHelp help = HelpOf(service, entity);
        if (entity.NameField is not null)
        {
            code.Append("    /// <summary>The ").Append(help.Nouns).Append(" to ").Append(verb).Append(", by name: exact, as Zabbix stores it, with no wildcards; a name two ")
                .Append(help.Nouns).Append(" share is an error, and neither is ").Append(done).Append(". A piped name selects the same way.")
                .Append(scope is null ? string.Empty : " With -" + scope.Switch + ", the " + scope.Entry.Noun + "s of that name.").Append("</summary>\n");
            code.Append("    [global::System.Management.Automation.Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]\n");
            if (scope is not null) code.Append(ParameterAttribute).Append("(Position = 0, ParameterSetName = ").Append(Lit(scope.SwitchSet)).Append(")]\n");
            code.Append("    [global::Community.Zabbix.PowerShell.ZabbixName]\n");
            // The name in the form the shell writes it, as Get- takes it (a user macro's backup_dir is {$BACKUP_DIR}).
            code.Append(ValueFormAttributes(CmdletsOf(entity.Object)?.ValueForms, entity.NameField));
            code.Append("    [global::System.Management.Automation.ValidateNotNullOrWhiteSpace]\n");
            code.Append("    [ZabbixCompleter<").Append(entityType).Append(">]\n");
            code.Append("    public override string[]? Name { get; set; }\n\n");
        }
        else
        {
            code.Append("    /// <summary>Not used: no name identifies ").Append(help.WithArticle).Append("; use -Id or the pipeline.</summary>\n");
            code.Append("    public override string[]? Name { get; set; }\n\n");
        }
        code.Append("    /// <summary>The ").Append(help.Nouns).Append(" to ").Append(verb).Append(", by id. A piped id selects the same way.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(Mandatory = true").Append(entity.NameField is null ? ", Position = 0" : string.Empty).Append(", ParameterSetName = ZabbixParameterSets.ById)]\n");
        code.Append("    [global::Community.Zabbix.PowerShell.ZabbixId]\n");
        // Id 0 is Zabbix's "none", never an object to change or delete.
        code.Append("    [global::Community.Zabbix.PowerShell.ZabbixPositiveId]\n");
        code.Append(IdCompleter(entity.Object));
        string idType = IdParameterType(entity);
        code.Append("    public ").Append(idType).Append("[]? Id { get; set; }\n\n");
        if (scope is null)
        {
            EmitIdValues(code, idType);
            return;
        }
        EmitScopeSelection(code, entity, scope, verb);
        // The ids of whichever parameter gave them: -Id's, or the scope's.
        code.Append("    /// <inheritdoc/>\n    private protected override ulong[]? IdValues\n    {\n");
        code.Append("        get => global::Community.Zabbix.PowerShell.ZabbixIdValues.Numbers(").Append(scope.IdParameter).Append(") ?? global::Community.Zabbix.PowerShell.ZabbixIdValues.Numbers(Id);\n");
        code.Append("        set\n        {\n            if (").Append(scope.IdParameter).Append(" is not null) ").Append(scope.IdParameter).Append(" = global::Community.Zabbix.PowerShell.ZabbixIdValues.Typed<").Append(scope.IdType).Append(">(value);\n");
        code.Append("            else Id = global::Community.Zabbix.PowerShell.ZabbixIdValues.Typed<").Append(idType).Append(">(value);\n        }\n    }\n\n");
    }

    // -Id's type: the object's own id (ZabbixHostId on a host's commands, so a piped record's typed id binds as itself and a
    // number or decimal text converts), a ulong where the object has no id type.
    private string IdParameterType(EntityInfo entity) => entity.IdKind == "id" ? _ids.Of(entity.Object) ?? _ids.ClrType(entity.Object, entity.IdField) ?? "ulong" : "ulong";

    // [ZabbixIdCompleter<TEntity>] for a parameter that takes the ids of apiObject's objects: Tab lists the objects by name and
    // inserts the id. None where the object has no name to show (a host interface), or no command reads it (no shape).
    private string IdCompleter(string? apiObject)
        => apiObject is not null && _entityByObject.TryGetValue(apiObject, out EntityInfo? entity) && entity.NameField is not null && entity.IdKind == "id"
            ? "    [global::Community.Zabbix.PowerShell.ZabbixIdCompleter<" + Qualified(entity.Read.Name) + ">]\n"
            : string.Empty;

    // The same, by the parameter's type: a typed id (ZabbixHostGroupId, ZabbixHostGroupId[]?) names its object.
    private string IdCompleterOfType(string parameterType)
        => IdObjectOf(parameterType) is { } apiObject ? IdCompleter(apiObject) : string.Empty;

    // The API object an id type is the id of, and what the module knows of that object; null for any other type.
    private string? IdObjectOf(string parameterType)
    {
        string element = parameterType.TrimEnd('?');
        if (element.EndsWith("[]", StringComparison.Ordinal)) element = element[..^2].TrimEnd('?');
        return _ids.Declared.Where(d => _ids.Of(d.Object) == element).Select(d => d.Object).ToList() is [string apiObject] ? apiObject : null;
    }

    private EntityInfo? IdEntityOf(string parameterType)
        => IdObjectOf(parameterType) is { } apiObject ? _entityByObject.GetValueOrDefault(apiObject) : null;

    // The base commands read and clear -Id as numbers (ZabbixGetCmdlet, ZabbixTargetCmdlet).
    // The object whose id the records of a many-per-id object are read by (history by item,
    // cmdlets.objects.<object>.manyPerId): an item for itemid.
    private EntityInfo? ManyOwner(string apiObject, EntityInfo entity)
        => LimitsById(apiObject, entity) && CmdletsOf(apiObject)?.ManyPerId is { } many && many.EndsWith("id", StringComparison.Ordinal)
            ? _entityByObject.GetValueOrDefault(many[..^2])
            : null;

    // The selection of a many-per-id object: its records have no id of their own, so the parameter is the object they
    // belong to, named and typed as that object is on every other command (-Item, a reference: an id, a name or the
    // object), and it is what the base reads as the ids (ZabbixGetCmdlet.IdParameter).
    private void EmitOwnerSelection(StringBuilder code, EntityInfo entity, EntityInfo owner)
    {
        string ownerType = Qualified(owner.Read.Name);
        string parameter = owner.Noun;
        code.Append("    /// <summary>The ").Append(Prose(owner.Noun)).Append("s whose records to read (each gives many): ids, names or objects (e.g. from Get-Zbx").Append(owner.Noun)
            .Append("); piped objects carrying <c>").Append(entity.IdMember).Append("</c> bind here, and a piped id selects the same way.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(ParameterSetName = ZabbixParameterSets.All, ValueFromPipelineByPropertyName = true)]\n");
        code.Append("    [global::System.Management.Automation.Alias(").Append(Lit(entity.IdMember)).Append(")]\n");
        code.Append("    [ZabbixReference<").Append(ownerType).Append(">]\n");
        code.Append("    [ZabbixCompleter<").Append(ownerType).Append(">]\n");
        code.Append("    public global::Community.Zabbix.PowerShell.ZabbixReference<").Append(ownerType).Append(">[]? ").Append(parameter).Append(" { get; set; }\n\n");
        code.Append("    /// <inheritdoc/>\n    private protected override string IdParameter => nameof(").Append(parameter).Append(");\n\n");
        // A name is 0 until ResolveIdReferences has resolved it, which the base does before it reads the ids.
        code.Append("    /// <inheritdoc/>\n    private protected override ulong[]? IdValues\n    {\n");
        code.Append("        get => ").Append(parameter).Append(" is null ? null : [.. ").Append(parameter).Append(".Select(static reference => reference.Id ?? 0UL)];\n");
        code.Append("        set => ").Append(parameter).Append(" = value is null ? null : [.. value.Select(global::Community.Zabbix.PowerShell.ZabbixReference<").Append(ownerType).Append(">.ById)];\n    }\n\n");
        code.Append("    /// <inheritdoc/>\n    private protected override bool ResolveIdReferences()\n    {\n");
        code.Append("        if (").Append(parameter).Append(" is not { } given || global::System.Array.TrueForAll(given, static reference => reference.Id is not null)) return true;\n");
        code.Append("        if (!TryRun(cancellationToken => ResolveAsync<").Append(ownerType).Append(">(given, cancellationToken), out global::System.Collections.Generic.IReadOnlyList<ulong>? ids, given) || ids.Count == 0) return false;\n");
        code.Append("        IdValues = [.. ids];\n        return true;\n    }\n\n");
    }

    private static void EmitIdValues(StringBuilder code, string idType)
    {
        code.Append("    /// <inheritdoc/>\n    private protected override ulong[]? IdValues\n    {\n");
        if (idType == "ulong")
        {
            code.Append("        get => Id;\n        set => Id = value;\n    }\n\n");
            return;
        }
        code.Append("        get => global::Community.Zabbix.PowerShell.ZabbixIdValues.Numbers(Id);\n");
        code.Append("        set => Id = global::Community.Zabbix.PowerShell.ZabbixIdValues.Typed<").Append(idType).Append(">(value);\n    }\n\n");
    }

    // The name of a reference-list field's raw-id twin (hosts -> HostIds): the singular of the field name plus "Ids",
    // the name a removed raw-id list carries beside the reference list that replaced it (Superseding).
    private static string ReferenceAlias(string fieldName)
        => (fieldName.EndsWith("s", StringComparison.Ordinal) ? fieldName[..^1] : fieldName) + "Ids";

    // An object whose requests carry a visible name beside a technical one (cmdlets.objects.<object>.names: a host's
    // "name" beside its "host") takes the technical name as -Name, the name Get-Zbx<Object> -Name selects by and the
    // records call HostName, and the visible name as -DisplayName (VisibleName on the records). Every other field
    // takes its member's name.
    // On a Set- (update), the object's own name field is its new name, -NewName: -Name says which objects to change there,
    // as it does on Get- (ZabbixTargetCmdlet).
    private const string DisplayNameParameter = "DisplayName";

    private string CmdletPropertyName(string? serviceObject, FieldDescription field, bool update = false)
    {
        if (update && Renames(serviceObject, field)) return "NewName";
        // An id field that takes its object as a reference is named for the object, its id's name kept as the alias the
        // pipeline binds (-Proxy, alias ProxyId). A name that would hide a PSCmdlet member is <Member>Reference, its
        // spelling an alias, as the Get- filter and New-ZbxHttpTest's -Host are.
        if (ScalarReference(serviceObject, field) is not null || InterfaceReference(serviceObject, field) is not null) return FilterProperty(ReferenceName(serviceObject!, field));
        CmdletObject? shape = CmdletsOf(serviceObject);
        string name = shape?.Names is { } names && field.Kind == "string"
            ? field.Wire == names.Technical ? "Name" : field.Wire == names.Display ? DisplayNameParameter : field.Name
            : Singular(field);
        if (!HidesCmdletMember(name)) return name;
        // A reference list whose singular is a PSCmdlet member (hosts: -Host) is <Member>Reference, as the Get- filter is.
        return field.Kind.StartsWith("list:object:", StringComparison.Ordinal) && TryReferenceList(field.Kind.Substring(12), out _) ? name + "Reference" : UnhiddenName(shape, field, name);
    }

    // A New-'s or Set-'s id field whose object a name identifies on the whole server (cmdlets.globalNames: a proxy, a role, a
    // user group) takes the object as a reference: an id, a name or the object, resolved before the call. An object whose
    // names repeat across hosts (an item, a value map, an interface, a discovery rule) keeps its id, as a name would not say
    // which; so does a builder's id, which no server resolves. The owner a New- creates on (an item's hostid, a host or a
    // template) is a reference to a host, beside which the command takes a template (OwnerTemplate). A field whose reference name another field of its request already has keeps
    // its id too, unless the description names its parameter (cmdlets.objects.<object>.referenceNames): a dashboard's
    // owner (userid) is -Owner, the frontend's label, beside the users it is shared with (users, -User).
    private EntityInfo? ScalarReference(string? serviceObject, FieldDescription field)
    {
        if (serviceObject is null || field.Kind != "id") return null;
        string? referred = _ownedIdObjects.TryGetValue((serviceObject, field.Wire), out string? owned) ? owned : _idObjects.GetValueOrDefault(field.Wire);
        if (referred is null || !_globalNames.Contains(referred) || !_entityByObject.TryGetValue(referred, out EntityInfo? entity) || entity.NameField is null) return null;
        string name = ReferenceName(serviceObject, field);
        bool taken = _byObjectRole[(serviceObject, "request")].Any(request => request.Fields.Contains(field)
            && request.Fields.Any(other => other != field && string.Equals(Singular(other), name, StringComparison.Ordinal)));
        return taken ? null : entity;
    }

    // The interface an item, a discovery rule or a prototype of either is polled through (interfaceid) is a reference to
    // the interface, -Interface, its id's name kept as the alias: an id or the object (a piped Get-ZbxHostInterface), never
    // a name, which an interface doesn't have. The interface's own request carries its id too, which stays an id.
    private EntityInfo? InterfaceReference(string? serviceObject, FieldDescription field)
        => serviceObject is not null && serviceObject != "hostinterface" && field.Kind == "id" && field.Wire == "interfaceid"
            && _entityByObject.TryGetValue("hostinterface", out EntityInfo? polled) ? polled : null;

    // The template a New- takes in place of its host (-Template beside -Host): the hostid an item, a discovery rule, a macro
    // or a value map is created on names a host or a template, which share the host table, and one reference type resolves
    // one of the two. An object a host's read record lists and a template's does not (an interface) is on hosts only.
    private EntityInfo? OwnerTemplate(string? serviceObject, FieldDescription field)
    {
        if (serviceObject is null || field.Wire != "hostid" || ScalarReference(serviceObject, field) is not { Object: "host" } host) return null;
        if (!_entityByObject.TryGetValue("template", out EntityInfo? template) || template.NameField is null || !_entityByObject.TryGetValue(serviceObject, out EntityInfo? owned)) return null;
        string listed = "list:object:" + owned.Read.Name;
        bool hostsOnly = host.Read.Fields.Any(f => f.Kind == listed) && !template.Read.Fields.Any(f => f.Kind == listed);
        bool taken = _byObjectRole[(serviceObject, "request")].Any(request => request.Fields.Contains(field)
            && request.Fields.Any(other => other != field && string.Equals(Singular(other), "Template", StringComparison.Ordinal)));
        return hostsOnly || taken ? null : template;
    }

    // A reference to one object is named for the object: its id field's name without Id (ProxyId: -Proxy), or the name
    // the description gives it where that one is another field's (cmdlets.objects.<object>.referenceNames).
    private string ReferenceName(string serviceObject, FieldDescription field)
    {
        if (CmdletsOf(serviceObject)?.ReferenceNames.FirstOrDefault(named => named.Wire == field.Wire) is { } reviewed) return reviewed.Parameter;
        string id = Singular(field);
        return id.Length > 2 && id.EndsWith("Id", StringComparison.Ordinal) ? id[..^2] : id;
    }

    // A reference name the description gives a field that no request of its object takes as a reference names no
    // parameter: the field is not an id of an object a name identifies on the whole server, or the name is another
    // field's. Reported at the entry, which is otherwise left without effect.
    private void CheckReferenceNames()
    {
        foreach (CmdletObject shape in _cmdletObjects.Values)
        {
            foreach (NamedReference named in shape.ReferenceNames)
            {
                FieldDescription[] fields = [.. _byObjectRole[(shape.Object, "request")].SelectMany(request => request.Fields).Where(field => field.Wire == named.Wire)];
                if (fields.Length > 0 && fields.All(field => ScalarReference(shape.Object, field) is not null)) continue;
                _problems.Add(new(ZabbixDiagnostics.Malformed, "the reference name " + named.Parameter + " names " + named.Wire
                    + ", which no request of " + shape.Object + " takes as a reference: not an id of an object a name identifies on the whole server, or a name another of its fields has", shape.Object, named.Wire));
            }
        }
    }

    // Whether the field is the object's own name (the entity's name field, text): the field a Set- renames the object with.
    private bool Renames(string? serviceObject, FieldDescription field)
        => serviceObject is not null && IsNameText(field) && _entityByObject.TryGetValue(serviceObject, out EntityInfo? entity) && field.Wire == entity.NameField;

    // Whether a field can be an object's name: text, or a macro's name, which the record types but the shell writes as text.
    private static bool IsNameText(FieldDescription field) => field.Kind is "string" or ZabbixTypedFields.UserMacro or ZabbixTypedFields.LldMacro;

    // SD03 "Use Singular Parameter Names", arrays included: a list field's parameter takes the singular of its member's
    // name (Tags: -Tag, Dependencies: -Dependency, Addresses: -Address); the record member keeps the plural.
    private static string Singular(FieldDescription field)
    {
        string name = field.Name;
        // the hosts a trapper allows are one text in the shell, as Zabbix writes them, so their parameter keeps the plural
        if (!field.Kind.StartsWith("list:", StringComparison.Ordinal) || field.Kind == ZabbixTypedFields.Peers) return name;
        if (name.EndsWith("ies", StringComparison.Ordinal)) return name.Substring(0, name.Length - 3) + "y";
        if (name.EndsWith("sses", StringComparison.Ordinal) || name.EndsWith("xes", StringComparison.Ordinal) || name.EndsWith("ches", StringComparison.Ordinal)) return name.Substring(0, name.Length - 2);
        if (name.EndsWith("Children", StringComparison.Ordinal)) return name.Substring(0, name.Length - 3);
        return name.EndsWith("s", StringComparison.Ordinal) && !name.EndsWith("ss", StringComparison.Ordinal) && !name.EndsWith("us", StringComparison.Ordinal) ? name.Substring(0, name.Length - 1) : name;
    }

    // A parameter named after one of PSCmdlet's own members (-Host is the host a command filters or creates on;
    // PSCmdlet.Host is the PowerShell host) would hide it with `new`. The property takes a name of its own and the
    // parameter keeps its spelling as an alias: the name the description gives the field (cmdlets.objects.<object>.unhide:
    // the technical name of a host is HostName, as on the read record), else its own name followed by Value; a
    // reference filter is <Member>Reference.
    private static bool HidesCmdletMember(string name) => Array.IndexOf(s_cmdletMembers, name) >= 0;

    private static string UnhiddenName(CmdletObject? shape, FieldDescription field, string name)
        => shape?.Unhidden.FirstOrDefault(u => u.Wire == field.Wire)?.Property ?? name + "Value";

    private static string FilterProperty(string concept) => HidesCmdletMember(concept) ? concept + "Reference" : concept;

    // The attributes a parameter carries to take its field's value in the form the shell writes, one per line: a user
    // macro's or an LLD macro's name (NAME -> {$NAME}, {#NAME}), a map's named colors (DarkGray -> 333333), a widget's
    // type (ProblemsBySeverity -> problemsbysv), each a transformation that also takes the wire value, and their
    // completions. A builder's forms are its own: a generated New-/Set- of the same fields takes records (-Shape,
    // -Widget), whose values are the wire's.
    // A Zabbix grammar's parameter, typed as the SDK type that reads it and bound through ZabbixValueAttribute<T>, which
    // reads the text the script was written in (an unquoted 90d is ninety days, not the number 90) and refuses, naming the
    // parameter, text the type can't read.
    private static string ZabbixValueAttribute(string grammar)
        => "    [global::Community.Zabbix.PowerShell.ZabbixValue<" + grammar + ">]\n";

    // The value forms that bind a JSON field themselves, in place of [ZabbixJson], each with what its help says it takes.
    private static readonly Dictionary<string, string> s_jsonForms = new(StringComparer.Ordinal)
    {
        ["ZabbixHttpPosts"] = "Text is the raw body, sent as written (user=Admin&amp;password=zabbix, or a JSON document). A hashtable is the form fields as names to values, whatever its keys are called; a list is the form fields one by one, each @{ name = ...; value = ... }.",
    };

    private static string ValueFormAttributes(EquatableArray<ValueForm>? forms, string? wire)
    {
        ValueForm? form = forms?.FirstOrDefault(f => f.Wire == wire);
        return form is null ? string.Empty : string.Concat(form.Attributes.Select(attribute => "    [" + attribute + "]\n"));
    }

    private void EmitParameter(StringBuilder code, string? serviceObject, FieldDescription field, ParamInfo info, HashSet<string>? siblingNames = null, string? conceptKey = null, int? position = null, bool create = false, bool update = false, bool several = false)
    {
        BuilderDescription? builder = serviceObject is null && conceptKey is not null ? _builders.GetValueOrDefault(conceptKey) : null;
        string? condition = serviceObject is not null && _requiredWhen.TryGetValue((serviceObject, field.Wire), out string? c) ? c
            : builder?.OwnerSupplied.FirstOrDefault(note => note.Wire == field.Wire)?.Text;
        bool required = field.Required && condition is null;
        // A nested-record builder (serviceObject null: New-ZbxTag, ...) carries no -AdditionalProperty, so its own required
        // field's parameter is the only way to supply it: Mandatory. A generated New- takes a required field as Mandatory in
        // its default set, Fields, and as optional in the AdditionalProperty set, where the hashtable may carry it
        // (New-ZbxProxy -AdditionalProperty @{ operating_mode = ... }) and EmitRequiredFieldValidation checks it once the
        // hashtable is merged, naming the field. A Set- requires nothing an update leaves out.
        bool mandatory = required && serviceObject is null;
        // An owner a template can take the place of is one of two parameters, neither Mandatory: the check after binding
        // requires one (EmitRequiredFieldValidation).
        EntityInfo? ownerTemplate = create ? OwnerTemplate(serviceObject, field) : null;
        // A scoped create selects its set by scope alone. Both sets verify required fields after binding.
        bool mandatoryInFields = create && serviceObject is not null && CmdletsOf(serviceObject)?.Scope is null && IsEscapableRequired(serviceObject, field) && SwitchOf(serviceObject, field) is null && ownerTemplate is null;
        // The field's own sentence names a host or a template; beside -Template the parameter is the host.
        string summary = ownerTemplate is not null
            ? "The host that owns the " + (HelpOf(serviceObject!)?.Noun ?? Prose(_entityByObject[serviceObject!].Noun)) + "."
            : Doc(DocSentences.Field(field.SummaryForParameter, field.Name, field.Wire), field.Wire);
        string cmdletProperty = builder is not null ? BuilderPropertyName(builder, field) : CmdletPropertyName(serviceObject, field, update);
        bool renames = update && Renames(serviceObject, field);
        code.Append("    /// <summary>");
        if (renames) code.Append("Renames the ").Append(HelpOf(serviceObject!)?.Noun ?? Prose(_entityByObject[serviceObject!].Noun)).Append(" to this name. ");
        code.Append(summary);
        if (several) code.Append(" Several names create one object each, every one with the other parameters' values.");
        if (condition is not null) code.Append(' ').Append(Doc(char.ToUpperInvariant(condition[0]) + condition[1..] + ".", condition));
        if (builder?.Defaults.FirstOrDefault(note => note.Wire == field.Wire)?.Text is { } filled) code.Append(' ').Append(Doc(filled, filled));
        // A builder talks to no server, so its references take ids and objects, never a name (decisions.md: a builder's ids
        // stay ids).
        if (info.Reference is not null) code.Append(serviceObject is null ? " Ids or objects (e.g. from Get-Zbx" : " Ids, names, or objects (e.g. from Get-Zbx").Append(info.Reference.EntityNoun).Append(").");
        if (info.Scalar is not null) code.Append(" An id, a name, or the object (e.g. from Get-Zbx").Append(info.Scalar.Noun).Append(").");
        if (info.IdReference is not null) code.Append(" An id or the object (e.g. from Get-Zbx").Append(info.IdReference.Noun).Append(").");
        if (ownerTemplate is not null) code.Append(" -Template takes a template in its place: exactly one of -Host and -Template is given.");
        // A JSON field the description gives a form of its own (cmdlets.builders.valueForms: a web scenario step's posts,
        // raw text or form fields) is bound by that form's attribute, which says what the text means; any other takes JSON.
        string valueForm = ValueFormAttributes(serviceObject is not null ? CmdletsOf(serviceObject)?.ValueForms : builder?.ValueForms, field.Wire);
        string? formed = info.Json ? s_jsonForms.FirstOrDefault(form => valueForm.Contains("[" + form.Key + "]", StringComparison.Ordinal)).Value : null;
        if (formed is not null) code.Append(' ').Append(formed);
        else if (info.Json) code.Append(" Takes a hashtable, an ordered dictionary, a [pscustomobject] or an array of them, JSON text, or a JsonElement.");
        code.Append("</summary>\n");
        // Every generated ZabbixReference<T>[] parameter carries ValueFromPipelineByPropertyName = true, so a piped
        // Get-Zbx<Entity> result's own id property binds by name (New-/Set-'s equivalent of the Get- filter
        // parameters above).
        // A generated New-/Set-, and a builder (one object out for each row in), takes every field by property name, so an Import-Csv row or a [pscustomobject] with Name,
        // InterfaceIP, ... columns creates or changes one object per row; the base unbinds what a piped Zabbix record
        // bound that is not its own (ZabbixPipedRecord). A secret is never taken from a piped object: a SecureString
        // has no conversion from a column's text, and a column of plaintext secrets is what the type exists to prevent.
        bool byPropertyName = info.Reference is not null || info.Scalar is not null || !info.Secret;
        string positioned = position is int at ? ", Position = " + at.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        string piped = byPropertyName ? ", ValueFromPipelineByPropertyName = true" : string.Empty;
        if (mandatoryInFields)
        {
            code.Append("    [global::System.Management.Automation.Parameter(Mandatory = true").Append(positioned).Append(piped).Append(", ParameterSetName = ZabbixParameterSets.Fields)]\n");
            code.Append("    [global::System.Management.Automation.Parameter(Mandatory = false").Append(positioned).Append(piped).Append(", ParameterSetName = ZabbixParameterSets.AdditionalProperty)]\n");
        }
        else
        {
            code.Append("    [global::System.Management.Automation.Parameter(Mandatory = ").Append(mandatory ? "true" : "false").Append(positioned).Append(piped).Append(")]\n");
        }
        // Every alias of the parameter, in one [Alias] (PowerShell takes one per parameter). An alias is kept only where it
        // binds something a parameter name cannot: a reference's id name, the property a piped record carries it by, the
        // spelling of a name that would hide a PSCmdlet member (-Host), and the one name host-like objects share for the
        // same field (-Name for the technical name, -DisplayName for the visible one).
        List<string> aliases = [];
        // The technical name keeps the wire's word (-Host), the one Send-ZbxData and the agent commands' -HostName say;
        // -NewName takes no alias: on a Set-, -Host would read as the host to change.
        NameFields? names = info.Reference is null && !renames ? CmdletsOf(serviceObject)?.Names : null;
        if (names is not null && field.Wire == names.Technical && field.Kind == "string") aliases.Add("Host");
        // On a New-, both names also take the member names the object's read record gives them (TechnicalName,
        // VisibleName), so a row exported from Get-Zbx<Object> creates the object it names. A Set- takes no such alias: a
        // row of read records piped to it would send back the visible name it already has.
        if (create && names is not null && field.Kind == "string" && (field.Wire == names.Technical || field.Wire == names.Display)
            && _entityByObject.TryGetValue(serviceObject!, out EntityInfo? named) && named.Read.Fields.FirstOrDefault(f => f.Wire == field.Wire) is { } read)
            aliases.Add(read.Name);
        // A reference to one object keeps its id's name, the property a piped record carries it by (-Proxy, ProxyId), after
        // its own spelling where that would hide a PSCmdlet member (-HostReference: Host, HostId).
        if (info.Scalar is not null)
        {
            aliases.Add(ReferenceName(serviceObject!, field));
            aliases.Add(Singular(field));
        }
        if (info.IdReference is not null) aliases.Add(Singular(field));
        if (!renames && cmdletProperty != field.Name && HidesCmdletMember(field.Name)) aliases.Insert(0, field.Name);
        if (!renames && cmdletProperty != Singular(field) && HidesCmdletMember(Singular(field))) aliases.Insert(0, Singular(field));
        // The id a builder requires takes the referenced object's own id name too, the property that object carries it by
        // (-IconId: an image's ImageId), so Get-Zbx<Object> pipes into it.
        if (builder is not null && field.Required && IdEntityOf(info.Type) is { } referenced && !_types[builder.Record].Fields.Any(other => string.Equals(BuilderPropertyName(builder, other), referenced.IdMember, StringComparison.OrdinalIgnoreCase)))
            aliases.Add(referenced.IdMember);
        // The part read back carries the field by its record's name (a page's Widgets), so it binds what it holds.
        if (builder is not null) aliases.AddRange(ReadNames(builder, field));
        aliases.RemoveAll(alias => string.Equals(alias, cmdletProperty, StringComparison.OrdinalIgnoreCase));
        if (aliases.Count > 0)
            code.Append("    [global::System.Management.Automation.Alias(").Append(string.Join(", ", aliases.Distinct(StringComparer.OrdinalIgnoreCase).Select(Lit))).Append(")]\n");
        bool booleanField = SwitchOf(serviceObject, field) is not null || info.Type == "bool?";
        if (info.Reference is not null || info.Scalar is not null)
        {
            string entityType = Qualified(info.Reference?.EntityReadType ?? info.Scalar!.Read.Name);
            if (serviceObject is null && info.Reference is not null)
            {
                code.Append("    [ZabbixReference<").Append(entityType).Append(">(IdsOnly = true)]\n");
                code.Append(IdCompleter(info.Reference.EntityObject));
            }
            else
            {
                code.Append("    [ZabbixReference<").Append(entityType).Append(">]\n");
                code.Append("    [ZabbixCompleter<").Append(entityType).Append(">]\n");
            }
        }
        if (info.IdReference is not null) code.Append("    [ZabbixReference<").Append(Qualified(info.IdReference.Read.Name)).Append(">(IdsOnly = true)]\n").Append(IdCompleter(info.IdReference.Object));
        else if (info.Reference is null && info.Scalar is null) code.Append(IdCompleterOfType(info.Type));
        code.Append(valueForm);
        if (info.Flags) code.Append("    [ZabbixFlags<").Append(info.Type.TrimEnd('?')).Append(">]\n");
        if (info.Clock) code.Append("    [global::Community.Zabbix.PowerShell.ZabbixClock]\n");
        if (info.TimeOfDay) code.Append("    [global::Community.Zabbix.PowerShell.ZabbixTimeOfDay]\n");
        if (info.Date) code.Append("    [global::Community.Zabbix.PowerShell.ZabbixDate]\n");
        // a number of seconds, as -DisplayPeriod 30 means (PowerShell's own TimeSpan binding reads a number as ticks); 0 is a value
        if (info.Duration) code.Append("    [global::Community.Zabbix.PowerShell.ZabbixDuration(RecordField = true)]\n");
        if (info.Json && formed is null) code.Append("    [ZabbixJson]\n");
        // A Zabbix grammar's parameter is its SDK type, bound from the text as written, a TimeSpan, a typed value or a list.
        if (info.Grammar is { } grammar) code.Append(ZabbixValueAttribute(grammar));
        // info.Type is "global::Community.Zabbix.<Record>[]?" here (the "list:object:" branch of Param()) — strip the trailing
        // array-and-nullable marker to get the element type ZabbixNameValueListAttribute<TRecord> is generic over.
        if (info.TagCondition) code.Append("    [ZabbixTagCondition<").Append(info.Type[..^"[]?".Length]).Append(">]\n");
        if (info.PairName is not null) code.Append("    [ZabbixNameValueList<").Append(info.Type[..^"[]?".Length]).Append(">(").Append(Lit(info.PairName)).Append(")]\n");
        // A New-'s (or a builder's) Boolean is a switch, as the cmdlet guidelines and Az ask of a create: -ShowLegend sends
        // true, -ShowLegend:$false false, and leaving it out sends nothing, so the server's default holds. A Set- keeps
        // bool?, where an update names the value it changes to.
        // A two-member enum the description names a switch follows the same rule: -ManualClose on New-ZbxTrigger,
        // -ManualClose $true or $false on Set-ZbxTrigger.
        bool enumSwitch = SwitchOf(serviceObject, field) is not null;
        bool asSwitch = (enumSwitch && !update) || IsCreateSwitch(info, create || builder is not null);
        string parameterType = asSwitch ? "global::System.Management.Automation.SwitchParameter" : enumSwitch ? "bool?" : info.Type;
        // A switch a row gives by property name comes as text (Import-Csv): True/False/1/0 bind as given, an empty cell
        // as not given (ZabbixSwitchTextAttribute); the binder alone takes no text for a switch.
        if (asSwitch && byPropertyName) code.Append("    [global::Community.Zabbix.PowerShell.ZabbixSwitchText]\n");
        // A Boolean a row gives the same way: the binder converts no text to a bool?, so a row's False bound nothing,
        // silently (ZabbixBooleanTextAttribute).
        else if (parameterType == "bool?" && byPropertyName) code.Append("    [global::Community.Zabbix.PowerShell.ZabbixBooleanText]\n");
        if (info.Type == "string?") code.Append(ZabbixApiEmitter.UrlSuppression(cmdletProperty, "    "));
        // A New- whose object needs nothing but its name creates one object per name (EmitNew).
        if (several) parameterType = "string[]?";
        code.Append("    public ").Append(parameterType).Append(' ').Append(cmdletProperty).Append(" { get; set; }\n\n");
        if (ownerTemplate is not null) EmitOwnerTemplateParameter(code, serviceObject!, ownerTemplate, positioned);
    }

    // -Template beside a New-'s -Host (OwnerTemplate): the same reference, to a template, bound from a piped template or a
    // row by its TemplateId, as -Host is from a host by its HostId.
    private void EmitOwnerTemplateParameter(StringBuilder code, string serviceObject, EntityInfo template, string positioned)
    {
        string entityType = Qualified(template.Read.Name);
        string noun = HelpOf(serviceObject)?.Noun ?? Prose(_entityByObject[serviceObject].Noun);
        code.Append("    /// <summary>The template that owns the ").Append(noun).Append(", in place of -Host. An id, a name, or the object (e.g. from Get-Zbx").Append(template.Noun).Append("). Exactly one of -Host and -Template is given.</summary>\n");
        code.Append("    [global::System.Management.Automation.Parameter(Mandatory = false").Append(positioned).Append(", ValueFromPipelineByPropertyName = true)]\n");
        code.Append("    [global::System.Management.Automation.Alias(").Append(Lit(template.IdMember)).Append(")]\n");
        code.Append("    [ZabbixReference<").Append(entityType).Append(">]\n");
        code.Append("    [ZabbixCompleter<").Append(entityType).Append(">]\n");
        code.Append("    public global::Community.Zabbix.PowerShell.ZabbixReference<").Append(entityType).Append(">? ").Append(OwnerTemplateProperty).Append(" { get; set; }\n\n");
    }

    private const string OwnerTemplateProperty = "Template";

    // A two-member 0/1 enum taken as a bare switch (New-ZbxTrigger -ManualClose), as the description's
    // cmdlets.objects.<object>.switches names it: the switch sends the first member when present, the second when given
    // as -X:$false, and nothing when not given. Not a rule over every 0/1 enum: most (Status Enabled/Disabled...) stay
    // enums.
    private SwitchField? SwitchOf(string? serviceObject, FieldDescription field)
        => CmdletsOf(serviceObject)?.Switches.FirstOrDefault(s => s.Wire == field.Wire);

    // A Boolean a New- or a builder takes, as a switch (EmitParameter).
    private static bool IsCreateSwitch(ParamInfo info, bool creates) => creates && info.Type == "bool?";

    // A create switch's value: true or false when bound, nothing when not.
    private static string CreateSwitchValue(string prop) => "IsBound(nameof(" + prop + ")) ? " + prop + ".IsPresent : (bool?)null";

    /// <summary><c>HostGroup</c> → <c>host group</c>: a cmdlet noun as prose, for the emitted help text only.</summary>
    /// <param name="noun">The noun without its <c>Zbx</c> prefix.</param>
    private static string Prose(string noun)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < noun.Length; i++)
        {
            char c = noun[i];
            if (i > 0 && char.IsUpper(c) && (char.IsLower(noun[i - 1]) || (i + 1 < noun.Length && char.IsLower(noun[i + 1])))) builder.Append(' ');
            builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }

    /// <summary>
    /// The generic escape hatch: a hashtable merged onto the built request last
    /// (<c>Zabbix.PowerShell.ZabbixPropertyOverrides.Apply</c>), so it wins over every named parameter above. A key that
    /// names a property of the request (case-insensitively, or by its wire name) sets it; any other key goes into the
    /// request's <c>AdditionalFields</c> bag (every sendable record has one, <see cref="ZabbixApiEmitter"/>) and is sent
    /// as a wire field the model does not expose.
    /// </summary>
    private static void EmitPropertiesParameter(StringBuilder code, bool create = false, bool scoped = false)
    {
        code.Append("    /// <summary>Extra fields merged onto the request last, winning over every parameter: keys are the API's field\n");
        code.Append("    /// names (or the request's property names, case-insensitively); a nested value may be a hashtable or an array.");
        // A scoped create has one set per scope. Both accept fields through this hashtable.
        code.Append(create ? " Given, the fields the server requires are optional parameters, as it may carry them.</summary>\n" : "</summary>\n");
        code.Append(create && !scoped ? "    [global::System.Management.Automation.Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.AdditionalProperty)]\n" : "    [global::System.Management.Automation.Parameter]\n");
        // settable, as the hand-written cmdlets' -AdditionalProperty: PowerShell's binder assigns a parameter through its setter
        code.Append("    public global::System.Collections.Hashtable? AdditionalProperty { get; set; }\n\n");
    }

    // ----- field kinds --------------------------------------------------------------------------------------

    // IsStruct: the parameter's non-nullable form is a value type (enum, int, …), so a required field is unwrapped
    // with .Value, never the null-forgiving operator (which does not convert Nullable<T> to T: CS0266).
    // Reference: set when the field is a nested request record whose only member is an id — the
    // parameter becomes ZabbixReference<TEntity>[] instead of the raw nested-record array. Flags: set when the
    // field is a [Flags] enum — the parameter gets a ZabbixFlagsAttribute<TEnum> transform so an array of
    // names or a bitmask integer binds to the scalar Nullable<TEnum>. PairName: the name wire field ("tag" or "name") when the field is a list of a nested request record with
    // exactly two string members, that name and "value" (tags; webhook parameters, headers, variables and
    // query fields) — the parameter gets a ZabbixNameValueListAttribute<TRecord> transform so a flat
    // hashtable-of-name-to-value shape binds too, beside the already-working typed array.
    // Json: an untyped JSON field (kind "json"), which the shell gives as a hashtable, an object, an array or JSON text —
    // the parameter gets the ZabbixJsonAttribute transform, because PowerShell has no conversion to JsonElement.
    // Grammar: a field of one of Zabbix's grammars (an interval, a length, a port, the allowed hosts, an item key), whose
    // parameter is the record member's SDK type (the allowed hosts an array of their entries) bound through
    // ZabbixValueAttribute<T>, T this type.
    // Scalar: the object an id field takes as a reference (ScalarReference), the parameter ZabbixReference<TEntity>.
    // IdReference: the object an id field takes as a reference by its id or the object only (InterfaceReference).
    // TagCondition: a list of a record of a tag, an operator and a value (a maintenance's or a connector's tags), whose
    // parameter takes a condition as every -Tag of a Get- does (ZabbixTagConditionAttribute).
    private sealed record ParamInfo(string Type, bool Secret, bool IsId, bool IsStruct, ReferenceListInfo? Reference = null, bool Flags = false, string? PairName = null, bool Json = false, bool Clock = false, bool TimeOfDay = false, bool Date = false, bool Duration = false, string? Grammar = null, EntityInfo? Scalar = null, EntityInfo? IdReference = null, bool TagCondition = false);

    /// <summary>A nested single-id request record recognized as a reference to an entity the generated entity table already knows.</summary>
    /// <param name="EntityObject">The entity's API object name (<c>hostgroup</c>).</param>
    /// <param name="EntityReadType">The entity's read-model type name (<c>ZabbixHostGroup</c> or, undecorated, <c>HostGroup</c>).</param>
    /// <param name="EntityNoun">The entity's cmdlet noun (<c>HostGroup</c>, as in <c>Get-ZbxHostGroup</c>).</param>
    /// <param name="RecordType">The nested request record's type name (<c>HostGroupRequest</c>).</param>
    /// <param name="RecordIdMember">The nested request record's own id member name (<c>GroupId</c>).</param>
    private sealed record ReferenceListInfo(string EntityObject, string EntityReadType, string EntityNoun, string RecordType, string RecordIdMember);

    private bool TryReferenceList(string recordName, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ReferenceListInfo? info)
    {
        info = null;
        if (!_types.TryGetValue(recordName, out TypeDescription? record) || record.Fields.Length != 1 || record.Fields[0].Kind != "id") return false;
        FieldDescription idField = record.Fields[0];
        string? entityObject = EntityObjectFor(recordName, idField.Wire);
        if (entityObject is null || !_entityByObject.TryGetValue(entityObject, out EntityInfo? entity)) return false;
        info = new ReferenceListInfo(entityObject, entity.Read.Name, entity.Noun, recordName, idField.Name);
        return true;
    }

    // A nested request record shaped like a tag or a name-value pair: a "tag" or "name" wire string field and a "value"
    // wire string field, nothing else (the shared ZabbixTagRequest; webhook parameters, headers, variables and query
    // fields).
    private string? PairNameOf(string recordName)
        => _types.TryGetValue(recordName, out TypeDescription? record) && record.Fields.Length == 2
            && record.Fields.All(f => f.Kind == "string")
            && record.Fields.Any(f => f.Wire == "value")
            && record.Fields.FirstOrDefault(f => f.Wire is "tag" or "name") is { } name
                ? name.Wire
                : null;

    // A nested request record of a tag, an operator and a value, nothing else.
    private bool IsTagCondition(string recordName)
        => _types.TryGetValue(recordName, out TypeDescription? record) && record.Fields.Length == 3
            && record.Fields.Any(f => f is { Wire: "tag", Kind: "string" }) && record.Fields.Any(f => f is { Wire: "value", Kind: "string" })
            && record.Fields.Any(f => f.Wire == "operator" && f.Kind.StartsWith("enum:", StringComparison.Ordinal));

    private ParamInfo? Param(FieldDescription field, string record, string? serviceObject = null)
    {
        bool secret = IsSecretName(field);
        // ModuleShapeTests.A_secret_is_never_a_positional_string flags any property whose name matches the secret
        // pattern, whatever its type: for a "string" field that is exactly the point (secret ⇒ SecureString below),
        // but a non-string field can share the pattern by naming accident (MediaTypeCreateRequest.TokensStatus is an
        // int flag, not a credential — "token" is a substring of "Tokens"). A field like that cannot be typed
        // SecureString, so it is left out rather than shipped mistyped or breaking the shared invariant.
        if (secret && field.Kind != "string")
        {
            _problems.Add(new(ZabbixDiagnostics.NotGenerated, "'" + field.Wire + "' is not a string but its name matches the secret pattern; left out to avoid a positional-secret false positive", record, field.Wire));
            return null;
        }
        switch (field.Kind)
        {
            case "id":
                if (ScalarReference(serviceObject, field) is { } referred)
                    return new("global::Community.Zabbix.PowerShell.ZabbixReference<" + Qualified(referred.Read.Name) + ">?", false, false, false, Scalar: referred);
                return InterfaceReference(serviceObject, field) is { } polled
                    ? new("global::Community.Zabbix.PowerShell.ZabbixReference<" + Qualified(polled.Read.Name) + ">?", false, false, false, IdReference: polled)
                    : new((_ids.ClrType(serviceObject, field.Wire, record) ?? "ulong") + "?", false, true, true);
            case "clock": return new("global::System.DateTimeOffset?", false, false, true, Clock: true);
            case "seconds" or "milliseconds": return new("global::System.TimeSpan?", false, false, true, Duration: true);
            case "date": return new("global::System.DateOnly?", false, false, true, Date: true);
            case "timeofday": return new("global::System.TimeOnly?", false, false, true, TimeOfDay: true);
            case "string": return secret ? new("global::System.Security.SecureString?", true, false, false) : new("string?", false, false, false);
            case "int": return new("int?", false, false, true);
            case "long": return new("long?", false, false, true);
            case "ulong": return new("ulong?", false, false, true);
            case "double": return new("double?", false, false, true);
            case "bool" or "apibool": return new("bool?", false, false, true);
            case "json": return new("global::System.Text.Json.JsonElement?", false, false, true, Json: true);
            // a field of a typed grammar is the record's own type, bound from the text as the shell writes it
            // (-TrapperHosts '10.0.0.0/8,::1' is two entries)
            case ZabbixTypedFields.Interval: return new("global::Community.Zabbix.ZabbixInterval?", false, false, true, Grammar: "global::Community.Zabbix.ZabbixInterval");
            case ZabbixTypedFields.Port: return new("global::Community.Zabbix.ZabbixPort?", false, false, true, Grammar: "global::Community.Zabbix.ZabbixPort");
            case ZabbixTypedFields.Duration: return new("global::Community.Zabbix.ZabbixDuration?", false, false, true, Grammar: "global::Community.Zabbix.ZabbixDuration");
            case ZabbixTypedFields.Peers: return new("global::Community.Zabbix.ZabbixPeer[]?", false, false, false, Grammar: "global::Community.Zabbix.ZabbixPeer");
            case ZabbixTypedFields.ItemKey: return new("global::Community.Zabbix.ZabbixItemKey?", false, false, true, Grammar: "global::Community.Zabbix.ZabbixItemKey");
            case ZabbixTypedFields.Color: return new("global::Community.Zabbix.ZabbixColor?", false, false, true, Grammar: "global::Community.Zabbix.ZabbixColor");
            case ZabbixTypedFields.TimePeriod: return new("global::Community.Zabbix.ZabbixTimePeriod?", false, false, true, Grammar: "global::Community.Zabbix.ZabbixTimePeriod");
            case ZabbixTypedFields.UserMacro: return new("global::Community.Zabbix.ZabbixMacroName?", false, false, true, Grammar: "global::Community.Zabbix.ZabbixMacroName");
            case ZabbixTypedFields.LldMacro: return new("global::Community.Zabbix.ZabbixLldMacroName?", false, false, true, Grammar: "global::Community.Zabbix.ZabbixLldMacroName");
        }
        if (field.Kind.StartsWith("enum:", StringComparison.Ordinal))
        {
            string name = field.Kind[5..];
            return IsKnownEnum(name)
                ? new(Qualified(name) + "?", false, false, true, Flags: _enums.TryGetValue(name, out EnumDescription? e) && e.Flags)
                : null;
        }
        if (field.Kind.StartsWith("object:", StringComparison.Ordinal))
        {
            string name = field.Kind[7..];
            return _types.ContainsKey(name) ? new(Qualified(name) + "?", false, false, false) : null;
        }
        if (field.Kind.StartsWith("list:object:", StringComparison.Ordinal))
        {
            string name = field.Kind[12..];
            if (!_types.ContainsKey(name)) return null;
            if (TryReferenceList(name, out ReferenceListInfo? reference))
                return new("global::Community.Zabbix.PowerShell.ZabbixReference<" + Qualified(reference.EntityReadType) + ">[]?", false, false, false, reference);
            return new(Qualified(name) + "[]?", false, false, false, PairName: PairNameOf(name), TagCondition: IsTagCondition(name));
        }
        if (field.Kind == "list:string") return new("string[]?", false, false, false);
        if (field.Kind == "list:double") return new("double[]?", false, false, false);
        if (field.Kind == "list:id") return new((_ids.ClrType(serviceObject, field.Wire, record) ?? "ulong") + "[]?", false, false, false);
        _problems.Add(new(ZabbixDiagnostics.NotGenerated, "'" + field.Kind + "' is not a kind the cmdlet generator turns into a parameter", record, field.Wire));
        return null;
    }

    private bool IsKnownEnum(string name) => api.Enums.Any(e => e.Name == name);

    private string Assign(string? serviceObject, FieldDescription field, ParamInfo info, string? cmdletProperty = null, bool update = false)
    {
        string prop = cmdletProperty ?? field.Name;
        if (SwitchOf(serviceObject, field) is { } members)
        {
            // A Set-'s is a bool? (EmitParameter): the value it changes to.
            if (update) return prop + " is { } @on ? (@on ? " + info.Type.TrimEnd('?') + "." + members.On + " : " + info.Type.TrimEnd('?') + "." + members.Off + ") : null";
            // IsBound, not MyInvocation.BoundParameters: a Set- builds its requests after the pipeline ended, each from the
            // parameters its own record bound (ZabbixSetCmdlet keeps them), where the dictionary holds only the command line's.
            string enumType = info.Type.TrimEnd('?');
            return "IsBound(nameof(" + prop + ")) ? (" + prop + ".IsPresent ? " + enumType + "." + members.On + " : " + enumType + "." + members.Off + ") : null";
        }
        if (info.IdReference is not null)
        {
            // An id given as 0 (Zabbix's "no interface", which the reference drops) is still sent, as -InterfaceId 0 was.
            return prop + "?.Id ?? (IsBound(nameof(" + prop + ")) ? 0UL : (ulong?)null)";
        }
        // A field whose null is a request of its own (a token that never expires, a report without a start date): the
        // parameter given as $null sends that null, and the parameter left out sends nothing. Bound, not merely null,
        // tells the two apart; a piped record's null property binds nothing, so Get- | Set- leaves the field as it is.
        if (field.Nullable && !field.Required)
        {
            string option = "global::Community.Zabbix.ZabbixOptional<" + info.Type.TrimEnd('?') + ">";
            return "IsBound(nameof(" + prop + ")) && " + prop + " is null ? " + option + ".Null : " + option + ".FromNullable(" + prop + ")";
        }
        if (info.Reference is not null)
        {
            // Resolved in one .get for every name among the references (ResolveAsync short-circuits to zero network
            // calls when every reference already carries an id — the common @($g.GroupId)/piped Get- objects shape), then mapped back onto the nested request record New- already sent.
            string entityType = Qualified(info.Reference.EntityReadType);
            string recordType = Qualified(info.Reference.RecordType);
            // All of them or no request (ResolveFieldAsync): a field sent with only the references
            // that resolved says less than was asked.
            // A required reference field left unbound is for -AdditionalProperty to supply (EmitRequiredFieldValidation has checked
            // one of the two is there): the placeholder is overwritten by ZabbixPropertyOverrides.Apply.
            return prop + " is null ? " + (field.Required ? "null!" : "null") + " : [.. global::System.Linq.Enumerable.Select(await ResolveFieldAsync<" + entityType + ">(" + prop
                + ", nameof(" + prop + "), cancellationToken).ConfigureAwait(false), id => new " + recordType + " { " + info.Reference.RecordIdMember + " = id })]";
        }
        // Only where the record's member is `required` (the create request): on the update request the same field is
        // optional, and the placeholder below would CHANGE it (Set-ZbxItem -Name x would send master_itemid "0", which
        // detaches a dependent item from its master).
        bool conditional = serviceObject is not null && field.Required && _requiredWhen.ContainsKey((serviceObject, field.Wire));
        if (conditional)
        {
            // ZabbixApiEmitter mirrors the schema's flat (unconditionally-true) "required" flag onto the request
            // record itself (a C# `required` member), so the record still demands a value even though the cmdlet
            // parameter above is deliberately not Mandatory. Falling back to the API's own documented default
            // (CItemGeneral.php's getValidationRules: master_itemid defaults to 0, url/snmp_oid to "") means an
            // unbound conditional parameter sends exactly what the API would have filled in itself, not a null the
            // `required` member forbids meaning and the null-forgiving operator would otherwise push onto the wire.
            return info.IsId ? prop + " ?? 0UL" : prop + " ?? string.Empty";
        }
        bool bang = field.Required && field.Kind is not ("bool" or "apibool");
        // a typed field's parameter is its value already; a required one that's unbound has the placeholder below
        if (info.Grammar is not null)
            return !bang ? prop : prop + " ?? " + (field.Kind == ZabbixTypedFields.Peers ? "[]" : "default");
        // On a generated New-/Set- (serviceObject not null), a required field's own parameter is Mandatory only in New-'s Fields
        // set (EmitParameter): in the AdditionalProperty set, and on a Set-, -AdditionalProperty can supply it instead (as for
        // New-ZbxProxy -OperatingMode) — so the value here can genuinely be unbound (null) even though the
        // record's own member is `required`. EmitRequiredFieldValidation (called before this expression runs) is
        // what actually enforces "required," with a clear error naming the field; the fallback below just avoids
        // building a request that would throw constructing it (id: "!.ToString()" NREs on null; struct: ".Value"
        // throws InvalidOperationException on null) — -AdditionalProperty overwrites the placeholder right after
        // (ZabbixPropertyOverrides.Apply) whenever it supplies the field, matching "wins over every parameter above."
        bool escapable = bang && serviceObject is not null;
        if (info.IsId) return escapable ? prop + " ?? 0UL" : (bang ? prop + ".Value" : prop);
        if (info.Secret)
            return bang
                ? "new global::System.Net.NetworkCredential(string.Empty, " + prop + "!).Password"
                : prop + " is null ? null : new global::System.Net.NetworkCredential(string.Empty, " + prop + ").Password";
        if (!bang) return prop;
        if (escapable) return info.IsStruct ? prop + " ?? default" : prop + "!";
        return info.IsStruct ? prop + ".Value" : prop + "!";
    }

    // The same "required, but escapable via -AdditionalProperty" test EmitParameter uses to decide Mandatory,
    // reused by EmitNew/EmitSet to know which fields need EmitRequiredFieldValidation.
    private bool IsEscapableRequired(string serviceObject, FieldDescription field)
        => field.Required && !_requiredWhen.ContainsKey((serviceObject, field.Wire));

    // "Mandatory=false, validated after -AdditionalProperty is merged" needs the check to run before the value
    // is used to build the request — MyInvocation.BoundParameters (was the named parameter itself bound this call?)
    // or ZabbixPropertyOverrides.SuppliesWireField (does -AdditionalProperty carry this wire field, by its C# name or its
    // own wire name?). Checking presence, not the resulting value, avoids a false positive on a struct field whose
    // valid value IS the type's default (e.g. an enum's zero member) — Assign()'s "?? default" fallback makes that
    // value indistinguishable from "unset" if the check inspected the built request instead.
    private void EmitRequiredFieldValidation(StringBuilder code, string indent, string serviceObject, string requestType, IReadOnlyList<(FieldDescription Field, ParamInfo Info)> escapableRequired, bool update = false)
    {
        foreach ((FieldDescription field, _) in escapableRequired)
        {
            string cmdletProperty = CmdletPropertyName(serviceObject, field, update);
            if (!update && OwnerTemplate(serviceObject, field) is not null)
            {
                EmitOwnerValidation(code, indent, requestType, field, cmdletProperty);
                continue;
            }
            // The message names the parameter as the user types it: -Host, not the property HostReference.
            string spelled = ScalarReference(serviceObject, field) is not null ? ReferenceName(serviceObject, field) : cmdletProperty;
            code.Append(indent).Append("if (!MyInvocation.BoundParameters.ContainsKey(nameof(").Append(cmdletProperty)
                .Append(")) && !global::Community.Zabbix.PowerShell.ZabbixPropertyOverrides.SuppliesWireField(AdditionalProperty, nameof(").Append(requestType).Append('.').Append(field.Name).Append("), ").Append(Lit(field.Wire)).Append("))\n");
            code.Append(indent).Append("    throw new global::Community.Zabbix.PowerShell.ZabbixParameterException(\"ZabbixRequiredFieldMissing\", nameof(").Append(cmdletProperty)
                .Append("), ").Append(Lit("'" + field.Wire + "' (-" + spelled + ") is required: supply it directly or via -AdditionalProperty.")).Append(");\n");
        }
    }

    // A New-'s owner is one of -Host and -Template (OwnerTemplate): both given name it twice, and neither, with no hostid in
    // -AdditionalProperty, leave the required field out.
    private static void EmitOwnerValidation(StringBuilder code, string indent, string requestType, FieldDescription field, string cmdletProperty)
    {
        code.Append(indent).Append("if (MyInvocation.BoundParameters.ContainsKey(nameof(").Append(cmdletProperty).Append(")) && MyInvocation.BoundParameters.ContainsKey(nameof(").Append(OwnerTemplateProperty).Append(")))\n");
        code.Append(indent).Append("    throw new global::Community.Zabbix.PowerShell.ZabbixParameterException(\"ZabbixOwnerConflict\", nameof(").Append(OwnerTemplateProperty)
            .Append("), ").Append(Lit("-Host and -Template both name the owner of '" + field.Wire + "': give one of the two.")).Append(");\n");
        code.Append(indent).Append("if (!MyInvocation.BoundParameters.ContainsKey(nameof(").Append(cmdletProperty).Append(")) && !MyInvocation.BoundParameters.ContainsKey(nameof(").Append(OwnerTemplateProperty)
            .Append(")) && !global::Community.Zabbix.PowerShell.ZabbixPropertyOverrides.SuppliesWireField(AdditionalProperty, nameof(").Append(requestType).Append('.').Append(field.Name).Append("), ").Append(Lit(field.Wire)).Append("))\n");
        code.Append(indent).Append("    throw new global::Community.Zabbix.PowerShell.ZabbixParameterException(\"ZabbixRequiredFieldMissing\", nameof(").Append(cmdletProperty)
            .Append("), ").Append(Lit("'" + field.Wire + "' (-Host or -Template) is required: supply one of them directly or via -AdditionalProperty.")).Append(");\n");
    }

    // ----- nested-record builders ------------------------------------------------------------------------------

    // The records the server answers for each nested request record: what create and update take as a field, the get answers
    // under the same wire name (dashboard.create's pages, a dashboard's pages), level by level.
    private readonly SortedDictionary<string, SortedSet<string>> _readParts = new(StringComparer.Ordinal);

    private void FindReadParts()
    {
        _readParts.Clear();
        foreach (ServiceDescription service in api.Services)
        {
            if (service.Model is not { } model || !_types.TryGetValue(model, out TypeDescription? read)) continue;
            foreach (MethodDescription method in service.Methods)
            {
                if (!method.IsRead && ObjectOf(method.Parameters) is { } name && _types.TryGetValue(name, out TypeDescription? request)) Pair(request, read);
            }
        }
        foreach (BuilderDescription builder in api.CmdletShape.Builders)
        {
            if (builder.Source is { } source && _types.TryGetValue(builder.Record, out TypeDescription? request) && _types.TryGetValue(source, out TypeDescription? read) && Add(request.Name, read.Name)) Pair(request, read);
        }

        void Pair(TypeDescription request, TypeDescription read)
        {
            foreach (FieldDescription field in request.Fields)
            {
                if (ObjectOf(field.Kind) is not { } part || !_types.TryGetValue(part, out TypeDescription? taken)) continue;
                // A list of records that only name an object by its id is no part of its own: the object itself, or its id, stands for it.
                if (field.Kind.StartsWith("list:", StringComparison.Ordinal) && taken.Fields.Length == 1 && taken.Fields[0].Kind == "id") continue;
                if (read.Fields.FirstOrDefault(f => f.Wire == field.Wire) is not { } answered || ObjectOf(answered.Kind) is not { } answer || !_types.TryGetValue(answer, out TypeDescription? given) || !given.IsRead) continue;
                if (Add(taken.Name, given.Name)) Pair(taken, given);
            }
        }

        bool Add(string request, string read)
        {
            if (!_readParts.TryGetValue(request, out SortedSet<string>? reads)) _readParts[request] = reads = new(StringComparer.Ordinal);
            return reads.Add(read);
        }
    }

    // The record a kind holds, one or a list of them; null for any other kind.
    private static string? ObjectOf(string kind)
        => kind.StartsWith("list:object:", StringComparison.Ordinal) ? kind["list:object:".Length..]
            : kind.StartsWith("object:", StringComparison.Ordinal) ? kind["object:".Length..] : null;

    private string EmitParts()
    {
        var code = new StringBuilder(Header("The parts of an object as the server answers them, and the request records that send the same part."));
        code.Append("namespace Community.Zabbix.PowerShell;\n\ninternal static partial class ZabbixParts\n{\n");
        code.Append("    private static readonly global::System.Collections.Frozen.FrozenDictionary<global::System.Type, global::System.Type[]> s_requests = global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new global::System.Collections.Generic.Dictionary<global::System.Type, global::System.Type[]>\n    {\n");
        foreach (IGrouping<string, string> read in _readParts.SelectMany(pair => pair.Value.Select(read => (Read: read, Request: pair.Key))).GroupBy(pair => pair.Read, pair => pair.Request).OrderBy(group => group.Key, StringComparer.Ordinal))
            code.Append("        [typeof(").Append(Qualified(read.Key)).Append(")] = [").Append(string.Join(", ", read.Select(request => "typeof(" + Qualified(request) + ")"))).Append("],\n");
        return code.Append("    });\n}\n").ToString();
    }

    // The names a builder's field has on the records its part is read back as, where they are not the parameter's own: a
    // dashboard page's Widgets for -Widget. A name another parameter of the builder has is that parameter's.
    private IEnumerable<string> ReadNames(BuilderDescription builder, FieldDescription field)
    {
        if (!_readParts.TryGetValue(builder.Record, out SortedSet<string>? reads)) return [];
        HashSet<string> own = new(_types[builder.Record].Fields.Select(f => BuilderPropertyName(builder, f)), StringComparer.OrdinalIgnoreCase);
        return reads.SelectMany(read => _types[read].Fields).Where(f => f.Wire == field.Wire && !own.Contains(f.Name)).Select(f => f.Name).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal);
    }

    private string EmitNestedBuilders()
    {
        var code = new StringBuilder(Header("Nested-record builders: each returns the SDK's typed request record, which the owner's parameter takes as it is, and which casts onto another owner's nested record of the same shape (ZabbixRecordConverter)."));
        code.Append("namespace Community.Zabbix.PowerShell.Commands;\n\n");
        foreach (BuilderDescription builder in api.CmdletShape.Builders)
        {
            (string concept, string recordName, string noun, string use, string what) = (builder.Concept, builder.Record, builder.Noun, builder.Use, builder.What);
            string[] positional = [.. builder.Positional];
            if (!_types.TryGetValue(recordName, out TypeDescription? record))
            {
                _problems.Add(new(ZabbixDiagnostics.NotGenerated, "'" + recordName + "' names no record the description declares; New-Zbx" + concept + " is not generated", concept, null));
                continue;
            }
            // A secret is never a builder's: the builder writes a record a script keeps, prints and pipes, where a
            // decoded SecureString would sit in clear (decisions.md, "secrets are SecureString", decoded only at the point of
            // use). The owner's New- and Set- take it instead (cmdlets.objects.<object>.nestedSecrets), or the builder takes the
            // user macro that holds it (valueForms: ZabbixSecretMacro), which names the secret and is not one.
            List<(FieldDescription Field, ParamInfo Info)> parameters = [.. record.Fields.Select(f => (f, HoldsMacro(builder, f) ? Param(f, record.Name)! with { Type = "string?", Secret = false } : Param(f, record.Name))).Where(p => p.Item2 is { Secret: false }).Select(p => (p.f, p.Item2!))];
            EmitBuilderHelp(code, concept, noun, use, what, [.. parameters.Where(p => Array.IndexOf(positional, p.Field.Wire) >= 0).OrderBy(p => Array.IndexOf(positional, p.Field.Wire)).Select(p => BuilderPropertyName(builder, p.Field))]);
            code.Append("[global::System.Management.Automation.Cmdlet(global::System.Management.Automation.VerbsCommon.New, \"Zbx").Append(concept).Append("\")]\n");
            code.Append("[global::System.Management.Automation.OutputType(typeof(").Append(Qualified(recordName)).Append("))]\n");
            code.Append(GeneratedCode).Append("public sealed class NewZbx").Append(concept).Append("Command : ZabbixBuilderCmdlet\n{\n");
            foreach ((FieldDescription field, ParamInfo info) in parameters)
                EmitParameter(code, null, field, info, conceptKey: concept, position: Array.IndexOf(positional, field.Wire) is var at and >= 0 ? at : null);
            string recordType = Qualified(recordName);
            if (builder.Source is { } source) code.Append("    private protected override global::System.Type? Source => typeof(").Append(Qualified(source)).Append(");\n\n");
            // What the server requires and the caller left out, where the frontend fills it in as well (cmdlets.builders.defaults).
            string complete = builder.Defaults.Count > 0 ? "ZabbixBuilderDefaults.Complete(" : string.Empty;
            code.Append("    private protected override object Build() => ").Append(complete).Append("new ").Append(recordType).Append("\n    {\n");
            foreach ((FieldDescription field, ParamInfo info) in parameters)
                Obsolete(code, field).Append("        ").Append(field.Name).Append(" = ").Append(BuilderValue(field, info, BuilderPropertyName(builder, field))).Append(",\n").Append(Restored(field));
            code.Append(builder.Defaults.Count > 0 ? "    });\n}\n\n" : "    };\n}\n\n");
        }
        return code.ToString();
    }

    private static bool HoldsMacro(BuilderDescription builder, FieldDescription field)
        => ValueFormAttributes(builder.ValueForms, field.Wire).Contains("ZabbixSecretMacro", StringComparison.Ordinal);

    // A builder's parameter is named for its record's member, unless the description names it (cmdlets.builders.parameterNames):
    // a name keeps one type across the modules, so a field whose member name is another type's elsewhere takes its own.
    private string BuilderPropertyName(BuilderDescription builder, FieldDescription field)
        => builder.ParameterNames.FirstOrDefault(named => named.Wire == field.Wire)?.Parameter ?? CmdletPropertyName(null, field);

    // One builder parameter as its record member's value. As Assign, minus what a builder does not have: no server to
    // resolve a reference's name through (ZabbixReference.RequireId refuses one), no -AdditionalProperty to supply a required
    // member.
    private string BuilderValue(FieldDescription field, ParamInfo info, string prop)
    {
        bool required = field.Required && field.Kind is not ("bool" or "apibool");
        if (IsCreateSwitch(info, creates: true)) return CreateSwitchValue(prop);
        if (info.Reference is not null)
            return prop + (required ? " is null ? null! : " : " is null ? null : ") + "[.. global::System.Linq.Enumerable.Select(" + prop + ", reference => new " + Qualified(info.Reference.RecordType)
                + " { " + info.Reference.RecordIdMember + " = reference.RequireId(\"" + prop + "\") })]";
        if (info.IsId) return prop + (required ? " ?? 0UL" : string.Empty);
        if (info.Grammar is not null) return required && info.IsStruct ? prop + ".GetValueOrDefault()" : prop;
        if (info.Secret) return prop + " is null ? null : new global::System.Net.NetworkCredential(string.Empty, " + prop + ").Password";
        if (!required) return prop;
        if (info.IsStruct) return prop + " ?? default";
        return info.Type == "string?" ? prop + " ?? string.Empty" : prop + "!";
    }

    // ----- shared -------------------------------------------------------------------------------------------

    private static string Prefixed(string name) => name.StartsWith("Zabbix", StringComparison.Ordinal) ? name : "Zabbix" + name;

    private string Qualified(string name) => ZabbixNames.Global(Prefixed(name), _sent);

    private static string Noun(string client)
    {
        string name = client.StartsWith("Zabbix", StringComparison.Ordinal) ? client[6..] : client;
        return name.EndsWith("Client", StringComparison.Ordinal) ? name[..^6] : name;
    }

    // A field the API deprecated is still a parameter: a server of the described range still takes it, and the SDK's field
    // gate refuses it where it was removed (ZabbixApiMethods.EnsureFieldSupported). Setting its [Obsolete] member is the
    // point, so the warning is off for that one line, never the file.
    private static StringBuilder Obsolete(StringBuilder code, FieldDescription field)
        => field.Deprecated is null ? code : code.Append("#pragma warning disable ZBX1001 // deprecated since Zabbix ").Append(field.Deprecated).Append(", still sent where the server takes it\n");

    // PSCmdlet's own members a Zabbix parameter could be named after (-Host): such a parameter's property takes another
    // name and keeps this one as an alias (CmdletPropertyName, FilterProperty), never `new`.
    // Every generated class says so, the mark tools and tests tell a generated command from a hand-written one by: the
    // two share one namespace, and a class is named for its command (GetZbxHostCommand), so an error id
    // ("<id>,<class>") stays the same when a command moves between them.
    private const string GeneratedCode = "[global::System.CodeDom.Compiler.GeneratedCode(\"Community.Zabbix.Generator\", \"1.0\")]\n";

    private static readonly string[] s_cmdletMembers = ["Host", "Events", "InvokeCommand", "InvokeProvider", "SessionState", "MyInvocation", "PagingParameters", "ParameterSetName", "CommandRuntime", "Stopping", "CommandOrigin", "JobRepository", "JobManager"];

    private static string Restored(FieldDescription field) => field.Deprecated is null ? string.Empty : "#pragma warning restore ZBX1001\n";

    // The name -Include takes for a select option: its parameter name without "Select" (SelectInterfaces: Interfaces).
    internal static string IncludeName(FieldDescription field) => field.Name.StartsWith("Select", StringComparison.Ordinal) && field.Name.Length > 6 ? field.Name[6..] : field.Name;

    // Where -Id selects many records, not one object each: history's -Id is the item's (itemid), so -First with it reads
    // the latest N values (with -SortField clock -SortOrder Descending), by what it can still let through (ServerLimit), for an id
    // given, piped or held with others for one read. Every other generated -Id is the object's own and selects one per id.
    private bool LimitsById(string apiObject, EntityInfo entity) => CmdletsOf(apiObject)?.ManyPerId is { } wire && entity.IdField == wire;

    private static string Doc(string? summary, string fallback) => CodeText.Doc(summary, fallback);

    private static string Lit(string value) => CodeText.Literal(value);

    private static string Header(string summary) =>
        // No <auto-generated/> marker and no blanket #pragma: the cmdlets are held to the library's analyzers like
        // hand-written code (as ZabbixApiEmitter's output is).
        // The file's own note is a plain comment: a doc comment ahead of a file-scoped namespace documents nothing (CS1587).
        "// Emitted by Zabbix.Generator (ZabbixCmdletEmitter) from schema/zabbix-api.json. Do not edit.\n// " + CodeText.Plain(summary) + "\n#nullable enable\n\n";
}
