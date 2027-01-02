// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;

namespace Community.Zabbix.Generator;

/// <summary>
/// The typed query over a <c>.get</c> (ADR 0032). For each get whose object has a read record, the models get
/// <c>Zabbix{Object}Where</c>, what the get can state in a <c>where</c> (its filter and search fields, typed as the
/// record types them, and its own parameters: ranges, lists, values, flags, switches and tags), and
/// <c>Zabbix{Object}Sort</c>, what it sorts by; with an internal <c>Zabbix{Object}Query</c> that puts the parameters a
/// query sets into the get's record and names the record's fields by wire. The client gets the query's first methods,
/// <c>Where</c>, <c>OrderBy</c>, <c>OrderByDescending</c>, <c>Take</c> and <c>Select</c>, so <c>from h in zabbix.Hosts</c>
/// binds with no step between.
/// </summary>
internal sealed partial class ZabbixApiEmitter
{
    // The get grammar's own options, which the query states with its methods (filter, search, sort, limit, output).
    private static readonly HashSet<string> s_queryGrammar = new(StringComparer.Ordinal)
    {
        "output", "filter", "search", "searchByAny", "startSearch", "excludeSearch", "searchWildcardsEnabled", "sortfield",
        "sortorder", "limit", "countOutput", "groupCount", "searchInventory", "preservekeys",
    };

    private const string QueryNamespace = "global::Community.Zabbix.";

    /// <summary>One member of a get's <c>Where</c> view: its declaration's type and initializer, and how the record takes it.</summary>
    private sealed record WhereMember(string Name, string Type, string Initializer, string Doc, string? Apply);

    /// <summary>The query's types for one get, or nothing when the get has no typed query.</summary>
    private (string Stem, TypeDescription Get, TypeDescription Model)? Queried(TypeDescription get)
    {
        if (get.Role != "get" || !get.Name.EndsWith("GetParameters", StringComparison.Ordinal) || !get.Fields.Any(f => f.Wire == "output")) return null;
        if (ModelOf(get) is not { } model) return null;
        // a required option (the APM gets' time_from and time_till, hostdashboard.get's hostids) must be one the Where view
        // states, and a query that leaves it unstated throws before any call
        if (get.Fields.Any(f => f.Required && f.Query is not { Range: not null } && !f.Kind.StartsWith("list:", StringComparison.Ordinal))) return null;
        if (!api.Services.Any(s => s.Object == get.Object && s.Methods.Any(m => m.Api == get.Method && m.Shape == "get-list"))) return null;
        return (Prefixed(get.Name[..^"GetParameters".Length]), get, model);
    }

    private IEnumerable<GeneratedSource> EmitQueries()
    {
        foreach (TypeDescription get in api.Types)
        {
            if (Queried(get) is not { } q) continue;
            yield return new(q.Stem + "Where.g.cs", EmitWhere(q.Stem, q.Get, q.Model));
            yield return new(q.Stem + "Sort.g.cs", EmitSortView(q.Stem, q.Get, q.Model));
        }
    }

    // ----- the where view ----------------------------------------------------------------------------------

    private string EmitWhere(string stem, TypeDescription get, TypeDescription model)
    {
        string record = ZabbixNames.Global(Prefixed(model.Name), _sent);
        string parameters = ZabbixNames.Global(Prefixed(get.Name), _sent);
        string name = stem + "Where";
        string method = get.Method ?? get.Name;
        List<WhereMember> members = WhereMembers(get, model, record, name);
        var code = new StringBuilder(Header(api.Range,
            "What <c>" + method + "</c> can state in a typed query's <c>where</c> (ADR 0032): the fields its <c>filter</c> and <c>search</c> take, and its own parameters. "
            + "A member exists only for what the get can send, and each takes only the operators Zabbix has a meaning for: <c>==</c> and <c>In</c> for a filter, "
            + "<c>Contains</c>, <c>StartsWith</c> and <c>Like</c> for a search, the comparisons for a range."));
        code.Append("/// <remarks>The parameter of <c>Where</c> on <c>").Append(Prefixed(get.Object ?? stem)).Append("</c>'s client; a query reaches it, never a caller.</remarks>\n");
        code.Append("public sealed class ").Append(name).Append("\n{\n");
        code.Append("    private ").Append(name).Append("()\n    {\n    }\n\n");
        code.Append("    /// <summary>The one view, which every query of the get shares.</summary>\n");
        code.Append("    internal static ").Append(name).Append(" Instance { get; } = new();\n\n");
        foreach (WhereMember member in members)
        {
            code.Append("    /// <summary>").Append(member.Doc).Append("</summary>\n");
            code.Append("    public ").Append(member.Type).Append(' ').Append(member.Name).Append(" { get; } = ").Append(member.Initializer).Append(";\n\n");
        }

        // a record to fill: a required member starts empty, and Apply throws if the query leaves it so
        string required = string.Join(", ", get.Fields.Where(f => f.Required).Select(f => Member(f.Name) + " = " + (f.Kind.StartsWith("list:", StringComparison.Ordinal) ? "[]" : "default")));
        code.Append("    /// <summary>A record for a query to fill.</summary>\n");
        code.Append("    internal static ").Append(parameters).Append(" Create() => new()").Append(required.Length == 0 ? string.Empty : " { " + required + " }").Append(";\n\n");

        // the record's parameters the query sets, each in its own typed member
        code.Append("    /// <summary>Puts what a query states in the get's record: its filter, search and their flags, its own parameters, its sort, limit and output.</summary>\n");
        code.Append("    /// <param name=\"parameters\">The get's record.</param>\n    /// <param name=\"lowered\">The query's condition, in the get's grammar.</param>\n");
        code.Append("    /// <param name=\"order\">The query's sort, in order; empty for none.</param>\n    /// <param name=\"limit\">The most records to read; null for no limit.</param>\n    /// <param name=\"output\">The fields to return; null for the get's default.</param>\n");
        code.Append("    internal static void Apply(").Append(parameters).Append(" parameters, global::Community.Zabbix.ZabbixLoweredQuery lowered, global::System.Collections.Generic.IReadOnlyList<global::Community.Zabbix.ZabbixSort<").Append(record)
            .Append(">> order, int? limit, global::System.Collections.Generic.IReadOnlyList<global::Community.Zabbix.ZabbixField<").Append(record).Append(">>? output)\n    {\n");
        code.Append(GrammarApply(get, method, OwnIds(get, model, members)));
        code.Append("        global::Community.Zabbix.ZabbixQueryParameters query = lowered.Parameters;\n");
        foreach (WhereMember member in members)
        {
            if (member.Apply is null) continue;
            code.Append(member.Apply);
        }
        code.Append("    }\n\n");

        // property name to wire name, for Select's output
        code.Append("    /// <summary>The wire name of a property of <see cref=\"").Append(Prefixed(model.Name)).Append("\"/> the get's <c>output</c> returns, for a query's <c>Select</c>; null for one a <c>select</c> option fills.</summary>\n");
        code.Append("    /// <param name=\"property\">The property's name.</param>\n");
        code.Append("    internal static string? WireOf(string property) => property switch\n    {\n");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (FieldDescription field in model.Fields)
        {
            string property = Member(field.Name).TrimStart('@');
            if (NestedRecord(field.Kind) is not null || field.Kind.StartsWith("list:object:", StringComparison.Ordinal) || !seen.Add(property)) continue;
            code.Append("        ").Append(Lit(property)).Append(" => ").Append(Lit(field.Wire)).Append(",\n");
        }
        code.Append("        _ => null,\n    };\n\n");

        // property name to the select option that fills it, for Include and for Select reading it
        code.Append("    /// <summary>Asks for a property of <see cref=\"").Append(Prefixed(model.Name)).Append("\"/> a <c>select</c> option fills, every field of it (<c>extend</c>); false for any other property.</summary>\n");
        code.Append("    /// <param name=\"parameters\">The get's record.</param>\n    /// <param name=\"property\">The property's name.</param>\n");
        code.Append("    /// <returns>Whether a select option fills the property.</returns>\n");
        code.Append("    internal static bool Include(").Append(parameters).Append(" parameters, string property)\n    {\n        switch (property)\n        {\n");
        var included = new HashSet<string>(StringComparer.Ordinal);
        foreach (FieldDescription field in model.Fields)
        {
            if (field.Removed is not null) continue;
            string property = Member(field.Name).TrimStart('@');
            FieldDescription? option = get.Fields.FirstOrDefault(f => f.Kind.StartsWith("output", StringComparison.Ordinal) && f.Wire != "output" && f.Removed is null && f.Deprecated is null
                && string.Equals(f.Wire, "select" + field.Wire, StringComparison.OrdinalIgnoreCase));
            if (option is null || !included.Add(property)) continue;
            code.Append("            case ").Append(Lit(property)).Append(":\n                parameters.").Append(Member(option.Name))
                .Append(" = global::Community.Zabbix.ZabbixOutput.Extend;\n                return true;\n");
        }
        // ZabbixItem.HostName is its host's name, read off selectHosts: a query that reads it asks for that one field, unless
        // the whole host is asked for already
        if (model.Name == "Item" && get.Fields.FirstOrDefault(f => f.Wire == "selectHosts") is { } hosts && included.Add("HostName"))
        {
            code.Append("            case \"HostName\":\n                parameters.").Append(Member(hosts.Name))
                .Append(" ??= [global::Community.Zabbix.ZabbixHostFields.HostName];\n                return true;\n");
        }
        code.Append("            default:\n                return false;\n        }\n    }\n");
        return code.Append("}\n").ToString();
    }

    private List<WhereMember> WhereMembers(TypeDescription get, TypeDescription model, string record, string name)
    {
        var members = new List<WhereMember>();
        var names = new HashSet<string>(StringComparer.Ordinal) { name, "Instance", "Apply", "WireOf", "Include", "ToString", "Equals", "GetHashCode", "GetType" };

        // ranges first: a range states == too, so where a filter field has the range's name the range wins
        var ranges = new Dictionary<string, (FieldDescription? From, FieldDescription? Till)>(StringComparer.Ordinal);
        foreach (FieldDescription field in get.Fields)
        {
            if (field.Query is { Range: { } role, Member: { } rangeMember })
            {
                ranges.TryGetValue(rangeMember, out (FieldDescription? From, FieldDescription? Till) pair);
                ranges[rangeMember] = role == "from" ? (field, pair.Till) : (pair.From, field);
            }
        }
        foreach (KeyValuePair<string, (FieldDescription? From, FieldDescription? Till)> range in ranges)
        {
            string rangeMember = range.Key;
            (FieldDescription? from, FieldDescription? till) = range.Value;
            if (!names.Add(rangeMember)) continue;
            FieldDescription any = from ?? till!;
            string? type = RangeValueType(any, get);
            if (type is null || from is null) continue;
            var apply = new StringBuilder(BoundApply(from, get.Method ?? get.Name));
            if (till is not null) apply.Append(BoundApply(till, get.Method ?? get.Name));
            string compared = "<c>" + from.Wire + "</c> " + Escaped(from.Query!.Compare) + (till is null ? string.Empty : ", <c>" + till.Wire + "</c> " + Escaped(till.Query!.Compare));
            if (till is null)
            {
                members.Add(new(rangeMember, QueryNamespace + "ZabbixLowerBoundField<" + record + ", " + type + ">",
                    "new(" + Lit(from.Wire) + ", " + (from.Query!.Inclusive ? "true" : "false") + ")",
                    "A lower bound only: <c>&gt;=</c> and <c>&gt;</c>, sent as " + compared + "." + Sentence(from.Summary), apply.ToString()));
            }
            else
            {
                // an id the get takes as a list too (event.get's eventids beside eventid_from and eventid_till): In sends it
                FieldDescription? list = get.Fields.FirstOrDefault(f => f.Kind == "list:id" && Member(f.Name) == rangeMember + "s" && f.Deprecated is null && f.Removed is null);
                string bounds = Lit(from.Wire) + ", " + (from.Query!.Inclusive ? "true" : "false") + ", " + Lit(till.Wire) + ", " + (till.Query!.Inclusive ? "true" : "false");
                if (list is not null)
                {
                    string local = Local(Member(list.Name));
                    apply.Append("        if (query.List<").Append(type).Append(">(").Append(Lit(list.Wire)).Append(") is { } ").Append(local).Append(") parameters.").Append(Member(list.Name)).Append(" = ").Append(local).Append(";\n");
                }
                members.Add(new(rangeMember, QueryNamespace + (list is null ? "ZabbixRangeField<" : "ZabbixIdRangeField<") + record + ", " + type + ">",
                    "new(" + bounds + (list is not null ? ", " + Lit(list.Wire) : from.Kind == "nanoseconds" ? ", ticks: true" : string.Empty) + ")",
                    "A range: every comparison, sent exactly whatever the service's own bounds are (it compares " + compared + ")" + (list is null ? "." : ", and <c>In</c> for several ids, sent as <c>" + list.Wire + "</c>.") + Sentence(from.Summary), apply.ToString()));
            }
        }

        // switches next: one reads both ways, where a filter on the same field takes only ==
        foreach (FieldDescription field in get.Fields)
        {
            if (field.Query is not { Switch: true } || field.Deprecated is not null || field.Removed is not null) continue;
            string property = Member(field.Name);
            if (!names.Add(property)) continue;
            members.Add(new(property, QueryNamespace + "ZabbixSwitch<" + record + ">", "new(" + Lit(field.Wire) + ")",
                "<c>" + field.Wire + "</c>, a switch Zabbix reads both ways: on, or <c>!</c> off." + Sentence(field.Summary),
                "        if (query.Value(" + Lit(field.Wire) + ") is bool " + Local(property) + ") parameters." + property + " = " + Local(property) + ";\n"));
        }

        // a value parameter the get defaults (event.get's source and object) over a filter field of its name: the default
        // is a condition of its own, so a filter by any other value would match nothing (CEvent.php 7.0:56, 218)
        foreach (FieldDescription field in get.Fields)
        {
            if (s_queryGrammar.Contains(field.Wire) || field.Query is not null || field.Deprecated is not null || field.Removed is not null || !field.Kind.StartsWith("enum:", StringComparison.Ordinal)) continue;
            if (field.Wire.EndsWith("evaltype", StringComparison.Ordinal) || ScalarType(field.Kind) is not { } scalar || FieldOf(model, field.Wire) is not ({ }, { })) continue;
            if (names.Add(Member(field.Name))) members.Add(ValueMember(field, scalar, record));
        }

        // filter and search, merged by wire: a field in both is a text field
        var emittedFilters = new HashSet<string>(StringComparer.Ordinal);
        var filters = new Dictionary<string, (string Member, string Element, FieldDescription Field)>(StringComparer.Ordinal);
        // a get without filter or search (trend.get, task.get) takes neither
        bool filterable = get.Fields.Any(f => f.Wire == "filter"), searchable = get.Fields.Any(f => f.Wire == "search");
        foreach ((string member, string wire, _, _, _, FieldDescription field, _) in filterable ? ConditionMembers(get, model, name, search: false) : [])
        {
            if (FilterShape(field.Kind, member) is not { } shape || field.Deprecated is not null) continue;
            // an id compares as its object's id type (ADR 0034), as the record's own property and the id lists do:
            // Where.HostId == hostId, where hostId is a ZabbixHostId; a number still converts to it implicitly
            string element = field.Kind == "id" && FieldOf(model, wire) is ({ } owner, _) ? ClrType("id", owner.Name, field.Wire) ?? shape.Element : shape.Element;
            filters[wire] = (member, element, field);
        }
        var searches = new Dictionary<string, (string Member, FieldDescription Field)>(StringComparer.Ordinal);
        foreach ((string member, string wire, _, _, _, FieldDescription field, _) in searchable ? ConditionMembers(get, model, name, search: true) : [])
        {
            if (field.Deprecated is null) searches[wire] = (member, field);
        }
        foreach (string wire in filters.Keys.Concat(searches.Keys).Distinct(StringComparer.Ordinal))
        {
            bool filtered = filters.TryGetValue(wire, out (string Member, string Element, FieldDescription Field) filter);
            bool searched = searches.TryGetValue(wire, out (string Member, FieldDescription Field) search);
            string member = filtered ? filter.Member : search.Member;
            FieldDescription field = filtered ? filter.Field : search.Field;
            if (!names.Add(member)) continue;
            if (filtered) emittedFilters.Add(wire);
            string type = filtered && searched
                ? QueryNamespace + "ZabbixTextField<" + record + ", " + filter.Element + ">"
                : filtered ? QueryNamespace + "ZabbixFilterField<" + record + ", " + filter.Element + ">"
                : QueryNamespace + "ZabbixSearchField<" + record + ">";
            string what = filtered && searched ? "filter and search" : filtered ? "filter" : "search only, the get doesn't filter by it";
            string caseNote = searched ? " A search ignores case." : string.Empty;
            members.Add(new(member, type, "new(" + Lit(wire) + ")", "<c>" + Doc(wire, wire) + "</c>: " + what + "." + caseNote + Sentence(field.Summary), null));
        }

        // the get's own parameters, each an SQL condition Zabbix ANDs with the rest
        string ownIds = (get.Object ?? string.Empty) + "ids";
        foreach (FieldDescription field in get.Fields)
        {
            string wire = field.Wire;
            if (s_queryGrammar.Contains(wire) || field.Kind.StartsWith("output", StringComparison.Ordinal) || wire.StartsWith("select", StringComparison.Ordinal)) continue;
            if (field.Query is { Option: true } or { Range: not null } or { Switch: true } || field.Deprecated is not null || field.Removed is not null) continue;
            string property = Member(field.Name);
            string local = Local(property);
            string set = "parameters." + property;
            WhereMember? member = null;
            if (TagShape(field) is { } shape)
            {
                // a tag filter (tags, problem_tags, ...) or an APM attribute filter: the same terms, keyed by tag or by key,
                // with their own evaltype (resource_attributes_evaltype) or the get's
                FieldDescription? evaluation = get.Fields.FirstOrDefault(f => f.Wire == wire + "_evaltype" && f.Kind.StartsWith("enum:", StringComparison.Ordinal))
                    ?? get.Fields.FirstOrDefault(f => f.Wire == "evaltype" && f.Kind.StartsWith("enum:", StringComparison.Ordinal));
                if (evaluation is null) continue;
                string evaluationLocal = Local(Member(evaluation.Name));
                string tags = "        if (query.Tags(" + Lit(wire) + ") is { } " + local + ") " + set + " = [.. global::System.Linq.Enumerable.Select(" + local
                    + ", static term => new " + shape.Element + " { " + shape.Key + " = term.Tag, " + shape.Operator + " = (" + shape.OperatorType + ")term.Operator, " + shape.Value + " = term.Value })];\n";
                string evaluated = "        if (query.Evaluation(" + Lit(evaluation.Wire) + ") is { } " + evaluationLocal + ") parameters." + Member(evaluation.Name) + " = (" + ClrType(evaluation.Kind, get.Name, evaluation.Wire) + ")" + evaluationLocal + ";\n";
                // two filters that share the get's evaltype set it once
                bool first = !members.Exists(m => m.Apply?.Contains("query.Evaluation(" + Lit(evaluation.Wire) + ")") == true);
                string example = shape.Key == "Tag"
                    ? "<c>Tags[\"name\"] == \"value\"</c>, <c>!=</c>, <c>Contains</c>, <c>Exists()</c> and their kin; they OR and AND in the shapes Zabbix's tag filter has."
                    : "<c>" + property + "[\"key\"] == \"value\"</c>, <c>!=</c>, <c>Contains</c>, <c>Exists()</c> and their kin; they OR and AND as a tag filter's do.";
                member = new(property, QueryNamespace + "ZabbixTagsField<" + record + ">", "new(" + Lit(wire) + ", " + Lit(evaluation.Wire) + ")",
                    "<c>" + wire + "</c> with <c>" + evaluation.Wire + "</c>: " + example + Sentence(field.Summary),
                    tags + (first ? evaluated : string.Empty));
            }
            else if (field.Kind is "apibool" or "bool")
            {
                bool both = field.Query is { Switch: true };
                member = new(property, QueryNamespace + (both ? "ZabbixSwitch<" : "ZabbixFlag<") + record + ">", "new(" + Lit(wire) + ")",
                    "<c>" + wire + "</c>, " + (both ? "a switch Zabbix reads both ways: on, or <c>!</c> off." : "a flag Zabbix reads only as on, so it has no <c>!</c>.") + Sentence(field.Summary),
                    "        if (query.Value(" + Lit(wire) + ") is bool " + local + ") " + set + " = " + local + ";\n");
            }
            else if (field.Kind.StartsWith("list:", StringComparison.Ordinal))
            {
                if (wire == ownIds && emittedFilters.Contains(wire[..^1])) continue;
                // an id list takes its object's id type (ADR 0034): Where.HostId == hostId, where hostId is a ZabbixHostId
                if ((field.Kind == "list:id" ? ClrType("id", get.Name, wire) : ScalarType(field.Kind[5..])) is not { } element) continue;
                string listMember = property.EndsWith("Ids", StringComparison.Ordinal) ? property[..^1] : property;
                member = new(listMember, QueryNamespace + "ZabbixListField<" + record + ", " + element + ">", "new(" + Lit(wire) + ")",
                    "<c>" + wire + "</c>: <c>==</c> one value, or <c>In</c> several; two conditions intersect." + Sentence(field.Summary),
                    "        if (query.List<" + element + ">(" + Lit(wire) + ") is { } " + local + ") " + set + " = " + local + Required(field, get.Method ?? get.Name, listMember) + ";\n");
            }
            else if (ScalarType(field.Kind) is { } scalar)
            {
                if (wire.EndsWith("evaltype", StringComparison.Ordinal)) continue;
                member = ValueMember(field, scalar, record);
            }
            if (member is not null && names.Add(member.Name)) members.Add(member);
        }
        return members;
    }

    // a parameter of one value: ==, and nothing else
    private static WhereMember ValueMember(FieldDescription field, string scalar, string record)
    {
        string property = Member(field.Name), local = Local(property);
        return new(property, QueryNamespace + "ZabbixValueField<" + record + ", " + scalar + ">", "new(" + Lit(field.Wire) + ")",
            "<c>" + field.Wire + "</c>: <c>==</c> one value." + Sentence(field.Summary),
            "        if (query.Value(" + Lit(field.Wire) + ") is " + scalar + " " + local + ") parameters." + property + " = " + local + ";\n");
    }

    // a scalar a list or value parameter holds, as C# types it; null for what isn't a scalar
    private string? ScalarType(string kind) => kind switch
    {
        "string" => "string",
        "id" or "ulong" => "ulong",
        "int" => "int",
        "long" => "long",
        "clock" => "global::System.DateTimeOffset",
        _ when kind.StartsWith("enum:", StringComparison.Ordinal) && _enums.ContainsKey(kind[5..]) => ClrType(kind, "query", null),
        _ => null,
    };

    // the type a range's value takes in a query: the reviewed kind, else the parameter's own
    private string? RangeValueType(FieldDescription field, TypeDescription get) => (field.Query?.Kind ?? field.Kind) == "id"
        ? ClrType("id", get.Name, field.Wire)                                                           // an id range takes the object's id type
        : field.Kind == "nanoseconds" ? "global::System.TimeSpan"                                       // an APM duration, compared to the tick
        : ScalarType(field.Query?.Kind ?? field.Kind);

    // one bound: the whole value the query lowered it to, as the parameter's member types it
    private string BoundApply(FieldDescription field, string method)
    {
        string property = Member(field.Name);
        string local = Local(property);
        string value = field.Kind switch
        {
            "clock" => "global::Community.Zabbix.ZabbixQueryParameters.Time(" + local + ")",
            "id" or "ulong" => "checked((ulong)" + local + ")",
            "nanoseconds" => "global::System.TimeSpan.FromTicks(" + local + ")",
            "int" => "checked((int)" + local + ")",
            // an enum range (a trigger's min_severity) bounds the member's number
            _ when field.Kind.StartsWith("enum:", StringComparison.Ordinal) && ClrType(field.Kind, "query", null) is { } type => "(" + type + ")checked((int)" + local + ")",
            _ => local,
        };
        return "        if (query.Bound(" + Lit(field.Wire) + ") is { } " + local + ") parameters." + property + " = " + value + Required(field, method, field.Query?.Member ?? property) + ";\n";
    }

    // a required option the query leaves unstated: thrown when the query is lowered, before any call
    private static string Required(FieldDescription field, string method, string member) => field.Required
        ? ";\n        else throw new global::System.InvalidOperationException(" + Lit(method + " requires " + field.Wire + ": state " + member + " in the query's Where.") + ")"
        : string.Empty;

    private static string Escaped(string? compare) => (compare ?? string.Empty).Replace("<", "&lt;").Replace(">", "&gt;");

    // the id methods a query can feed: each acts on the records the query selects (history.clear and usermacro.deleteglobal
    // take ids of another kind than the get's records, and token.generate answers tokens, not ids: they stay out)
    private static readonly HashSet<string> s_queryActions = new(StringComparer.Ordinal) { "DeleteAsync", "UnblockAsync", "ProvisionAsync", "ResetTotpAsync" };

    // The record's own id beside the get's list of them (hostid, hostids): a query that ANDs the id sends the list, as
    // FindAsync and Get- -Id do, and only an OR with another field sends the filter. The list is the id lookup every get
    // has; the filter is not the same everywhere: history.get checks the items it may read by itemids, and without them reads
    // every item of a caller who isn't a Super admin first (CHistory.php 7.0:127-137).
    private (string Wire, string Option, string Type)? OwnIds(TypeDescription get, TypeDescription model, List<WhereMember> members)
    {
        if (api.Services.FirstOrDefault(s => s.Object == get.Object) is not { } service || ZabbixCmdletEmitter.EntityIdField(service, model) is not { Kind: "id" } id) return null;
        if (get.Fields.FirstOrDefault(f => f.Kind == "list:id" && f.Wire == id.Wire + "s" && f.Removed is null) is not { } list) return null;
        if (ClrType("id", get.Name, list.Wire) is not { } type) return null;
        return members.Exists(m => m.Apply is null && m.Initializer == "new(" + Lit(id.Wire) + ")" && m.Type.EndsWith(", " + type + ">", StringComparison.Ordinal))
            ? (id.Wire, Member(list.Name), type)
            : null;
    }

    // the get's own spelling of the common grammar: what it has is set, and what a query asks of what it lacks throws
    private static string GrammarApply(TypeDescription get, string method, (string Wire, string Option, string Type)? ownIds)
    {
        bool Has(string wire) => get.Fields.Any(f => f.Wire == wire && f.Removed is null);
        string Lacks(string what) => "throw new global::System.NotSupportedException(" + Lit(method + " has no " + what + ".") + ")";
        var code = new StringBuilder();
        if (ownIds is { } own)
        {
            code.Append("        global::System.Collections.Generic.IReadOnlyList<").Append(own.Type).Append(">? own = lowered.Ids<").Append(own.Type).Append(">(").Append(Lit(own.Wire)).Append(");\n");
            code.Append("        if (own is not null) parameters.").Append(own.Option).Append(" = own;\n");
        }
        foreach ((string part, string wire) in new[] { ("Filter", "filter"), ("Search", "search") })
        {
            if (part == "Filter" && ownIds is { } listed)
                code.Append("        foreach (global::System.Collections.Generic.KeyValuePair<string, global::Community.Zabbix.ZabbixFieldValue> pair in lowered.Filter)\n            if (own is null || pair.Key != ").Append(Lit(listed.Wire)).Append(") parameters.Filter[pair.Key] = pair.Value;\n");
            else if (Has(wire)) code.Append("        foreach (global::System.Collections.Generic.KeyValuePair<string, global::Community.Zabbix.ZabbixFieldValue> pair in lowered.").Append(part).Append(") parameters.").Append(part).Append("[pair.Key] = pair.Value;\n");
            else code.Append("        if (lowered.").Append(part).Append(".Count > 0) ").Append(Lacks(wire)).Append(";\n");
        }
        foreach ((string property, string wire) in new[] { ("SearchByAny", "searchByAny"), ("StartSearch", "startSearch"), ("ExcludeSearch", "excludeSearch"), ("SearchWildcardsEnabled", "searchWildcardsEnabled") })
        {
            if (Has(wire)) code.Append("        parameters.").Append(property).Append(" = lowered.").Append(property).Append(";\n");
            else code.Append("        if (lowered.").Append(property).Append(" == true) ").Append(Lacks(wire)).Append(";\n");
        }
        code.Append("        if (order.Count > 0) ").Append(Has("sortfield") ? "parameters.Sort = order" : Lacks("sortfield")).Append(";\n");
        code.Append("        if (limit is { } taken) ").Append(Has("limit") ? "parameters.Limit = taken" : Lacks("limit")).Append(";\n");
        if (Has("output")) code.Append("        if (output is not null) parameters.Output = global::Community.Zabbix.ZabbixOutput.Of([.. output]);\n");
        return code.ToString();
    }

    // a list of {tag|key, operator, value} terms Zabbix reads as a tag filter (CApiTagHelper): its element, member names and operator type
    private (string Element, string Key, string Operator, string OperatorType, string Value)? TagShape(FieldDescription field)
    {
        if (!field.Kind.StartsWith("list:object:", StringComparison.Ordinal) || !_types.TryGetValue(field.Kind["list:object:".Length..], out TypeDescription? element)) return null;
        FieldDescription? key = element.Fields.FirstOrDefault(f => f.Wire is "tag" or "key" && f.Kind == "string");
        FieldDescription? op = element.Fields.FirstOrDefault(f => f.Wire == "operator" && f.Kind.StartsWith("enum:", StringComparison.Ordinal));
        FieldDescription? value = element.Fields.FirstOrDefault(f => f.Wire == "value" && f.Kind == "string");
        if (key is null || op is null || value is null || element.Fields.Count != 3) return null;
        return (ZabbixNames.Global(Prefixed(element.Name), _sent), Member(key.Name), Member(op.Name), ClrType(op.Kind, element.Name, op.Wire) ?? "int", Member(value.Name));
    }

    // the field of a mass request that names the records it acts on: required, and a list of the object's ids (hostids) or
    // of objects that hold only its id (hosts: [{hostid}]); host.massadd's templates and template.massadd's templates_link
    // name other objects, and they aren't required
    private (FieldDescription Field, string? Element, string? ElementKey)? MassTarget(TypeDescription request, string idWire)
    {
        foreach (FieldDescription field in request.Fields.Where(f => f.Required && f.Removed is null))
        {
            if (field.Kind == "list:id" && field.Wire == idWire + "s") return (field, null, null);
            if (field.Kind.StartsWith("list:object:", StringComparison.Ordinal) && _types.TryGetValue(field.Kind["list:object:".Length..], out TypeDescription? element)
                && element.Fields.Count(f => f.Removed is null) == 1 && element.Fields.FirstOrDefault(f => f.Wire == idWire && f.Kind == "id" && f.Removed is null) is { } key)
            {
                return (field, ZabbixNames.Global(Prefixed(element.Name), _sent), Member(key.Name));
            }
        }
        return null;
    }

    // The clients' batched mass add and remove, by client class: emitted beside the query actions that know the request's
    // target list, so the client's own call splits the same way a query's does.
    private readonly Dictionary<string, StringBuilder> _batchedMass = new(StringComparer.Ordinal);

    // MassAddAsync(request, options) and MassAddAsync(request, configure) on the client: the request's list of the service's
    // own objects (host.massadd's hosts) splits into batches (ZabbixBatchOptions), and each batch is the request with that
    // part of the list, through the one call
    private void EmitBatchedMass(string client, MethodDescription mass, string request, string answered, (FieldDescription Field, string? Element, string? ElementKey) target, bool adds)
    {
        string name = client[(client.LastIndexOf('.') + 1)..];
        if (!_batchedMass.TryGetValue(name, out StringBuilder? code)) _batchedMass[name] = code = new StringBuilder();
        string list = Member(target.Field.Name);
        string summary = "\n    /// <summary><c>" + mass.Api + "</c> over the records <paramref name=\"request\"/> names in <c>" + target.Field.Wire + "</c>, split into batches: each batch "
            + (adds ? "adds" : "removes") + " the rest of the request " + (adds ? "to" : "from") + " its part of the list, in one call.</summary>\n"
            + "    /// <param name=\"request\">What to " + (adds ? "add" : "remove") + ", and the records (<c>" + target.Field.Wire + "</c>).</param>\n";
        const string Returns = "    /// <param name=\"cancellationToken\">Cancels the calls.</param>\n    /// <returns>The ids the server answered, in the order of the records.</returns>\n"
            + "    /// <exception cref=\"global::Community.Zabbix.ZabbixBatchException\">A batch failed: the exception names the records done, those that failed and those not sent.</exception>\n";
        string signature = "    public virtual global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<" + answered + ">> " + mass.Name + "(" + request + " request, ";
        code.Append(summary).Append("    /// <param name=\"options\">How to split the call into batches; <see langword=\"null\"/> for the client's (<see cref=\"global::Community.Zabbix.ZabbixClientOptions.Batch\"/>).</param>\n").Append(Returns);
        code.Append(signature).Append("global::Community.Zabbix.ZabbixBatchOptions? options, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(request);\n");
        string items = target.Element is null ? "[.. request." + list + "]" : "[.. global::System.Linq.Enumerable.Select(request." + list + ", static item => item." + target.ElementKey + ")]";
        string part = target.Element is null ? "batch" : "[.. global::System.Linq.Enumerable.Select(batch, static id => new " + target.Element + " { " + target.ElementKey + " = id })]";
        code.Append("        return global::Community.Zabbix.ZabbixBatches.RunAsync(").Append(Lit(mass.Api)).Append(", ").Append(items).Append(", options ?? BatchDefaults, (batch, token) => ")
            .Append(mass.Name).Append("(request with { ").Append(list).Append(" = ").Append(part).Append(" }, token), cancellationToken);\n    }\n");
        code.Append(summary).Append("    /// <param name=\"configure\">Sets how to split the call into batches, starting from the client's options (<see cref=\"global::Community.Zabbix.ZabbixClientOptions.Batch\"/>).</param>\n").Append(Returns);
        code.Append(signature).Append("global::System.Action<global::Community.Zabbix.ZabbixBatchOptions> configure, global::System.Threading.CancellationToken cancellationToken = default)\n");
        code.Append("        => ").Append(mass.Name).Append("(request, global::Community.Zabbix.ZabbixBatchOptions.From(BatchDefaults, configure), cancellationToken);\n");
    }

    private const string QueryBatchThrows = "    /// <exception cref=\"global::Community.Zabbix.ZabbixBatchException\">The query's batches (<c>WithBatchSize</c>, or the client's <see cref=\"global::Community.Zabbix.ZabbixClientOptions.Batch\"/>) had one fail: the exception names the records done, those that failed and those not sent.</exception>\n";

    // the ids a query's action reads, and the early return when it selects nothing
    private string ReadIds(ServiceDescription service, FieldDescription id)
        => "        global::System.Collections.Generic.IReadOnlyList<" + OwnId(service) + "> ids = await query.Select(static record => global::Community.Zabbix.ZabbixQueryIds.Of(record." + Member(id.Name) + ")).ToListAsync(cancellationToken).ConfigureAwait(false);\n"
            + "        if (ids.Count == 0) return [];\n";

    private static string Sentence(string? summary) => DocSentences.OwnSentence(summary) is { Length: > 0 } own ? " " + Doc(own, string.Empty) : string.Empty;

    // ----- the sort view -----------------------------------------------------------------------------------

    private string EmitSortView(string stem, TypeDescription get, TypeDescription model)
    {
        string recordName = Prefixed(model.Name);
        string record = ZabbixNames.Global(recordName, _sent);
        string name = stem + "Sort";
        string method = get.Method ?? get.Name;
        var code = new StringBuilder(Header(api.Range, "What <c>" + method + "</c> can sort by (<c>sortfield</c>), for a typed query's <c>orderby</c> (ADR 0032)."));
        code.Append("/// <remarks>The parameter of <c>OrderBy</c> and <c>ThenBy</c> on a query of the get; a query reaches it, never a caller.</remarks>\n");
        code.Append("public sealed class ").Append(name).Append("\n{\n");
        code.Append("    private ").Append(name).Append("()\n    {\n    }\n\n");
        code.Append("    /// <summary>The one view, which every query of the get shares.</summary>\n");
        code.Append("    internal static ").Append(name).Append(" Instance { get; } = new();\n");
        var seen = new HashSet<string>(StringComparer.Ordinal) { name, "Instance" };
        foreach (string wire in get.Sortable)
        {
            // a clock's nanoseconds, folded into the one member (ZabbixClockPairs), sort by themselves: after the clock
            if (model.Fields.FirstOrDefault(f => f.Nanoseconds == wire) is { } clock)
            {
                string nanoseconds = Member(clock.Name).TrimStart('@') + "Nanoseconds";
                if (!seen.Add(nanoseconds)) continue;
                code.Append("\n    /// <summary>Sorts by the nanoseconds of <see cref=\"").Append(recordName).Append('.').Append(Member(clock.Name).TrimStart('@')).Append("\"/> (<c>").Append(Doc(wire, wire)).Append("</c>): what <c>ThenBy</c> takes after the clock.</summary>\n");
                code.Append("    public global::Community.Zabbix.ZabbixField<").Append(record).Append("> ").Append(nanoseconds).Append(" { get; } = new(").Append(Lit(wire)).Append(");\n");
                continue;
            }
            if (FieldOf(model, wire) is not ({ } owner, { } field) || owner != model) continue;
            string member = Member(field.Name);
            if (!seen.Add(member)) continue;
            code.Append("\n    /// <summary>Sorts by <see cref=\"").Append(recordName).Append('.').Append(member.TrimStart('@')).Append("\"/> (<c>").Append(Doc(wire, wire)).Append("</c>).</summary>\n");
            code.Append("    public global::Community.Zabbix.ZabbixField<").Append(record).Append("> ").Append(member).Append(" { get; } = new(").Append(Lit(wire)).Append(");\n");
        }
        return code.Append("}\n").ToString();
    }

    // ----- the clients' query methods ---------------------------------------------------------------------

    // Extension methods, not members: a client's every member is virtual for a test to substitute it, and a query is
    // built over the client's own virtual reads, so a substituted client's queries call its overrides.
    private string EmitQueryExtensions()
    {
        var code = new StringBuilder(Header(api.Range,
            "Starts a typed query (ADR 0032) on each client with a <c>.get</c>: <c>Where</c>, <c>OrderBy</c>, <c>OrderByDescending</c>, <c>Take</c>, <c>Select</c> and <c>AsQuery</c>, so <c>from h in zabbix.Hosts where ... select ...</c> binds with no step between."));
        code.Append("/// <remarks>Each query runs through the client's own <c>ListAsync</c> and <c>LongCountAsync</c>, so a client a test substitutes answers its queries too.</remarks>\n");
        code.Append("public static class ZabbixQueryExtensions\n{\n");
        bool first = true;
        foreach (ServiceDescription service in api.Services)
        {
            foreach (MethodDescription m in service.Methods)
            {
                if (m.Shape != "get-list") continue;
                string recordName = m.Parameters.StartsWith("object:", StringComparison.Ordinal) ? m.Parameters[7..] : m.Parameters;
                if (!_types.TryGetValue(recordName, out TypeDescription? get) || Queried(get) is not { } q) continue;
                if (!first) code.Append('\n');
                first = false;
                EmitQueryMethods(code, service, m, q);
            }
        }

        // Skip: the offset where the get has one (the APM gets, on 8.0), and a compile error everywhere else, which the
        // closed overloads above beat wherever they apply
        code.Append("\n    /// <summary>Unsupported: this get has no offset.</summary>\n");
        code.Append("    /// <typeparam name=\"TRecord\">The record.</typeparam>\n    /// <typeparam name=\"TWhere\">The get's where view.</typeparam>\n");
        code.Append("    /// <typeparam name=\"TSort\">The get's sort view.</typeparam>\n    /// <typeparam name=\"TParameters\">The get's parameters.</typeparam>\n");
        code.Append("    /// <param name=\"query\">The query to read from.</param>\n    /// <param name=\"count\">The records to skip.</param>\n    /// <returns>Never returns.</returns>\n");
        code.Append("    [global::System.Obsolete(\"Zabbix's get has no offset: sort by an id and filter past the last one read, or use Take.\", error: true)]\n");
        code.Append("    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]\n");
        code.Append("    public static global::Community.Zabbix.ZabbixQuery<TRecord, TWhere, TSort, TParameters> Skip<TRecord, TWhere, TSort, TParameters>(this global::Community.Zabbix.ZabbixQuery<TRecord, TWhere, TSort, TParameters> query, int count)\n");
        code.Append("        where TParameters : class\n        => throw new global::System.NotSupportedException();\n");
        code.Append("}\n");
        // the clients' batched mass calls (EmitBatchedMass), each in its client's own partial class
        foreach (KeyValuePair<string, StringBuilder> partial in _batchedMass.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            code.Append("\npublic partial class ").Append(partial.Key).Append("\n{").Append(partial.Value).Append("}\n");
        _batchedMass.Clear();
        return code.ToString();
    }

    // await foreach over a query pages through the client's EnumerateAsync where it reads the query's record (ADR 0033); a
    // cursor's EnumerateAsync owns the sort, so a query that orders reads one .get there
    private string QueryEnumerate(ServiceDescription service, MethodDescription m, TypeDescription model)
    {
        if (m.Result != "list:object:" + model.Name) return string.Empty;
        return Paging(service) switch
        {
            ZabbixPaging.ByIds => ", client.EnumerateAsync",
            ZabbixPaging.Cursor => ", (parameters, token) => parameters.Sort is null ? client.EnumerateAsync(parameters, token) : null",
            _ => string.Empty,
        };
    }

    private void EmitQueryMethods(StringBuilder code, ServiceDescription service, MethodDescription m, (string Stem, TypeDescription Get, TypeDescription Model) q)
    {
        string parameters = ZabbixNames.Global(Prefixed(q.Get.Name), _sent);
        string client = "global::Community.Zabbix." + service.Client;
        string model = ZabbixNames.Global(Prefixed(q.Model.Name), _sent);
        string where = QueryNamespace + q.Stem + "Where";
        string sort = QueryNamespace + q.Stem + "Sort";
        string query = "global::Community.Zabbix.ZabbixQuery<" + model + ", " + where + ", " + sort + ", " + parameters + ">";
        string source = "global::Community.Zabbix.ZabbixQuerySource<" + model + ", " + where + ", " + sort + ", " + parameters + ">";
        string api = m.Api;
        const string ClientDoc = "    /// <param name=\"client\">The client whose reads the query runs through.</param>\n";
        code.Append("    /// <summary>Starts a typed query of <c>").Append(api).Append("</c> over every record, for what the other starts don't begin with (<c>Configure</c>, <c>CountAsync</c>, <c>await foreach</c>).</summary>\n");
        code.Append(ClientDoc).Append("    /// <returns>The query; nothing is sent until it's read.</returns>\n");
        code.Append("    public static ").Append(query).Append(" AsQuery(this ").Append(client).Append(" client)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(client);\n");
        code.Append("        return new(new ").Append(source).Append('(').Append(where).Append(".Create, ").Append(where).Append(".Instance, ").Append(sort).Append(".Instance, ")
            .Append(where).Append(".Apply, ").Append(where).Append(".WireOf, ").Append(where).Append(".Include, client.ListAsync, ").Append(m.Count ? "client.LongCountAsync" : "null").Append(", client").Append(QueryEnumerate(service, m, q.Model)).Append("));\n    }\n\n");
        code.Append("    /// <summary>Starts a typed query of <c>").Append(api).Append("</c> with the records <paramref name=\"predicate\"/> states: <c>from x in client where ... select ...</c> binds here.</summary>\n");
        code.Append(ClientDoc).Append("    /// <param name=\"predicate\">The condition, over what the get can filter, search and select by.</param>\n");
        code.Append("    /// <returns>The query; nothing is sent until it's read.</returns>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentException\">The condition mixes AND and OR in a way one get can't send.</exception>\n");
        code.Append("    public static ").Append(query).Append(" Where(this ").Append(client).Append(" client, global::System.Func<").Append(where).Append(", global::Community.Zabbix.ZabbixCondition<").Append(model).Append(">> predicate) => client.AsQuery().Where(predicate);\n\n");
        code.Append("    /// <summary>Starts a typed query of <c>").Append(api).Append("</c> sorted by a field, lowest first.</summary>\n");
        code.Append(ClientDoc).Append("    /// <param name=\"field\">The field, of those the get sorts by.</param>\n    /// <returns>The query; nothing is sent until it's read.</returns>\n");
        code.Append("    public static ").Append(query).Append(" OrderBy(this ").Append(client).Append(" client, global::System.Func<").Append(sort).Append(", global::Community.Zabbix.ZabbixField<").Append(model).Append(">> field) => client.AsQuery().OrderBy(field);\n\n");
        code.Append("    /// <summary>Starts a typed query of <c>").Append(api).Append("</c> sorted by a field, highest first.</summary>\n");
        code.Append(ClientDoc).Append("    /// <param name=\"field\">The field, of those the get sorts by.</param>\n    /// <returns>The query; nothing is sent until it's read.</returns>\n");
        code.Append("    public static ").Append(query).Append(" OrderByDescending(this ").Append(client).Append(" client, global::System.Func<").Append(sort).Append(", global::Community.Zabbix.ZabbixField<").Append(model).Append(">> field) => client.AsQuery().OrderByDescending(field);\n\n");
        code.Append("    /// <summary>Starts a typed query of <c>").Append(api).Append("</c> that reads at most <paramref name=\"count\"/> records.</summary>\n");
        code.Append(ClientDoc).Append("    /// <param name=\"count\">The most records to read; at least 1.</param>\n    /// <returns>The query; nothing is sent until it's read.</returns>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentOutOfRangeException\"><paramref name=\"count\"/> is below 1.</exception>\n");
        code.Append("    public static ").Append(query).Append(" Take(this ").Append(client).Append(" client, int count) => client.AsQuery().Take(count);\n\n");
        code.Append("    /// <summary>Starts a typed query of <c>").Append(api).Append("</c> that reads only the fields <paramref name=\"selector\"/> uses (<c>output</c>).</summary>\n");
        code.Append("    /// <typeparam name=\"TResult\">What each record becomes.</typeparam>\n");
        code.Append(ClientDoc).Append("    /// <param name=\"selector\">Shapes a record; only its reads of the record's properties are sent.</param>\n    /// <returns>The query; nothing is sent until it's read.</returns>\n");
        code.Append("    /// <exception cref=\"global::System.NotSupportedException\">The body reads a property a <c>select</c> option fills.</exception>\n");
        code.Append("    public static global::Community.Zabbix.ZabbixProjection<").Append(model).Append(", ").Append(parameters).Append(", TResult> Select<TResult>(this ").Append(client).Append(" client, global::System.Linq.Expressions.Expression<global::System.Func<")
            .Append(model).Append(", TResult>> selector) => client.AsQuery().Select(selector);\n");
        // what the service does to a list of its ids, done to the records a query selects, in batches as the query says
        if (ZabbixCmdletEmitter.EntityIdField(service, q.Model) is { Kind: "id" } id)
        {
            foreach (MethodDescription action in service.Methods.Where(a => a.Shape == "ids" && a.Parameters == "list:id" && s_queryActions.Contains(a.Name) && a.Result.StartsWith("ids:", StringComparison.Ordinal)))
            {
                code.Append("\n    /// <summary><c>").Append(action.Api).Append("</c> for every record the query selects: reads their ids (<c>").Append(id.Wire).Append("</c>), then sends them in one call, or in batches as <c>WithBatchSize</c> sets.</summary>\n");
                code.Append("    /// <param name=\"query\">The query; it must state a condition.</param>\n    /// <param name=\"cancellationToken\">Cancels the calls.</param>\n");
                code.Append("    /// <returns>The ids the server answered; empty when the query selects nothing, and then only the read is sent.</returns>\n");
                code.Append("    /// <exception cref=\"global::System.InvalidOperationException\">The query states no condition, so it would act on every record: pass the ids to <c>").Append(action.Name).Append("</c> instead.</exception>\n");
                code.Append(QueryBatchThrows);
                string answered = AnsweredId(service, action.Result[4..]);
                code.Append("    public static async global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<").Append(answered).Append(">> ").Append(action.Name).Append("(this ").Append(query).Append(" query, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
                code.Append("        global::System.ArgumentNullException.ThrowIfNull(query);\n");
                code.Append("        if (!query.Conditioned) throw new global::System.InvalidOperationException(").Append(Lit(action.Api + " on a query with no Where would act on every record: state a condition, or pass the ids.")).Append(");\n");
                code.Append(ReadIds(service, id));
                code.Append("        return await ((").Append(client).Append(")query.Client).").Append(action.Name).Append("(ids, query.Batch, cancellationToken).ConfigureAwait(false);\n    }\n");
            }
        }
        // the service's update, the same change to every record a query selects: EF Core's ExecuteUpdate, in one *.update call
        if (ZabbixCmdletEmitter.EntityIdField(service, q.Model) is { Kind: "id" } updated
            && service.Methods.FirstOrDefault(a => a.Name == "UpdateAsync" && a.Batch && a.Parameters.StartsWith("list:object:", StringComparison.Ordinal) && a.Removed is null && a.Result.StartsWith("ids:", StringComparison.Ordinal)) is { } update
            && _types.TryGetValue(update.Parameters[12..], out TypeDescription? shape)
            && shape.Fields.FirstOrDefault(f => f.Wire == updated.Wire) is { } key
            && ClrType("object:" + update.Parameters[12..], service.Object, update.Api) is { } element)
        {
            code.Append("\n    /// <summary><c>").Append(update.Api).Append("</c> for every record the query selects: reads their ids (<c>").Append(updated.Wire).Append("</c>), then sends the same change for each in one call, or in batches as <c>WithBatchSize</c> sets.</summary>\n");
            code.Append("    /// <param name=\"query\">The query; it must state a condition.</param>\n");
            code.Append("    /// <param name=\"set\">Sets the fields to change; it runs once for each record, on a request that already has the record's id.</param>\n");
            code.Append("    /// <param name=\"cancellationToken\">Cancels the calls.</param>\n");
            code.Append("    /// <returns>The ids the server answered; empty when the query selects nothing, and then only the read is sent.</returns>\n");
            code.Append("    /// <exception cref=\"global::System.InvalidOperationException\">The query states no condition, so it would change every record: pass the requests to <c>UpdateAsync</c> instead.</exception>\n");
            code.Append(QueryBatchThrows);
            string updatedId = AnsweredId(service, update.Result[4..]);
            code.Append("    public static async global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<").Append(updatedId).Append(">> UpdateAsync(this ").Append(query)
                .Append(" query, global::System.Action<").Append(element).Append("> set, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
            code.Append("        global::System.ArgumentNullException.ThrowIfNull(query);\n        global::System.ArgumentNullException.ThrowIfNull(set);\n");
            code.Append("        if (!query.Conditioned) throw new global::System.InvalidOperationException(").Append(Lit(update.Api + " on a query with no Where would change every record: state a condition, or pass the requests.")).Append(");\n");
            code.Append(ReadIds(service, updated));
            code.Append("        var requests = new global::System.Collections.Generic.List<").Append(element).Append(">(ids.Count);\n");
            code.Append("        foreach (var id in ids)\n        {\n            var request = new ").Append(element).Append(" { ").Append(Member(key.Name)).Append(" = id };\n            set(request);\n            requests.Add(request);\n        }\n");
            code.Append("        return await ((").Append(client).Append(")query.Client).UpdateAsync(requests, query.Batch, cancellationToken).ConfigureAwait(false);\n    }\n");
        }
        // the service's mass add and mass remove, for the records a query selects: the request's required list of the
        // service's own ids (host.massadd's hosts, hostgroup.massremove's groupids) is the query's, and a lambda sets the rest
        if (ZabbixCmdletEmitter.EntityIdField(service, q.Model) is { Kind: "id" } massed)
        {
            foreach (MethodDescription mass in service.Methods.Where(a => a.Name is "MassAddAsync" or "MassRemoveAsync" && a.Removed is null && a.Shape == "call" && a.Parameters.StartsWith("object:", StringComparison.Ordinal) && a.Result.StartsWith("ids:", StringComparison.Ordinal)))
            {
                if (!_types.TryGetValue(mass.Parameters[7..], out TypeDescription? massShape) || MassTarget(massShape, massed.Wire) is not { } target
                    || ClrType(mass.Parameters, service.Object, mass.Api) is not { } request) continue;
                // every required list starts empty; configure fills the others (hostgroup.massadd's hosts), checked before the read
                List<FieldDescription> needed = [.. massShape.Fields.Where(f => f.Required && f.Removed is null && f != target.Field)];
                if (needed.Any(f => !f.Kind.StartsWith("list:", StringComparison.Ordinal))) continue;
                bool adds = mass.Name == "MassAddAsync";
                code.Append("\n    /// <summary><c>").Append(mass.Api).Append("</c> for every record the query selects: reads their ids (<c>").Append(massed.Wire).Append("</c>), then ")
                    .Append(adds ? "adds" : "removes").Append(" what <paramref name=\"configure\"/> names ").Append(adds ? "to" : "from").Append(" all of them in one call, or in batches as <c>WithBatchSize</c> sets.</summary>\n");
                code.Append("    /// <param name=\"query\">The query; it must state a condition.</param>\n");
                code.Append("    /// <param name=\"configure\">Sets what to ").Append(adds ? "add" : "remove").Append("; the query's records (<c>").Append(target.Field.Wire).Append("</c>) are filled in after it runs.</param>\n");
                code.Append("    /// <param name=\"cancellationToken\">Cancels the calls.</param>\n");
                code.Append("    /// <returns>The ids the server answered; empty when the query selects nothing, and then only the read is sent.</returns>\n");
                code.Append("    /// <exception cref=\"global::System.InvalidOperationException\">The query states no condition, so it would change every record: pass the request to <c>").Append(mass.Name).Append("</c> instead.</exception>\n");
                if (needed.Count > 0)
                    code.Append("    /// <exception cref=\"global::System.ArgumentException\"><paramref name=\"configure\"/> leaves ").Append(string.Join(" or ", needed.Select(f => "<c>" + f.Wire + "</c>"))).Append(" empty; nothing is sent.</exception>\n");
                code.Append(QueryBatchThrows);
                string answered = AnsweredId(service, mass.Result[4..]);
                code.Append("    public static async global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<").Append(answered).Append(">> ").Append(mass.Name).Append("(this ").Append(query)
                    .Append(" query, global::System.Action<").Append(request).Append("> configure, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
                code.Append("        global::System.ArgumentNullException.ThrowIfNull(query);\n        global::System.ArgumentNullException.ThrowIfNull(configure);\n");
                code.Append("        if (!query.Conditioned) throw new global::System.InvalidOperationException(").Append(Lit(mass.Api + " on a query with no Where would change every record: state a condition, or pass the request.")).Append(");\n");
                code.Append("        var request = new ").Append(request).Append(" { ").Append(string.Join(", ", new[] { target.Field }.Concat(needed).Select(f => Member(f.Name) + " = []"))).Append(" };\n");
                code.Append("        configure(request);\n");
                foreach (FieldDescription other in needed)
                {
                    code.Append("        if (request.").Append(Member(other.Name)).Append(" is not { Count: > 0 }) throw new global::System.ArgumentException(")
                        .Append(Lit(mass.Api + " needs " + other.Wire + ": set " + Member(other.Name).TrimStart('@') + " in configure.")).Append(", nameof(configure));\n");
                }
                code.Append(ReadIds(service, massed));
                code.Append("        var client = (").Append(client).Append(")query.Client;\n");
                code.Append("        return await global::Community.Zabbix.ZabbixBatches.RunAsync(").Append(Lit(mass.Api)).Append(", ids, query.Batch ?? client.BatchDefaults, (batch, token) => client.").Append(mass.Name)
                    .Append("(request with { ").Append(Member(target.Field.Name)).Append(" = ");
                if (target.Element is { } massElement) code.Append("[.. global::System.Linq.Enumerable.Select(batch, static id => new ").Append(massElement).Append(" { ").Append(target.ElementKey).Append(" = id })]");
                else code.Append("batch");
                code.Append(" }, token), cancellationToken).ConfigureAwait(false);\n    }\n");
                EmitBatchedMass(client, mass, request, answered, target, adds);
            }
        }
        // event.acknowledge for the events or problems a query selects (ZabbixProblemClient.AcknowledgeAsync is hand-written)
        if (service.Object is "event" or "problem")
        {
            string request = ZabbixNames.Global("ZabbixEventAcknowledgeRequest", _sent);
            code.Append("\n    /// <summary><c>event.acknowledge</c> for every ").Append(service.Object).Append(" the query selects: reads their event ids, then acts on them in one call, or in batches as <c>WithBatchSize</c> sets.</summary>\n");
            code.Append("    /// <param name=\"query\">The query; it must state a condition.</param>\n");
            code.Append("    /// <param name=\"action\">What to do: acknowledge, close, add a message, change the severity, suppress, and their kin, combined as flags.</param>\n");
            code.Append("    /// <param name=\"configure\">Sets the rest of the request: the message, the severity, how long to suppress.</param>\n");
            code.Append("    /// <param name=\"cancellationToken\">Cancels the calls.</param>\n");
            code.Append("    /// <returns>The ids of the events the server acted on; empty when the query selects nothing, and then only the read is sent.</returns>\n");
            code.Append("    /// <exception cref=\"global::System.InvalidOperationException\">The query states no condition, so it would act on every event.</exception>\n");
            code.Append(QueryBatchThrows);
            code.Append("    public static async global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<global::Community.Zabbix.ZabbixEventId>> AcknowledgeAsync(this ").Append(query)
                .Append(" query, global::Community.Zabbix.ZabbixEventActions action, global::System.Action<").Append(request).Append("> configure, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
            code.Append("        global::System.ArgumentNullException.ThrowIfNull(query);\n        global::System.ArgumentNullException.ThrowIfNull(configure);\n");
            code.Append("        if (!query.Conditioned) throw new global::System.InvalidOperationException(\"event.acknowledge on a query with no Where would act on every event: state a condition.\");\n");
            code.Append("        global::System.Collections.Generic.IReadOnlyList<global::Community.Zabbix.ZabbixEventId> ids = await query.Select(static record => global::Community.Zabbix.ZabbixQueryIds.Of(record.EventId)).ToListAsync(cancellationToken).ConfigureAwait(false);\n");
            code.Append("        if (ids.Count == 0) return [];\n");
            code.Append("        var request = new ").Append(request).Append("(action, ids);\n        configure(request);\n");
            code.Append("        var client = (").Append(client).Append(")query.Client;\n");
            code.Append("        return await global::Community.Zabbix.ZabbixBatches.RunAsync(\"event.acknowledge\", ids, query.Batch ?? client.BatchDefaults, (batch, token) => client.AcknowledgeAsync(request with { EventIds = batch }, token), cancellationToken).ConfigureAwait(false);\n    }\n");
            code.Append("\n    /// <summary><c>event.acknowledge</c> for every ").Append(service.Object).Append(" the query selects, with no message, severity or suppression time.</summary>\n");
            code.Append("    /// <param name=\"query\">The query; it must state a condition.</param>\n");
            code.Append("    /// <param name=\"action\">What to do: acknowledge, close, unacknowledge, unsuppress, and their kin, combined as flags.</param>\n");
            code.Append("    /// <param name=\"cancellationToken\">Cancels the calls.</param>\n");
            code.Append("    /// <returns>The ids of the events the server acted on; empty when the query selects nothing, and then only the read is sent.</returns>\n");
            code.Append("    /// <exception cref=\"global::System.InvalidOperationException\">The query states no condition, so it would act on every event.</exception>\n");
            code.Append(QueryBatchThrows);
            code.Append("    public static global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<global::Community.Zabbix.ZabbixEventId>> AcknowledgeAsync(this ").Append(query)
                .Append(" query, global::Community.Zabbix.ZabbixEventActions action, global::System.Threading.CancellationToken cancellationToken = default)\n");
            code.Append("        => query.AcknowledgeAsync(action, static _ => { }, cancellationToken);\n");
            code.Append("\n    /// <summary>Acknowledges every ").Append(service.Object).Append(" the query selects with a message: <c>event.acknowledge</c> with the two actions.</summary>\n");
            code.Append("    /// <param name=\"query\">The query; it must state a condition.</param>\n");
            code.Append("    /// <param name=\"message\">The message each event gets.</param>\n");
            code.Append("    /// <param name=\"cancellationToken\">Cancels the calls.</param>\n");
            code.Append("    /// <returns>The ids of the events the server acted on; empty when the query selects nothing, and then only the read is sent.</returns>\n");
            code.Append("    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"message\"/> is <see langword=\"null\"/>.</exception>\n");
            code.Append("    /// <exception cref=\"global::System.ArgumentException\"><paramref name=\"message\"/> is empty or white space.</exception>\n");
            code.Append("    /// <exception cref=\"global::System.InvalidOperationException\">The query states no condition, so it would act on every event.</exception>\n");
            code.Append(QueryBatchThrows);
            code.Append("    public static global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<global::Community.Zabbix.ZabbixEventId>> AcknowledgeAsync(this ").Append(query)
                .Append(" query, string message, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
            code.Append("        global::System.ArgumentException.ThrowIfNullOrWhiteSpace(message);\n");
            code.Append("        return query.AcknowledgeAsync(global::Community.Zabbix.ZabbixEventActions.Acknowledge | global::Community.Zabbix.ZabbixEventActions.Message, request => request.Message = message, cancellationToken);\n    }\n");
        }
        if (q.Get.Fields.Any(f => f.Wire == "groupBy" && f.Removed is null) && service.Client == "ZabbixEventClient")
        {
            code.Append("\n    /// <summary>Counts the events the query selects for each object (a trigger's id, for trigger events): <c>countOutput</c> with <c>groupBy: [\"objectid\"]</c>.</summary>\n");
            code.Append("    /// <param name=\"query\">The query to read from.</param>\n    /// <param name=\"cancellationToken\">Cancels the call.</param>\n");
            code.Append("    /// <returns>The count of each object's events, by the object's id; empty when the query can't match anything, and then no call is made.</returns>\n");
            code.Append("    public static async global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyDictionary<ulong, long>> CountByObjectAsync(this ").Append(query).Append(" query, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
            code.Append("        global::System.ArgumentNullException.ThrowIfNull(query);\n");
            code.Append("        return query.ToParameters() is { } parameters\n            ? await ((").Append(client).Append(")query.Client).CountByObjectAsync(parameters, cancellationToken).ConfigureAwait(false)\n");
            code.Append("            : new global::System.Collections.Generic.Dictionary<ulong, long>();\n    }\n");
        }
        if (q.Get.Fields.FirstOrDefault(f => f.Wire == "offset" && f.Removed is null) is { } offset)
        {
            code.Append("\n    /// <summary>Skips <paramref name=\"count\"/> records: <c>offset</c>").Append(offset.Since is { } since ? ", which Zabbix " + since + " and later take" : string.Empty).Append(".</summary>\n");
            code.Append("    /// <param name=\"query\">The query to read from.</param>\n    /// <param name=\"count\">The records to skip; 0 or more.</param>\n    /// <returns>The query with the offset.</returns>\n");
            code.Append("    /// <exception cref=\"global::System.ArgumentOutOfRangeException\"><paramref name=\"count\"/> is negative.</exception>\n");
            code.Append("    public static ").Append(query).Append(" Skip(this ").Append(query).Append(" query, int count)\n    {\n");
            code.Append("        global::System.ArgumentNullException.ThrowIfNull(query);\n        global::System.ArgumentOutOfRangeException.ThrowIfNegative(count);\n");
            code.Append("        return query.Configure(parameters => parameters.").Append(Member(offset.Name)).Append(" = count);\n    }\n");
        }
    }
}
