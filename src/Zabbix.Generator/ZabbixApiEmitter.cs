// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Community.Zabbix.Generator;

/// <summary>
/// Emits the API's source files from one description. Used twice: by <see cref="ZabbixApiGenerator"/> at compile time for the
/// records, enums, capability table and clients, and by the build step (<c>Zabbix.Generator.Context</c>) for the JSON
/// context, which System.Text.Json's own generator must see as real source.
/// </summary>
/// <param name="api">The description.</param>
/// <param name="shipped">The members the last release shipped, as <c>ZabbixHost.Name</c> (<c>PublicAPI.Shipped.txt</c>): a member renamed since keeps its shipped name as an <c>[Obsolete]</c> forwarder.</param>
internal sealed partial class ZabbixApiEmitter(ApiDescription api, EquatableArray<string> shipped = default)
{
    private readonly HashSet<string> _shipped = new(shipped, StringComparer.Ordinal);
    private readonly Dictionary<string, TypeDescription> _types = api.Types.ToDictionary(t => t.Name, StringComparer.Ordinal);
    private readonly HashSet<string> _sent = ZabbixNames.Sent(api);
    private readonly Dictionary<string, EnumDescription> _enums = api.Enums.ToDictionary(e => e.Name, StringComparer.Ordinal);
    private readonly Dictionary<string, string> _jsonRoots = new(StringComparer.Ordinal);
    private readonly List<EmitProblem> _problems = [];
    private readonly List<string> _sendableBags = [];
    private readonly ZabbixIdTypes _ids = new(api);

    private static readonly HashSet<string> s_reservedMembers = new(StringComparer.Ordinal)
    {
        "Equals", "GetHashCode", "ToString", "GetType", "EqualityContract", "PrintMembers", "MemberwiseClone", "ReferenceEquals",
        "AdditionalFields", "FilterableFields", "SearchableFields", "SortableFields", "ModelledWires",
    };

    // The options every queryable .get shares carry the interface's names, whatever the overlay calls them.
    private static readonly Dictionary<string, string> s_commonGetOptions = new(StringComparer.Ordinal)
    {
        ["output"] = "Output",
        ["filter"] = "Filter",
        ["search"] = "Search",
        ["searchByAny"] = "SearchByAny",
        ["startSearch"] = "StartSearch",
        ["excludeSearch"] = "ExcludeSearch",
        ["searchWildcardsEnabled"] = "SearchWildcardsEnabled",
        ["limit"] = "Limit",
        ["sortfield"] = "SortField",
        ["sortorder"] = "SortOrder",
    };

    private const string SortDirections = "global::System.Collections.Generic.IReadOnlyList<global::System.ComponentModel.ListSortDirection>";

    // The get options that change the shape of the reply, so a typed get couldn't read it: a count for its records, rows of
    // counts, or its records keyed by id (ADR 0013, section 4). They aren't members of a get's parameters, and the bag refuses
    // them (ZabbixExtensionDataGuard.ReplyShapes); CountAsync counts, adding countOutput to the parameters it sends.
    private static readonly HashSet<string> s_replyShapes = new(StringComparer.Ordinal) { "countOutput", "groupCount", "groupBy", "preservekeys" };

    // The enums Community.Zabbix.Abstractions declares, by hand, with the same name, values and JSON converter, because a
    // package below the API uses them too: the wire's connection options connect with the API's TLSConnect modes
    // (Community.Zabbix.Wire can't reference the API, ADR 0006). The records name them as they name any enum, and the
    // description still holds their members for the cmdlets' help; only the declaration isn't written here.
    private static readonly HashSet<string> s_declaredInAbstractions = new(StringComparer.Ordinal) { "ZabbixTlsConnectMode" };

    // The enums emitted into Community.Zabbix.Abstractions, beside the ids, rather than into the API's models, because a
    // package below the API reads them too: the wire client's queue overview and item test name an item's type, and the
    // item test its value type, state, preprocessing and HTTP settings, and the report test its period, and a row that reads "item type 7" isn't typed. Generated there rather than declared by hand, so a type a new Zabbix version
    // adds arrives with its [ZabbixSupported] like any other member.
    private static readonly HashSet<string> s_emittedInAbstractions = new(StringComparer.Ordinal) { "ZabbixItemType", "ZabbixItemValueType", "ZabbixItemState",
        "ZabbixPreprocessingType", "ZabbixPreprocessingErrorHandler", "ZabbixHttpRequestMethod", "ZabbixItemPostType", "ZabbixHttpTestRetrieveMode", "ZabbixItemHttpOutputFormat", "ZabbixReportPeriod" };

    /// <summary>The generated files of one part, and what was refused.</summary>
    /// <param name="part">Which assembly is being built.</param>
    /// <param name="cancellationToken">Stops between files.</param>
    public EmitResult Emit(ZabbixApiPart part, CancellationToken cancellationToken = default)
    {
        _problems.Clear();
        _jsonRoots.Clear();
        _sendableBags.Clear();
        var files = new List<GeneratedSource>();
        if (part == ZabbixApiPart.Ids)
        {
            files.AddRange(EmitIdTypes());
            foreach (EnumDescription e in api.Enums)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (s_emittedInAbstractions.Contains(Prefixed(e.Name))) files.Add(new(Prefixed(e.Name) + ".g.cs", EmitEnum(e, belowTheApi: true)));
            }
        }
        else if (part == ZabbixApiPart.Models)
        {
            foreach (EnumDescription e in api.Enums)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (s_declaredInAbstractions.Contains(Prefixed(e.Name)) || s_emittedInAbstractions.Contains(Prefixed(e.Name))) continue;
                files.Add(new(Prefixed(e.Name) + ".g.cs", EmitEnum(e)));
            }
            foreach (TypeDescription t in api.Types)
            {
                cancellationToken.ThrowIfCancellationRequested();
                files.Add(new(Prefixed(t.Name) + ".g.cs", EmitRecord(t)));
            }
            files.AddRange(EmitFieldGrammar());
            files.AddRange(EmitQueries());
            files.Add(new("ZabbixApiMethods.g.cs", EmitCapabilities()));
            files.Add(new("ZabbixApiMethod.g.cs", EmitMethodNames()));
            files.Add(new("ZabbixApiSuppressions.g.cs", EmitSuppressions()));
        }
        else
        {
            foreach (ServiceDescription service in api.Services)
            {
                cancellationToken.ThrowIfCancellationRequested();
                files.Add(new(service.Client + ".g.cs", EmitClient(service)));
            }
            files.Add(new("ZabbixApi.g.cs", EmitAggregate(api.Services)));
            files.Add(new("ZabbixQueryExtensions.g.cs", EmitQueryExtensions()));
            files.Add(new("ZabbixClient.Clients.g.cs", EmitClientProperties(api.Services)));
            files.Add(new("ZabbixConfigurationSecrets.g.cs", EmitSecretFields()));
        }
        return new([.. files], [.. _problems]);
    }

    /// <summary>The JSON context source (<c>ZabbixApiJson.g.cs</c>): every record and every list the clients send or
    /// receive, as one <c>JsonSerializerContext</c>; with what the clients' emission refused.</summary>
    /// <param name="cancellationToken">Stops between files.</param>
    public EmitResult ContextSource(CancellationToken cancellationToken = default)
    {
        EmitResult clients = Emit(ZabbixApiPart.Clients, cancellationToken);
        return new([new("ZabbixApiJson.g.cs", EmitContext())], clients.Problems);
    }

    // ----- names -------------------------------------------------------------------------------------------

    private static string Prefixed(string name) => name.StartsWith("Zabbix", StringComparison.Ordinal) ? name : "Zabbix" + name;

    private string Qualified(string name) => ZabbixNames.Global(Prefixed(name), _sent);

    private string NamespaceOf(string name) => ZabbixNames.NamespaceOf(name, _sent);

    private static string Member(string name) => CodeText.Identifier(s_reservedMembers.Contains(name) ? name + "Value" : name);

    // The description's sentences may carry <c>…</c>, <b>…</b> and <see cref="…"/>; anything else is escaped (CodeText).
    private static string Doc(string? summary, string fallback) => CodeText.Doc(summary, fallback);

    private static string Lit(string value) => CodeText.Literal(value);

    // A file in the root names the requests unqualified (a client's parameters, a cref), so it brings their namespace in.
    private static string Header(string range, string summary, string ns = "Community.Zabbix") =>
        Opening(range, ns) + "/// <summary>" + summary + "</summary>\n";

    private static string Opening(string range, string ns = "Community.Zabbix") =>
        "// Emitted by Zabbix.Generator from the Zabbix " + range + " API description (schema/zabbix-api.json). Do not edit.\n#nullable enable\nnamespace " + ns + ";\n\n"
        + (ns == ZabbixNames.RequestsNamespace ? string.Empty : "using " + ZabbixNames.RequestsNamespace + ";\n\n");

    private static string Versioning(string? since, string? removed, string? replacement, string indent)
    {
        var code = new StringBuilder();
        if (since is not null) code.Append(indent).Append("[global::Community.Zabbix.ZabbixSupported(").Append(Lit(since)).Append(")]\n");
        if (removed is not null)
        {
            code.Append(indent).Append("[global::Community.Zabbix.ZabbixUnsupported(").Append(Lit(removed));
            if (replacement is not null) code.Append(", ").Append(Lit(replacement));
            code.Append(")]\n");
        }
        return code.ToString();
    }

    /// <summary>A kind as a C# type (never nullable; the caller adds <c>?</c>), or null (and a problem) when the kind is not one the generator knows.</summary>
    private string? ClrType(string kind, string record, string? wire)
    {
        switch (kind)
        {
            case "string":
                return "string";
            case "id":
                {
                    string? apiObject = _types.TryGetValue(record, out TypeDescription? owner) ? owner.Object : record;
                    // a link request belongs to no object: its id is the linked record's (TemplateGroupRequest: a template group's)
                    if (owner is { Role: "nested-request", Fields.Length: 1 } && owner.Fields[0] is { Required: true, Kind: "id" } link
                        && link.Wire == wire && LinkedRecord(owner.Name, link.Wire) is { Object: { } linked })
                    {
                        apiObject = linked;
                    }
                    return _ids.ClrType(apiObject, wire, record) ?? "ulong";
                }
            case "clock":
                return "global::System.DateTimeOffset";
            case "date":
                return "global::System.DateOnly";
            case "timeofday":
                return "global::System.TimeOnly";
            // a Zabbix release the API packs into one integer, two digits a part (a proxy's version, 70002)
            case "packedversion":
                return "global::System.Version";
            case "int":
                return "int";
            case "long":
                return "long";
            case "ulong":
                return "ulong";
            case "double":
                return "double";
            case "seconds" or "milliseconds" or "nanoseconds":
                return "global::System.TimeSpan";
            case ZabbixTypedFields.NanoTime:
                return "global::Community.Zabbix.ZabbixTimestamp";
            case ZabbixTypedFields.TraceId:
                return "global::System.Diagnostics.ActivityTraceId";
            case ZabbixTypedFields.SpanId:
                return "global::System.Diagnostics.ActivitySpanId";
            case "bool" or "apibool":
                return "bool";
            case "json":
                return "global::System.Text.Json.JsonElement";
            case ZabbixTypedFields.Interval:
                return "global::Community.Zabbix.ZabbixInterval";
            case ZabbixTypedFields.Duration:
                return "global::Community.Zabbix.ZabbixDuration";
            case ZabbixTypedFields.Port:
                return "global::Community.Zabbix.ZabbixPort";
            case ZabbixTypedFields.ItemKey:
                return "global::Community.Zabbix.ZabbixItemKey";
            case ZabbixTypedFields.Color:
                return "global::Community.Zabbix.ZabbixColor";
            case ZabbixTypedFields.TimePeriod:
                return "global::Community.Zabbix.ZabbixTimePeriod";
            case ZabbixTypedFields.UserMacro:
                return "global::Community.Zabbix.ZabbixMacroName";
            case ZabbixTypedFields.LldMacro:
                return "global::Community.Zabbix.ZabbixLldMacroName";
            case "peer":
                return "global::Community.Zabbix.ZabbixPeer";
            case "filter":
                return "global::System.Collections.Generic.IReadOnlyDictionary<string, global::Community.Zabbix.ZabbixFieldValue>";
            default:
                break;
        }
        if (kind.StartsWith("enum:", StringComparison.Ordinal))
        {
            string name = kind[5..];
            if (_enums.ContainsKey(name)) return Qualified(name);
            _problems.Add(new(ZabbixDiagnostics.Undeclared, $"'{kind}' names an enum the description does not declare", record, wire));
            return null;
        }
        if (kind.StartsWith("object:", StringComparison.Ordinal))
        {
            string name = kind[7..];
            if (_types.ContainsKey(name)) return Qualified(name);
            _problems.Add(new(ZabbixDiagnostics.Undeclared, $"'{kind}' names a record the description does not declare", record, wire));
            return null;
        }
        // what a get's output, select or sort names: the fields of the record the rest of the kind names
        if (kind.StartsWith(ZabbixTypedFields.Output, StringComparison.Ordinal))
        {
            string? target = ClrType(kind[ZabbixTypedFields.Output.Length..], record, wire);
            return target is null ? null : "global::Community.Zabbix.ZabbixOutput<" + target + ">";
        }
        if (kind.StartsWith("field:", StringComparison.Ordinal))
        {
            string? target = ClrType(kind[6..], record, wire);
            return target is null ? null : "global::Community.Zabbix.ZabbixField<" + target + ">";
        }
        if (kind.StartsWith("list:", StringComparison.Ordinal))
        {
            string? element = ClrType(kind[5..], record, wire);
            return element is null ? null : "global::System.Collections.Generic.IReadOnlyList<" + element + ">";
        }
        if (kind.StartsWith("map:", StringComparison.Ordinal))
        {
            string? element = ClrType(kind[4..], record, wire);
            return element is null ? null : "global::System.Collections.Generic.IReadOnlyDictionary<string, " + element + ">";
        }
        // a reply keyed by the ids its request named: the host's id, the event's id
        if (kind.StartsWith(ZabbixTypedFields.IdMap, StringComparison.Ordinal))
        {
            string rest = kind[ZabbixTypedFields.IdMap.Length..];
            int colon = rest.IndexOf(':');
            string? element = colon < 0 ? null : ClrType(rest[(colon + 1)..], record, wire);
            return element is null ? null : "global::System.Collections.Generic.IReadOnlyDictionary<" + (_ids.Of(rest[..colon]) ?? "ulong") + ", " + element + ">";
        }
        _problems.Add(new(ZabbixDiagnostics.UnknownKind, $"'{kind}' is not a kind the generator knows", record, wire));
        return null;
    }

    private string Root(string clrType)
    {
        if (!_jsonRoots.TryGetValue(clrType, out string? name))
        {
            var builder = new StringBuilder();
            foreach (string qualified in clrType.Split(['<', '>', ',', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                string word = qualified[(qualified.LastIndexOf('.') + 1)..];
                builder.Append(word switch { "string" => "String", "bool" => "Boolean", "int" => "Int32", "long" => "Int64", "ulong" => "UInt64", "double" => "Double", _ => word });
            }
            name = builder.ToString();
            _jsonRoots[clrType] = name;
        }
        return "global::Community.Zabbix.ZabbixApiJson.Default." + name;
    }

    // ----- secrets -----------------------------------------------------------------------------------------

    // Every wire field the description models that holds a secret, by the rule that makes a cmdlet's parameter a
    // SecureString (ZabbixSecretNames): the names a configuration export carries a secret under, which
    // ZabbixConfigurationDocument redacts. The export writes a field by its API name (an interface's authpassphrase, a web
    // scenario's http_password, an item's ssl_key_password), except a media type's passwd, which it writes as password,
    // the name an item's own field has.
    private string EmitSecretFields()
    {
        var code = new StringBuilder(Opening(api.Range, "Community.Zabbix"));
        code.Append("internal static partial class ZabbixConfigurationSecrets\n{\n");
        code.Append("    private static partial global::System.Collections.Generic.IEnumerable<string> SecretFields() =>\n    [\n");
        foreach (string wire in api.Types.SelectMany(t => t.Fields).Where(ZabbixSecretNames.IsSecret).Select(f => f.Wire).Distinct(StringComparer.Ordinal).OrderBy(w => w, StringComparer.Ordinal))
            code.Append("        ").Append(Lit(wire)).Append(",\n");
        code.Append("    ];\n}\n");
        return code.ToString();
    }

    // ----- enums -------------------------------------------------------------------------------------------

    private string EmitEnum(EnumDescription e, bool belowTheApi = false)
    {
        string name = Prefixed(e.Name);
        string header = Header(api.Range, Doc(DocSentences.Enum(e.Summary, e.Name, e.Family, e.Flags), e.Family));
        // no using of the requests' namespace below the API: Zabbix.Abstractions has no such namespace
        if (belowTheApi) header = header.Replace("using " + ZabbixNames.RequestsNamespace + ";\n\n", string.Empty);
        var code = new StringBuilder(header);
        if (e.Flags) code.Append("[global::System.Flags]\n");
        // The generated code is analysed like hand-written code (.editorconfig: generated_code = false), and an
        // .editorconfig severity does not reach a source-generated tree (CA1720 = none in [*.cs] leaves CA1720 errors in
        // this output), so a design rule the Zabbix numbering answers is suppressed here, on the one symbol, with its reason.
        // Every enum has a zero value by now (ZabbixEnumDefaults), so CA1008 has nothing to report.
        long[] values = [.. e.Members.Select(m => m.Value)];
        if (!e.Flags && LooksLikeFlags(values))
            code.Append(Suppress("Design", "CA1027:Mark enums with FlagsAttribute", "One code per object, not bits: the API validates a single " + e.Family + "_* value (its 'in' list), and values that happen to be powers of two do not combine."));
        // An enum the API writes as strings (the configuration formats, json, xml and yaml) is written by the BCL's own
        // converter, each member by its wire text; every other by its number, as Zabbix sends it.
        code.Append(e.IsText
            ? "[global::System.Text.Json.Serialization.JsonConverter(typeof(global::System.Text.Json.Serialization.JsonStringEnumConverter<" + name + ">))]\n"
            : "[global::System.Text.Json.Serialization.JsonConverter(typeof(global::Community.Zabbix.ZabbixEnumConverter<" + name + ">))]\n");
        code.Append("public enum ").Append(name).Append("\n{\n");
        foreach (EnumMember member in e.Members)
        {
            string text = DocSentences.Member(member.Summary, member.Name, member.Define, member.Value);
            code.Append("    /// <summary>").Append(Doc(text, member.Name)).Append("</summary>\n");
            code.Append(Versioning(member.Since, member.Removed, null, "    "));
            if (e.IsText) code.Append("    [global::System.Text.Json.Serialization.JsonStringEnumMemberName(").Append(Lit(member.Wire!)).Append(")]\n");
            // Float, Unsigned, Single, Int32, String: Zabbix's own word for the value (ITEM_VALUE_TYPE_FLOAT is "Numeric
            // (float)" in its documentation and frontend); an enum member's wire form is its number, so no attribute keeps
            // the Zabbix word if the member is renamed
            if (s_typeWords.Contains(member.Name))
                code.Append("    ").Append(Suppress("Naming", "CA1720:Identifiers should not contain type names", "Zabbix's own name for the value (" + (member.Define ?? e.Family + "_*") + "); the wire value is the number."));
            code.Append("    ").Append(CodeText.Identifier(member.Name)).Append(" = ").Append(member.Value.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        }
        return code.Append("}\n").ToString();
    }

    // The words CA1720 reads as type names (the extractor renames a record member named so; an enum member keeps it).
    private static readonly HashSet<string> s_typeWords = new(StringComparer.Ordinal)
    {
        "Object", "Obj", "String", "Char", "Int", "Integer", "Long", "Short", "Float", "Double", "Decimal", "Single",
        "Signed", "Unsigned", "Guid", "Pointer", "Ptr", "Int16", "Int32", "Int64", "UInt16", "UInt32", "UInt64",
    };

    private static string Suppress(string category, string rule, string justification)
        => "[global::System.Diagnostics.CodeAnalysis.SuppressMessage(\"" + category + "\", \"" + rule + "\", Justification = " + Lit(justification) + ")]\n";

    // CA1027's own test (every enum of this description checked against it): the values are not one
    // contiguous run, and each non-zero value is a power of two or the union of the other values it contains.
    private static bool LooksLikeFlags(long[] values)
    {
        ulong[] sorted = [.. values.Select(v => unchecked((ulong)v)).Distinct().OrderBy(v => v)];
        ulong[] nonZero = [.. sorted.Where(v => v != 0)];
        if (nonZero.Length == 0) return false;
        bool contiguous = true;
        for (int i = 1; i < sorted.Length; i++) contiguous &= sorted[i] - sorted[i - 1] == 1;
        if (contiguous) return false;
        foreach (ulong v in nonZero)
        {
            if ((v & (v - 1)) == 0) continue;
            ulong union = 0;
            foreach (ulong w in nonZero) if (w != v && (w & v) == w) union |= w;
            if (union != v) return false;
        }
        return true;
    }

    /// <summary>
    /// CA1056 on a string member one of whose words is Url, Uri or Urn (the analyzer's own test): suppressed on that
    /// member with its reason, shared by the records and the PowerShell parameters that set them; empty otherwise.
    /// </summary>
    /// <param name="member">The C# member name.</param>
    /// <param name="indent">The member's indentation.</param>
    internal static string UrlSuppression(string member, string indent)
    {
        bool url = false;
        for (int start = 0; start < member.Length;)
        {
            int end = start + 1;
            while (end < member.Length && !char.IsUpper(member[end])) end++;
            url |= member.AsSpan(start, end - start) is "Url" or "Uri" or "Urn";
            start = end;
        }
        if (!url) return string.Empty;
        string why = member switch
        {
            // url_name: the text a menu shows for the link
            _ when member.EndsWith("Name", StringComparison.Ordinal) => "The link's display name, not a URL.",
            // uri_valid_schemes: the settings' comma-separated scheme list
            _ when member.EndsWith("Schemes", StringComparison.Ordinal) => "A comma-separated list of URI schemes, not a URI.",
            _ => "Zabbix URL text (CUrlValidator.php 8.0:60-160): a relative path is a URL and a macro ({$MACRO}, {EVENT.TAGS.x}, {INVENTORY.URL.A}) passes unparsed, so the wire value is not a System.Uri.",
        };
        return indent + Suppress("Design", "CA1056:URI-like properties should not be strings", why);
    }

    // ----- records -----------------------------------------------------------------------------------------

    // Which bag a record carries. The extension-data bag a caller (the PowerShell -Properties hashtable, or any SDK user
    // on a newer Zabbix) can use to send a field this record does not model is scoped to the top-level records a caller
    // builds and sends: *CreateRequest/*UpdateRequest/*MassUpdateRequest (role "request") and *GetParameters (role
    // "get"). Not "nested-request" (a TagFilter, a HostGroupRequest nested in one of those): those are small, closed
    // shapes the parent already covers field-by-field, and giving every nested object its own bag would multiply the
    // surface for no caller need identified so far. A read record's bag is not one of its public properties:
    // IZabbixAdditionalFields, implemented explicitly.
    private sealed record RecordShape(bool SendableBag, bool ReadBag, bool Request)
    {
        public bool HasBag => ReadBag || SendableBag;

        public static RecordShape Of(TypeDescription t)
        {
            bool sendable = t.Role is "request" or "get";
            return new(sendable, t.ExtensionData && !sendable, !t.IsRead && t.Role != "get");
        }
    }

    // What the members a record declares feed the steps after them: the wire names its serialization guard knows, the
    // text form's members, the equality's members and the required members its constructor takes.
    private sealed record RecordMembers(List<string> Wires, List<(string Member, string Kind, bool Secret, bool Obsolete, bool Optional)> Printed, List<(string Member, string Type, string Kind, bool Obsolete)> Compared, List<(string Member, string Type, FieldDescription Field)> Required);

    // One record: its declaration, its constructors, its members, its conversions, its bag and the guard on it, its text
    // form, its equality and, on a get's parameters, the field sets the API validates.
    private string EmitRecord(TypeDescription t)
    {
        string name = Prefixed(t.Name);
        RecordShape shape = RecordShape.Of(t);
        var code = new StringBuilder(Header(api.Range, Doc(t.Summary, t.Name), NamespaceOf(Prefixed(t.Name))));
        EmitRecordDeclaration(code, t, name, shape);
        // the members first, so the constructors take exactly the required members the record declares
        var fields = new StringBuilder();
        RecordMembers members = EmitRecordFields(fields, t, name, shape);
        EmitConstructors(code, t, name, members.Required);
        code.Append(fields);
        if (shape.Request)
        {
            EmitIdConversion(code, t, name, members.Required);
            EmitLinkConstructor(code, t, name);
            EmitTupleConversion(code, t, name, members.Required);
        }
        if (shape.HasBag) EmitAdditionalFields(code, t, name, shape);
        if (shape.SendableBag) EmitSerializingGuard(code, name, members.Wires, t.Role == "get");
        EmitPrintMembers(code, members.Printed, shape.HasBag);
        EmitEquality(code, name, members.Compared, shape.HasBag);
        if (t.Role == "get") EmitFieldSets(code, t);
        while (code.Length > 1 && code[^1] == '\n' && code[^2] == '\n') code.Length--;
        return code.Append("}\n").ToString();
    }

    // A request that is only an id reads as the id: Groups = [groupId], as a caller would write it.
    private static void EmitIdConversion(StringBuilder code, TypeDescription t, string name, List<(string Member, string Type, FieldDescription Field)> required)
    {
        if (t.Fields.Length != 1 || t.Fields[0] is not { Required: true, Kind: "id" } || required.Count != 1) return;
        code.Append("    /// <summary>Converts an id to the request that names it.</summary>\n    /// <param name=\"id\">The id to name.</param>\n    /// <returns>The request.</returns>\n");
        code.Append("    public static implicit operator ").Append(name).Append("(ulong id) => FromUInt64(id);\n\n");
        code.Append("    /// <summary>The request that names an id.</summary>\n    /// <param name=\"id\">The id to name.</param>\n    /// <returns>The request.</returns>\n");
        code.Append("    public static ").Append(name).Append(" FromUInt64(ulong id) => new(id);\n\n");
        if (required[0].Type is { } idType && idType != "ulong")
        {
            code.Append("    /// <summary>Converts an id to the request that names it.</summary>\n    /// <param name=\"id\">The id to name.</param>\n    /// <returns>The request.</returns>\n");
            string from = "From" + idType[(idType.LastIndexOf('.') + 1)..];
            code.Append("    public static implicit operator ").Append(name).Append('(').Append(idType).Append(" id) => ").Append(from).Append("(id);\n\n");
            code.Append("    /// <summary>The request that names an id.</summary>\n    /// <param name=\"id\">The id to name.</param>\n    /// <returns>The request.</returns>\n");
            code.Append("    public static ").Append(name).Append(' ').Append(from).Append('(').Append(idType).Append(" id) => new(id);\n\n");
        }
    }

    // The requests that link a read object take the record: h.Templates = [new(template)], m.Groups = [new(group)], with no id
    // written out (ADR 0018, section 5). Every request whose one field is a required id gets one, when that id is a read
    // record's own id (ZabbixCmdletEmitter.EntityIdField). A constructor, not a conversion: the record may have been read
    // without its id, and an implicit conversion must neither lose data nor throw.
    private void EmitLinkConstructor(StringBuilder code, TypeDescription t, string name)
    {
        if (t.Role != "nested-request" || t.Fields.Length != 1 || t.Fields[0] is not { Required: true, Kind: "id" } id) return;
        if (LinkedRecord(t.Name, id.Wire) is not { } read || read.Fields.FirstOrDefault(f => f.Wire == id.Wire && f.Kind == "id") is not { } readId) return;
        (string parameter, string noun) = LinkWords(read.Name);
        code.Append("    /// <summary>Initializes the request that names <paramref name=\"").Append(parameter).Append("\"/> by its id: <c>[new(").Append(parameter).Append(")]</c>.</summary>\n");
        code.Append("    /// <param name=\"").Append(parameter).Append("\">The ").Append(noun).Append(", as the API read it, with its id (<c>").Append(id.Wire).Append("</c>).</param>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"").Append(parameter).Append("\"/> is <see langword=\"null\"/>.</exception>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentException\"><paramref name=\"").Append(parameter).Append("\"/> was read without its id: its output left out <c>").Append(id.Wire).Append("</c>.</exception>\n");
        code.Append("    [global::System.Diagnostics.CodeAnalysis.SetsRequiredMembers]\n");
        code.Append("    public ").Append(name).Append('(').Append(Qualified(read.Name)).Append(' ').Append(parameter).Append(")\n");
        code.Append("        : this((").Append(parameter).Append(" ?? throw new global::System.ArgumentNullException(nameof(").Append(parameter).Append("))).").Append(Member(readId.Name))
            .Append(" ?? throw new global::System.ArgumentException(").Append(Lit("The " + noun + " was read without its id; read it with " + id.Wire + " in its output to link it.")).Append(", nameof(").Append(parameter).Append(")))\n");
        code.Append("    {\n    }\n\n");
    }

    // Each read record by its own id's wire name: hostid is a host's, groupid a host group's and a template group's.
    private Dictionary<string, List<(string Object, TypeDescription Read)>>? _readsById;

    /// <summary>
    /// The read record a link request's id names. Several records share an id's wire name (<c>groupid</c>: host and template
    /// groups; <c>triggerid</c>: triggers and their prototypes), so a prototype is taken only by a request about prototypes, then
    /// the record whose first word is the request's (<c>TemplateMassAddGroupRequest</c>: a template group), then the shortest
    /// object, which is the plain one (<c>MaintenanceGroupRequest</c>: a host group).
    /// </summary>
    private TypeDescription? LinkedRecord(string request, string wire)
    {
        if (_readsById is null)
        {
            _readsById = new(StringComparer.Ordinal);
            foreach (ServiceDescription service in api.Services)
            {
                if (service.Methods.FirstOrDefault(m => m.Shape == "get-list" && m.Result.StartsWith("list:object:", StringComparison.Ordinal)) is not { } get
                    || !_types.TryGetValue(get.Result[12..], out TypeDescription? read)
                    || ZabbixCmdletEmitter.EntityIdField(service, read) is not { Kind: "id" } own)
                {
                    continue;
                }
                if (!_readsById.TryGetValue(own.Wire, out List<(string, TypeDescription)>? reads)) _readsById[own.Wire] = reads = [];
                reads.Add((service.Object, read));
            }
        }
        if (!_readsById.TryGetValue(wire, out List<(string Object, TypeDescription Read)>? candidates)) return null;
        bool prototypes = request.Contains("Prototype");
        List<(string Object, TypeDescription Read)> kept = [.. candidates.Where(c => prototypes || !c.Read.Name.Contains("Prototype"))];
        string first = FirstWord(request);
        List<(string Object, TypeDescription Read)> sameWord = [.. kept.Where(c => FirstWord(c.Read.Name) == first)];
        if (sameWord.Count > 0) kept = sameWord;
        return kept.OrderBy(c => c.Object.Length).ThenBy(c => c.Object, StringComparer.Ordinal).Select(c => c.Read).FirstOrDefault();
    }

    private static string FirstWord(string pascal)
    {
        int end = 1;
        while (end < pascal.Length && !char.IsUpper(pascal[end])) end++;
        return pascal[..end];
    }

    /// <summary>
    /// The constructor's parameter and the noun its documentation uses, from the record's name: <c>HostGroup</c> is a
    /// <c>group</c> and a "host group", as every group is a <c>group</c>; <c>Service</c> is a <c>service</c>.
    /// </summary>
    private static (string Parameter, string Noun) LinkWords(string record)
    {
        string bare = record.EndsWith("Record", StringComparison.Ordinal) ? record[..^6] : record;
        var words = new List<string>();
        int start = 0;
        for (int i = 1; i <= bare.Length; i++)
        {
            if (i == bare.Length || char.IsUpper(bare[i]))
            {
                words.Add(char.ToLowerInvariant(bare[start]) + bare[(start + 1)..i]);
                start = i;
            }
        }
        string parameter = words[^1] == "group" ? "group" : string.Concat(words.Select((w, k) => k == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));
        return (parameter, string.Join(" ", words));
    }

    /// <summary>
    /// A record's constructors, when it has required members: one that takes them, in the order a short create takes the
    /// fields (<see cref="ShortCreateOrder"/>: a list last, so a name comes first), marked <c>SetsRequiredMembers</c>; and
    /// one that takes nothing, for an initializer that sets them, which the compiler checks. The Azure SDK's options shape,
    /// required values in the constructor and the rest settable, and the C# reference's own example of
    /// <c>required</c> members, which keeps both constructors.
    /// </summary>
    private static void EmitConstructors(StringBuilder code, TypeDescription t, string name, List<(string Member, string Type, FieldDescription Field)> required)
    {
        if (required.Count == 0) return;
        string what = t.Role switch
        {
            "get" => "the parameters",
            "request" => "the request",
            _ => "the record",
        };
        string from = t.Role is "request" or "get" && t.Method is { } method ? "the fields <c>" + method + "</c> requires" : "the fields it requires";
        code.Append("    /// <summary>Initializes ").Append(what).Append(" with no field set; an initializer sets its <c>required</c> members.</summary>\n");
        code.Append("    public ").Append(name).Append("()\n    {\n    }\n\n");
        code.Append("    /// <summary>Initializes ").Append(what).Append(" from ").Append(from).Append(".</summary>\n");
        List<(string Member, string Type, FieldDescription Field)> ordered = ShortCreateOrder(required);
        foreach ((string member, _, FieldDescription field) in ordered)
            code.Append("    /// <param name=\"").Append(Local(member).TrimStart('@')).Append("\">").Append(Doc(DocSentences.Field(field.Summary, member, field.Wire), field.Wire)).Append("</param>\n");
        code.Append("    [global::System.Diagnostics.CodeAnalysis.SetsRequiredMembers]\n");
        if (ordered.Any(r => r.Field.Kind == "string" && r.Member.Contains("Url")))
            code.Append("    ").Append(Suppress("Design", "CA1054:URI-like parameters should not be strings", "The API takes this field as text: it may hold a macro, which isn't a URI."));
        // a flag is bool? on the record, so a converter can read an absent one; the constructor takes the value it requires
        code.Append("    public ").Append(name).Append('(').Append(string.Join(", ", ordered.Select(r => (r.Field.Kind is "bool" or "apibool" ? "bool" : r.Type) + " " + Local(r.Member)))).Append(")\n    {\n");
        foreach ((string member, _, _) in ordered) code.Append("        ").Append(member).Append(" = ").Append(Local(member)).Append(";\n");
        code.Append("    }\n\n");
    }

    // The order a short create and a record's constructor take the required fields in: as the description lists them, a
    // list after the rest, so CreateAsync("web-02", [groupId]) reads in the order a caller says it.
    private static List<T> ShortCreateOrder<T>(IEnumerable<T> required, Func<T, string> kind)
        => [.. required.OrderBy(r => kind(r).StartsWith("list:", StringComparison.Ordinal))];

    private static List<(string Member, string Type, FieldDescription Field)> ShortCreateOrder(List<(string Member, string Type, FieldDescription Field)> required)
        => ShortCreateOrder(required, r => r.Field.Kind);

    /// <summary>
    /// A tag or a user macro from a pair, as a caller writes one: <c>Tags = [("env", "prod")]</c>,
    /// <c>Macros = [("{$SNMP_COMMUNITY}", "public")]</c>, with the named alternative CA2225 asks for. A record nested in a
    /// request whose fields are a tag's (<c>tag</c> and <c>value</c>, the tag required) or a user macro's (<c>macro</c> and
    /// <c>value</c> beside its own attributes, nothing else required) converts from a pair; a tag filter, whose operator
    /// changes what the pair means, and a discovery filter's condition on a macro don't.
    /// </summary>
    /// <remarks>
    /// Every such record has the same shape, whatever its method requires: a constructor that takes the pair's two values,
    /// and a conversion from each pair a caller can write. A macro's name is typed, so its record converts from
    /// <c>(ZabbixMacroName, string)</c> as well as from <c>(string, string)</c>: C# doesn't chain the string's own conversion
    /// to a name into a user-defined conversion from the tuple, so the pair that carries a name with a context needs its own.
    /// A create and an update differ in what they require, never in how a caller writes them.
    /// </remarks>
    private static void EmitTupleConversion(StringBuilder code, TypeDescription t, string name, List<(string Member, string Type, FieldDescription Field)> required)
    {
        if (t.Role != "nested-request" || TuplePair(t) is not { } pair) return;
        FieldDescription first = pair.First;
        FieldDescription value = pair.Value;
        string firstMember = Member(first.Name);
        string valueMember = Member(value.Name);
        bool tag = first.Wire == "tag";
        string parameter = first.Wire;
        string noun = tag ? "a tag and its value" : "a user macro and its value";
        string verb = tag ? "sets them" : "sets it";
        string what = tag ? "tag" : "macro";
        string firstType = tag ? "string" : MacroName;
        // the constructor the required members already gave the record, when they are the pair itself
        List<(string Member, string Type, FieldDescription Field)> ordered = ShortCreateOrder(required);
        if (!(ordered.Count == 2 && ordered[0].Field == first && ordered[1].Field == value))
        {
            if (required.Count == 0)
            {
                code.Append("    /// <summary>Initializes the record with no field set.</summary>\n");
                code.Append("    public ").Append(name).Append("()\n    {\n    }\n\n");
            }
            code.Append("    /// <summary>Initializes the record from ").Append(noun).Append(".</summary>\n");
            code.Append("    /// <param name=\"").Append(Local(firstMember).TrimStart('@')).Append("\">").Append(Doc(DocSentences.Field(first.Summary, firstMember, first.Wire), first.Wire)).Append("</param>\n");
            code.Append("    /// <param name=\"").Append(Local(valueMember).TrimStart('@')).Append("\">").Append(Doc(DocSentences.Field(value.Summary, valueMember, value.Wire), value.Wire)).Append("</param>\n");
            if (required.Count > 0) code.Append("    [global::System.Diagnostics.CodeAnalysis.SetsRequiredMembers]\n");
            code.Append("    public ").Append(name).Append('(').Append(firstType).Append(' ').Append(Local(firstMember)).Append(", string ").Append(Local(valueMember)).Append(")\n    {\n");
            code.Append("        ").Append(firstMember).Append(" = ").Append(Local(firstMember)).Append(";\n");
            code.Append("        ").Append(valueMember).Append(" = ").Append(Local(valueMember)).Append(";\n    }\n\n");
        }
        string creation = "new(" + parameter + "." + firstMember + ", " + parameter + "." + valueMember + ")";
        foreach (string type in tag ? ["string"] : new[] { "string", MacroName })
        {
            string tuple = "(" + type + " " + firstMember + ", string " + valueMember + ")";
            code.Append("    /// <summary>Converts ").Append(noun).Append(" to the record that ").Append(verb).Append(".</summary>\n");
            code.Append("    /// <param name=\"").Append(parameter).Append("\">The ").Append(what).Append("'s name and value.</param>\n    /// <returns>The record.</returns>\n");
            code.Append("    public static implicit operator ").Append(name).Append('(').Append(tuple).Append(' ').Append(parameter).Append(") => FromValueTuple(").Append(parameter).Append(");\n\n");
            code.Append("    /// <summary>The record that sets ").Append(noun).Append(".</summary>\n");
            code.Append("    /// <param name=\"").Append(parameter).Append("\">The ").Append(what).Append("'s name and value.</param>\n    /// <returns>The record.</returns>\n");
            code.Append("    public static ").Append(name).Append(" FromValueTuple(").Append(tuple).Append(' ').Append(parameter).Append(") => ").Append(creation).Append(";\n\n");
        }
    }

    private const string MacroName = "global::Community.Zabbix.ZabbixMacroName";

    // The two fields a pair converts to, or null: a tag's name and value, or a user macro's.
    private static (FieldDescription First, FieldDescription Value)? TuplePair(TypeDescription t)
    {
        FieldDescription? value = t.Fields.FirstOrDefault(f => f.Wire == "value" && f.Kind == "string");
        if (value is null) return null;
        if (t.Fields.Length == 2 && t.Fields.FirstOrDefault(f => f.Wire == "tag" && f.Kind == "string" && f.Required) is { } tag)
            return (tag, value);
        if (t.Fields.FirstOrDefault(f => f.Wire == "macro" && f.Kind == ZabbixTypedFields.UserMacro) is { } macro
            && t.Fields.All(f => f == macro || f == value || s_macroAttributes.Contains(f.Wire))
            && t.Fields.Where(f => f.Required).All(f => f == macro || f == value))
            return (macro, value);
        return null;
    }

    // What a user macro carries beside its name and value: its id, an update's; its type; its description; whether
    // discovery set it; and a template's configuration of it.
    private static readonly HashSet<string> s_macroAttributes = new(StringComparer.Ordinal) { "hostmacroid", "globalmacroid", "type", "description", "automatic", "config" };

    private void EmitRecordDeclaration(StringBuilder code, TypeDescription t, string name, RecordShape shape)
    {
        code.Append("public sealed partial record ").Append(name);
        List<string> bases = [];
        // a get whose output and sort name one record's fields takes them as that record's: IZabbixGetParameters<ZabbixHost>
        if (t.GetParameters)
            bases.Add(QueriedRecord(t) is { } queried ? "global::Community.Zabbix.IZabbixGetParameters<" + queried + ">" : "global::Community.Zabbix.IZabbixGetParameters");
        if (shape.ReadBag) bases.Add("global::Community.Zabbix.IZabbixAdditionalFields");
        if (shape.SendableBag) bases.Add("global::System.Text.Json.Serialization.IJsonOnSerializing");
        if (bases.Count > 0) code.Append(" : ").Append(string.Join(", ", bases));
        code.Append("\n{\n");
    }

    // The record a queryable get's output and sort both name the fields of, as a C# type; null when they don't name one
    // record's.
    private string? QueriedRecord(TypeDescription get)
    {
        string? output = get.Fields.FirstOrDefault(f => f.Wire == "output")?.Kind;
        string? sort = get.Fields.FirstOrDefault(f => f.Wire == "sortfield")?.Kind;
        if (output is null || sort is null || !output.StartsWith(ZabbixTypedFields.Output + "object:", StringComparison.Ordinal)) return null;
        string target = output[ZabbixTypedFields.Output.Length..];
        return sort == ZabbixTypedFields.SortFields + target ? ClrType(target, get.Name, "output") : null;
    }

    // Where a human names the field: its entry in schema/overlay.json, as a JSON pointer (RFC 6901). The description is
    // generated from the overlay, so a name written there survives the next regeneration; one written in zabbix-api.json
    // does not.
    private static string OverlayField(TypeDescription t, FieldDescription field)
        => "schema/overlay.json#/types/" + Pointer(t.DescribedName ?? t.Name) + "/fields/" + Pointer(field.Wire) + "/name";

    private static string Pointer(string token) => token.Replace("~", "~0").Replace("/", "~1");

    // Every field a member, in description order; a field whose name collides or whose kind has no CLR type is reported
    // and left out.
    private RecordMembers EmitRecordFields(StringBuilder code, TypeDescription t, string name, RecordShape shape)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var members = new RecordMembers([], [], [], []);
        foreach (FieldDescription field in t.Fields)
        {
            string member = Member(t.Role == "get" && s_commonGetOptions.TryGetValue(field.Wire, out string? common) ? common : field.Name);
            if (member == name)
            {
                _problems.Add(new(ZabbixDiagnostics.FieldCollision, $"field '{field.Wire}' would be named {member}, the record's own name; name it at {OverlayField(t, field)}", t.Name, field.Wire));
                continue;
            }
            if (!seen.Add(member))
            {
                _problems.Add(new(ZabbixDiagnostics.FieldCollision, $"field '{field.Wire}' would be named {member}, which another field of {t.Name} already is; name it at {OverlayField(t, field)}", t.Name, field.Wire));
                continue;
            }
            if (t.Role == "get" && s_replyShapes.Contains(field.Wire)) continue;
            // a typed sort is one member over the sortfield and sortorder lists the wire keeps in step
            FieldDescription? sortOrder = t.Role == "get" ? t.Fields.FirstOrDefault(f => f.Wire == "sortorder") : null;
            bool sorted = sortOrder is not null && t.Fields.Any(f => f.Wire == "sortfield" && f.Kind.StartsWith(ZabbixTypedFields.SortFields, StringComparison.Ordinal));
            if (sorted && field == sortOrder) continue;
            // the get grammar's sortorder is a closed pair of words, the BCL's ListSortDirection
            string? type = t.Role == "get" && field.Wire == "sortorder" ? SortDirections : ClrType(field.Kind, t.Name, field.Wire);
            if (type is null) continue;
            if (sorted && field.Wire == "sortfield")
                EmitSort(code, field, type, members);
            else if (t.Role == "get" && field.Kind == "filter" && field.Wire is "filter" or "search")
                EmitConditions(code, t, field, member, ConditionsType(t, field.Wire == "search"), members);
            else if (EmitRecordField(code, t, field, member, type, shape.Request, members) is { } declared)
                EmitRenamedForwarder(code, name, field, member, declared.Type, declared.Setter);
        }
        return members;
    }

    /// <summary>
    /// A member renamed through <c>words.json</c> or the overlay after a release keeps its shipped name until the next
    /// major version (decisions.md, "The generated surface keeps SemVer after 1.0"): where the shipped baseline has the old
    /// name, an <c>[Obsolete]</c> property under it forwards to the new one, out of the JSON contract, the text form and
    /// the editor's list. A record renamed has no forwarder: one assembly can't give a type two names.
    /// </summary>
    private void EmitRenamedForwarder(StringBuilder code, string record, FieldDescription field, string member, string declared, string setter)
    {
        if (field.PreviousName is not { } previous) return;
        string old = Member(previous);
        string current = member.TrimStart('@');
        if (old == member || !_shipped.Contains(record + "." + old.TrimStart('@'))) return;
        code.Append("    /// <summary>The name <see cref=\"").Append(current).Append("\"/> had before it was renamed, kept until the next major version.</summary>\n");
        code.Append("    ").Append(ZabbixObsoletions.Attribute(Lit("Renamed to " + current + "."), ZabbixObsoletions.RenamedMember)).Append('\n');
        code.Append("    [global::System.Text.Json.Serialization.JsonIgnore]\n");
        code.Append("    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]\n");
        code.Append("    public ").Append(declared).Append(' ').Append(old).Append(" { get => ").Append(member).Append("; ").Append(setter).Append(" => ").Append(member).Append(" = value; }\n\n");
    }

    /// <summary>
    /// The <c>[Obsolete]</c> of a field Zabbix deprecates (<see cref="ZabbixObsoletions.DeprecatedField"/>): the version, and the
    /// member to set instead where the source names a replacement and <paramref name="record"/> has it (its wire name otherwise).
    /// </summary>
    private static string Deprecation(FieldDescription field, TypeDescription? record)
    {
        string? instead = field.Replacement is not { } wire ? null
            : record?.Fields.FirstOrDefault(f => f.Wire == wire) is { } replacement ? Member(replacement.Name).TrimStart('@') : wire;
        string message = "Zabbix " + field.Deprecated + " deprecates this field" + (instead is null ? "." : "; use " + instead + ".");
        return ZabbixObsoletions.Attribute(Lit(message), ZabbixObsoletions.DeprecatedField);
    }

    // One field's member; what it was declared as (its type and setter), or null for one a forwarder can't stand in for.
    private (string Type, string Setter)? EmitRecordField(StringBuilder code, TypeDescription t, FieldDescription field, string member, string type, bool request, RecordMembers members)
    {
        // a request's required field, and a .get's own (hostdashboard.get's hostids): the record cannot be built without it
        bool required = (request || t.Role == "get") && field.Required;
        if (required) members.Required.Add((member, type, field));
        string setter = Setter(t, field, required);
        if (field.Nanoseconds is not null)
        {
            EmitClockPair(code, field, member, setter, members);
            return null;
        }
        // a host's interfaces: the first of each type that leaves Main unset is the main one (ZabbixInterface.MarkMain)
        bool marksMain = setter == "set" && field.Kind == MainMarkedInterfaces;
        // a flag stays bool? even when required: its converters are JsonConverter<bool?>
        string nullable = field.Kind is "bool" or "apibool" ? "?" : string.Empty;
        // an option whose null is a request of its own (history.get's maxValueSize, a report's dates): absent, null or a value
        bool optional = IsOptional(field, required);
        if (optional) type = "global::Community.Zabbix.ZabbixOptional<" + type + ">";
        // an option the server reads as there or not: false would switch it on (CHost.php 8.0:285), so only true is sent,
        // through a member of its own, and false means what it says on every version
        bool presence = field.Presence && t.Role == "get" && field.Kind == "apibool";
        code.Append("    /// <summary>").Append(Doc(DocSentences.Field(field.Summary, member, field.Wire), field.Wire)).Append("</summary>\n");
        List<string> remarks = [];
        if (presence)
            remarks.Add("Sent only when <see langword=\"true\"/>: the server asks only whether the option is there, so <see langword=\"false\"/> is left out and means the same as unset.");
        if (field.Json is not null) remarks.Add("Untyped JSON: " + Doc(field.Json, "untyped") + ".");
        if (t.Role == "get" && OutputField.Sentence(field) is { Length: > 0 } takes)
            remarks.Add(Doc(takes, field.Wire) + " The call checks the list before it sends.");
        if (marksMain)
            remarks.Add("An interface that leaves <c>Main</c> unset, as <see cref=\"global::Community.Zabbix.ZabbixInterface\"/>'s factories do, is the main one if it's the first of its type and no other of its type is marked main, and otherwise isn't.");
        // the condition the object's commands state for their parameter (requiredWhen), for who builds the request in C#
        if (t.Role == "request" && t.Method == t.Object + ".create" && RequiredWhen(t.Object, field.Wire) is { } condition)
            remarks.Add("Required when " + Doc(condition, field.Wire) + ".");
        if (field.Secret) remarks.Add("A secret: the record's text form and the SDK's logs show it redacted.");
        if (remarks.Count > 0) code.Append("    /// <remarks>").Append(string.Join(" ", remarks)).Append("</remarks>\n");
        code.Append(presence ? "    [global::System.Text.Json.Serialization.JsonIgnore]\n" : "    [global::System.Text.Json.Serialization.JsonPropertyName(" + Lit(field.Wire) + ")]\n");
        string? converter = presence ? null : field.Kind switch
        {
            _ when field.AsText => "global::Community.Zabbix.ZabbixEnumTextConverter<" + type + ">",
            "string" when t.Name == "DeviceInitResult" && field.Wire == "bridge_adapter_encryption_key"
                => "global::Community.Zabbix.ZabbixBridgeKeyConverter",
            "bool" => "global::Community.Zabbix.ZabbixFlagConverter",
            "apibool" => "global::Community.Zabbix.ZabbixBoolConverter",
            // PHP writes an empty object as [] (json_encode of an empty array): a read-side object reads [] as absent
            _ when t.IsRead && field.Kind.StartsWith("object:", StringComparison.Ordinal) => "global::Community.Zabbix.ZabbixObjectOrEmptyArrayConverter<" + type + ">",
            // PHP answers some text lists as one string on some rows (a user's media sendto: an array for e-mail, a
            // string for SMS, CUser.php 8.0:3540): a read list of text reads either
            "list:string" when t.IsRead => "global::Community.Zabbix.ZabbixTextListConverter",
            // PHP writes a map with no entries, or whose names count from 0, as an array: a read map of text reads either
            "map:string" when t.IsRead => "global::Community.Zabbix.ZabbixTextMapConverter",
            // the hosts that may send to a trapper are one comma-separated text on the wire
            ZabbixTypedFields.Peers => "global::Community.Zabbix.ZabbixPeerListConverter",
            // a generic value's converter is named for its record: System.Text.Json's generator takes only a closed one
            _ when field.Kind.StartsWith(ZabbixTypedFields.Output, StringComparison.Ordinal) => "global::Community.Zabbix.ZabbixOutputConverter<" + TypeArgument(type) + ">",

            // an instant the API writes as Unix seconds, a number or its text; one whose 0 is "none" reads it as null
            "clock" => field.ZeroIsNone ? "global::Community.Zabbix.ZabbixUnixTimeOrNoneConverter" : "global::Community.Zabbix.ZabbixUnixTimeConverter",
            // a date the API writes as YYYY-MM-DD (API_DATE)
            "date" => "global::Community.Zabbix.ZabbixDateConverter",
            // a time of day the API writes as seconds after midnight
            "timeofday" => "global::Community.Zabbix.ZabbixTimeOfDayConverter",
            // a Zabbix release the API packs into one integer, 0 for none
            "packedversion" => "global::Community.Zabbix.ZabbixPackedVersionConverter",
            // a length of time the API writes as a whole number of seconds or milliseconds
            "seconds" => "global::Community.Zabbix.ZabbixSecondsConverter",
            "milliseconds" => "global::Community.Zabbix.ZabbixMillisecondsConverter",
            "nanoseconds" => "global::Community.Zabbix.ZabbixNanosecondsConverter",
            // an OpenTelemetry id the APM API writes as hex text, empty for none
            ZabbixTypedFields.TraceId => "global::Community.Zabbix.ZabbixTraceIdConverter",
            ZabbixTypedFields.SpanId => "global::Community.Zabbix.ZabbixSpanIdConverter",
            "list:" + ZabbixTypedFields.TraceId => "global::Community.Zabbix.ZabbixTraceIdListConverter",
            "list:" + ZabbixTypedFields.SpanId => "global::Community.Zabbix.ZabbixSpanIdListConverter",
            _ => null,
        };
        if (optional)
        {
            // a date's "none" is the empty text (API_DATE) and an instant's is 0, not null
            converter = field.Kind switch
            {
                "date" => "global::Community.Zabbix.ZabbixOptionalDateConverter",
                "clock" => "global::Community.Zabbix.ZabbixOptionalUnixTimeConverter",
                _ => "global::Community.Zabbix.ZabbixOptionalConverter<" + type[(type.IndexOf('<') + 1)..^1] + ">",
            };
            code.Append("    [global::System.Text.Json.Serialization.JsonIgnore(Condition = global::System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]\n");
        }
        if (converter is not null) code.Append("    [global::System.Text.Json.Serialization.JsonConverter(typeof(").Append(converter).Append("))]\n");
        code.Append(Versioning(field.Since, field.Removed, field.Replacement is null ? null : "use " + field.Replacement, "    "));
        if (field.Deprecated is not null) code.Append("    ").Append(Deprecation(field, t)).Append('\n');
        // StringLength, not MaxLength: MaxLengthAttribute(int)'s validation covers both strings and collections, so it
        // checks for ICollection by reflection at runtime (RequiresUnreferencedCode, IL2026 under trimming) even for a
        // string. StringLengthAttribute is the string-only rule and needs no reflection — trim-safe, same check.
        if (field.MaxLength is int length && field.Kind == "string")
            code.Append("    [global::System.ComponentModel.DataAnnotations.StringLength(").Append(length.ToString(CultureInfo.InvariantCulture)).Append(")]\n");
        if (required) code.Append("    [global::System.Text.Json.Serialization.JsonRequired]\n");
        // a secret is classified, so the redactor sees it wherever the record is logged
        if (field.Secret) code.Append("    [global::Community.Zabbix.ZabbixSecret]\n");
        if (type == "string") code.Append(UrlSuppression(member, "    "));
        members.Printed.Add((member, field.Kind, field.Secret || ZabbixTypesEmitter.IsCommunity(field), field.Deprecated is not null, optional));   // a community is printed as a secret is
        members.Compared.Add((member, type + (required ? nullable : optional ? string.Empty : "?"), field.Kind, field.Deprecated is not null));
        string accessors = marksMain
            ? " { get; set => field = global::Community.Zabbix.ZabbixInterface.MarkMain(value); }\n\n"
            : " { get; " + setter + "; }\n\n";
        code.Append("    public ").Append(required ? "required " : string.Empty).Append(type).Append(required ? nullable + " " : optional ? " " : "? ").Append(member).Append(accessors);
        if (presence)
        {
            code.Append("    [global::System.Text.Json.Serialization.JsonInclude]\n");
            code.Append("    [global::System.Text.Json.Serialization.JsonPropertyName(").Append(Lit(field.Wire)).Append(")]\n");
            code.Append("    [global::System.Text.Json.Serialization.JsonConverter(typeof(global::Community.Zabbix.ZabbixBoolConverter))]\n");
            code.Append("    internal bool? ").Append(member.TrimStart('@')).Append("Sent => ").Append(member).Append(" is true ? true : null;\n\n");
        }
        members.Wires.Add(field.Wire);
        return (type + (required ? nullable : optional ? string.Empty : "?"), setter);
    }

    // When the server requires an object's field that its own rules leave optional: the service's requiredWhen note.
    private string? RequiredWhen(string? apiObject, string wire)
        => api.Services.FirstOrDefault(s => s.Object == apiObject)?.RequiredWhen.FirstOrDefault(note => note.Wire == wire)?.Text;

    /// <summary>
    /// Whether a field is a <c>ZabbixOptional&lt;T&gt;</c> member: an option whose <c>null</c> is a request of its own
    /// (<c>nullable</c>), of a kind that has a value to send beside it, and not required. A date's <c>Null</c> is sent as
    /// the empty text, its "none" (<c>API_DATE</c>), and that of an instant whose 0 is "none" as 0 (a token that never
    /// expires, a suppression with no end).
    /// </summary>
    private static bool IsOptional(FieldDescription field, bool required)
        => field.Nullable && !required && (field.Kind is "int" or "long" or "double" or "date" || field is { Kind: "clock", ZeroIsNone: true });

    /// <summary>
    /// A member's setter: <c>set</c> where a lambda fills the record, <c>init</c> elsewhere. A get's parameters are filled
    /// in a lambda, <c>ListAsync(q =&gt; q.Limit = 10)</c>, and so are a request's fields,
    /// <c>CreateAsync("web-02", [groupId], h =&gt; h.Status = …)</c>, as the Azure SDK's options are, a required one too, so
    /// a lambda can change what a short create filled in for it (an item created from a typed key is named after its key
    /// until the lambda names it). An id the request requires is set once, by its constructor or an initializer, so a
    /// resource's <c>UpdateAsync</c> lambda can't change the id it updates. A record nested in a request, and what a read
    /// returns, are values: <c>with</c> makes a changed copy.
    /// </summary>
    private static string Setter(TypeDescription t, FieldDescription field, bool required)
        => t.Role == "get" || (t.Role == "request" && !(required && field.Kind == "id")) ? "set" : "init";

    // The type argument of a generic type's name: ZabbixOutput<ZabbixHost> gives ZabbixHost.
    private static string TypeArgument(string type) => type[(type.IndexOf('<') + 1)..^1];

    // The interfaces a host's create and update hold: the records ZabbixInterface's factories make, whose Main the list
    // decides when they leave it unset (ZabbixInterface.MarkMain).
    private const string MainMarkedInterfaces = "list:object:HostInterfaceRequest";

    // A get's filter or search: never null, so q.Filter.Status = [...] needs no new, over the dictionary the wire carries,
    // which is absent when nothing is set.
    private static void EmitConditions(StringBuilder code, TypeDescription t, FieldDescription field, string member, string type, RecordMembers members)
    {
        string wire = member.TrimStart('@') + "Fields";
        const string Dictionary = "global::System.Collections.Generic.IReadOnlyDictionary<string, global::Community.Zabbix.ZabbixFieldValue>";
        code.Append("    /// <summary>").Append(Doc(DocSentences.Field(field.Summary, member, field.Wire), field.Wire)).Append("</summary>\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonIgnore]\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonPropertyName(").Append(Lit(field.Wire)).Append(")]\n");
        code.Append("    [global::System.Diagnostics.CodeAnalysis.AllowNull]\n");
        code.Append("    public ").Append(type).Append(' ').Append(member).Append(" { get => field ??= new(); set; }\n\n");
        if (t.GetParameters) code.Append("    global::Community.Zabbix.ZabbixGetConditions global::Community.Zabbix.IZabbixGetParameters.").Append(member).Append(" => ").Append(member).Append(";\n\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonInclude]\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonPropertyName(").Append(Lit(field.Wire)).Append(")]\n");
        code.Append("    internal ").Append(Dictionary).Append("? ").Append(wire).Append("\n    {\n");
        code.Append("        get => ").Append(member).Append(".Count > 0 ? ").Append(member).Append(" : null;\n");
        code.Append("        init => ").Append(member).Append(" = new(value);\n    }\n\n");
        members.Printed.Add((wire, "conditions", false, false, false));
        members.Compared.Add((wire, Dictionary + "?", "filter", false));
        members.Wires.Add(field.Wire);
    }

    /// <summary>
    /// A get's sort: one list of <c>ZabbixSort&lt;TRecord&gt;</c>, each a field and its direction, over the two lists the
    /// wire keeps in step, <c>sortfield</c> and <c>sortorder</c> (<c>ZabbixSortWire</c>), as a clock pair is one member over
    /// two. A caller writes <c>q.Sort = [ZabbixHostFields.VisibleName.Descending(), ZabbixHostFields.HostId]</c>, and a
    /// direction can't fall out of step with its field. The public member carries the wire name <c>sortfield</c>, as a
    /// filter's does, for what binds a record by its wire names (the PowerShell module).
    /// </summary>
    private static void EmitSort(StringBuilder code, FieldDescription sortField, string fieldsType, RecordMembers members)
    {
        string record = TypeArgument(TypeArgument(fieldsType));
        string sort = "global::System.Collections.Generic.IReadOnlyList<global::Community.Zabbix.ZabbixSort<" + record + ">>";
        const string Wire = "global::Community.Zabbix.ZabbixSortWire";
        code.Append("    /// <summary>").Append(Doc(DocSentences.Field(sortField.Summary, "Sort", sortField.Wire), sortField.Wire))
            .Append(" Each field sorts ascending unless it's <c>Descending()</c>; the directions go as <c>sortorder</c>.</summary>\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonIgnore]\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonPropertyName(").Append(Lit(sortField.Wire)).Append(")]\n");
        code.Append(Versioning(sortField.Since, sortField.Removed, sortField.Replacement is null ? null : "use " + sortField.Replacement, "    "));
        code.Append("    public ").Append(sort).Append("? Sort\n    {\n");
        code.Append("        get => ").Append(Wire).Append(".Join(SortFieldWire, SortOrderWire);\n");
        code.Append("        set => (SortFieldWire, SortOrderWire) = ").Append(Wire).Append(".Split(value);\n    }\n\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonInclude]\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonPropertyName(").Append(Lit(sortField.Wire)).Append(")]\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonConverter(typeof(global::Community.Zabbix.ZabbixFieldListConverter<").Append(record).Append(">))]\n");
        code.Append("    internal ").Append(fieldsType).Append("? SortFieldWire { get; set; }\n\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonInclude]\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonPropertyName(\"sortorder\")]\n");
        code.Append("    internal ").Append(SortDirections).Append("? SortOrderWire { get; set; }\n\n");
        members.Printed.Add(("Sort", "list:sort", false, false, false));
        // compared as the one sort, so a sortorder that leaves its last fields ascending equals one that says so
        members.Compared.Add(("Sort", sort + "?", "list:sort", false));
        members.Wires.Add(sortField.Wire);
        members.Wires.Add("sortorder");
    }

    // A clock and its nanoseconds (clock and ns): one DateTimeOffset member over two wire members the JSON contract reads
    // and writes, so the record says one time and the wire keeps its two fields. An internal member keeps the exact
    // instant for the SDK's own reads, which page by it. The nanoseconds are checked as they are read (0 to 999,999,999),
    // so the member never throws.
    private static void EmitClockPair(StringBuilder code, FieldDescription field, string member, string setter, RecordMembers members)
    {
        string seconds = member.TrimStart('@') + "Seconds";
        string nanoseconds = member.TrimStart('@') + "Nanoseconds";
        const string Fields = "global::Community.Zabbix.ZabbixClockFields";
        code.Append("    /// <summary>").Append(Doc(DocSentences.Field(field.Summary, member, field.Wire), field.Wire))
            .Append(" To 100 ns, as a <see cref=\"global::System.DateTimeOffset\"/> holds it; the wire's <c>").Append(field.Nanoseconds).Append("</c> field carries the rest.</summary>\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonIgnore]\n");
        code.Append(Versioning(field.Since, field.Removed, field.Replacement is null ? null : "use " + field.Replacement, "    "));
        code.Append("    public global::System.DateTimeOffset? ").Append(member).Append("\n    {\n");
        // a clock whose 0 is "none" (an item's lastclock, a problem's r_clock) is null at 0, and so is its exact instant
        string orNone = field.ZeroIsNone ? "OrNone" : string.Empty;
        code.Append("        get => ").Append(Fields).Append(".Time").Append(orNone).Append('(').Append(seconds).Append(", ").Append(nanoseconds).Append(");\n");
        code.Append("        ").Append(setter).Append(" => (").Append(seconds).Append(", ").Append(nanoseconds).Append(") = ").Append(Fields).Append(".Split(value);\n    }\n\n");
        code.Append("    internal global::Community.Zabbix.ZabbixClock? ").Append(member.TrimStart('@')).Append("Exact => ").Append(Fields).Append(".Join").Append(orNone).Append('(').Append(seconds).Append(", ").Append(nanoseconds).Append(");\n\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonInclude]\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonPropertyName(").Append(Lit(field.Wire)).Append(")]\n");
        code.Append("    internal long? ").Append(seconds).Append(" { get; ").Append(setter).Append("; }\n\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonInclude]\n");
        code.Append("    [global::System.Text.Json.Serialization.JsonPropertyName(").Append(Lit(field.Nanoseconds!)).Append(")]\n");
        code.Append("    internal int? ").Append(nanoseconds).Append(" { get; ").Append(setter).Append(" => field = ").Append(Fields).Append(".Nanoseconds(value, ").Append(Lit(field.Nanoseconds!)).Append("); }\n\n");
        members.Printed.Add((member, field.Kind, false, false, false));
        members.Compared.Add((member.TrimStart('@') + "Exact", "global::Community.Zabbix.ZabbixClock?", field.Kind, false));
        members.Wires.Add(field.Wire);
        members.Wires.Add(field.Nanoseconds!);
    }

    // The bag: a read record keeps what the server returned that the description does not model, a sendable record
    // takes what a caller sends beyond it.
    private void EmitAdditionalFields(StringBuilder code, TypeDescription t, string name, RecordShape shape)
    {
        if (t.ExtensionData)
        {
            // A field the server returns that the description does not model is kept, not dropped. A newer Zabbix adds
            // fields before the SDK knows them; refusing the whole reply (JsonUnmappedMemberHandling.Disallow) would turn a
            // harmless addition into a failed call, and ignoring it (the default) would lose it silently.
            code.Append("    /// <summary>Every field the server returned that the description does not model (a newer Zabbix, or a field the\n");
            code.Append("    /// extraction could not type): kept verbatim, never dropped. <see langword=\"null\"/> on a server the description covers.</summary>\n");
        }
        else
        {
            // A caller (the PowerShell -Properties hashtable, or an SDK user on a newer Zabbix) can set a wire field this
            // record does not model. Sent verbatim, beside the modelled fields, on the next serialization.
            code.Append("    /// <summary>A wire field this record does not model, to send anyway (a newer Zabbix, or the PowerShell\n");
            code.Append("    /// <c>-Properties</c> hashtable's escape hatch). A key that names a field this record already models is\n");
            code.Append("    /// refused at serialization time (see the <c>OnSerializing</c> guard below), not sent twice.</summary>\n");
        }
        // A setter, not init: System.Text.Json's source generator binds init-only members through its constructor
        // delegate, which extension data cannot join (it throws InvalidOperationException).
        code.Append("    [global::System.Text.Json.Serialization.JsonExtensionData]\n");
        if (shape.ReadBag)
        {
            // internal (the SDK's JSON context sees it through InternalsVisibleTo) and reached through the interface:
            // ConvertTo-Json reflects public properties and honours only Newtonsoft's [JsonIgnore]
            code.Append("    [global::System.Text.Json.Serialization.JsonInclude]\n");
            code.Append("    internal global::System.Collections.Generic.IDictionary<string, global::System.Text.Json.JsonElement>? AdditionalFields { get; set; }\n\n");
            code.Append("    /// <inheritdoc/>\n");
            code.Append("    global::System.Collections.Generic.IDictionary<string, global::System.Text.Json.JsonElement>? global::Community.Zabbix.IZabbixAdditionalFields.AdditionalFields => AdditionalFields;\n\n");
        }
        else
        {
            // CA2227 is answered once for every bag, in ZabbixApiSuppressions.g.cs (EmitSuppressions)
            _sendableBags.Add(name);
            code.Append("    public global::System.Collections.Generic.IDictionary<string, global::System.Text.Json.JsonElement>? AdditionalFields { get; set; }\n\n");
        }
    }

    // System.Text.Json writes extension data after the modelled properties without checking for a name collision, so a
    // bag key equal to a modelled field's wire name serializes as a duplicate JSON member (`{"host":"h","host":"dup"}`):
    // which member a reader keeps is the reader's choice, not a contract this SDK can promise. IJsonOnSerializing runs
    // under the source generator (no reflection needed), so the collision is refused before anything is sent, rather
    // than shipped as silently ambiguous wire bytes.
    // A get's parameters also refuse what would change the shape of the reply (s_replyShapes).
    private static void EmitSerializingGuard(StringBuilder code, string name, List<string> wires, bool get)
    {
        // the modelled wire names once per type, not a new set on every serialization (CA1861)
        code.Append("    private static readonly global::System.Collections.Frozen.FrozenSet<string> ModelledWires = ").Append(Set([.. wires])).Append(";\n\n");
        code.Append("    void global::System.Text.Json.Serialization.IJsonOnSerializing.OnSerializing()\n");
        code.Append("        => global::Community.Zabbix.ZabbixExtensionDataGuard.Refuse(AdditionalFields, ").Append(Lit(name)).Append(", ModelledWires")
            .Append(get ? ", global::Community.Zabbix.ZabbixExtensionDataGuard.ReplyShapes" : string.Empty).Append(");\n\n");
    }

    // A get's parameters name the fields filter, search and sortfield accept, as the API validates them.
    private static void EmitFieldSets(StringBuilder code, TypeDescription t)
    {
        code.Append("    /// <summary>The fields <c>filter</c> accepts, as <c>").Append(t.Method ?? t.Name).Append("</c> validates them; empty when the API names no list (any column but a text one, which <c>search</c> takes).</summary>\n");
        code.Append("    public static global::System.Collections.Frozen.FrozenSet<string> FilterableFields { get; } = ").Append(Set(t.Filterable)).Append(";\n\n");
        code.Append("    /// <summary>The fields <c>search</c> accepts, as <c>").Append(t.Method ?? t.Name).Append("</c> validates them; empty when the API names no list (any text column).</summary>\n");
        code.Append("    public static global::System.Collections.Frozen.FrozenSet<string> SearchableFields { get; } = ").Append(Set(t.Searchable)).Append(";\n\n");
        code.Append("    /// <summary>The fields <c>sortfield</c> accepts, as <c>").Append(t.Method ?? t.Name).Append("</c> checks them (its <c>sortfield</c> rule, else the service's <c>$sortColumns</c>); empty when the API sorts by nothing.</summary>\n");
        code.Append("    public static global::System.Collections.Frozen.FrozenSet<string> SortableFields { get; } = ").Append(Set(t.Sortable)).Append(";\n\n");
    }

    /// <summary>
    /// A record's compiler-written <c>ToString()</c> prints every property: a read record's forty members, most of them
    /// empty (<c>MonitoredBy = ,</c>), a list as its type name, and a PSK, a password or a token in clear into an exception
    /// message, a log line, a debugger or PowerShell's default view. Every record writes its own <c>PrintMembers</c> (the
    /// hook the compiler's <c>ToString()</c> calls, C# records spec) over <c>ZabbixRecordText</c>: a member that is set, a
    /// list or dictionary as how many it holds, a secret as <c>***</c>, raw JSON as its kind (its text may hold a secret
    /// the record's members hide), the bag as how many fields it keeps.
    /// </summary>
    private static void EmitPrintMembers(StringBuilder code, List<(string Member, string Kind, bool Secret, bool Obsolete, bool Optional)> printed, bool bag)
    {
        const string Text = "global::Community.Zabbix.ZabbixRecordText";
        static bool Counted(string kind) => kind is "filter" or "conditions" || kind.StartsWith("list:", StringComparison.Ordinal) || kind.StartsWith("map:", StringComparison.Ordinal);
        bool obsolete = printed.Exists(p => p.Obsolete);
        code.Append("    private bool PrintMembers(global::System.Text.StringBuilder builder)\n    {\n");
        code.Append("        bool more = false;\n");
        if (obsolete) code.Append("#pragma warning disable ZBX1001 // the text form reads the deprecated members too, as the compiler's would\n");
        foreach ((string member, string kind, bool secret, _, bool optional) in printed)
        {
            string label = Lit(kind == "conditions" ? member[..^"Fields".Length].TrimStart('@') : member.TrimStart('@'));
            code.Append("        ").Append(Text).Append(
                secret ? ".Secret(builder, ref more, " + label + ", " + member + " is not null);\n"
                : kind == "json" ? ".Json(builder, ref more, " + label + ", " + (optional ? member + ".IsSent ? " + member + " : null" : member) + ");\n"
                : Counted(kind) ? ".Count(builder, ref more, " + label + ", " + member + ");\n"
                : optional ? ".Member(builder, ref more, " + label + ", " + member + ".IsSent ? " + member + " : null);\n"
                : ".Member(builder, ref more, " + label + ", " + member + ");\n");
        }
        if (obsolete) code.Append("#pragma warning restore ZBX1001\n");
        if (bag) code.Append("        ").Append(Text).Append(".Count(builder, ref more, \"AdditionalFields\", AdditionalFields);\n");
        code.Append("        return more;\n    }\n\n");
    }

    /// <summary>
    /// Value equality over the record's lists, filters, JSON and bag: the compiler's synthesized <c>Equals</c> compares an
    /// <c>IReadOnlyList</c>, an <c>IReadOnlyDictionary</c>, the <c>AdditionalFields</c> bag and a <c>JsonElement</c> by
    /// reference, so two records read from equal replies would be unequal. A record with such a member writes its own
    /// <c>Equals(T?)</c> and <c>GetHashCode()</c> (the compiler's <c>==</c>, <c>!=</c> and <c>Equals(object)</c> call them,
    /// C# records spec) over <c>ZabbixValueEquality</c>: a list element by element in order, a dictionary key by key, JSON by
    /// <c>JsonElement.DeepEquals</c>, every other member as the compiler would. A record of scalars keeps the compiler's.
    /// </summary>
    private static void EmitEquality(StringBuilder code, string name, List<(string Member, string Type, string Kind, bool Obsolete)> members, bool bag)
    {
        static string Shape(string kind) => kind.StartsWith("list:", StringComparison.Ordinal) ? "list" : kind is "filter" || kind.StartsWith("map:", StringComparison.Ordinal) ? "dictionary" : kind is "json" ? "json" : "value";
        if (!bag && !members.Exists(m => Shape(m.Kind) != "value")) return;
        bool obsolete = members.Exists(m => m.Obsolete);
        const string Equality = "global::Community.Zabbix.ZabbixValueEquality";
        code.Append("    /// <summary>Whether <paramref name=\"other\"/> holds the same values: a list element by element in order, a dictionary key\n");
        code.Append("    /// by key, JSON by its content, every other member as a record compares it.</summary>\n");
        code.Append("    /// <param name=\"other\">The record to compare with this one; <see langword=\"null\"/> is never equal.</param>\n");
        code.Append("    /// <returns><see langword=\"true\"/> when every member holds the same value; otherwise <see langword=\"false\"/>.</returns>\n");
        code.Append("    public bool Equals(").Append(name).Append("? other)\n    {\n");
        code.Append("        if (ReferenceEquals(this, other)) return true;\n");
        code.Append("        if (other is null) return false;\n");
        if (obsolete) code.Append("#pragma warning disable ZBX1001 // equality reads the deprecated members too, as the compiler's would\n");
        code.Append("        return true");
        foreach ((string member, string type, string kind, _) in members)
        {
            code.Append("\n            && ");
            code.Append(Shape(kind) switch
            {
                "list" => Equality + ".ListEqual(" + member + ", other." + member + ")",
                "dictionary" => Equality + ".DictionaryEqual(" + member + ", other." + member + ")",
                "json" => Equality + ".JsonEqual(" + member + ", other." + member + ")",
                _ => "global::System.Collections.Generic.EqualityComparer<" + type + ">.Default.Equals(" + member + ", other." + member + ")",
            });
        }
        if (bag) code.Append("\n            && ").Append(Equality).Append(".DictionaryEqual(AdditionalFields, other.AdditionalFields)");
        code.Append(";\n");
        if (obsolete) code.Append("#pragma warning restore ZBX1001\n");
        code.Append("    }\n\n");
        code.Append("    /// <inheritdoc/>\n    public override int GetHashCode()\n    {\n");
        code.Append("        var hash = new global::System.HashCode();\n");
        if (obsolete) code.Append("#pragma warning disable ZBX1001 // as Equals\n");
        foreach ((string member, _, string kind, _) in members)
        {
            code.Append(Shape(kind) switch
            {
                "list" => "        " + Equality + ".AddList(ref hash, " + member + ");\n",
                "dictionary" => "        " + Equality + ".AddDictionary(ref hash, " + member + ");\n",
                "json" => "        " + Equality + ".AddJson(ref hash, " + member + ");\n",
                _ => "        hash.Add(" + member + ");\n",
            });
        }
        if (obsolete) code.Append("#pragma warning restore ZBX1001\n");
        if (bag) code.Append("        ").Append(Equality).Append(".AddDictionary(ref hash, AdditionalFields);\n");
        code.Append("        return hash.ToHashCode();\n    }\n\n");
    }

    private static string Set(EquatableArray<string> values)
        => values.IsEmpty
            ? "global::System.Collections.Frozen.FrozenSet<string>.Empty"
            : "global::System.Collections.Frozen.FrozenSet.Create<string>(global::System.StringComparer.Ordinal, " + string.Join(", ", values.Select(Lit)) + ")";

    // ----- suppressions -------------------------------------------------------------------------------------

    /// <summary>
    /// The one place a rule is suppressed for a whole family of generated members, counted: CA2227 on every sendable
    /// record's <c>AdditionalFields</c>. The bag is the caller's replaceable, null-by-default escape hatch, settable as
    /// the BCL's own extension-data bags are (<c>ProblemDetails.Extensions</c>): System.Text.Json (through .NET 10)
    /// takes extension data only as a mutable <c>IDictionary</c> and its source generator cannot fill an init-only one,
    /// and a get-only bag created per instance would be shared by a record's <c>with</c> copy.
    /// <c>GeneratedApiTests</c> pins the count to the records reflection finds with a settable bag.
    /// </summary>
    private string EmitSuppressions()
    {
        var code = new StringBuilder("// Emitted by Zabbix.Generator from the Zabbix " + api.Range + " API description (schema/zabbix-api.json). Do not edit.\n");
        code.Append("// CA2227 on the AdditionalFields of ").Append(_sendableBags.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" sendable records: the caller's replaceable, null-by-default escape hatch (ZabbixApiEmitter.EmitSuppressions).\n");
        foreach (string record in _sendableBags.OrderBy(r => r, StringComparer.Ordinal))
        {
            code.Append("[assembly: global::System.Diagnostics.CodeAnalysis.SuppressMessage(\"Usage\", \"CA2227:Collection properties should be read only\", Justification = \"The caller's replaceable, null-by-default extension-data bag; System.Text.Json takes extension data only as a settable IDictionary.\", Scope = \"member\", Target = ")
                .Append(Lit("~P:" + NamespaceOf(record) + "." + record + ".AdditionalFields")).Append(")]\n");
        }
        return code.ToString();
    }

    // ----- the capability table --------------------------------------------------------------------------------

    /// <summary>
    /// The name of <paramref name="m"/>'s <c>ZabbixApiMethod</c> member: its object's client stem and the method's own name,
    /// <c>host.get</c> → <c>HostGet</c>, <c>configuration.import</c> → <c>ConfigurationImport</c>, <c>hanode.get</c> →
    /// <c>HANodeGet</c>. One per wire method: a client's method names are its own (<c>MethodCollision</c> otherwise).
    /// </summary>
    internal static string MethodMember(ServiceDescription service, MethodDescription m)
    {
        string stem = service.Client.StartsWith("Zabbix", StringComparison.Ordinal) ? service.Client[6..] : service.Client;
        if (stem.EndsWith("Client", StringComparison.Ordinal)) stem = stem[..^6];
        string verb = m.Name.EndsWith("Async", StringComparison.Ordinal) ? m.Name[..^5] : m.Name;
        return stem + verb;
    }

    // The member that names m, as an expression the clients and the table write.
    private static string Method(ServiceDescription service, MethodDescription m) => "global::Community.Zabbix.ZabbixApiMethod." + MethodMember(service, m);

    // ZabbixApiMethod's members: one per method of every described version, as HttpMethod.Get and HashAlgorithmName.SHA256
    // name the values a caller most often wants.
    private string EmitMethodNames()
    {
        var code = new StringBuilder(Opening(api.Range));
        code.Append("public readonly partial struct ZabbixApiMethod\n{\n");
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (ServiceDescription service in api.Services)
        {
            foreach (MethodDescription m in service.Methods)
            {
                string member = MethodMember(service, m);
                if (!named.Add(member))
                {
                    _problems.Add(new(ZabbixDiagnostics.MethodCollision, $"two methods would both be ZabbixApiMethod.{member}; name one at schema/overlay.json#/methods/{Pointer(m.Api)}/name", service.Object, m.Api));
                    continue;
                }
                string? removed = m.Removed ?? service.Removed;
                code.Append("    /// <summary>Gets <c>").Append(m.Api).Append("</c>").Append(Traits(m)).Append("</summary>\n");
                code.Append(Versioning(m.Since ?? service.Since, removed, m.Replacement, "    "));
                code.Append("    public static global::Community.Zabbix.ZabbixApiMethod ").Append(member).Append(" => new(").Append(Lit(m.Api)).Append(");\n\n");
            }
        }
        while (code.Length > 1 && code[^1] == '\n' && code[^2] == '\n') code.Length--;
        return code.Append("}\n").ToString();
    }

    private string EmitCapabilities()
    {
        string? userType = api.Enums.FirstOrDefault(e => e.Family == "USER_TYPE")?.Name;
        const string InfoType = "global::Community.Zabbix.ZabbixApiMethodInfo";
        const string MethodType = "global::Community.Zabbix.ZabbixApiMethod";
        var code = new StringBuilder(Header(api.Range, "Describes every API method per version: since, removed in, the minimum user type (<c>ACCESS_RULES</c>), whether it reads, whether it needs a session (<c>requiresAuthentication()</c>), all read from the Zabbix source."));
        code.Append("public static partial class ZabbixApiMethods\n{\n");
        code.Append("    /// <summary>The Zabbix versions the table describes, oldest first.</summary>\n");
        code.Append("    public static global::System.Collections.Generic.IReadOnlyList<global::System.Version> DescribedVersions { get; } = global::System.Array.AsReadOnly(new global::System.Version[] { ")
            .Append(string.Join(", ", api.Versions.Select(VersionLiteral))).Append(" });\n\n");
        // keyed by the method, whose equality ignores case as Zabbix's routing does
        code.Append("    private static global::System.Collections.Frozen.FrozenDictionary<").Append(MethodType).Append(", ").Append(InfoType).Append("> Describe() => global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new global::System.Collections.Generic.Dictionary<").Append(MethodType).Append(", ").Append(InfoType).Append(">\n    {\n");
        foreach (ServiceDescription service in api.Services)
        {
            foreach (MethodDescription m in service.Methods)
            {
                string since = m.Since ?? service.Since ?? api.Oldest;
                string? removed = m.Removed ?? service.Removed;
                string min = m.MinUserType is int u
                    ? userType is not null ? "(" + Qualified(userType) + ")" + u.ToString(CultureInfo.InvariantCulture) : "(int?)" + u.ToString(CultureInfo.InvariantCulture)
                    : "null";
                string method = Method(service, m);
                string[] traits = [.. new[] { (m.IsRead, "Read"), (m.Idempotent, "Idempotent"), (m.RequiresAuthentication, "RequiresAuthentication") }
                    .Where(trait => trait.Item1).Select(trait => "global::Community.Zabbix.ZabbixApiMethodTraits." + trait.Item2)];
                // the record is nominal (ADR 0018 §3): a member the catalogue gains later is one more initializer here
                code.Append("        [").Append(method).Append("] = new() { Method = ").Append(method)
                    .Append(", Since = ").Append(VersionLiteral(since)).Append(", RemovedIn = ").Append(removed is null ? "null" : VersionLiteral(removed))
                    .Append(", MinimumUserType = ").Append(min)
                    .Append(", Traits = ").Append(traits.Length == 0 ? "global::Community.Zabbix.ZabbixApiMethodTraits.None" : string.Join(" | ", traits))
                    .Append(", AcceptsAuthenticationSince = ").Append(m.AcceptsAuthenticationSince is null ? "null" : VersionLiteral(m.AcceptsAuthenticationSince))
                    .Append(", Replacement = ").Append(m.Replacement is null ? "null" : Lit(m.Replacement)).Append(" },\n");
            }
        }
        code.Append("    });\n\n");
        // the fields not every version takes, per method: what the client checks before it sends (EmitFieldGate)
        const string FieldsType = "global::System.Collections.Frozen.FrozenDictionary<string, global::Community.Zabbix.ZabbixApiField>";
        code.Append("    private static global::System.Collections.Frozen.FrozenDictionary<").Append(MethodType).Append(", ").Append(FieldsType).Append("> DescribeFields() => global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new global::System.Collections.Generic.Dictionary<").Append(MethodType).Append(", ").Append(FieldsType).Append(">\n    {\n");
        foreach (ServiceDescription service in api.Services)
        {
            foreach (MethodDescription m in service.Methods)
            {
                ImmutableArray<GatedField> versioned = VersionedFields(service, m);
                if (versioned.IsEmpty) continue;
                string method = Method(service, m);
                code.Append("        [").Append(method).Append("] = global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new global::System.Collections.Generic.Dictionary<string, global::Community.Zabbix.ZabbixApiField>(global::System.StringComparer.Ordinal)\n        {\n");
                foreach (GatedField f in versioned)
                {
                    code.Append("            [").Append(Lit(f.Field.Wire)).Append("] = new() { Method = ").Append(method).Append(", Field = ").Append(Lit(f.Field.Wire))
                        .Append(", Since = ").Append(VersionLiteral(f.Since))
                        .Append(", RemovedIn = ").Append(f.Removed is null ? "null" : VersionLiteral(f.Removed))
                        .Append(", Replacement = ").Append(f.Removed is null || f.Field.Replacement is null ? "null" : Lit(f.Field.Replacement)).Append(" },\n");
                }
                code.Append("        }, global::System.StringComparer.Ordinal),\n");
            }
        }
        code.Append("    });\n\n");
        // the fields each select option takes: what the client checks a field list against before it sends (EmitOutputChecks)
        const string ListType = "global::Community.Zabbix.ZabbixApiMethods.OutputFieldList";
        const string OptionsType = "global::System.Collections.Frozen.FrozenDictionary<string, " + ListType + ">";
        code.Append("    private static global::System.Collections.Frozen.FrozenDictionary<").Append(MethodType).Append(", ").Append(OptionsType).Append("> DescribeOutputFields() => global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new global::System.Collections.Generic.Dictionary<").Append(MethodType).Append(", ").Append(OptionsType).Append(">\n    {\n");
        foreach (ServiceDescription service in api.Services)
        {
            foreach (MethodDescription m in service.Methods)
            {
                ImmutableArray<CheckedSelect> selects = CheckedSelects(m);
                if (selects.IsEmpty) continue;
                string method = Method(service, m);
                code.Append("        [").Append(method).Append("] = global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new global::System.Collections.Generic.Dictionary<string, ").Append(ListType).Append(">(global::System.StringComparer.Ordinal)\n        {\n");
                foreach (CheckedSelect select in selects)
                {
                    FieldDescription f = select.Field;
                    code.Append("            [").Append(Lit(f.Wire)).Append("] = new(").Append(f.OutputFieldsSince is null ? "null" : VersionLiteral(f.OutputFieldsSince)).Append(", [")
                        .Append(string.Join(", ", f.OutputFields.Select(o => "(" + Lit(o.Wire) + ", " + (o.Since is null ? "null" : VersionLiteral(o.Since)) + ", " + (o.Removed is null ? "null" : VersionLiteral(o.Removed)) + ")")))
                        .Append("]),\n");
                }
                code.Append("        }, global::System.StringComparer.Ordinal),\n");
            }
        }
        code.Append("    });\n}\n");
        return code.ToString();
    }

    /// <summary>
    /// A select option whose field list the client checks before it sends: the field, its member on the get's parameters,
    /// and whether the list differs between versions, so the check needs the server's version.
    /// </summary>
    private sealed record CheckedSelect(FieldDescription Field, string Member, bool VariesByVersion);

    /// <summary>The select options of <paramref name="m"/>'s get parameters that carry a field list (<c>outputFields</c>).</summary>
    private ImmutableArray<CheckedSelect> CheckedSelects(MethodDescription m)
    {
        string p = m.Parameters;
        string? record = p.StartsWith("object:", StringComparison.Ordinal) ? p[7..] : null;
        if (record is null || !_types.TryGetValue(record, out TypeDescription? t) || t.Role != "get") return [];
        return [.. t.Fields
            .Where(f => f.OutputFields.Length > 0 && f.Kind.StartsWith(ZabbixTypedFields.Output, StringComparison.Ordinal))
            .Select(f => new CheckedSelect(f, Member(f.Name), f.OutputFieldsSince is not null || f.OutputFields.Any(o => o.Since is not null || o.Removed is not null)))];
    }

    /// <summary>
    /// The select check: before sending, a select option's field list that names a field the option does not take is refused
    /// with <see cref="ArgumentException"/>, naming the field and the list (<c>ZabbixApiMethods.EnsureOutputFields</c>). The
    /// server's version is asked for only for an option whose list differs between versions, and only when it names fields.
    /// </summary>
    private static void EmitOutputChecks(StringBuilder code, string method, ImmutableArray<CheckedSelect> selects)
    {
        foreach (CheckedSelect select in selects)
        {
            FieldDescription f = select.Field;
            if (f.Deprecated is not null) code.Append("#pragma warning disable ZBX1001 // a deprecated select is still checked where the server takes it\n");
            string read = "parameters." + select.Member;
            string call = "global::Community.Zabbix.ZabbixApiMethods.EnsureOutputFields(" + method + ", " + Lit(f.Wire) + ", " + read + ", ";
            if (select.VariesByVersion)
                code.Append("        if (").Append(read).Append("?.Fields is not null) ").Append(call).Append("await ApiVersion(cancellationToken).ConfigureAwait(false), nameof(parameters));\n");
            else
                code.Append("        ").Append(call).Append("null, nameof(parameters));\n");
            if (f.Deprecated is not null) code.Append("#pragma warning restore ZBX1001\n");
        }
    }

    /// <summary>
    /// A field the client checks against the server's version before it sends: the first version that takes it, the first
    /// that no longer does (or null), the member that holds it, and whether that member is a <c>ZabbixOptional&lt;T&gt;</c>,
    /// which is set when it <c>IsSent</c>.
    /// </summary>
    private sealed record GatedField(FieldDescription Field, string Since, string? Removed, string Member, bool Optional, string? Condition = null);

    /// <summary>
    /// The fields of <paramref name="m"/>'s request or get parameters that not every version it exists in takes: a get
    /// option newer than its get, or gone from it, and a request field a version refuses (<c>refused</c>). The extractor
    /// reads the options each version's get accepts, so an option missing from a version is a fact; a get that lets
    /// unexpected options through ignores it, and a dropped filter widens the read. A request field's other edges are the
    /// server's to judge, because a request's absence from a version's rules proves nothing: 7.0 validates
    /// <c>map.create</c>'s <c>links</c> by hand (CMap.php 7.0:582-603), though only 7.4's rules name them.
    /// </summary>
    private ImmutableArray<GatedField> VersionedFields(ServiceDescription service, MethodDescription m)
    {
        string p = m.Parameters;
        string? record = p.StartsWith("list:object:", StringComparison.Ordinal) ? p[12..] : p.StartsWith("object:", StringComparison.Ordinal) ? p[7..] : null;
        if (record is null || !_types.TryGetValue(record, out TypeDescription? t)) return [];
        bool get = t.Role == "get";
        string arrived = m.Since ?? service.Since ?? api.Oldest;
        string? left = m.Removed ?? service.Removed;
        var gated = new List<GatedField>();
        foreach (FieldDescription f in t.Fields)
        {
            // what changes the reply's shape is no member of a get's parameters, and every version takes it
            if (get && s_replyShapes.Contains(f.Wire)) continue;
            string since = get && f.Since is { } s && VersionOrder(s) > VersionOrder(arrived) ? s : arrived;
            string? removed = f.Removed is { } r && (f.Refused || get) && (left is null || VersionOrder(r) < VersionOrder(left)) ? r : null;
            if (since == arrived && removed is null) continue;
            string member = Member(get && s_commonGetOptions.TryGetValue(f.Wire, out string? common) ? common : f.Name);
            gated.Add(new(f, since, removed, member, IsOptional(f, f.Required)));
        }
        // Unioning versions of a get also unions the fields inside filter and search. A server with an
        // older table may accept and discard one of these fields. Keep its dotted path in the public table.
        if (get && t.GetParameters && ModelOf(t) is { } model)
        {
            foreach (FieldDescription option in t.Fields.Where(f => f.Wire is "filter" or "search"))
            {
                bool search = option.Wire == "search";
                foreach (FieldDescription field in model.Fields)
                {
                    string? since = field.Since;
                    // The certificate fields exist on older proxies, but only 8.0 accepts a substring search.
                    if (search && m.Api == "proxy.get" && field.Wire is "tls_issuer" or "tls_subject") since = "8.0";
                    if (since is null || VersionOrder(since) <= VersionOrder(arrived)) continue;
                    if ((search ? t.Searchable : t.Filterable) is { Length: > 0 } allowed && !allowed.Contains(field.Wire)) continue;
                    if (field.Kind.StartsWith("list:", StringComparison.Ordinal) || field.Kind.StartsWith("object:", StringComparison.Ordinal)) continue;
                    gated.Add(new(field with { Wire = option.Wire + "." + field.Wire }, since, null,
                        search ? "Search" : "Filter", false, field.Wire));
                }
            }
        }
        return [.. gated];
    }

    private static long VersionOrder(string version)
    {
        string[] parts = version.Split('.');
        return long.Parse(parts[0], CultureInfo.InvariantCulture) * 1000 + (parts.Length > 1 ? long.Parse(parts[1], CultureInfo.InvariantCulture) : 0);
    }

    /// <summary>
    /// The field gate: before sending, a request (or get's parameters) that sets a field the server's version does not
    /// take is refused here, naming the version it arrived in, or the one it left in and the field to send instead
    /// (<see cref="VersionedFields"/>; <c>ZabbixApiMethods.EnsureFieldSupported</c>). The version is only asked for when
    /// such a field is set. <paramref name="subject"/> is the expression each check reads the fields from (one request,
    /// or the loop variable over <paramref name="loopOver"/>).
    /// </summary>
    private static void EmitFieldGate(StringBuilder code, string method, ImmutableArray<GatedField> refused, string subject, string? loopOver, string? loopType, bool nullable)
    {
        if (refused.IsEmpty) return;
        string Read(GatedField f) => subject + (nullable ? "?." : ".") + f.Member;
        // a ZabbixOptional<T> is a struct, set when it is sent; any other member is set when it isn't null
        string Set(GatedField f) => f.Condition is { } wire ? Read(f) + ".ContainsKey(" + Lit(wire) + ")"
            : f.Optional ? Read(f) + ".IsSent" + (nullable ? " == true" : string.Empty) : Read(f) + " is not null";
        // a refused field is API_DEPRECATED before it goes, so its member is [Obsolete]: reading it is the point
        code.Append("#pragma warning disable ZBX1001\n");
        string indent = "        ";
        // The version is asked for once, and only when a gated field is set: one test over every gated field, then
        // each field's check against that one version (a `fieldServer ??=` per check read as always-null to CA1508 on
        // the first check of a one-request gate)
        string any = string.Join(" || ", refused.Select(Set));
        if (loopOver is not null)
        {
            code.Append(indent).Append("global::System.Version? fieldServer = null;\n");
            code.Append(indent).Append("foreach (").Append(loopType).Append(' ').Append(subject).Append(" in ").Append(loopOver).Append(")\n").Append(indent).Append("{\n");
            indent += "    ";
            code.Append(indent).Append("if (").Append(any).Append(")\n").Append(indent).Append("{\n");
            code.Append(indent).Append("    fieldServer ??= await ApiVersion(cancellationToken).ConfigureAwait(false);\n");
        }
        else
        {
            code.Append(indent).Append("if (").Append(any).Append(")\n").Append(indent).Append("{\n");
            code.Append(indent).Append("    global::System.Version fieldServer = await ApiVersion(cancellationToken).ConfigureAwait(false);\n");
        }
        foreach (GatedField f in refused)
        {
            code.Append(indent).Append("    if (").Append(Set(f)).Append(") global::Community.Zabbix.ZabbixApiMethods.EnsureFieldSupported(").Append(method).Append(", ").Append(Lit(f.Field.Wire))
                .Append(", fieldServer);\n");
        }
        code.Append(indent).Append("}\n");
        if (loopOver is not null) code.Append("        }\n");
        code.Append("#pragma warning restore ZBX1001\n");
    }

    private static string VersionLiteral(string version) => "new global::System.Version(" + version.Replace(".", ", ") + ")";

    // ----- clients -----------------------------------------------------------------------------------------

    private string EmitClient(ServiceDescription service)
    {
        string client = service.Client;
        string summary = "The <c>" + service.Object + "</c> API" + (service.Summary is not null ? ": " + Doc(service.Summary, service.Object) : ".");
        var code = new StringBuilder(Header(api.Range, summary));
        code.Append(Versioning(service.Since, service.Removed, null, string.Empty));
        code.Append("public partial class ").Append(client).Append("\n{\n");
        code.Append("    /// <summary>Over a transport, with the server's API version for the methods that are not in every version.</summary>\n");
        code.Append("    /// <param name=\"transport\">The JSON-RPC transport.</param>\n    /// <param name=\"apiVersion\">The server's API version (<c>apiinfo.version</c>, read once by the caller).</param>\n");
        code.Append("    internal ").Append(client).Append("(global::Community.Zabbix.IZabbixTransport transport, global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task<global::System.Version>> apiVersion)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(transport);\n        global::System.ArgumentNullException.ThrowIfNull(apiVersion);\n        _transport = transport;\n        _apiVersion = apiVersion;\n    }\n\n");
        // the Azure SDK's shape for a client a caller's test substitutes: a protected parameterless constructor beside the
        // internal one the API builds, every call virtual (dotnet-client-constructor-for-mocking), except a read of everything,
        // which calls the parameters' overload beside it: the Framework Design Guidelines make only the longest overload virtual
        code.Append("    /// <summary>For a type that derives from this client to substitute it in a test; every call is virtual, or calls one that is. A client built\n");
        code.Append("    /// this way has no transport, so a call it does not override fails.</summary>\n");
        code.Append("    protected ").Append(client).Append("()\n    {\n    }\n\n");
        // null only in a client built for mocking: a call it doesn't override says so, as the hand-written clients and resources do
        const string VersionRead = "global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task<global::System.Version>>";
        const string Mocked = "throw new global::System.InvalidOperationException(\"The client was built for mocking, and this member is not overridden.\")";
        code.Append("    private readonly global::Community.Zabbix.IZabbixTransport? _transport;\n\n");
        code.Append("    private readonly ").Append(VersionRead).Append("? _apiVersion;\n\n");
        code.Append("    /// <summary>The transport every call goes through.</summary>\n    internal global::Community.Zabbix.IZabbixTransport Transport => _transport ?? ").Append(Mocked).Append(";\n\n");
        code.Append("    /// <summary>The server's API version, for the version gate.</summary>\n    internal ").Append(VersionRead).Append(" ApiVersion => _apiVersion ?? ").Append(Mocked).Append(";\n\n");
        code.Append("    /// <summary>How the client splits a call over several objects unless the call says otherwise (<see cref=\"global::Community.Zabbix.ZabbixClientOptions.Batch\"/>).</summary>\n");
        code.Append("    internal global::Community.Zabbix.ZabbixBatchOptions? BatchDefaults => _transport?.Batch;\n");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (MethodDescription method in service.Methods)
        {
            if (!names.Add(method.Name))
            {
                _problems.Add(new(ZabbixDiagnostics.MethodCollision, $"two methods of {service.Object} are both named {method.Name}; name one at schema/overlay.json#/methods/{Pointer(method.Api)}/name", service.Object, method.Api));
                continue;
            }
            EmitMethod(code, service, method);
        }
        code.Append("}\n");
        if (service.Object == "host" && _types.TryGetValue("HostGetParameters", out TypeDescription? host)) EmitHostReadOptions(code, host);
        return code.ToString();
    }

    // A scoped host read owns its predicate. Expose only the output and related records the caller can select.
    private void EmitHostReadOptions(StringBuilder code, TypeDescription host)
    {
        const string Parameters = "global::Community.Zabbix.Requests.ZabbixHostGetParameters";
        code.Append("\n/// <summary>The fields and related objects to include when reading one host.</summary>\n");
        code.Append("public sealed class ZabbixHostReadOptions\n{\n");
        code.Append("    private readonly ").Append(Parameters).Append(" _parameters;\n");
        code.Append("    internal ZabbixHostReadOptions(").Append(Parameters).Append(" parameters) => _parameters = parameters;\n");
        foreach (FieldDescription field in host.Fields)
        {
            if (field.Wire is not ("output" or "limitSelects") && !field.Wire.StartsWith("select", StringComparison.Ordinal)) continue;
            string member = Member(field.Name);
            string? type = ClrType(field.Kind, "HostGetParameters", field.Wire);
            if (type is null) continue;
            code.Append("\n    /// <inheritdoc cref=\"").Append(Parameters).Append('.').Append(member).Append("\"/>\n");
            code.Append(Versioning(field.Since, field.Removed, field.Replacement is null ? null : "use " + field.Replacement, "    "));
            if (field.Deprecated is not null) code.Append("    ").Append(Deprecation(field, host)).Append('\n');
            code.Append("    public ").Append(type).Append("? ").Append(member).Append(" { get => _parameters.").Append(member)
                .Append("; set => _parameters.").Append(member).Append(" = value; }\n");
        }
        code.Append("}\n");
    }

    private bool Gated(ServiceDescription service, MethodDescription m)
        => (m.Since ?? service.Since) is string since && since != api.Oldest || (m.Removed ?? service.Removed) is not null;

    private void EmitMethod(StringBuilder code, ServiceDescription service, MethodDescription m)
    {
        if (m.Shape is "get-list" or "get-object")
        {
            EmitGet(code, service, m);
            return;
        }
        string? type;
        string name;
        string argument;
        string info;
        bool optional = false;
        string doc;
        string? batchElement = null;
        if (m.Parameters == "none")
        {
            (type, name, argument, info, doc) = (null, string.Empty, "global::Community.Zabbix.ZabbixIds.EmptyObject", Root("global::System.Text.Json.JsonElement"), string.Empty);
        }
        else if (m.Parameters is "list:id" or "list:string")
        {
            type = m.Parameters == "list:id" ? "global::System.Collections.Generic.IEnumerable<" + TakenId(service, m) + ">" : "global::System.Collections.Generic.IEnumerable<string>";
            (name, argument, info, doc) = ("ids", "ids", Root(type), "The ids of the objects <c>" + m.Api + "</c> acts on.");
        }
        else if (m.Parameters.StartsWith("object:", StringComparison.Ordinal) || m.Parameters.StartsWith("list:object:", StringComparison.Ordinal))
        {
            bool list = m.Parameters.StartsWith("list:", StringComparison.Ordinal);
            string record = list ? m.Parameters[12..] : m.Parameters[7..];
            type = ClrType("object:" + record, service.Object, m.Api);
            if (type is null) return;
            // The request is always the caller's to give, even when none of its fields is required: a default argument is
            // compiled into the caller (overloads, not defaults), and hostinterface.replacehostinterfaces sent with none
            // could only fail.
            (name, argument, info, doc) = ("request", "request", Root(type), "The fields <c>" + m.Api + "</c> takes.");
            if (list && m.Batch) batchElement = type;
        }
        else if (m.Parameters == "json")
        {
            type = "global::System.Text.Json.JsonElement";
            (name, argument, info, doc) = ("parameters", "parameters", Root(type), "The parameters <c>" + m.Api + "</c> takes, as the API documents them.");
        }
        else
        {
            _problems.Add(new(ZabbixDiagnostics.UnknownKind, $"'{m.Parameters}' is not a parameter kind the generator knows", service.Object, m.Api));
            return;
        }
        (string ReturnType, string? ResultInfo, Func<string, string> Body, string Returns)? result = Result(service, m);
        if (result is null) return;
        bool deletesOne = m.Parameters == "list:id" && m.Name.StartsWith("Delete", StringComparison.Ordinal) && m.Result.StartsWith("ids:", StringComparison.Ordinal);
        bool overloaded = deletesOne || batchElement is not null;
        // one object of a method that takes several: one id back (Azure's general-client-standardize-verbs)
        EmitOne(code, service, m, type, name, argument, info, optional, doc, batchElement is not null && OneId(service, m) is { } one ? one : result.Value, many: false, overloaded);
        if (deletesOne)
        {
            string own = TakenId(service, m);
            string Ids = "global::System.Collections.Generic.IEnumerable<" + own + ">";
            EmitOne(code, service, m, own, "id", "new " + own + "[] { id }", Root(Ids), false, "The id of the object <c>" + m.Api + "</c> acts on.",
                ("global::System.Threading.Tasks.Task", null, send => "_ = global::Community.Zabbix.ZabbixIds.ReadOne(await " + send + ".ConfigureAwait(false), " + Lit(m.Result[4..]) + ");", "A task that completes when the server has answered with the object's id."), many: false, overloaded);
        }
        if (batchElement is not null && m.Name == "CreateAsync" && OneId(service, m) is not null) EmitShortCreate(code, service, m, m.Parameters[12..], batchElement);
        if (batchElement is not null)
        {
            string listType = "global::System.Collections.Generic.List<" + batchElement + ">";
            EmitOne(code, service, m, "global::System.Collections.Generic.IEnumerable<" + batchElement + ">", "requests", "new " + listType + "(requests)", Root(listType), false, "The objects to send in one <c>" + m.Api + "</c> call, each with the fields it takes.", result.Value, many: true, overloaded);
        }
    }

    // A create from the fields it can't go without, beside the request that has them all: CreateAsync("web-02", [groupId]),
    // as Azure's guidelines ask for the simple case. Too many required fields read worse than the request, a list goes
    // last so a name comes first, and a secret never goes in an argument a log could print.
    private void EmitShortCreate(StringBuilder code, ServiceDescription service, MethodDescription m, string record, string request)
    {
        if (!_types.TryGetValue(record, out TypeDescription? t)) return;
        List<FieldDescription> required = ShortCreateOrder(t.Fields.Where(f => f.Required), f => f.Kind);
        if (required.Count is 0 or > 5 || required.Any(f => f.Secret || f.Kind is "bool" or "apibool")) return;
        if (required is [{ Kind: var only }] && only.StartsWith("list:", StringComparison.Ordinal)) return;
        var parameters = new List<string>();
        var names = new List<string>();
        var fieldDocs = new StringBuilder();
        foreach (FieldDescription field in required)
        {
            string? type = ClrType(field.Kind, t.Name, field.Wire);
            if (type is null) return;
            string member = Member(field.Name);
            string local = Local(member);
            fieldDocs.Append("    /// <param name=\"").Append(local.TrimStart('@')).Append("\">").Append(Doc(DocSentences.Field(field.Summary, member, field.Wire), field.Wire)).Append("</param>\n");
            parameters.Add(type + " " + local);
            names.Add(local);
        }
        string fields = string.Join(", ", parameters);
        string arguments = string.Join(", ", names);
        string returns = "    /// <returns>The id the server answered in <c>" + m.Result[4..] + "</c>: the object the call created.</returns>\n";
        string attributes = Versioning(m.Since, m.Removed, m.Replacement, "    ");
        if (required.Any(f => f.Kind == "string" && Member(f.Name).Contains("Url")))
            attributes += "    " + Suppress("Design", "CA1054:URI-like parameters should not be strings", "The API takes this field as text: it may hold a macro, which isn't a URI.") + "\n";
        string creates = "Creates " + Nouns(service).WithArticle + " from the fields it requires.";
        string summary = "\n    /// <summary>" + creates + " Calls <c>" + m.Api + "</c>" + Traits(m) + " To set more, pass a lambda that sets them, or a <see cref=\"" + request + "\"/>.</summary>\n" + fieldDocs;
        code.Append(summary).Append(TokenDoc).Append(returns).Append(Manual(m)).Append(attributes);
        code.Append("    public virtual global::System.Threading.Tasks.Task<").Append(AnsweredId(service, m.Result[4..])).Append("> CreateAsync(").Append(fields).Append(", ").Append(Token).Append(" cancellationToken = default)\n");
        code.Append("        => CreateAsync(new ").Append(request).Append('(').Append(arguments).Append("), cancellationToken);\n");
        EmitConfiguredCreate(code, m, AnsweredId(service, m.Result[4..]), creates, request, fieldDocs.ToString(), fields, arguments, names, returns, Manual(m) + attributes);
    }

    /// <summary>
    /// A create from the fields it requires and a lambda for the rest, <c>CreateAsync("web-02", [groupId], h =&gt; h.Status =
    /// …)</c>, as a read takes one for its parameters: the request is built from the required values, the lambda sets the
    /// others, and the request's own overload sends it, so a test double that overrides that one serves this too. Its
    /// <see cref="CancellationToken"/> is last and optional (ADR 0013, section 6).
    /// </summary>
    private static void EmitConfiguredCreate(StringBuilder code, MethodDescription m, string id, string creates, string request, string fieldDocs, string fields, string arguments, List<string> names, string returns, string attributes)
    {
        string action = "global::System.Action<" + request + ">";
        string summary = "\n    /// <summary>" + creates + " Calls <c>" + m.Api + "</c> from them, with the others <paramref name=\"configure\"/> sets" + Traits(m) + "</summary>\n"
            + fieldDocs + "    /// <param name=\"configure\">Sets the request's other fields.</param>\n";
        const string NullConfigure = "    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"configure\"/> is <see langword=\"null\"/>.</exception>\n";
        // the request's local can't be named as a required field's parameter is (task.create requires a request)
        string local = "request";
        while (names.Contains("@" + local)) local = "configured" + local[0].ToString().ToUpperInvariant() + local[1..];
        code.Append(summary).Append(TokenDoc).Append(returns).Append(NullConfigure).Append(attributes);
        code.Append("    public virtual global::System.Threading.Tasks.Task<").Append(id).Append("> CreateAsync(").Append(fields).Append(", ").Append(action).Append(" configure, ").Append(Token).Append(" cancellationToken = default)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(configure);\n");
        code.Append("        var ").Append(local).Append(" = new ").Append(request).Append('(').Append(arguments).Append(");\n");
        code.Append("        configure(").Append(local).Append(");\n");
        code.Append("        return CreateAsync(").Append(local).Append(", cancellationToken);\n    }\n");
    }

    // The id type of a service's own objects; a ulong where the object has none (docs/adr/0034-typed-ids.md).
    private string OwnId(ServiceDescription service) => _ids.Of(service.Object) ?? "ulong";

    // The id type of the ids a write answers in a field (hostids): its object's, by the field's name.
    // A write's answer names its own objects, so a field the facts don't name (itemprototype.delete's prototypeids) is
    // the service's own id.
    private string AnsweredId(ServiceDescription service, string field) => _ids.ClrType(service.Object, field) ?? _ids.Of(service.Object) ?? "ulong";

    // The ids a method takes: its object's own, or, for an object with no ids of its own (history.clear takes items), the
    // ids it answers with. A method that answers another id of its object's records than their own takes that one:
    // usermacro.deleteglobal answers globalmacroids, a global macro's id space, where usermacro.delete answers
    // hostmacroids. An answer that names no field of the records (discoveryruleprototype.delete's ruleids) says nothing.
    private string TakenId(ServiceDescription service, MethodDescription m)
    {
        if (!m.Result.StartsWith("ids:", StringComparison.Ordinal)) return OwnId(service);
        string answered = m.Result[4..];
        if (_ids.Of(service.Object) is not { } own) return AnsweredId(service, answered);
        string id = answered.EndsWith("ids", StringComparison.Ordinal) ? answered[..^1] : answered;
        return service.Model is { } model && _types.TryGetValue(model, out TypeDescription? read) && read.Fields.Any(f => f.Kind == "id" && f.Wire == id)
            ? AnsweredId(service, answered)
            : own;
    }

    // The single-object form of a write that answers ids: the one id, checked to be one.
    private (string ReturnType, string? ResultInfo, Func<string, string> Body, string Returns)? OneId(ServiceDescription service, MethodDescription m)
    {
        if (!m.Result.StartsWith("ids:", StringComparison.Ordinal)) return null;
        string field = m.Result[4..];
        string id = AnsweredId(service, field);
        return ("global::System.Threading.Tasks.Task<" + id + ">", null, send => "return global::Community.Zabbix.ZabbixIds.ReadOne" + (id == "ulong" ? string.Empty : "<" + id + ">") + "(await " + send + ".ConfigureAwait(false), " + Lit(field) + ");",
            "The id the server answered in <c>" + field + "</c>: the object the call created or changed.");
    }

    // The result kinds that read a reply with two shapes (docs/generator-diagnostics.md).
    private const string OrEmpty = "or-empty:";
    private const string OrText = "or-text:";

    private (string ReturnType, string? ResultInfo, Func<string, string> Body, string Returns)? Result(ServiceDescription service, MethodDescription m)
    {
        const string Task = "global::System.Threading.Tasks.Task";
        string r = m.Result;
        if (r.StartsWith("ids:", StringComparison.Ordinal))
        {
            string field = r[4..];
            string id = AnsweredId(service, field);
            return (Task + "<global::System.Collections.Generic.IReadOnlyList<" + id + ">>", null, send => "return global::Community.Zabbix.ZabbixIds.Read" + (id == "ulong" ? string.Empty : "<" + id + ">") + "(await " + send + ".ConfigureAwait(false), " + Lit(field) + ");",
                "The ids the server answered in <c>" + field + "</c>: the objects the call created or changed, in the order it took them.");
        }
        if (r == "json")
            return (Task + "<global::System.Text.Json.JsonElement>", null, send => "return await " + send + ".ConfigureAwait(false);", "The result, as the API answered it.");
        if (r == "string")
            return (Task + "<string>", null, send => "return global::Community.Zabbix.ZabbixApiResults.ReadText(await " + send + ".ConfigureAwait(false), " + Lit(m.Api) + ");", "The text the API answered.");
        // a Zabbix version the API answers as its text (apiinfo.version's "8.0.0"): a System.Version (ADR 0013, section 7)
        if (r == "version")
            return (Task + "<global::System.Version>", null, send => "return global::Community.Zabbix.ZabbixApiResults.ReadVersion(await " + send + ".ConfigureAwait(false), " + Lit(m.Api) + ");", "The version the API answered.");
        // a write the API answers with true and nothing else: the answer is checked, and there's nothing to return
        if (r == "true")
            return (Task, null, send => "global::Community.Zabbix.ZabbixApiResults.ReadTrue(await " + send + ".ConfigureAwait(false), " + Lit(m.Api) + ");", "A task that completes when the server has answered <c>true</c>.");
        // a record the API answers as true, or as PHP's empty array, when it has nothing to say: those read as an empty record
        if (r.StartsWith(OrEmpty, StringComparison.Ordinal))
        {
            string? record = ClrType(r[OrEmpty.Length..], service.Object, m.Api);
            if (record is null) return null;
            string info = Root(record);
            return (Task + "<" + record + ">", null, send => "return global::Community.Zabbix.ZabbixApiResults.ReadOrEmpty(await " + send + ".ConfigureAwait(false), " + info + ", " + Lit(m.Api) + ");",
                "The result the API answered; an empty one when the API answered <c>true</c> or an empty list.");
        }
        // a record the API answers as one of its fields' text unless the request asks for the record: or-text:object:X:wire
        if (r.StartsWith(OrText, StringComparison.Ordinal))
        {
            int last = r.LastIndexOf(':');
            string kind = r[OrText.Length..last];
            string wire = r[(last + 1)..];
            string? record = ClrType(kind, service.Object, m.Api);
            if (record is null) return null;
            if (!_types.TryGetValue(kind["object:".Length..], out TypeDescription? type) || type.Fields.FirstOrDefault(f => f.Wire == wire) is not { } field)
            {
                _problems.Add(new(ZabbixDiagnostics.Undeclared, $"'{r}' names a field '{wire}' the record does not declare", service.Object, m.Api));
                return null;
            }
            string info = Root(record);
            string member = Member(field.Name);
            return (Task + "<" + record + ">", null, send => "return global::Community.Zabbix.ZabbixApiResults.ReadOrText(await " + send + ".ConfigureAwait(false), " + info
                + ", static text => new " + record + " { " + member + " = text }, " + Lit(m.Api) + ");",
                "The result the API answered; when the API answered text, a result that holds it in <see cref=\"" + record + "." + member + "\"/>.");
        }
        string? clr = ClrType(r, service.Object, m.Api);
        if (clr is null) return null;
        return (Task + "<" + clr + ">", Root(clr), send => "return await " + send + ".ConfigureAwait(false);", "The result the API answered.");
    }

    // a batched overload's documentation: the one call's, and the batch failure after what it returns
    private static string WithBatchThrows(string details, string throws)
    {
        int cut = details.IndexOf("</returns>\n", StringComparison.Ordinal) + "</returns>\n".Length;
        return details.Substring(0, cut) + throws + details.Substring(cut);
    }

    private void EmitOne(StringBuilder code, ServiceDescription service, MethodDescription m, string? parameterType, string parameterName, string argument,
        string info, bool optional, string doc, (string ReturnType, string? ResultInfo, Func<string, string> Body, string Returns) result, bool many, bool overloaded)
    {
        string send = "Transport.SendAsync(" + Lit(m.Api) + ", " + argument + ", " + info + (result.ResultInfo is null ? string.Empty : ", " + result.ResultInfo) + ", cancellationToken)";
        bool gated = Gated(service, m);
        string name = CodeText.Identifier(m.Name);
        string summary = "\n    /// <summary>" + Led(Lead(service, m, many ? "requests" : parameterName), "<c>" + m.Api + "</c>" + (many ? " for several at once" : string.Empty) + Traits(m)) + "</summary>\n";
        string parameterDoc = parameterType is null ? string.Empty : "    /// <param name=\"" + parameterName + "\">" + doc + "</param>\n";
        ImmutableArray<GatedField> gatedFields = parameterType is not null && (parameterName == "request" || parameterName == "requests") ? VersionedFields(service, m) : [];
        string details = "    /// <returns>" + result.Returns + "</returns>\n" + Throws(m.Api, gated && m.Emulation is null, gatedFields)
            + Remarks(m, gated && m.Emulation is not null)
            + (parameterName == "id" && m.Name == "DeleteAsync" ? Example("await zabbix." + service.Property + ".DeleteAsync(" + Variable(service) + "Id);") : string.Empty)
            + Manual(m) + Versioning(m.Since, m.Removed, m.Replacement, "    ");
        // A target-typed request, CreateAsync(new("web-02", [groupId]) { … }), converts to every parameter type there is, the
        // several's list and a short create's first field among them, so the one request's overloads go first: the
        // compiler's tie-break for an overload added beside others (OverloadResolutionPriorityAttribute).
        if (overloaded && parameterName == "request") details += "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]\n";
        // One, several and the one-id delete overload one verb, and each takes an optional CancellationToken last (ADR 0013,
        // section 6).
        // A list of ids or of requests that answers ids splits into batches (ZabbixBatchOptions): the public overloads take
        // the options, a lambda over them, or neither (the client's), and each batch goes through the one call below
        const string Answers = "global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<";
        bool batched = parameterType is not null && (many || (parameterName == "ids" && m.Parameters == "list:id")) && result.ReturnType.StartsWith(Answers, StringComparison.Ordinal);
        if (batched)
        {
            string item = parameterType![(parameterType!.IndexOf('<') + 1)..^1];
            string core = name.Substring(0, name.Length - "Async".Length) + "InOneCallAsync";
            const string OptionsDoc = "    /// <param name=\"options\">How to split the call into batches; <see langword=\"null\"/> for the client's (<see cref=\"global::Community.Zabbix.ZabbixClientOptions.Batch\"/>).</param>\n";
            const string ConfigureDoc = "    /// <param name=\"configure\">Sets how to split the call into batches, starting from the client's options (<see cref=\"global::Community.Zabbix.ZabbixClientOptions.Batch\"/>).</param>\n";
            const string BatchThrows = "    /// <exception cref=\"global::Community.Zabbix.ZabbixBatchException\">The call was split into batches, and one failed: the exception names what succeeded, what failed and what wasn't sent.</exception>\n";
            string signature = "    public virtual " + result.ReturnType + " " + name + "(" + parameterType + " " + parameterName + ", ";
            code.Append(summary).Append(parameterDoc).Append(TokenDoc).Append(details);
            code.Append(signature).Append(Token).Append(" cancellationToken = default)\n");
            code.Append("        => ").Append(name).Append('(').Append(parameterName).Append(", BatchDefaults, cancellationToken);\n");
            code.Append(summary).Append(parameterDoc).Append(OptionsDoc).Append(TokenDoc).Append(WithBatchThrows(details, BatchThrows));
            code.Append(signature.Replace("public virtual ", "public virtual async ")).Append("global::Community.Zabbix.ZabbixBatchOptions? options, ").Append(Token).Append(" cancellationToken = default)\n    {\n");
            code.Append("        global::System.ArgumentNullException.ThrowIfNull(").Append(parameterName).Append(");\n");
            code.Append("        return await global::Community.Zabbix.ZabbixBatches.RunAsync(").Append(Lit(m.Api)).Append(", global::System.Linq.Enumerable.ToList(").Append(parameterName).Append("), options ?? BatchDefaults, (batch, token) => ")
                .Append(core).Append("(batch, token), cancellationToken).ConfigureAwait(false);\n    }\n");
            code.Append(summary).Append(parameterDoc).Append(ConfigureDoc).Append(TokenDoc).Append(WithBatchThrows(details, BatchThrows));
            code.Append(signature).Append("global::System.Action<global::Community.Zabbix.ZabbixBatchOptions> configure, ").Append(Token).Append(" cancellationToken = default)\n");
            code.Append("        => ").Append(name).Append('(').Append(parameterName).Append(", global::Community.Zabbix.ZabbixBatchOptions.From(BatchDefaults, configure), cancellationToken);\n");
            code.Append("\n    // one batch of ").Append(m.Api).Append(", in one call\n");
            code.Append("    private async ").Append(result.ReturnType).Append(' ').Append(core).Append("(global::System.Collections.Generic.IEnumerable<").Append(item).Append("> ").Append(parameterName).Append(", ");
            parameterType = "global::System.Collections.Generic.IEnumerable<" + item + ">";
        }
        else
        {
            code.Append(summary).Append(parameterDoc).Append(TokenDoc).Append(details);
            code.Append("    public virtual async ").Append(result.ReturnType).Append(' ').Append(name).Append('(');
        }
        if (parameterType is not null && !batched)
            code.Append(parameterType).Append(optional ? "? " : " ").Append(parameterName).Append(optional ? " = null" : string.Empty).Append(", ");
        code.Append(Token).Append(batched ? " cancellationToken)\n    {\n" : " cancellationToken = default)\n    {\n");
        if (parameterType is not null && !optional && !parameterType.EndsWith("JsonElement", StringComparison.Ordinal) && parameterType != "ulong" && parameterType != OwnId(service) && parameterType != TakenId(service, m))
            code.Append("        global::System.ArgumentNullException.ThrowIfNull(").Append(parameterName).Append(");\n");
        ImmutableArray<GatedField> refused = gatedFields;
        if (!refused.IsEmpty && many)
        {
            // several requests: read once into the list that is sent, and check every one of them
            string element = parameterType![(parameterType!.IndexOf('<') + 1)..^1];
            code.Append("        global::System.Collections.Generic.List<").Append(element).Append("> all = ").Append(argument).Append(";\n");
            send = send.Replace(argument, "all");
            EmitFieldGate(code, Method(service, m), refused, "each", "all", element, nullable: false);
        }
        else if (!refused.IsEmpty)
        {
            EmitFieldGate(code, Method(service, m), refused, parameterName, null, null, nullable: optional);
        }
        // A delete's one-id overload stands for the ids overload, and so does its emulation: the ids emulation, given the one id.
        bool oneOfIds = parameterName == "id";
        if (gated)
        {
            code.Append("        global::System.Version server = await ApiVersion(cancellationToken).ConfigureAwait(false);\n");
            if (m.Emulation is not null && !many && parameterType is not null && oneOfIds)
            {
                code.Append("        if (!global::Community.Zabbix.ZabbixApiMethods.Supports(").Append(Method(service, m)).Append(", server))\n        {\n");
                code.Append("            _ = await ").Append(m.Emulation).Append("(new ").Append(OwnId(service)).Append("[] { id }, server, cancellationToken).ConfigureAwait(false);\n");
                code.Append("            return;\n        }\n");
            }
            else if (m.Emulation is not null && !many && parameterType is not null)
            {
                code.Append("        if (!global::Community.Zabbix.ZabbixApiMethods.Supports(").Append(Method(service, m)).Append(", server))\n");
                // The emulation's parameter is never optional (it always has a request to work from); an optional public
                // parameter defaults it here, the same default the direct call below uses.
                code.Append("            return await ").Append(m.Emulation).Append('(').Append(parameterName).Append(optional ? " ?? new()" : string.Empty).Append(", server, cancellationToken).ConfigureAwait(false);\n");
            }
            else if (m.Emulation is not null && many && m.Result.StartsWith("ids:", StringComparison.Ordinal))
            {
                // Several requests: the emulation of several, all at once, so the server checks them together as the removed
                // method checked its batch (one request after another would fail a batch that is only valid whole, such as
                // a swap of the default interface); it answers with their ids in the order asked.
                code.Append("        if (!global::Community.Zabbix.ZabbixApiMethods.Supports(").Append(Method(service, m)).Append(", server))\n");
                code.Append("            return await ").Append(m.Emulation).Append('(').Append(refused.IsEmpty ? argument : "all").Append(", server, cancellationToken).ConfigureAwait(false);\n");
            }
            else
            {
                code.Append("        global::Community.Zabbix.ZabbixApiMethods.EnsureSupported(").Append(Method(service, m)).Append(", server);\n");
            }
        }
        code.Append("        ").Append(result.Body(send)).Append("\n    }\n");
        if (m.Emulation is not null && !many && parameterType is not null && !oneOfIds)
        {
            code.Append("\n    // What stands in for ").Append(m.Api).Append(" where the server no longer has it: hand-written beside the client (src/Zabbix.Sdk).\n");
            code.Append("    private partial ").Append(result.ReturnType).Append(' ').Append(m.Emulation).Append('(').Append(parameterType).Append(' ').Append(parameterName).Append(", global::System.Version server, global::System.Threading.CancellationToken cancellationToken);\n");
        }
        else if (m.Emulation is not null && many && m.Result.StartsWith("ids:", StringComparison.Ordinal))
        {
            string element = parameterType![(parameterType!.IndexOf('<') + 1)..^1];
            code.Append("\n    // What stands in for ").Append(m.Api).Append(" of several where the server no longer has it: hand-written beside the client (src/Zabbix.Sdk).\n");
            code.Append("    private partial ").Append(result.ReturnType).Append(' ').Append(m.Emulation).Append("(global::System.Collections.Generic.IReadOnlyList<").Append(element)
                .Append("> requests, global::System.Version server, global::System.Threading.CancellationToken cancellationToken);\n");
        }
    }

    private static string Traits(MethodDescription m)
    {
        var parts = new List<string> { m.IsRead ? "reads" : m.Idempotent ? "safe to repeat" : "writes" };
        if (!m.RequiresAuthentication) parts.Add("no session");
        return " (" + string.Join(", ", parts) + ").";
    }

    /// <summary>
    /// The exceptions a generated call documents: one block, what every call through the transport can throw
    /// (<c>IZabbixTransport</c>'s outcomes: the server's error answer, the HTTP exchange failing, the deadline passing, a
    /// reply that isn't the answer, a result the model can't read), and <c>ZabbixVersionException</c> where the client
    /// checks the server's version first, for the method itself or for a field the version does not take. The
    /// hand-written calls (<c>ZabbixItemClient.CreateAsync</c>, <c>ZabbixClient.SendAsync</c>) copy the block.
    /// </summary>
    private static string Throws(string api, bool methodGated, ImmutableArray<GatedField> gatedFields)
    {
        var code = new StringBuilder();
        code.Append("    /// <exception cref=\"global::Community.Zabbix.ZabbixApiException\">The server answered <c>").Append(api).Append("</c> with an error (<see cref=\"global::Community.Zabbix.ZabbixApiException.Kind\"/> classifies it).</exception>\n");
        code.Append("    /// <exception cref=\"global::System.Net.Http.HttpRequestException\">The request could not be sent, or the server answered with an HTTP failure status.</exception>\n");
        code.Append("    /// <exception cref=\"global::System.TimeoutException\">The reply did not arrive within the call's deadline (<see cref=\"global::Community.Zabbix.ZabbixClientOptions.Timeouts\"/>).</exception>\n");
        code.Append("    /// <exception cref=\"global::System.IO.InvalidDataException\">The reply is not the API's answer to this request.</exception>\n");
        code.Append("    /// <exception cref=\"global::System.Text.Json.JsonException\">The result is not what the model reads.</exception>\n");
        string fields = string.Join(", ", gatedFields.Select(f => "<c>" + f.Field.Wire + "</c>"));
        if (methodGated)
            code.Append("    /// <exception cref=\"global::Community.Zabbix.ZabbixVersionException\">The server's version does not have <c>").Append(api).Append("</c>")
                .Append(gatedFields.IsEmpty ? "." : ", or does not take a field that is set (" + fields + ").").Append("</exception>\n");
        else if (!gatedFields.IsEmpty)
            code.Append("    /// <exception cref=\"global::Community.Zabbix.ZabbixVersionException\">A field is set that the server's version does not take (").Append(fields).Append(").</exception>\n");
        return code.ToString();
    }

    /// <summary>
    /// The remarks of a generated call: the emulation where the server no longer has the method, and the Zabbix frontend
    /// class that implements it, named without a line number (a line moves with every Zabbix release).
    /// </summary>
    private static string Remarks(MethodDescription m, bool emulated, bool paged = false, string? enumeratedBy = null, string? enumeratedWith = null, string? byIds = null)
    {
        string? implementation = m.Source is { } source ? source.Split(':')[0] : null;
        implementation = implementation?[(implementation.LastIndexOf('/') + 1)..];
        var sentences = new List<string>();
        if (emulated)
            sentences.Add("Where the server no longer has <c>" + m.Api + "</c>, the change is made with the methods it has, in calls that are not one "
                + "transaction: a change someone else makes between them can be undone, or can fail this call after it wrote (the SDK's known limitations, Behaviour).");
        if (paged) sentences.Add(enumeratedWith is null ? OnePage : enumeratedBy is not null ? EnumeratedPage(enumeratedBy, enumeratedWith) : byIds is not null ? EnumeratedByIdsPage(byIds, enumeratedWith) : OnePage);
        if (implementation is not null) sentences.Add("The Zabbix frontend implements <c>" + m.Api + "</c> in <c>" + implementation + "</c>.");
        return sentences.Count == 0 ? string.Empty : "    /// <remarks>" + string.Join(" ", sentences) + "</remarks>\n";
    }

    /// <summary>
    /// Why a list read is one reply and not a pageable sequence: the <c>.get</c> grammar has <c>limit</c> but no offset
    /// and no comparison operator, so no cursor can be built over it (decisions.md, "A list read is one reply"); EnumeratedByIdsPage names the paged form a get with ids has (ADR 0033).
    /// </summary>
    internal const string OnePage = "The reply is read whole, bounded by <see cref=\"global::Community.Zabbix.ZabbixClientOptions.MaxResponseContentBytes\"/>; "
        + "there is no paged form, because the API's <c>.get</c> has a <c>limit</c> but no offset or cursor to continue from. "
        + "Narrow a large read with the parameters.";

    /// <summary>
    /// A list read of a client whose <c>.get</c> has a moving filter: still one reply, and its remarks name the method that
    /// reads page by page (ADR 0018, section 6).
    /// </summary>
    internal static string EnumeratedPage(string cursor, string parameters) => "The reply is read whole, bounded by <see cref=\"global::Community.Zabbix.ZabbixClientOptions.MaxResponseContentBytes\"/>; "
        + "<see cref=\"EnumerateAsync(" + parameters.Replace("global::", string.Empty) + ", System.Threading.CancellationToken)\"/> reads what the parameters select page by page instead, on the API's moving filter <c>" + cursor + "</c>.";

    private void EmitGet(StringBuilder code, ServiceDescription service, MethodDescription m)
    {
        string record = m.Parameters.StartsWith("object:", StringComparison.Ordinal) ? m.Parameters[7..] : m.Parameters;
        string? parameters = ClrType("object:" + record, service.Object, m.Api);
        string? result = ClrType(m.Result, service.Object, m.Api);
        if (parameters is null || result is null) return;
        bool gated = Gated(service, m);
        string gate = gated ? "        global::Community.Zabbix.ZabbixApiMethods.EnsureSupported(" + Method(service, m) + ", await ApiVersion(cancellationToken).ConfigureAwait(false));\n" : string.Empty;
        ImmutableArray<GatedField> refused = VersionedFields(service, m);
        // a .get with a required option (hostdashboard.get's hostids) has no "everything" call: the parameters are required
        bool required = _types.TryGetValue(record, out TypeDescription? described) && described.Fields.Any(f => f.Required);
        bool one = m.Shape == "get-object";
        string selected = one ? "The object, as the server answered it." : "The objects the parameters select, in the order the server answered them; empty when none matches.";
        // what every version would answer differently is refused before it's sent: an empty list in the filter (7.0 skips
        // the field and returns everything, zbx_empty in CApiService.php 7.0:1035-1039; 7.4 and 8.0 match nothing,
        // db.inc.php 8.0:492-494), and a limit below 1 (the older gets read it as none, CHost.php 8.0:461; the strict ones
        // refuse it, CEvent.php 8.0:106)
        bool filtered = described is not null && described.Fields.Any(f => f.Wire == "filter" && f.Kind == "filter");
        PagedRead? enumerated = m.Shape == "get-list" ? Enumerated(service, m, described) : null;
        IdPagedRead? byIds = enumerated is null ? EnumeratedByIds(service, m, described) : null;
        FieldDescription? limit = described?.Fields.FirstOrDefault(f => f.Wire == "limit" && f.Kind == "int");
        string checks = (filtered ? "        global::Community.Zabbix.ZabbixGetConditions.ThrowIfEmptyList(parameters.Filter, nameof(parameters));\n" : string.Empty)
            + (limit is not null ? "        if (parameters." + Member(limit.Name) + " is < 1) throw new global::System.ArgumentOutOfRangeException(nameof(parameters), parameters." + Member(limit.Name) + ", \"A limit is at least 1: Zabbix 7.x reads a lower one as no limit and its stricter gets refuse it; leave it unset for no limit.\");\n" : string.Empty);
        string selection = m.Api is "item.get" or "discoveryrule.get" or "image.get" or "script.get" or "template.get"
            or "user.get" or "usermacro.get" or "history.get" or "event.get"
            ? "        global::Community.Zabbix.ZabbixReadConditions.Validate(parameters);\n" : string.Empty;
        // a select option's field list the option does not take is refused too (EmitOutputChecks): one ArgumentException says both
        ImmutableArray<CheckedSelect> selects = CheckedSelects(m);
        string[] arguments = [.. new[]
        {
            filtered ? "A field of the filter is an empty list: Zabbix 7.0 reads it as no condition and returns everything, 7.4 and later as matching nothing, so it's refused before it's sent; leave the field unset instead." : null,
            selection.Length == 0 ? null : "A condition or sort cannot be applied reliably by this method in the selected mode.",
            selects.IsEmpty ? null : (filtered ? "Or a" : "A") + " select option's field list names a field the option does not take, which the server would refuse; the message names the fields it takes.",
        }.OfType<string>()];
        string argumentDoc = arguments.Length == 0 ? string.Empty : "    /// <exception cref=\"global::System.ArgumentException\">" + string.Join(" ", arguments) + "</exception>\n";
        string checksDoc = argumentDoc
            + (limit is not null ? "    /// <exception cref=\"global::System.ArgumentOutOfRangeException\">The limit is below 1, which Zabbix 7.x reads as no limit and its stricter gets refuse.</exception>\n" : string.Empty);
        var body = new StringBuilder(checks).Append(selection).Append(gate);
        EmitFieldGate(body, Method(service, m), refused, "parameters", null, null, nullable: false);
        EmitOutputChecks(body, Method(service, m), selects);
        string validation = body.ToString();
        body.Append("        return await Transport.SendAsync(").Append(Lit(m.Api)).Append(", parameters, ").Append(Root(parameters)).Append(", ").Append(Root(result)).Append(", cancellationToken).ConfigureAwait(false);\n");
        (string noun, string nouns, _) = Nouns(service);
        string client = "zabbix." + service.Property;
        string found = Local(service.Property);
        found = found.StartsWith("@", StringComparison.Ordinal) ? found.Substring(1) + "Records" : found;
        EmitReads(code, new Reads(
            one ? "GetAsync" : "ListAsync", parameters, "global::System.Threading.Tasks.Task<" + result + ">", required,
            Everything: (one ? "Reads the " + noun + "." : "Reads every " + noun + ", as one reply.") + " Calls <c>" + m.Api + "</c>" + Traits(m),
            EverythingReturns: one ? "The object, as the server answered it." : "The objects, in the order the server answered them; empty when there are none.",
            Selecting: (one ? "Reads the " + noun + "." : "Reads the " + nouns + " that the parameters select, as one reply.") + " Calls <c>" + m.Api + "</c>" + Traits(m),
            Configured: (one ? "Reads the " + noun + "." : "Reads the " + nouns + " that the parameters select, as one reply.") + " Calls <c>" + m.Api + "</c> with the parameters <paramref name=\"configure\"/> fills" + Traits(m)
                + (described is not null && Queried(described) is not null ? " A LINQ query, <c>" + client + ".Where(…)</c>, is the usual way to write this read; use this form to set the API's own parameters by name." : string.Empty),
            ParametersDoc: "What to select and what to return.",
            Returns: selected,
            Details: checksDoc + Throws(m.Api, gated, refused) + Remarks(m, emulated: false, paged: m.Shape == "get-list", enumeratedBy: enumerated?.From.Wire, enumeratedWith: parameters, byIds: byIds?.Ids.Wire) + Manual(m),
            Attributes: Versioning(m.Since, m.Removed, m.Replacement, "    "),
            EverythingExample: Example("var " + found + " = await " + client + (one ? ".GetAsync();" : ".ListAsync();")),
            ConfiguredExample: limit is null ? string.Empty : Example("// at most 10, with every field", "var " + found + " = await " + client + ".ListAsync(q =>", "{", "    q.Output = ZabbixOutput.Extend;", "    q." + Member(limit.Name) + " = 10;", "});")), body.ToString());
        if (m.Shape != "get-list" || !_types.ContainsKey(record)) return;
        if (!required) EmitGetById(code, service, m, record, parameters, result);
        if (enumerated is not null) EmitEnumerate(code, service, m, enumerated, parameters, required, Throws(m.Api, gated, refused));
        else if (byIds is not null) EmitEnumerateByIds(code, service, m, byIds, parameters, required, validation, argumentDoc + Throws(m.Api, gated, refused));
        if (m.Count)
        {
            var count = new StringBuilder(filtered ? "        global::Community.Zabbix.ZabbixGetConditions.ThrowIfEmptyList(parameters.Filter, nameof(parameters));\n" : string.Empty).Append(selection).Append(gate);
            EmitFieldGate(count, Method(service, m), refused, "parameters", null, null, nullable: false);
            EmitOutputChecks(count, Method(service, m), selects);
            count.Append("        return global::Community.Zabbix.ZabbixApiResults.ReadCount(await Transport.SendAsync(").Append(Lit(m.Api)).Append(", global::Community.Zabbix.ZabbixApiResults.Counting(parameters, ").Append(Root(parameters)).Append("), ")
                .Append(Root("global::System.Text.Json.Nodes.JsonNode")).Append(", cancellationToken).ConfigureAwait(false), ").Append(Lit(m.Api)).Append(");\n");
            // CountAsync is the int every LINQ count is, through LongCountAsync, which queries and the cmdlets call
            EmitReads(code, new Reads(
                "CountAsync", parameters, "global::System.Threading.Tasks.Task<int>", required,
                Everything: "Counts every " + noun + ", without reading them. Calls <c>" + m.Api + "</c> with <c>countOutput</c>.",
                EverythingReturns: "How many objects there are.",
                Selecting: "Counts the " + nouns + " that the parameters select, without reading them. Calls <c>" + m.Api + "</c> with <c>countOutput</c>.",
                Configured: "Counts the " + nouns + " that the parameters select, without reading them. Calls <c>" + m.Api + "</c> with <c>countOutput</c> and the parameters <paramref name=\"configure\"/> fills.",
                ParametersDoc: "What to select.",
                Returns: "How many objects the parameters select.",
                Details: Overflow + argumentDoc + Throws(m.Api, gated, refused) + Remarks(m, emulated: false) + Manual(m),
                Attributes: Versioning(m.Since, m.Removed, m.Replacement, "    "),
                EverythingExample: Example("int count = await " + client + ".CountAsync();")), "        return checked((int)await LongCountAsync(parameters, cancellationToken).ConfigureAwait(false));\n");
            EmitReads(code, new Reads(
                "LongCountAsync", parameters, "global::System.Threading.Tasks.Task<long>", required,
                Everything: "Counts every " + noun + " as a 64-bit integer, without reading them. Calls <c>" + m.Api + "</c> with <c>countOutput</c>.",
                EverythingReturns: "How many objects there are.",
                Selecting: "Counts the " + nouns + " that the parameters select as a 64-bit integer, without reading them. Calls <c>" + m.Api + "</c> with <c>countOutput</c>.",
                Configured: "Counts the " + nouns + " that the parameters select as a 64-bit integer, without reading them. Calls <c>" + m.Api + "</c> with <c>countOutput</c> and the parameters <paramref name=\"configure\"/> fills.",
                ParametersDoc: "What to select.",
                Returns: "How many objects the parameters select.",
                Details: argumentDoc + Throws(m.Api, gated, refused) + Remarks(m, emulated: false) + Manual(m),
                Attributes: Versioning(m.Since, m.Removed, m.Replacement, "    "),
                EverythingExample: Example("long count = await " + client + ".LongCountAsync();")), count.ToString());
        }
    }

    /// <summary>
    /// The words of one read verb, <c>ListAsync</c>, <c>CountAsync</c> or <c>LongCountAsync</c>: its types, whether its parameters are required, and
    /// what each of its overloads says.
    /// </summary>
    private sealed record Reads(string Verb, string Parameters, string ReturnType, bool Required, string Everything, string EverythingReturns,
        string Selecting, string Configured, string ParametersDoc, string Returns, string Details, string Attributes,
        string EverythingExample = "", string ConfiguredExample = "");

    private const string Overflow = "    /// <exception cref=\"global::System.OverflowException\">There are more than <see cref=\"int.MaxValue\"/> objects: use <c>LongCountAsync</c>.</exception>\n";

    private const string Token = "global::System.Threading.CancellationToken";

    private const string TokenDoc = "    /// <param name=\"cancellationToken\">Cancels the call.</param>\n";

    /// <summary>
    /// A read verb's overloads (ADR 0013, section 6): each takes an optional <see cref="CancellationToken"/> last. A verb whose
    /// parameters are required is the one overload. Otherwise the verb takes nothing, for everything; the parameters; or a
    /// lambda that fills them, <c>ListAsync(q =&gt; q.Search.VisibleName = "web")</c>, as Graph's
    /// <c>GetAsync(config =&gt; config.QueryParameters.Select = [...])</c> does. The parameters' overload does the work, and a
    /// test double overrides it.
    /// </summary>
    private static void EmitReads(StringBuilder code, Reads r, string body)
    {
        string parameters = "    /// <param name=\"parameters\">" + r.ParametersDoc + "</param>\n";
        string nullParameters = "    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"parameters\"/> is <see langword=\"null\"/>.</exception>\n";
        string core = "    public virtual async " + r.ReturnType + " " + r.Verb + "(" + r.Parameters + " parameters, " + Token + " cancellationToken = default)\n    {\n"
            + "        global::System.ArgumentNullException.ThrowIfNull(parameters);\n" + body + "    }\n";
        if (r.Required)
        {
            ReadDoc(code, r.Selecting, parameters + TokenDoc, r.Returns, nullParameters + r.Details, r.Attributes);
            code.Append(core);
            return;
        }

        ReadDoc(code, r.Everything, TokenDoc, r.EverythingReturns, r.Details + r.EverythingExample, r.Attributes);
        // Virtual as every other overload, so a mock sets up the call the code makes (Azure SDK guidelines: every service
        // method virtual), though it calls through the parameters' overload.
        code.Append("    public virtual ").Append(r.ReturnType).Append(' ').Append(r.Verb).Append('(').Append(Token).Append(" cancellationToken = default)\n        => ")
            .Append(r.Verb).Append("(new ").Append(r.Parameters).Append("(), cancellationToken);\n");

        ReadDoc(code, r.Selecting, parameters + TokenDoc, r.Returns, nullParameters + r.Details, r.Attributes);
        // Prefer the parameter record for a target-typed new() over Action<T> and CancellationToken.
        if (r.Verb == "ListAsync") code.Append("    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]\n");
        code.Append(core);

        string configure = "    /// <param name=\"configure\">Fills the parameters: " + char.ToLowerInvariant(r.ParametersDoc[0]) + r.ParametersDoc[1..] + "</param>\n";
        string nullConfigure = "    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"configure\"/> is <see langword=\"null\"/>.</exception>\n";
        string action = "global::System.Action<" + r.Parameters + ">";
        ReadDoc(code, r.Configured, configure + TokenDoc, r.Returns, nullConfigure + r.Details + r.ConfiguredExample, r.Attributes);
        code.Append("    public virtual ").Append(r.ReturnType).Append(' ').Append(r.Verb).Append('(').Append(action).Append(" configure, ").Append(Token).Append(" cancellationToken = default)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(configure);\n");
        code.Append("        var parameters = new ").Append(r.Parameters).Append("();\n        configure(parameters);\n");
        code.Append("        return ").Append(r.Verb).Append("(parameters, cancellationToken);\n    }\n");
    }

    private static void ReadDoc(StringBuilder code, string summary, string parameters, string returns, string details, string attributes)
        => code.Append("\n    /// <summary>").Append(summary).Append("</summary>\n").Append(parameters).Append("    /// <returns>").Append(returns).Append("</returns>\n").Append(details).Append(attributes);

    /// <summary>
    /// The moving filter of a <c>.get</c> that reads page by page (ADR 0018, section 6), by object: the cursor's lower bound,
    /// the upper bound beside it when the cursor is a time, the field the page is sorted by, and whether the server reads
    /// the bounds as exclusive. <c>alert.get</c> does (<c>a.clock&gt;time_from</c>, <c>a.clock&lt;time_till</c>,
    /// <c>CAlert.php</c>); <c>auditlog.get</c> (<c>CAuditLog.php</c>) and <c>eventid_from</c> (<c>CEvent.php</c>,
    /// <c>CProblem.php</c>) are inclusive. <c>trend.get</c> is not here: it has no <c>sortfield</c>, so a page edge has no
    /// order to continue from.
    /// </summary>
    private static readonly Dictionary<string, (string From, string? Till, string Sort, bool Exclusive)> s_cursors = new(StringComparer.Ordinal)
    {
        ["event"] = ("eventid_from", null, "eventid", false),
        ["problem"] = ("eventid_from", null, "eventid", false),
        ["alert"] = ("time_from", "time_till", "clock", true),
        ["auditlog"] = ("time_from", "time_till", "clock", false),
    };

    /// <summary>What an <c>EnumerateAsync</c> is written from: the parameters' cursor fields, limit and output, and the read record and the field its rows are ordered by.</summary>
    private sealed record PagedRead(FieldDescription From, FieldDescription? Till, string SortWire, bool Exclusive, FieldDescription Limit, FieldDescription? Output, string Record, FieldDescription Ordered);

    // Only where the description bears the cursor out: the get takes the bound and a limit, its sortable fields hold the
    // sort field (the sortable list read from the frontend's sortColumns), and the record reads that field.
    private PagedRead? Enumerated(ServiceDescription service, MethodDescription m, TypeDescription? get)
    {
        if (get is null || !s_cursors.TryGetValue(service.Object, out (string From, string? Till, string Sort, bool Exclusive) cursor)) return null;
        if (!get.Sortable.Contains(cursor.Sort) || !get.Fields.Any(f => f.Wire == "sortfield")) return null;
        if (!m.Result.StartsWith("list:object:", StringComparison.Ordinal) || !_types.TryGetValue(m.Result[12..], out TypeDescription? read)) return null;
        bool time = cursor.Till is not null;
        if (get.Fields.FirstOrDefault(f => f.Wire == cursor.From && f.Kind == (time ? "clock" : "id")) is not { } from) return null;
        FieldDescription? till = time ? get.Fields.FirstOrDefault(f => f.Wire == cursor.Till && f.Kind == "clock") : null;
        if (time && till is null) return null;
        if (get.Fields.FirstOrDefault(f => f.Wire == "limit" && f.Kind == "int") is not { } limit) return null;
        if (read.Fields.FirstOrDefault(f => f.Wire == cursor.Sort && f.Kind == (time ? "clock" : "id")) is not { } ordered) return null;
        return new PagedRead(from, till, cursor.Sort, cursor.Exclusive, limit, get.Fields.FirstOrDefault(f => f.Wire == "output" && f.Kind.StartsWith(ZabbixTypedFields.Output + "object:", StringComparison.Ordinal)), Qualified(read.Name), ordered);
    }

    /// <summary>
    /// <c>EnumerateAsync</c>: the lazy twin of <c>ListAsync</c>, as <c>Directory.EnumerateFiles</c> is of <c>GetFiles</c>. It
    /// reads what the parameters select 5,000 at a time and yields items, not pages, through the SDK's two cursors
    /// (<c>ZabbixHistoryRead.ByIdAsync</c> and <c>BySecondAsync</c>). The sort is its own, so a caller who sets it is refused
    /// when the call is made, not when the enumeration starts. A caller's lower bound on the cursor's field seeds the
    /// cursor, an upper bound ends the read, and a limit caps the total.
    /// </summary>
    private void EmitEnumerate(StringBuilder code, ServiceDescription service, MethodDescription m, PagedRead p, string parameters, bool required, string throws)
    {
        string nouns = Nouns(service).Many;
        string item = Variable(service);
        bool time = p.Till is not null;
        string from = Member(p.From.Name);
        string limit = Member(p.Limit.Name);
        string ordered = Member(p.Ordered.Name);
        string field = p.Record + "Fields." + ordered;
        const string Read = "global::Community.Zabbix.ZabbixHistoryRead";
        string remarks = "    /// <remarks>The API has no cursor of its own, so each page is a <c>" + m.Api + "</c> whose <c>" + p.From.Wire + "</c> is past what was read: "
            + (time
                ? "the second after the last one read. A second a page ends inside is read again whole first, so rows that share it are neither lost nor read twice."
                : "the id after the last one read, so no object is read twice.")
            + " The first page starts at the lower bound the parameters set, if any, and no page goes back before it; an upper bound is sent on every page and ends the read."
            + " The exceptions of each page's call are thrown by the enumeration. <see cref=\"ListAsync(" + parameters.Replace("global::", string.Empty) + ", System.Threading.CancellationToken)\"/> reads one reply instead.</remarks>\n";

        if (!required)
            EmitEnumerateEverything(code, m, p.Record, parameters, "Reads every " + Nouns(service).One + ", page by page, as they're enumerated. Calls <c>" + m.Api + "</c> for each page, in <c>" + p.SortWire + "</c> order, 5,000 to a request.",
                "in <c>" + p.SortWire + "</c> order", throws + remarks, service, item);

        // The lambda form fills the parameters and hands them to the parameters form, as ListAsync's two forms do, so a
        // stored query enumerates as a written one and an override of the parameters form serves both.
        code.Append("\n    /// <summary>Reads the ").Append(nouns).Append(" that the parameters <paramref name=\"configure\"/> fills select, page by page, as they're enumerated. Calls <c>").Append(m.Api).Append("</c> for each page, in <c>")
            .Append(p.SortWire).Append("</c> order, 5,000 to a request.</summary>\n");
        code.Append("    /// <param name=\"configure\">Fills the parameters: what to select and what to return. A lower bound starts the cursor at <c>").Append(p.From.Wire).Append("</c> on the first page, an upper bound ends the read, and a limit caps the total; the sort is the method's own.</param>\n");
        code.Append("    /// <param name=\"cancellationToken\">Stops the next request.</param>\n");
        code.Append("    /// <returns>The objects, in <c>").Append(p.SortWire).Append("</c> order; each page is read when the enumeration reaches it.</returns>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"configure\"/> is <see langword=\"null\"/>.</exception>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentException\"><paramref name=\"configure\"/> set the sort, which the method sets to page.</exception>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentOutOfRangeException\">The limit is below 1.</exception>\n");
        code.Append(throws);
        code.Append(remarks);
        code.Append(Example(Call("await foreach (var " + item + " in zabbix." + service.Property, ".EnumerateAsync(q => q." + limit + " = 20_000))"), "{", "    // each page is read when the loop reaches it", "}"));
        code.Append(Manual(m));
        code.Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
        code.Append("    public virtual global::System.Collections.Generic.IAsyncEnumerable<").Append(p.Record).Append("> EnumerateAsync(global::System.Action<").Append(parameters).Append("> configure, ").Append(Token).Append(" cancellationToken = default)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(configure);\n");
        code.Append("        var parameters = new ").Append(parameters).Append("();\n        configure(parameters);\n");
        code.Append("        return EnumerateAsync(parameters, cancellationToken);\n    }\n");

        code.Append("\n    /// <summary>Reads the ").Append(nouns).Append(" that <paramref name=\"parameters\"/> select, page by page, as they're enumerated. Calls <c>").Append(m.Api).Append("</c> for each page, in <c>")
            .Append(p.SortWire).Append("</c> order, 5,000 to a request.</summary>\n");
        code.Append("    /// <param name=\"parameters\">What to select and what to return. A lower bound starts the cursor at <c>").Append(p.From.Wire).Append("</c> on the first page, an upper bound ends the read, and a limit caps the total; the sort is the method's own. They're read when the call is made, not changed.</param>\n");
        code.Append("    /// <param name=\"cancellationToken\">Stops the next request.</param>\n");
        code.Append("    /// <returns>The objects, in <c>").Append(p.SortWire).Append("</c> order; each page is read when the enumeration reaches it.</returns>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"parameters\"/> is <see langword=\"null\"/>.</exception>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentException\"><paramref name=\"parameters\"/> set the sort, which the method sets to page.</exception>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentOutOfRangeException\">The limit is below 1.</exception>\n");
        code.Append(throws);
        code.Append(remarks);
        code.Append(Manual(m));
        code.Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
        if (!required) code.Append("    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]\n");
        code.Append("    public virtual global::System.Collections.Generic.IAsyncEnumerable<").Append(p.Record).Append("> EnumerateAsync(").Append(parameters).Append(" parameters, ").Append(Token).Append(" cancellationToken = default)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(parameters);\n");
        code.Append("        if (parameters.Sort is not null) throw new global::System.ArgumentException(").Append(Lit("EnumerateAsync sorts by " + p.SortWire + " to page; leave Sort unset.")).Append(", nameof(parameters));\n");
        code.Append("        if (parameters.").Append(limit).Append(" is < 1) throw new global::System.ArgumentOutOfRangeException(nameof(parameters), parameters.").Append(limit).Append(", \"A limit is at least 1; leave it unset to read every object.\");\n");
        code.Append("        ").Append(parameters).Append(" paged = parameters with { Sort = [").Append(field).Append(']');
        if (p.Output is { } output) code.Append(", ").Append(s_commonGetOptions["output"]).Append(" = ").Append(Read).Append(".Including(parameters.").Append(s_commonGetOptions["output"]).Append(", ").Append(field).Append(')');
        code.Append(" };\n");
        if (!time)
        {
            code.Append("        return ").Append(Read).Append(".ByIdAsync<").Append(p.Record).Append(">((cursor, limit, token) => ListAsync(paged with { ").Append(from).Append(" = cursor, ").Append(limit).Append(" = limit }, token), static found => found.")
                .Append(ordered).Append(_ids.ClrType(service.Object, p.Ordered.Wire) is null ? string.Empty : "?.Value").Append(", parameters.").Append(from).Append(_ids.ClrType(service.Object, p.From.Wire) is null ? string.Empty : "?.Value").Append(", parameters.").Append(limit).Append(", cancellationToken);\n    }\n");
            return;
        }
        string till = Member(p.Till!.Name);
        string shift = p.Exclusive ? " - 1" : string.Empty;
        string unshift = p.Exclusive ? " + 1" : string.Empty;
        if (p.Exclusive) code.Append("        // ").Append(m.Api).Append(" reads both bounds as exclusive: the cursor's seconds are inclusive, so each moves by one on the wire\n");
        // the caller's bounds as the cursor's inclusive seconds: the first page starts at one, and the other ends the read
        code.Append("        long? first = parameters.").Append(from).Append("?.ToUnixTimeSeconds()").Append(unshift).Append(";\n");
        code.Append("        long? last = parameters.").Append(till).Append("?.ToUnixTimeSeconds()").Append(shift).Append(";\n");
        code.Append("        return ").Append(Read).Append(".BySecondAsync<").Append(p.Record).Append(">(async (start, through, limit, token) =>\n        {\n");
        code.Append("            global::System.Collections.Generic.IReadOnlyList<").Append(p.Record).Append("> page = await ListAsync(paged with { ")
            .Append(from).Append(" = start is long since ? global::System.DateTimeOffset.FromUnixTimeSeconds(since").Append(shift).Append(") : null, ")
            .Append(till).Append(" = through is long end ? global::System.DateTimeOffset.FromUnixTimeSeconds(end").Append(unshift).Append(") : null, ")
            .Append(limit).Append(" = limit }, token).ConfigureAwait(false);\n");
        code.Append("            return (page.Count, [.. global::System.Linq.Enumerable.Where(page, static found => found.").Append(ordered).Append(" is not null)]);\n");
        code.Append("        }, static found => found.").Append(ordered).Append("!.Value.ToUnixTimeSeconds(), first, last, parameters.").Append(limit).Append(", null, cancellationToken);\n    }\n");
    }

    // One object by its id, through the list get (a type that overrides that for a test serves this too): the read
    // record's own id, selected by the get's own *ids option (templateids, not filter.templateid, which template.get
    // ignores). Named as DbSet<T>.FindAsync is, for the same answer: the object, or null, where ListAsync answers a list.
    // Only for a record with an id of its own (HasOwnId): a history or trend row leads with its item's id, which many rows
    // share, so finding "the one" by it would answer an arbitrary row.
    private void EmitGetById(StringBuilder code, ServiceDescription service, MethodDescription m, string record, string parameters, string result)
    {
        // event.get reads trigger events unless told another source and object (CEvent.php 8.0:57-58, 217-218): an
        // event's find by id is written beside the client (src/Zabbix.Sdk, ZabbixEventClient.Find.cs), across them all
        if (s_ownFind.Contains(service.Object)) return;
        if (!m.Result.StartsWith("list:object:", StringComparison.Ordinal) || !_types.TryGetValue(m.Result[12..], out TypeDescription? read)) return;
        if (!_types.TryGetValue(record, out TypeDescription? get) || !HasOwnId(service, get)) return;
        if (ZabbixCmdletEmitter.EntityIdField(service, read) is not { } id) return;
        if (get.Fields.FirstOrDefault(f => f.Kind == "list:id" && f.Wire == id.Wire + "s") is not { } ids) return;
        string element = result[(result.IndexOf('<') + 1)..^1];
        EmitRequiredLookup(code, service, m, element, OwnId(service), null);
        string variable = Variable(service);
        code.Append("\n    /// <summary>Finds the ").Append(Nouns(service).One).Append(" with the given id. Calls <c>").Append(m.Api).Append("</c> for the one object whose <c>").Append(id.Wire).Append("</c> is <paramref name=\"id\"/>").Append(Traits(m)).Append("</summary>\n");
        code.Append("    /// <param name=\"id\">The object's id.</param>\n    /// <param name=\"cancellationToken\">Cancels the call.</param>\n");
        code.Append("    /// <returns>The object, or <see langword=\"null\"/> when the server has none with that id that the caller may read.</returns>\n");
        code.Append(Throws(m.Api, Gated(service, m), VersionedFields(service, m)));
        code.Append(Remarks(m, emulated: false));
        code.Append(Example(Call("var " + variable + " = await zabbix." + service.Property, ".FindAsync(" + variable + "Id);"), "if (" + variable + " is null)", "{", "    // no such " + Nouns(service).One + ", or the caller may not read it", "}"));
        code.Append(Manual(m));
        code.Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
        code.Append("    public virtual async global::System.Threading.Tasks.Task<").Append(element).Append("?> FindAsync(").Append(OwnId(service)).Append(" id, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
        code.Append("        ").Append(result).Append(" found = await ListAsync(new ").Append(parameters).Append(" { ").Append(Member(ids.Name)).Append(" = [id] }, cancellationToken).ConfigureAwait(false);\n");
        code.Append("        return global::Community.Zabbix.ZabbixLookup.Single(found);\n    }\n");
        // Hosts, groups and items additionally expose the monitoring tree.
        if (s_namedNodes.Contains(service.Object))
        {
            string type = service.Object == "host" ? "ZabbixHostResource" : "ZabbixHostGroupResource";
            EmitNamedLookup(code, service, m, read, get, id, type, element, parameters, null);
            return;
        }
        if (service.Object == "item" || _ids.Of(service.Object) is not { } own) return;
        bool deletes = service.Methods.Any(d => d.Name == "DeleteAsync" && d.Parameters == "list:id" && d.Result.StartsWith("ids:", StringComparison.Ordinal));
        string? update = deletes ? UpdateById(service) : null;
        string node = "global::Community.Zabbix." + (update is not null ? "ZabbixUpdatableObjectResource<" + element + ", " + own + ", " + update + ">" : "ZabbixObjectResource<" + element + ", " + own + ">");
        code.Append("\n    /// <summary>One <c>").Append(service.Object).Append("</c>, by its id; no call is made until it's asked.</summary>\n");
        code.Append("    /// <param name=\"id\">The object's id.</param>\n    /// <returns>The object's resource.</returns>\n");
        code.Append("    public virtual ").Append(node).Append(" ById(").Append(own).Append(" id) => new(id, ").Append(Lit(service.Object)).Append(", FindAsync");
        // the resource fills in its id and sends the request through UpdateAsync, so a test double that overrides it serves the resource too
        if (update is not null) code.Append(", DeleteAsync, static objectId => new ").Append(update).Append("(objectId), UpdateAsync");
        code.Append(");\n");
        EmitNamedLookup(code, service, m, read, get, id, node, element, parameters, update);
    }

    private static void EmitRequiredLookup(StringBuilder code, ServiceDescription service, MethodDescription m, string element, string type, string? name)
    {
        string parameter = name is null ? "id" : "name";
        string suffix = name is null ? "Async" : "ByNameAsync";
        code.Append("\n    /// <summary>Reads the ").Append(service.Object).Append(" with this ").Append(name ?? "id").Append(".</summary>\n");
        code.Append("    /// <param name=\"").Append(parameter).Append("\">The object's ").Append(name ?? "id").Append(".</param>\n").Append(TokenDoc);
        code.Append("    /// <returns>The matching record.</returns>\n");
        code.Append("    /// <exception cref=\"global::Community.Zabbix.ZabbixNotFoundException\">No matching record is visible.</exception>\n");
        code.Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
        code.Append("    public virtual async global::System.Threading.Tasks.Task<").Append(element).Append("> Get").Append(suffix).Append('(').Append(type)
            .Append(' ').Append(parameter).Append(", ").Append(Token).Append(" cancellationToken = default)\n        => await Find").Append(suffix).Append('(')
            .Append(parameter).Append(", cancellationToken).ConfigureAwait(false) ?? throw global::Community.Zabbix.ZabbixNotFoundException.")
            .Append(name is null ? "ForId(" : "ForName(").Append(Lit(service.Object)).Append(name is null ? ", id.Value);\n" : ", name);\n");
    }

    // The clients whose object has a name unique to it, which open a resource by it as hosts and host groups do (ADR 0018,
    // section 5): by the field ZabbixCmdletEmitter.EntityNameField picks, host for a template, username for a user, name for
    // the others. Each refuses a second object of the name on create and update ('... already exists.', checkDuplicates in its
    // API class). Left out, as one name can be several objects: a token (unique to its user), a script (to its menu path), a
    // service, a user directory (the SAML one may have none), and what belongs to a host. An MFA method's name is unique too,
    // but mfa.get doesn't filter by it.
    private static readonly HashSet<string> s_uniqueNames = new(StringComparer.Ordinal)
    {
        "action", "ceprule", "connector", "correlation", "dashboard", "drule", "iconmap", "image", "maintenance", "map", "mediatype",
        "proxy", "proxygroup", "regexp", "report", "role", "sla", "template", "templategroup", "user", "usergroup",
    };

    // ByName returns the resource ById does without making a call. The resource's first read is one get filtered
    // by the name, through the list get, so a type that overrides that for a test serves the resource too.
    private static void EmitNamedLookup(StringBuilder code, ServiceDescription service, MethodDescription m, TypeDescription read, TypeDescription get, FieldDescription id,
        string node, string element, string parameters, string? update)
    {
        if ((!s_uniqueNames.Contains(service.Object) && !s_namedNodes.Contains(service.Object)) || ZabbixCmdletEmitter.EntityNameField(service.Object, read) is not { } name) return;
        // an empty filterable list is a filter on any of the record's fields, as the filter types read it (ConditionMembers)
        if (get.Filterable.Length > 0 && !get.Filterable.Contains(name.Wire) || !get.Fields.Any(f => f.Wire == "filter" && f.Kind == "filter")) return;
        string what = name.Wire switch
        {
            "host" => "technical name",
            "username" => "username",
            _ => "name",
        };
        EmitRequiredLookup(code, service, m, element, "string", what);
        if (!s_namedNodes.Contains(service.Object))
        {
            code.Append("\n    /// <summary>One <c>").Append(service.Object).Append("</c>, by its ").Append(what).Append(" (<c>").Append(name.Wire).Append("</c>), which is unique to it; no call is made until it's asked.</summary>\n");
            code.Append("    /// <param name=\"name\">The object's ").Append(what).Append(".</param>\n");
            code.Append("    /// <returns>The object's resource, the one its id reaches too. Its first read is one <c>").Append(m.Api).Append("</c> filtered by the ").Append(what)
                .Append(", and a missing one throws <see cref=\"global::Community.Zabbix.ZabbixNotFoundException\"/> there.</returns>\n");
            code.Append("    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"name\"/> is <see langword=\"null\"/>.</exception>\n");
            code.Append("    /// <exception cref=\"global::System.ArgumentException\"><paramref name=\"name\"/> is empty or white space.</exception>\n");
            code.Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
            code.Append("    public virtual ").Append(node).Append(" ByName(string name)\n    {\n");
            code.Append("        global::System.ArgumentException.ThrowIfNullOrWhiteSpace(name);\n");
            code.Append("        return new(name, ").Append(Lit(service.Object)).Append(", FindAsync, FindByNameAsync, static found => found.").Append(Member(id.Name));
            if (update is not null) code.Append(", DeleteAsync, static objectId => new ").Append(update).Append("(objectId), UpdateAsync");
            code.Append(");\n    }\n\n");
        }
        code.Append("    /// <summary>Finds the ").Append(service.Object).Append(" with this exact ").Append(what).Append(".</summary>\n");
        code.Append("    /// <param name=\"name\">The object's ").Append(what).Append(".</param>\n").Append(TokenDoc);
        code.Append("    /// <returns>The record, or <see langword=\"null\"/> if no matching record is visible.</returns>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentException\">The name is missing or blank.</exception>\n");
        code.Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
        code.Append("    public virtual async global::System.Threading.Tasks.Task<").Append(element).Append("?> FindByNameAsync(string name, global::System.Threading.CancellationToken cancellationToken = default)\n    {\n");
        code.Append("        global::System.ArgumentException.ThrowIfNullOrWhiteSpace(name);\n");
        code.Append("        global::System.Collections.Generic.IReadOnlyList<").Append(element).Append("> found = await ListAsync(new ").Append(parameters)
            .Append(get.Fields.Any(f => f.Wire == "limit") ? " { Limit = 2, " : " { ")
            .Append("Filter = new([new global::System.Collections.Generic.KeyValuePair<string, global::Community.Zabbix.ZabbixFieldValue>(").Append(Lit(name.Wire)).Append(", name)]) }, cancellationToken).ConfigureAwait(false);\n");
        code.Append("        return global::Community.Zabbix.ZabbixLookup.Single(found);\n    }\n");
    }

    /// <summary>
    /// Whether the records a get returns have an id of their own: the object names it (<c>idField</c>, a host dashboard's
    /// <c>dashboardid</c>), or the get takes <c>preservekeys</c>, which keys its reply by each record's own id
    /// (<c>CApiService</c>). <c>history.get</c> and <c>trend.get</c> take no <c>preservekeys</c>: their rows have no id,
    /// and the item id they lead with is shared by every row of the item.
    /// </summary>
    internal static bool HasOwnId(ServiceDescription service, TypeDescription get)
        => service.IdField is not null || get.Fields.Any(f => f.Wire == "preservekeys");

    // The objects whose resources are written by hand, a host's and a host group's: one resource type whether reached by id or by name.
    private static readonly HashSet<string> s_namedNodes = new(StringComparer.Ordinal) { "host", "hostgroup" };

    // The objects whose FindAsync and ById are written by hand, beside the client.
    private static readonly HashSet<string> s_ownFind = new(StringComparer.Ordinal) { "event" };

    // The request a resource of this client updates its object with, when the update takes several and requires only the
    // object's id: the resource's UpdateAsync builds it from the id and a lambda sets the rest.
    private string? UpdateById(ServiceDescription service)
    {
        if (service.Methods.FirstOrDefault(u => u.Name == "UpdateAsync" && u.Batch && u.Parameters.StartsWith("list:object:", StringComparison.Ordinal) && u.Result.StartsWith("ids:", StringComparison.Ordinal)) is not { } method) return null;
        if (!_types.TryGetValue(method.Parameters[12..], out TypeDescription? request)) return null;
        return request.Fields.Where(f => f.Required).ToArray() is [{ Kind: "id" }] ? Qualified(request.Name) : null;
    }

    // ----- aggregate and context ----------------------------------------------------------------------------

    private string EmitAggregate(EquatableArray<ServiceDescription> clients)
    {
        var code = new StringBuilder(Header(api.Range, "Provides the whole Zabbix " + api.Range + " API, one client per object. Each property speaks for one API object; every call goes through the one transport, and the methods not in every version ask the server's version first."));
        code.Append("internal partial class ZabbixApi\n{\n    /// <summary>Over a transport.</summary>\n    /// <param name=\"transport\">The JSON-RPC transport.</param>\n");
        code.Append("    /// <param name=\"apiVersion\">The server's API version (<c>apiinfo.version</c>), read once by the caller and shared by every client.</param>\n");
        code.Append("    internal ZabbixApi(global::Community.Zabbix.IZabbixTransport transport, global::System.Func<global::System.Threading.CancellationToken, global::System.Threading.Tasks.Task<global::System.Version>> apiVersion)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(transport);\n        global::System.ArgumentNullException.ThrowIfNull(apiVersion);\n        Transport = transport;\n");
        foreach (ServiceDescription s in clients) code.Append("        ").Append(CodeText.Identifier(s.Property)).Append(" = new global::Community.Zabbix.").Append(s.Client).Append("(transport, apiVersion);\n");
        code.Append("    }\n\n");
        code.Append("    /// <summary>For a type that derives from this one to substitute the API in a test: it overrides the clients the code\n");
        code.Append("    /// under test reads. An API built this way has no transport and no clients of its own.</summary>\n");
        code.Append("    protected ZabbixApi()\n    {\n        Transport = null!;\n");
        foreach (ServiceDescription s in clients) code.Append("        ").Append(CodeText.Identifier(s.Property)).Append(" = null!;\n");
        code.Append("    }\n\n    /// <summary>The transport every client shares.</summary>\n    internal global::Community.Zabbix.IZabbixTransport Transport { get; }\n");
        foreach (ServiceDescription s in clients)
        {
            code.Append("\n    /// <summary>The <see cref=\"global::Community.Zabbix.").Append(s.Client).Append("\"/>.</summary>\n");
            code.Append(Versioning(s.Since, s.Removed, null, "    "));
            code.Append("    public virtual global::Community.Zabbix.").Append(s.Client).Append(' ').Append(CodeText.Identifier(s.Property)).Append(" { get; }\n");
        }
        return code.Append("}\n").ToString();
    }

    // The root's clients: zabbix.Hosts, as Graph's client.Me. Each goes through the internal aggregate, and a test double
    // overrides the property it needs.
    private string EmitClientProperties(EquatableArray<ServiceDescription> clients)
    {
        var code = new StringBuilder(Opening(api.Range));
        code.Append("public partial class ZabbixClient\n{\n");
        foreach (ServiceDescription s in clients)
        {
            code.Append("    /// <summary>The <c>").Append(s.Object).Append("</c> API").Append(s.Summary is not null ? ": " + Doc(s.Summary, s.Object) : ".").Append("</summary>\n");
            code.Append(Versioning(s.Since, s.Removed, null, "    "));
            code.Append("    public virtual global::Community.Zabbix.").Append(s.Client).Append(' ').Append(CodeText.Identifier(s.Property)).Append(" => Api.").Append(CodeText.Identifier(s.Property)).Append(";\n\n");
        }
        while (code.Length > 1 && code[^1] == '\n' && code[^2] == '\n') code.Length--;
        return code.Append("}\n").ToString();
    }

    private string EmitContext()
    {
        foreach (TypeDescription t in api.Types) Root(Qualified(t.Name));
        Root("string");
        Root("bool");
        Root("global::System.Text.Json.JsonElement");
        Root("global::System.Text.Json.Nodes.JsonNode");
        Root("global::System.Collections.Generic.IReadOnlyList<string>");
        Root("global::System.Collections.Generic.IEnumerable<string>");
        Root("global::System.Collections.Generic.IReadOnlyList<ulong>");
        Root("global::System.Collections.Generic.IEnumerable<ulong>");
        // a member holds a list of peers, written by its own converter, so one peer has a contract only as a root
        Root("global::Community.Zabbix.ZabbixPeer");
        var code = new StringBuilder(Header(api.Range, "The JSON serializer context for the API: every record, request and parameter set, source-generated."));
        code.Append("[global::System.Text.Json.Serialization.JsonSourceGenerationOptions(\n    DefaultIgnoreCondition = global::System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,\n    NumberHandling = global::System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,\n    Converters = new[] { typeof(global::Community.Zabbix.ZabbixIdConverter), typeof(global::Community.Zabbix.ZabbixFiniteDoubleConverter), typeof(global::Community.Zabbix.ZabbixSortDirectionConverter) },\n    GenerationMode = global::System.Text.Json.Serialization.JsonSourceGenerationMode.Default)]\n");
        foreach (KeyValuePair<string, string> root in _jsonRoots.OrderBy(r => r.Value, StringComparer.Ordinal))
            code.Append("[global::System.Text.Json.Serialization.JsonSerializable(typeof(").Append(root.Key).Append("), TypeInfoPropertyName = ").Append(Lit(root.Value)).Append(")]\n");
        return code.Append("internal sealed partial class ZabbixApiJson : global::System.Text.Json.Serialization.JsonSerializerContext\n{\n}\n").ToString();
    }
}
