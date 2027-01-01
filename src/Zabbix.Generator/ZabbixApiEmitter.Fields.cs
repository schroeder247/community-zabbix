// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;

namespace Community.Zabbix.Generator;

/// <summary>
/// The typed side of a <c>.get</c>'s field grammar. <c>filter</c>, <c>search</c>, <c>output</c>, the <c>select</c>
/// options and <c>sortfield</c> take wire field names, and the description already knows each object's fields, their C#
/// names and their types, so it emits: <c>Zabbix{Record}Fields</c>, every field of each record an output, a select or a
/// sort names, as a <c>ZabbixField&lt;ZabbixRecord&gt;</c> under its C# name; <c>Zabbix{Object}GetFilter</c>, one typed
/// list per field <c>filter</c> accepts; and <c>Zabbix{Object}GetSearch</c>, one text per field <c>search</c> accepts.
/// The filter and the search are <c>ZabbixGetConditions</c>, whose indexer sets a field they do not type, by its wire
/// name.
/// </summary>
internal sealed partial class ZabbixApiEmitter
{
    // The members a filter or search has as a dictionary: a field of the same name takes Value after it.
    private static readonly HashSet<string> s_dictionaryMembers = new(StringComparer.Ordinal)
    {
        "Count", "Keys", "Values", "Item", "ContainsKey", "TryGetValue", "GetEnumerator", "Entries",
    };

    // A member's value as a local: its name in camel case, escaped (@status), so no keyword or member is hidden. A leading
    // acronym is lower case whole (IP: ip), and before a word all but the word's capital (IPRange: ipRange, HANodeId:
    // haNodeId), as the capitalization conventions write ioStream.
    private static string Local(string member)
    {
        string bare = member.TrimStart('@');
        int capitals = 0;
        while (capitals < bare.Length && char.IsUpper(bare[capitals])) capitals++;
        int lower = capitals <= 1 ? 1 : capitals == bare.Length ? capitals : capitals - 1;
        return "@" + new string([.. bare[..lower].Select(char.ToLowerInvariant)]) + bare[lower..];
    }

    // The read record a get's parameters return, through the object's client.
    private TypeDescription? ModelOf(TypeDescription get)
        => api.Services.FirstOrDefault(s => s.Object == get.Object && s.Model is not null) is { Model: { } model } && _types.TryGetValue(model, out TypeDescription? read) ? read : null;

    // One field of the read record a filter or search names by wire: the record's own field, else the one field of that
    // wire among the records it holds (a host's interfaces carry ip and dns, which host.get filters by).
    private (TypeDescription Owner, FieldDescription Field)? FieldOf(TypeDescription model, string wire)
    {
        FieldDescription? own = model.Fields.FirstOrDefault(f => f.Wire == wire);
        if (own is not null) return (model, own);
        (TypeDescription Owner, FieldDescription Field)[] nested = [.. model.Fields
            .Select(f => NestedRecord(f.Kind))
            .OfType<TypeDescription>()
            .Distinct()
            .SelectMany(t => t.Fields.Where(f => f.Wire == wire).Select(f => (t, f)))];
        return nested.Length == 1 ? nested[0] : null;
    }

    private TypeDescription? NestedRecord(string kind)
    {
        string bare = kind.StartsWith("list:", StringComparison.Ordinal) ? kind[5..] : kind;
        return bare.StartsWith("object:", StringComparison.Ordinal) && _types.TryGetValue(bare[7..], out TypeDescription? nested) ? nested : null;
    }

    // An id a filter compares as its object's id type (ADR 0034), as the read record types the field: sent as its decimal
    // text, read back through the id's number; null for an id with no type of its own (a polymorphic objectid).
    private (string Element, string Value, string Read)? IdFilterShape(TypeDescription owner, FieldDescription field, string member)
    {
        if (field.Kind != "id" || ClrType("id", owner.Name, field.Wire) is not { } type || type == "ulong") return null;
        const string Entries = "global::Community.Zabbix.ZabbixFieldEntries";
        return (type, Entries + ".Of(" + Local(member) + ", static value => value.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture))", Entries + ".Ids(wireValue, static id => new " + type + "(id))");
    }

    // How a filter sends one field's values: the element type a caller writes and the conversion to ZabbixFieldValue; and
    // how it reads them back from a condition set by wire name (TrySetMember's wireValue), null where they aren't the
    // element's. A kind with no scalar wire form (a list, a record, JSON) is not a filter's to type.
    private (string Element, string Value, string Read)? FilterShape(string kind, string member)
    {
        const string Entries = "global::Community.Zabbix.ZabbixFieldEntries";
        string local = Local(member);
        static string Numbers(string convert) => Entries + ".Numbers(wireValue, " + convert + ")";
        static string Texts(string type) => Entries + ".Texts(wireValue, static text => " + type + ".Parse(text))";
        return kind switch
        {
            "string" => ("string", Entries + ".Of(" + local + ")", Entries + ".Texts(wireValue)"),
            "id" => ("ulong", Entries + ".Of(" + local + ", static value => value.ToString(global::System.Globalization.CultureInfo.InvariantCulture))", Entries + ".Ids(wireValue)"),
            "clock" => ("global::System.DateTimeOffset", Entries + ".Of(" + local + ", static value => value.ToUnixTimeSeconds())", Numbers("static seconds => global::System.DateTimeOffset.FromUnixTimeSeconds(seconds)")),
            "timeofday" => ("global::System.TimeOnly", Entries + ".Of(" + local + ", static value => value.Ticks / global::System.TimeSpan.TicksPerSecond)", Numbers("static seconds => global::System.TimeOnly.FromTimeSpan(global::System.TimeSpan.FromSeconds(seconds))")),
            "packedversion" => ("global::System.Version", Entries + ".Of(" + local + ", static value => global::Community.Zabbix.ZabbixPackedVersion.Pack(value))", Numbers("static packed => global::Community.Zabbix.ZabbixPackedVersion.Unpacked(packed)")),
            "int" => (kind, Entries + ".Of(" + local + ", static value => (long)value)", Numbers("static number => checked((int)number)")),
            "long" => (kind, Entries + ".Of(" + local + ", static value => (long)value)", Numbers("static number => number")),
            "ulong" => ("ulong", Entries + ".Of(" + local + ", static value => value.ToString(global::System.Globalization.CultureInfo.InvariantCulture))", Entries + ".Ids(wireValue)"),
            "double" => ("double", Entries + ".Of(" + local + ", static value => value.ToString(\"R\", global::System.Globalization.CultureInfo.InvariantCulture))", Entries + ".Doubles(wireValue)"),
            "bool" or "apibool" => ("bool", Entries + ".Of(" + local + ", static value => value ? 1L : 0L)", Numbers("static number => number != 0")),
            // an interval, a length, a port or an item key as the record types it, sent as Zabbix spells it; the hosts a
            // trapper allows, as text
            ZabbixTypedFields.Interval => ("global::Community.Zabbix.ZabbixInterval", Entries + ".Of(" + local + ", static value => value.ToString())", Texts("global::Community.Zabbix.ZabbixInterval")),
            ZabbixTypedFields.Port => ("global::Community.Zabbix.ZabbixPort", Entries + ".Of(" + local + ", static value => value.ToString())", Texts("global::Community.Zabbix.ZabbixPort")),
            ZabbixTypedFields.Duration => ("global::Community.Zabbix.ZabbixDuration", Entries + ".Of(" + local + ", static value => value.ToString())", Texts("global::Community.Zabbix.ZabbixDuration")),
            ZabbixTypedFields.ItemKey => ("global::Community.Zabbix.ZabbixItemKey", Entries + ".Of(" + local + ", static value => value.ToString())", Texts("global::Community.Zabbix.ZabbixItemKey")),
            ZabbixTypedFields.Color => ("global::Community.Zabbix.ZabbixColor", Entries + ".Of(" + local + ", static value => value.ToString())", Texts("global::Community.Zabbix.ZabbixColor")),
            ZabbixTypedFields.TimePeriod => ("global::Community.Zabbix.ZabbixTimePeriod", Entries + ".Of(" + local + ", static value => value.ToString())", Texts("global::Community.Zabbix.ZabbixTimePeriod")),
            ZabbixTypedFields.UserMacro => ("global::Community.Zabbix.ZabbixMacroName", Entries + ".Of(" + local + ", static value => value.ToString())", Texts("global::Community.Zabbix.ZabbixMacroName")),
            ZabbixTypedFields.LldMacro => ("global::Community.Zabbix.ZabbixLldMacroName", Entries + ".Of(" + local + ", static value => value.ToString())", Texts("global::Community.Zabbix.ZabbixLldMacroName")),
            // an OpenTelemetry id, filtered by its hex text
            ZabbixTypedFields.TraceId => ("global::System.Diagnostics.ActivityTraceId", Entries + ".Of(" + local + ", static value => value.ToHexString())", Entries + ".Texts(wireValue, static text => global::System.Diagnostics.ActivityTraceId.CreateFromString(text))"),
            ZabbixTypedFields.SpanId => ("global::System.Diagnostics.ActivitySpanId", Entries + ".Of(" + local + ", static value => value.ToHexString())", Entries + ".Texts(wireValue, static text => global::System.Diagnostics.ActivitySpanId.CreateFromString(text))"),
            ZabbixTypedFields.Peers => ("string", Entries + ".Of(" + local + ")", Entries + ".Texts(wireValue)"),
            _ when kind.StartsWith("enum:", StringComparison.Ordinal) && _enums.ContainsKey(kind[5..])
                => (Qualified(kind[5..]), Entries + ".Of(" + local + ", static value => (long)value)", Numbers("static number => (" + Qualified(kind[5..]) + ")number")),
            _ => null,
        };
    }

    // The files of the typed field grammar: the fields of every record an output, a select or a sort names, in the order
    // the description first names each, and a filter and a search per get whose object has a read record.
    private IEnumerable<GeneratedSource> EmitFieldGrammar()
    {
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (FieldDescription field in api.Types.SelectMany(t => t.Fields))
        {
            string target = field.Kind.StartsWith(ZabbixTypedFields.Output, StringComparison.Ordinal) ? field.Kind[ZabbixTypedFields.Output.Length..]
                : field.Kind.StartsWith(ZabbixTypedFields.SortFields, StringComparison.Ordinal) ? field.Kind[ZabbixTypedFields.SortFields.Length..]
                : string.Empty;
            if (target.StartsWith("object:", StringComparison.Ordinal) && _types.TryGetValue(target[7..], out TypeDescription? record) && named.Add(record.Name))
                yield return new(Prefixed(record.Name) + "Fields.g.cs", EmitFieldNames(record));
        }
        foreach (TypeDescription get in api.Types.Where(t => t.Role == "get" && t.GetParameters && t.Name.EndsWith("GetParameters", StringComparison.Ordinal)))
        {
            if (ModelOf(get) is not { } model) continue;
            string stem = Prefixed(get.Name[..^"Parameters".Length]);
            if (EmitFieldValues(get, model, stem + "Filter", search: false) is { } filter) yield return new(stem + "Filter.g.cs", filter);
            if (EmitFieldValues(get, model, stem + "Search", search: true) is { } search) yield return new(stem + "Search.g.cs", search);
        }
    }

    // The type of a get's filter or search: its typed conditions, or the fields by wire name where it has none.
    private string ConditionsType(TypeDescription get, bool search)
    {
        const string Untyped = "global::Community.Zabbix.ZabbixGetFields";
        if (!get.GetParameters || !get.Name.EndsWith("GetParameters", StringComparison.Ordinal) || ModelOf(get) is not { } model) return Untyped;
        string name = Prefixed(get.Name[..^"Parameters".Length]) + (search ? "Search" : "Filter");
        return ConditionMembers(get, model, name, search).Count > 0 ? ZabbixNames.Global(name, _sent) : Untyped;
    }

    // A record's fields, each a ZabbixField<TRecord> under its member's name; a clock folded with its nanoseconds
    // (ZabbixClockPairs) has a field for each of its two wire fields, so an output or a sort can name both.
    private string EmitFieldNames(TypeDescription model)
    {
        string record = Prefixed(model.Name);
        string name = record + "Fields";
        string type = "global::Community.Zabbix.ZabbixField<" + ZabbixNames.Global(record, _sent) + ">";
        string first = Member(model.Fields.Length > 0 ? model.Fields[0].Name : "Id");
        var code = new StringBuilder(Header(api.Range,
            "The fields of <see cref=\"" + record + "\"/>, under their C# names, for a get's <c>output</c>, a <c>select</c> option that returns the record, and its sort: <c>Output = [" + name + "." + first + "]</c>."));
        code.Append("public static class ").Append(name).Append("\n{\n");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (FieldDescription field in model.Fields)
        {
            string member = Member(field.Name);
            if (member == name || !seen.Add(member)) continue;
            string cref = record + "." + member.TrimStart('@');
            code.Append("    /// <summary>Represents <c>").Append(Doc(field.Wire, field.Wire)).Append("</c>, the field <see cref=\"").Append(cref).Append("\"/> holds.</summary>\n");
            code.Append("    public static readonly ").Append(type).Append(' ').Append(member).Append(" = new(").Append(Lit(field.Wire)).Append(");\n\n");
            string nanoseconds = member.TrimStart('@') + "Nanoseconds";
            if (field.Nanoseconds is null || model.Fields.Any(f => Member(f.Name) == nanoseconds) || !seen.Add(nanoseconds)) continue;
            code.Append("    /// <summary>Represents <c>").Append(Doc(field.Nanoseconds, field.Nanoseconds)).Append("</c>, the nanoseconds <see cref=\"").Append(cref).Append("\"/> holds beside its seconds.</summary>\n");
            code.Append("    public static readonly ").Append(type).Append(' ').Append(nanoseconds).Append(" = new(").Append(Lit(field.Nanoseconds)).Append(");\n\n");
        }
        while (code.Length > 1 && code[^1] == '\n' && code[^2] == '\n') code.Length--;
        return code.Append("}\n").ToString();
    }

    // What a filter or search names: each field the get takes and the read record types, with how to send its value.
    private List<(string Member, string Wire, string Type, string Value, string Read, FieldDescription Field, string Owner)> ConditionMembers(TypeDescription get, TypeDescription model, string name, bool search)
    {
        IEnumerable<string> wires = (search ? get.Searchable : get.Filterable) is { Length: > 0 } listed
            ? listed
            : model.Fields.Select(f => f.Wire);
        var members = new List<(string Member, string Wire, string Type, string Value, string Read, FieldDescription Field, string Owner)>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { name };
        foreach (string wire in wires)
        {
            // a secret is never a condition: the reply does not carry it, and a filter on it would print and log it
            if (FieldOf(model, wire) is not ({ } owner, { } field) || field.Secret) continue;
            // a column the server's filter skips is never a member: a condition on it would be dropped without an error and
            // the get would answer every object (a trigger's comments, a text column); its search still takes it
            if (!search && get.Unfilterable.Contains(wire)) continue;
            string member = Member(field.Name);
            if (s_dictionaryMembers.Contains(member)) member += "Value";
            if (search)
            {
                // a search is a substring of the field's text, the text of an interval, a length, a port, an item key and a
                // trapper's hosts too
                if (field.Kind is not ("string" or ZabbixTypedFields.Interval or ZabbixTypedFields.Duration or ZabbixTypedFields.Port or ZabbixTypedFields.ItemKey or ZabbixTypedFields.Color or ZabbixTypedFields.TimePeriod or ZabbixTypedFields.UserMacro or ZabbixTypedFields.LldMacro or ZabbixTypedFields.Peers) || !seen.Add(member)) continue;
                members.Add((member, wire, "string", "global::Community.Zabbix.ZabbixFieldValue.FromString(" + Local(member) + ")", "global::Community.Zabbix.ZabbixFieldEntries.Text(wireValue)", field, Prefixed(owner.Name) + "." + Member(field.Name).TrimStart('@')));
            }
            else if ((IdFilterShape(owner, field, member) ?? FilterShape(field.Kind, member)) is { } shape && seen.Add(member))
            {
                members.Add((member, wire, "global::System.Collections.Generic.IReadOnlyList<" + shape.Element + ">", shape.Value, shape.Read, field, Prefixed(owner.Name) + "." + Member(field.Name).TrimStart('@')));
            }
        }
        return members;
    }

    // A filter (a list of values per field, sent as an array) or a search (one text per field): a member per field,
    // over the base that adds the fields set by wire name, the dictionary the parameters send, equality and the text form.
    private string? EmitFieldValues(TypeDescription get, TypeDescription model, string name, bool search)
    {
        string record = Prefixed(model.Name);
        string parameters = Prefixed(get.Name);
        string method = get.Method ?? get.Name;
        List<(string Member, string Wire, string Type, string Value, string Read, FieldDescription Field, string Owner)> members = ConditionMembers(get, model, name, search);
        if (members.Count == 0) return null;
        string summary = search
            ? "The <c>search</c> of <c>" + method + "</c> by field: each member set is one pattern its field must contain (<see cref=\"" + parameters + ".StartSearch\"/>, <see cref=\"" + parameters + ".SearchWildcardsEnabled\"/> and <see cref=\"" + parameters + ".SearchByAny\"/> say how)."
            : "The <c>filter</c> of <c>" + method + "</c> by field, typed as <see cref=\"" + record + "\"/> types it: each member set is one condition, met when the field holds one of its values.";
        const string Pair = "global::System.Collections.Generic.KeyValuePair<string, global::Community.Zabbix.ZabbixFieldValue>";
        var code = new StringBuilder(Header(api.Range, summary, NamespaceOf(name)));
        code.Append(Suppress("Naming", "CA1710:Identifiers should have correct suffix", "The API's own word for the parameter it fills (filter, search); the dictionary is the shape the parameter is sent in, not what the type is.")).Append('\n');
        code.Append("public sealed record ").Append(name).Append(" : global::Community.Zabbix.ZabbixGetConditions\n{\n");
        code.Append("    /// <summary>Initializes conditions with nothing set.</summary>\n    public ").Append(name).Append("()\n    {\n    }\n\n");
        code.Append("    /// <summary>Initializes conditions with fields set by their wire names.</summary>\n    /// <param name=\"fields\">The wire names and values; none when <see langword=\"null\"/>.</param>\n");
        code.Append("    public ").Append(name).Append("(global::System.Collections.Generic.IEnumerable<").Append(Pair).Append(">? fields)\n        : base(fields)\n    {\n    }\n\n");
        foreach ((string member, string wire, string type, _, _, FieldDescription field, string owner) in members)
        {
            code.Append("    /// <summary>").Append(search ? "Text that " : "Values one of which ").Append("<see cref=\"").Append(owner).Append("\"/> ")
                .Append(search ? "contains" : "holds").Append(" (<c>").Append(Doc(wire, wire)).Append("</c>).</summary>\n");
            if (field.Deprecated is not null) code.Append("    ").Append(Deprecation(field, model)).Append('\n');
            if (type == "string") code.Append(UrlSuppression(member, "    "));
            // setting the member drops a condition set on its field by wire name: the later word is sent
            code.Append("    public ").Append(type).Append("? ").Append(member).Append(" { get; set { field = value; Forget(").Append(Lit(wire)).Append("); } }\n\n");
        }
        code.Append("    /// <summary>Whether <paramref name=\"other\"/> sets the same fields to the same values.</summary>\n");
        code.Append("    /// <param name=\"other\">The ").Append(search ? "search" : "filter").Append(" to compare with this one; <see langword=\"null\"/> is never equal.</param>\n");
        code.Append("    /// <returns><see langword=\"true\"/> when both send the same fields with the same values; otherwise <see langword=\"false\"/>.</returns>\n");
        code.Append("    public bool Equals(").Append(name).Append("? other) => base.Equals(other);\n\n");
        code.Append("    /// <inheritdoc/>\n    public override int GetHashCode() => base.GetHashCode();\n\n");
        code.Append("    /// <inheritdoc/>\n    protected override bool PrintMembers(global::System.Text.StringBuilder builder) => base.PrintMembers(builder);\n\n");
        bool obsolete = members.Exists(m => m.Field.Deprecated is not null);
        code.Append("    /// <inheritdoc/>\n    protected override global::System.Collections.Generic.IEnumerable<").Append(Pair).Append("> MemberConditions()\n    {\n");
        if (obsolete) code.Append("#pragma warning disable ZBX1001 // the dictionary sends the deprecated fields too\n");
        foreach ((string member, string wire, _, string value, _, _, _) in members)
        {
            string local = Local(member);
            code.Append("        if (").Append(member).Append(" is { } ").Append(local).Append(") yield return new(").Append(Lit(wire)).Append(", ").Append(value).Append(");\n");
        }
        if (obsolete) code.Append("#pragma warning restore ZBX1001\n");
        code.Append("    }\n\n");
        // the fields the server's filter skips are refused by the indexer, so a condition by wire name can't name one either
        string[] skipped = search ? [] : [.. get.Unfilterable.Where(wire => FieldOf(model, wire) is ({ }, { }))];
        if (skipped.Length > 0)
            code.Append("    /// <inheritdoc/>\n    protected override bool IsSkippedByServer(string wireName) => wireName is ").Append(string.Join(" or ", skipped.Select(Lit))).Append(";\n\n");
        // a condition set by its wire name (the indexer, a deserialized filter) sets the member that types it
        code.Append("    /// <inheritdoc/>\n    protected override bool TrySetMember(string wireName, global::Community.Zabbix.ZabbixFieldValue wireValue)\n    {\n");
        if (obsolete) code.Append("#pragma warning disable ZBX1001 // a deprecated field is set on its member too\n");
        code.Append("        switch (wireName)\n        {\n");
        var cased = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string member, string wire, _, _, string read, _, _) in members)
        {
            if (!cased.Add(wire)) continue;
            string local = Local(member);
            code.Append("            case ").Append(Lit(wire)).Append(":\n            {\n");
            code.Append("                if (").Append(read).Append(" is not { } ").Append(local).Append(") return false;\n");
            code.Append("                ").Append(member).Append(" = ").Append(local).Append(";\n                return true;\n            }\n");
        }
        code.Append("            default:\n                return false;\n        }\n");
        if (obsolete) code.Append("#pragma warning restore ZBX1001\n");
        code.Append("    }\n");
        return code.Append("}\n").ToString();
    }
}
