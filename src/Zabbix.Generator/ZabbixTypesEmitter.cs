// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Xml.Linq;

namespace Community.Zabbix.Generator;

/// <summary>
/// Generates the text of <c>Community.Zabbix.types.ps1xml</c>, the module's type data, written at build time under
/// <c>obj/</c> and never checked in (ADR 0004). Each
/// <c>role: request/nested-request/get</c> record registers <c>Zabbix.PowerShell.ZabbixRecordConverter</c> as its
/// <c>&lt;TypeConverter&gt;</c>, so a bare hashtable binds to it through PowerShell's own parameter binder; each
/// <c>role: read</c> record registers <c>Zabbix.PowerShell.ZabbixAdditionalFieldsAdapter</c> as its
/// <c>&lt;TypeAdapter&gt;</c>, so <c>$result.newfield</c> reads a wire field the record does not model, and a
/// <c>DefaultKeyPropertySet</c>, the property a bare <c>Sort-Object</c>, <c>Group-Object</c> or <c>Compare-Object</c> uses.
/// </summary>
/// <remarks>A pure function of <see cref="ApiDescription"/>, called by the build-time writer
/// (<c>tools/Zabbix.PowerShell.HelpGen</c>), which reads the description text rather than reflecting over the assembly
/// the build is still writing.</remarks>
internal static class ZabbixTypesEmitter
{
    private const string Converter = "Community.Zabbix.PowerShell.ZabbixRecordConverter";
    private const string Adapter = "Community.Zabbix.PowerShell.ZabbixAdditionalFieldsAdapter";

    private static string FullName(TypeDescription type, ISet<string> sent)
    {
        string name = type.Name.StartsWith("Zabbix", StringComparison.Ordinal) ? type.Name : "Zabbix" + type.Name;
        return ZabbixNames.NamespaceOf(name, sent) + "." + name;
    }

    /// <summary>The generated <c>Community.Zabbix.types.ps1xml</c> text, LF-terminated, ending in a trailing newline.</summary>
    public static string Generate(ApiDescription description)
    {
        if (description is null) throw new ArgumentNullException(nameof(description));
        HashSet<string> sent = ZabbixNames.Sent(description);
        var bound = new SortedSet<string>(StringComparer.Ordinal);
        var adapted = new SortedSet<string>(StringComparer.Ordinal);
        var members = new SortedDictionary<string, List<XElement>>(StringComparer.Ordinal);
        Dictionary<string, ServiceDescription> services = description.Services
            .GroupBy(s => s.Object, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (TypeDescription type in description.Types)
        {
            string full = FullName(type, sent);
            if (type.Role is "request" or "nested-request" or "get") bound.Add(full);
            else if (type.Role == "read" && type.ExtensionData) adapted.Add(full);
            List<XElement> extra = type.Role is "read" or "nested-read" ? ShellMembers(type, services) : [];
            if (type.Role == "read" && KeyOf(type, services) is { } key) extra.Add(KeySet(key));
            if (extra.Count > 0) members[full] = extra;
        }
        var types = new XElement("Types",
            bound.Select(name => new XElement("Type",
                new XElement("Name", name),
                new XElement("TypeConverter", new XElement("TypeName", Converter)))),
            adapted.Select(name => new XElement("Type",
                new XElement("Name", name),
                new XElement("TypeAdapter", new XElement("TypeName", Adapter)),
                members.TryGetValue(name, out List<XElement>? extra) && members.Remove(name) ? new XElement("Members", extra) : null)),
            members.Select(entry => new XElement("Type",
                new XElement("Name", entry.Key),
                new XElement("Members", entry.Value))),
            // An id type serializes as its number's text (docs/adr/0034-typed-ids.md): Export-Clixml, a remoting session and a
            // job hand on "10084", as they did when the id was a ulong, never a property bag of Value.
            new ZabbixIdTypes(description).Declared.Select(id => id.Type).OrderBy(type => type, StringComparer.Ordinal).Select(type => new XElement("Type",
                new XElement("Name", "Community.Zabbix." + type),
                new XElement("Members", new XElement("MemberSet",
                    new XElement("Name", "PSStandardMembers"),
                    new XElement("Members", new XElement("NoteProperty", new XElement("Name", "SerializationMethod"), new XElement("Value", "String"))))))));
        // An explicit utf-8 XDeclaration — but XDocument.Save(TextWriter) ignores it and instead declares the
        // TextWriter's OWN .Encoding (a plain StringWriter's is UTF-16) regardless of what bytes actually reach
        // disk: the declaration stays "utf-16" even with the XDeclaration below unless the writer overrides .Encoding.
        // The writer here (ZabbixWriteTypesPs1XmlTask, File.WriteAllText with no Encoding argument) writes UTF-8 with
        // no BOM, so a mismatched declaration would ship a file whose XML declaration lies about its own encoding
        // (pwsh's XML parser refuses it); Utf8StringWriter below is the standard fix (override .Encoding, the only
        // member XDocument.Save actually reads it from).
        var document = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XComment(" Generated by Zabbix.PowerShell.csproj's ZabbixGenerateTypesPs1Xml target from Zabbix.Generator's ZabbixTypesEmitter. Do not edit. "),
            types);
        using var writer = new Utf8StringWriter();
        document.Save(writer);
        return writer.ToString().Replace("\r\n", "\n") + "\n";
    }

    /// <summary>
    /// Generates the text of <c>Community.Zabbix.format.ps1xml</c> (loaded by the manifest's <c>FormatsToProcess</c>): a table, a
    /// list and a wide view per read record, derived from the description, so <c>Get-ZbxHost</c> prints a table of the
    /// columns a reader scans (Learn, "Strongly Encouraged Development Guidelines", SC01 "Update Display Information"),
    /// never the long property dump PowerShell falls back to for a record with more than four properties. Every view is for
    /// a person: no view shows machine data (<see cref="IsMachineData(FieldDescription)"/>: ids, secrets, uuids, hashes, raw JSON), which
    /// stays on the record, where <c>Select-Object</c>, <c>Format-List *</c> and a script read it. The columns are a rule
    /// over the model, not a list per entity: the entity's name (<see cref="ZabbixCmdletEmitter.EntityNameField"/>, the
    /// field the cmdlets resolve by), then the record's scalar fields whose wire name is in <see cref="SummaryWires"/>, in
    /// that order, at most <see cref="MaxColumns"/> in all; a record the rule finds fewer than two columns for shows its
    /// first scalar fields instead. The list view is the table's columns followed by every other field a person reads, in
    /// the record's order (<c>-Include</c> collections included, but not the <c>AdditionalFields</c> bag, which the adapter
    /// already surfaces as properties); the wide view is the name. A nested read record (a host's groups, an item's tags)
    /// gets the same views, unless it has four or fewer fields and none of them machine data, which PowerShell's own table
    /// already shows as it should; a singleton read record (no id, no name) gets a list view; a record with nothing but
    /// machine data gets none. Every clock, in every view, shows as a local date and time; the property keeps the
    /// <c>DateTimeOffset</c>.
    /// </summary>
    /// <param name="description">The description.</param>
    public static string GenerateFormat(ApiDescription description)
    {
        if (description is null) throw new ArgumentNullException(nameof(description));
        HashSet<string> sent = ZabbixNames.Sent(description);
        Dictionary<string, ServiceDescription> services = description.Services
            .GroupBy(s => s.Object, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var views = new List<XElement>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, TypeDescription> types = TypesByName(description);
        foreach (TypeDescription type in description.Types.Where(t => t.IsRead).OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            string full = FullName(type, sent);
            if (!seen.Add(full)) continue;
            IReadOnlyList<FieldDescription> columns = TableColumns(type, services, type.Role == "read" ? description.CmdletShape.Objects.FirstOrDefault(o => o.Object == type.Object)?.View : null);
            string shortName = full[(full.LastIndexOf('.') + 1)..];
            FieldDescription[] human = [.. type.Fields.Where(f => !IsMachineData(f, types))];
            // Nothing a person reads: no view, and the record's own members show.
            if (human.Length == 0) continue;
            // A small nested record with nothing a person needn't see: PowerShell's own table shows it as it should, unless
            // it carries a clock, which would print as its clock.ns text.
            if (type.Role == "nested-read" && type.Fields.Length <= 4 && human.Length == type.Fields.Length && !type.Fields.Any(IsTime)) continue;
            if (columns.Count == 0 && type.Role == "read" && IsSingleton(type))
            {
                // A singleton (authentication, housekeeping, settings: one document, no id) is read as a list: every
                // field a person reads, without the AdditionalFields bag.
                views.Add(ListView(shortName, full, human));
                continue;
            }
            // A record with no name and one column or none: its first fields a person reads, so its rows can be told apart.
            if (columns.Count < 2 && ZabbixCmdletEmitter.EntityNameField(type.Role == "read" ? type.Object ?? string.Empty : string.Empty, type) is null)
                columns = [.. columns.Concat(human.Where(f => Scalar(f) && !columns.Contains(f))).Take(MaxColumns)];
            if (columns.Count == 0)
            {
                views.Add(ListView(shortName, full, human));
                continue;
            }
            views.Add(new XElement("View",
                new XElement("Name", shortName + ".Table"),
                new XElement("ViewSelectedBy", new XElement("TypeName", full)),
                new XElement("TableControl",
                    new XElement("TableHeaders", columns.Select(c => new XElement("TableColumnHeader", Cell(c, type, types).Name == "ScriptBlock" ? new XElement("Label", c.Name) : null))),
                    new XElement("TableRowEntries", new XElement("TableRowEntry", new XElement("TableColumnItems",
                        columns.Select(c => new XElement("TableColumnItem", Cell(c, type, types)))))))));
            views.Add(new XElement("View",
                new XElement("Name", shortName + ".List"),
                new XElement("ViewSelectedBy", new XElement("TypeName", full)),
                new XElement("ListControl", new XElement("ListEntries", new XElement("ListEntry", new XElement("ListItems",
                    columns.Concat(human.Where(f => !columns.Contains(f)))
                        .Select(f => new XElement("ListItem", IsTime(f) ? new XElement("Label", f.Name) : null, Value(f)))))))));
            views.Add(new XElement("View",
                new XElement("Name", shortName + ".Wide"),
                new XElement("ViewSelectedBy", new XElement("TypeName", full)),
                new XElement("WideControl", new XElement("WideEntries", new XElement("WideEntry",
                    new XElement("WideItem", Value(columns.FirstOrDefault(c => !IsTime(c) && Scalar(c)) ?? columns[0])))))));
        }
        var document = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XComment(" Generated by Zabbix.PowerShell.csproj's ZabbixGenerateTypesPs1Xml target from Zabbix.Generator's ZabbixTypesEmitter.GenerateFormat. Do not edit. "),
            new XElement("Configuration", new XElement("ViewDefinitions", views)));
        using var writer = new Utf8StringWriter();
        document.Save(writer);
        return writer.ToString().Replace("\r\n", "\n") + "\n";
    }

    private static XElement ListView(string shortName, string full, IReadOnlyList<FieldDescription> fields)
        => new("View",
            new XElement("Name", shortName + ".List"),
            new XElement("ViewSelectedBy", new XElement("TypeName", full)),
            new XElement("ListControl", new XElement("ListEntries", new XElement("ListEntry", new XElement("ListItems",
                fields.Select(f => new XElement("ListItem", IsTime(f) ? new XElement("Label", f.Name) : null, Value(f))))))));

    /// <summary>
    /// Whether <paramref name="field"/> is data for a machine rather than a person, which no view shows: an id or a list of
    /// ids (<c>hostid</c>, <c>groupids</c>), a secret (a password, key or token) or an SNMP community (<see cref="IsCommunity"/>), an object's <c>uuid</c> or another unique
    /// string the server makes (an audit record's <c>auditid</c>, <c>recordsetid</c> and <c>resource_cuid</c>, an HA node's
    /// <c>ha_nodeid</c>, the server's <c>serverid</c>, a trace's and a span's ids), a hash (<c>*_hash</c>), a clock's
    /// nanoseconds held apart from it (<c>lastns</c>), a bitmask (<c>flags</c> as a number; as an enum it names what it
    /// means) and raw JSON. The record keeps every one: <c>$host.HostId</c>, <c>Select-Object HostId</c> and
    /// <c>Format-List *</c> read it.
    /// </summary>
    /// <param name="field">A read record's field.</param>
    public static bool IsMachineData(FieldDescription field)
    {
        if (field is null) throw new ArgumentNullException(nameof(field));
        return field.Kind is "id" or "list:id" or "json"
            || field.Secret
            || IsCommunity(field)
            || field.Wire is "uuid" or "serverid" or "auditid" or "recordsetid" or "ha_nodeid" or "traceid" or "spanid" or "parent_spanid" or "ns" or "lastns"
            || field.Wire.EndsWith("_hash", StringComparison.Ordinal)
            || field.Wire.EndsWith("cuid", StringComparison.Ordinal)
            || (field.Wire == "flags" && field.Kind is "int" or "long");
    }

    /// <summary>
    /// Whether <paramref name="field"/> is an SNMPv1 or v2c community (an interface's <c>community</c>, a discovery check's
    /// <c>snmp_community</c>): a password in all but name, so no view shows it and a record's text prints it as
    /// <c>***</c>, as it does a secret. Its parameters still take text, as the API's own tools do.
    /// </summary>
    /// <param name="field">A record's field.</param>
    public static bool IsCommunity(FieldDescription field)
    {
        if (field is null) throw new ArgumentNullException(nameof(field));
        return field.Wire is "community" or "snmp_community" && field.Kind == "string";
    }

    /// <summary>
    /// As <see cref="IsMachineData(FieldDescription)"/>, and also a field that holds records (one or a list) with nothing
    /// but machine data in them: an action operation's <c>opmessage_grp</c> rows (their own id, the operation's and the
    /// user group's), a host prototype's group links. Their records print as ids, so no list view shows the field.
    /// </summary>
    /// <param name="field">A read record's field.</param>
    /// <param name="types">The description's types by name (<see cref="TypesByName"/>).</param>
    public static bool IsMachineData(FieldDescription field, IReadOnlyDictionary<string, TypeDescription> types)
    {
        if (field is null) throw new ArgumentNullException(nameof(field));
        if (types is null) throw new ArgumentNullException(nameof(types));
        if (IsMachineData(field)) return true;
        string kind = field.Kind.StartsWith("list:", StringComparison.Ordinal) ? field.Kind["list:".Length..] : field.Kind;
        return kind.StartsWith("object:", StringComparison.Ordinal) && types.TryGetValue(kind["object:".Length..], out TypeDescription? nested)
            && nested.Fields.Length > 0 && nested.Fields.All(IsMachineData);
    }

    /// <summary>The description's types by name, the first of a name where two roles share it.</summary>
    /// <param name="description">The description.</param>
    public static Dictionary<string, TypeDescription> TypesByName(ApiDescription description)
    {
        if (description is null) throw new ArgumentNullException(nameof(description));
        var types = new Dictionary<string, TypeDescription>(StringComparer.Ordinal);
        foreach (TypeDescription type in description.Types) if (!types.ContainsKey(type.Name)) types[type.Name] = type;
        return types;
    }

    // A field a table column can show in one cell: not a list, a nested record, a select or JSON.
    private static bool Scalar(FieldDescription f) => !f.Kind.StartsWith("list:", StringComparison.Ordinal)
        && !f.Kind.StartsWith("object:", StringComparison.Ordinal) && !f.Kind.StartsWith(ZabbixTypedFields.Output, StringComparison.Ordinal) && f.Kind != "json";

    // One document with neither an id of its own (<object>id) nor a name to tell instances apart (authentication,
    // housekeeping, settings); an id it holds of another object (settings' alert_usrgrpid) is no id of its own.
    private static bool IsSingleton(TypeDescription type)
        => type.Object is { } apiObject
            && !type.Fields.Any(f => f.Kind == "id" && f.Wire == apiObject + "id")
            && ZabbixCmdletEmitter.EntityNameField(apiObject, type) is null;

    // A clock shows as local time; the property itself keeps the instant, so Where-Object/Sort-Object and a script see
    // what the API sent. Zabbix's 0 (never) shows as nothing.
    private static bool IsTime(FieldDescription field) => field.Kind == "clock";

    private static XElement Value(FieldDescription field) => IsTime(field)
        ? new XElement("ScriptBlock", "if ($_." + field.Name + " -and $_." + field.Name + ".ToUnixTimeSeconds() -gt 0) { $_." + field.Name + ".LocalDateTime }")
        : new XElement("PropertyName", field.Name);

    /// <summary>
    /// The names a reviewed view shows that the read record has no field for, by the wire name the view lists them under.
    /// The record holds only an id (a history value's item, a problem's trigger) and its <c>.get</c> has no select option
    /// for the object, so the module looks the name up and puts it on the record under this member (<c>ZabbixRowNames</c>
    /// in <c>Zabbix.PowerShell</c>). No parameter binds any of these names from a piped record.
    /// </summary>
    public static IReadOnlyDictionary<string, FieldDescription> LookedUp { get; } = new Dictionary<string, FieldDescription>(StringComparer.Ordinal)
    {
        ["hosts"] = Named("Hosts", "hosts", "list:object:Host"),
        ["item_name"] = Named("ItemName", "item_name", "string"),
        ["user_name"] = Named("UserName", "user_name", "string"),
    };

    private static FieldDescription Named(string name, string wire, string kind) => new(name, wire, kind, false, null, null, null, null, null, null, false, null);

    // A table's cell: the object a record belongs to by its name (its hosts, its role, a discovered host's addresses) where
    // the list shows the nested record, and an item's last value with its units, as the frontend writes it.
    private static XElement Cell(FieldDescription field, TypeDescription type, Dictionary<string, TypeDescription> types)
    {
        if (field.Wire == "lastvalue" && type.Fields.FirstOrDefault(f => f.Wire == "units") is { } units)
            return new XElement("ScriptBlock", "if ($_." + field.Name + ") { ('{0} {1}' -f $_." + field.Name + ", ($_." + units.Name + " -replace '^!')).TrimEnd() }");
        string kind = field.Kind.StartsWith("list:", StringComparison.Ordinal) ? field.Kind["list:".Length..] : field.Kind;
        if (!kind.StartsWith("object:", StringComparison.Ordinal) || !types.TryGetValue(kind["object:".Length..], out TypeDescription? nested)) return Value(field);
        string? Member(string wire) => nested.Fields.FirstOrDefault(f => f.Wire == wire)?.Name;
        string name = (Member("host"), Member("name")) switch
        {
            ({ } technical, { } visible) => "if ($_." + visible + ") { $_." + visible + " } else { $_." + technical + " }",
            (null, { } only) => "$_." + only,
            _ => "$_." + (Member("ip") ?? nested.Fields.First(Scalar).Name),
        };
        return new XElement("ScriptBlock", "@($_." + field.Name + " | ForEach-Object { " + name + " } | Select-Object -Unique) -join ', '");
    }

    /// <summary>At most this many table columns: what fits a 120-column console with the names Zabbix objects carry.</summary>
    public const int MaxColumns = 6;

    /// <summary>
    /// The wire names that make a table column after the name, in column order: a second name (a host's or a template's
    /// visible <c>name</c> beside its technical <c>host</c>, an alert's <c>subject</c>), the identifying key of an item or a
    /// macro, where an interface or a proxy is reached, then what a reader scans a list of monitoring objects for (the last
    /// value, state, kind, severity, when, the value). A field the
    /// description marks as one kind's only is left out, and so is machine data (<see cref="IsMachineData(FieldDescription)"/>). One
    /// vocabulary over every record, so a new record gets a table from its own fields with no line here.
    /// </summary>
    public static IReadOnlyList<string> SummaryWires { get; } =
    [
        "name", "subject", "key_", "macro", "ip", "dns", "address", "port", "status", "lastvalue", "lastclock", "state", "type", "value_type", "priority",
        "operating_mode", "available", "eventsource", "clock", "value", "severity", "acknowledged", "value_min",
        "value_avg", "value_max", "source",
    ];

    // A field the description says applies to one kind of record only ("(LOG history only)") is empty on the others,
    // so it makes no column.
    private static bool OneKindOnly(FieldDescription field)
        => field.Summary is { } summary && System.Text.RegularExpressions.Regex.IsMatch(summary, @"\([A-Za-z ]+ only\)");

    /// <summary>The table columns <see cref="GenerateFormat"/> gives <paramref name="type"/>.</summary>
    /// <param name="type">A read or nested read record.</param>
    /// <param name="services">The API objects by name.</param>
    /// <param name="view">The object's reviewed columns (<c>cmdlets.objects.&lt;object&gt;.view</c>, wire names in order, or a
    /// name the module looks up, <see cref="LookedUp"/>), which win over the rule; <see langword="null"/> or empty when the rule picks them. Machine data is left out of it as
    /// well.</param>
    public static IReadOnlyList<FieldDescription> TableColumns(TypeDescription type, IReadOnlyDictionary<string, ServiceDescription> services, IReadOnlyList<string>? view = null)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        if (services is null) throw new ArgumentNullException(nameof(services));
        if (view is { Count: > 0 })
            return [.. view.Select(wire => type.Fields.FirstOrDefault(f => f.Wire == wire) ?? (LookedUp.TryGetValue(wire, out FieldDescription? looked) ? looked : null)).Where(f => f is not null && !IsMachineData(f)).Select(f => f!)];
        FieldDescription? name = ZabbixCmdletEmitter.EntityNameField(type.Role == "read" ? type.Object ?? string.Empty : string.Empty, type);
        var columns = new List<FieldDescription>(MaxColumns);
        if (name is not null && Scalar(name) && !IsMachineData(name)) columns.Add(name);
        foreach (string wire in SummaryWires)
        {
            if (columns.Count == MaxColumns) break;
            if (type.Fields.FirstOrDefault(f => f.Wire == wire) is { } field && Scalar(field) && !OneKindOnly(field) && !IsMachineData(field) && !columns.Contains(field)) columns.Add(field);
        }
        return columns;
    }

    // The member names the shell expects on these objects, as ETS members on the read
    // records rather than second model properties — a tag's Name (the records say Tag), a host's or template's
    // DisplayName (VisibleName), a user macro's Name (its bare name: {$NAME} -> NAME), and the Name of every record a
    // command selects by -Name (a host's HostName, a user's UserName). Only where the record has no member of that name
    // already.
    private static List<XElement> ShellMembers(TypeDescription type, Dictionary<string, ServiceDescription> services)
    {
        HashSet<string> names = [.. type.Fields.Select(f => f.Name)];
        string? WireMember(string wire) => type.Fields.FirstOrDefault(f => f.Wire == wire)?.Name;
        var extra = new List<XElement>();
        if (WireMember("tag") is { } tag && WireMember("value") is not null && !names.Contains("Name"))
            extra.Add(Alias("Name", tag));
        if (type.Role == "read" && names.Contains("VisibleName") && !names.Contains("DisplayName"))
            extra.Add(Alias("DisplayName", "VisibleName"));
        if (type.Role == "read" && type.Object == "usermacro" && WireMember("macro") is { } macro && !names.Contains("Name"))
            extra.Add(new XElement("ScriptProperty",
                new XElement("Name", "Name"),
                new XElement("GetScriptBlock", "$this." + macro + " -replace '^\\{\\$(.*)\\}$', '$1'")));
        // The name a command selects the object by is -Name on every command, so the record answers .Name too: a host's is
        // its HostName, a user's its UserName. Without it (New-ZbxHost -Name 'web-01').Name is empty, and so is the Name
        // column of Select-Object Name. An alias, so the record keeps one member per field.
        if (type.Role == "read" && ZabbixCmdletEmitter.EntityNameField(type.Object ?? string.Empty, type) is { } named
            && named.Name != "Name" && !names.Contains("Name") && !extra.Exists(member => (string?)member.Element("Name") == "Name"))
            extra.Add(Alias("Name", named.Name));
        if (Shown(type, services) is { } shown)
            extra.Add(new XElement("ScriptMethod", new XElement("Name", "ToString"), new XElement("Script", shown)));
        // A clock as a local date beside the instant (Zabbix.PowerShell.ZabbixTimeMembers): a code property, which
        // runs no script, so it works in a constrained language session.
        foreach ((string member, string clock) in new[] { ("Time", "clock"), ("LastTime", "lastclock") })
        {
            if (names.Contains(member) || type.Fields.FirstOrDefault(f => f.Wire == clock) is not { Kind: "clock" } field) continue;
            if (field.Name != (clock == "clock" ? "Clock" : "LastClock")) continue;
            extra.Add(new XElement("CodeProperty",
                new XElement("Name", member),
                new XElement("GetCodeReference",
                    new XElement("TypeName", "Community.Zabbix.PowerShell.ZabbixTimeMembers"),
                    new XElement("MethodName", member))));
        }
        return extra;
    }

    // A record's text where the shell shows it as a value — an item of a host's Groups or Tags in Format-List/-Table,
    // "{Linux servers, Databases}" — rather than the C# record's compiler ToString, which prints every member,
    // AdditionalFields included: a tag as "tag: value", otherwise the name; a record with no name (a host's interface,
    // an action's operation) as the first fields its table shows that are set ("192.0.2.10 10050"). The id only when
    // nothing a person reads was read (an output of the id alone) or the record holds nothing else.
    private static string? Shown(TypeDescription type, Dictionary<string, ServiceDescription> services)
    {
        string? WireMember(string wire) => type.Fields.FirstOrDefault(f => f.Wire == wire)?.Name;
        if (WireMember("tag") is { } tag && WireMember("value") is { } value)
            return "if ($this." + value + ") { '{0}: {1}' -f $this." + tag + ", $this." + value + " } else { [string]$this." + tag + " }";
        FieldDescription? name = ZabbixCmdletEmitter.EntityNameField(type.Role == "read" ? type.Object ?? string.Empty : string.Empty, type);
        FieldDescription? id = type.Fields.FirstOrDefault(f => f.Kind == "id");
        if (name is null)
        {
            // The table's columns, padded with the record's first fields a person reads as its table is when it has fewer than two.
            List<FieldDescription> columns = [.. TableColumns(type, services, null).Where(f => !IsTime(f))];
            if (columns.Count < 2) columns.AddRange(type.Fields.Where(f => Scalar(f) && !IsMachineData(f) && !IsTime(f) && !columns.Contains(f)));
            FieldDescription[] summary = [.. columns.Take(ShownFields)];
            if (summary.Length > 0)
            {
                string text = "(@(" + string.Join(", ", summary.Select(f => "[string]$this." + f.Name)) + ") -ne '') -join ' '";
                return id is null ? text : "$text = " + text + "; if ($text) { $text } else { [string]$this." + id.Name + " }";
            }
        }
        if (name is not null && id is not null && name.Name != id.Name)
            return "if ($null -ne $this." + name.Name + ") { [string]$this." + name.Name + " } else { [string]$this." + id.Name + " }";
        if ((name ?? id) is { } only) return "[string]$this." + only.Name;
        return null;
    }

    // How many fields a nameless record's text joins: enough to tell two apart, short enough for one cell of a list.
    private const int ShownFields = 3;

    // The property a read record is told apart by (about_Types.ps1xml, PSStandardMembers): the name the cmdlets select
    // and resolve by, or the id where the record has no name (a key for sorting, which no view shows). Without it a bare
    // Sort-Object compares the records' text.
    private static FieldDescription? KeyOf(TypeDescription type, Dictionary<string, ServiceDescription> services)
        => ZabbixCmdletEmitter.EntityNameField(type.Object ?? string.Empty, type)
            ?? (type.Object is { } apiObject && services.TryGetValue(apiObject, out ServiceDescription? service)
                ? ZabbixCmdletEmitter.EntityIdField(service, type)
                : type.Fields.FirstOrDefault(f => f.Kind == "id"));

    private static XElement KeySet(FieldDescription key)
        => new("MemberSet",
            new XElement("Name", "PSStandardMembers"),
            new XElement("Members", new XElement("PropertySet",
                new XElement("Name", "DefaultKeyPropertySet"),
                new XElement("ReferencedProperties", new XElement("Name", key.Name)))));

    private static XElement Alias(string name, string referenced)
        => new("AliasProperty", new XElement("Name", name), new XElement("ReferencedMemberName", referenced));

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}
