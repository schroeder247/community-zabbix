// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// The kinds of a typed grammar (ADR 0013, section 5) and the typing the generator derives. The description holds what
/// Zabbix's source states; which .NET type the SDK gives a field of a grammar Zabbix writes as text is reviewed data, the
/// overlay's <c>fieldKinds</c> (<c>schema/overlay.json</c>), so the merge checks each entry against the model and the
/// description carries the kind:
/// <list type="bullet">
/// <item><see cref="Interval"/>: an update interval, <c>ZabbixInterval</c>.</item>
/// <item><see cref="Duration"/>: a length of time, a time unit (<c>API_TIME_UNIT</c>), <c>ZabbixDuration</c>.</item>
/// <item><see cref="Port"/>: a port, <c>ZabbixPort</c>.</item>
/// <item><see cref="Color"/>: a color, <c>ZabbixColor</c>.</item>
/// <item><see cref="TimePeriod"/>: a time period, <c>ZabbixTimePeriod</c>.</item>
/// <item><see cref="UserMacro"/>: a user macro's name, <c>ZabbixMacroName</c>.</item>
/// <item><see cref="LldMacro"/>: a low-level discovery macro's name, <c>ZabbixLldMacroName</c>.</item>
/// <item><see cref="NanoTime"/>: an APM instant to the nanosecond, <c>ZabbixTimestamp</c>.</item>
/// <item><see cref="TraceId"/> and <see cref="SpanId"/>: OpenTelemetry ids, <c>ActivityTraceId</c> and <c>ActivitySpanId</c>.</item>
/// <item><see cref="Peers"/>: the hosts that may send to a trapper, a list of <c>ZabbixPeer</c>.</item>
/// <item><see cref="ItemKey"/>: an item key, <c>ZabbixItemKey</c>.</item>
/// </list>
/// What follows from the model is typed here, once, in <see cref="ApiDescription.Read(string, List{EmitProblem})"/>
/// before the records are named, so every emitter (the records, the cmdlets, the views) sees it:
/// <list type="bullet">
/// <item><c>output:</c> and <c>list:field:</c>: a get's <c>output</c>, its <c>select</c> options and its <c>sortfield</c>,
/// typed by the record whose fields they name (<c>output:object:Host</c>), or <c>json</c> where the SDK reads that
/// object as JSON.</item>
/// <item><see cref="IdMap"/>: a method's reply keyed by the ids it was asked about, then the object they're of (<c>idmap:host:list:object:Script</c>, <c>script.getscriptsbyhosts</c>).</item>
/// </list>
/// </summary>
internal static class ZabbixTypedFields
{
    /// <summary>An update interval, in the grammar the API checks a delay against (<c>API_ITEM_DELAY</c>).</summary>
    public const string Interval = "interval";

    /// <summary>A length of time, the first part of an update interval: a number with a suffix, or a macro (<c>API_TIME_UNIT</c>).</summary>
    public const string Duration = "duration";

    /// <summary>A port: a number, or a macro where Zabbix takes one (<c>API_PORT</c>).</summary>
    public const string Port = "port";

    /// <summary>An item key: its name and parameters, as the item's <c>key_</c> holds them.</summary>
    public const string ItemKey = "itemkey";

    /// <summary>A color: six hex digits, red, green and blue (<c>API_COLOR</c>).</summary>
    public const string Color = "color";

    /// <summary>A time period: days of the week and a time of day, several joined by <c>;</c>, or a user macro (<c>API_TIME_PERIOD</c>).</summary>
    public const string TimePeriod = "timeperiod";

    /// <summary>A user macro's name, sent in braces: <c>{$SNMP_COMMUNITY}</c>.</summary>
    public const string UserMacro = "usermacro";

    /// <summary>A low-level discovery macro's name, sent in braces: <c>{#FSNAME}</c>.</summary>
    public const string LldMacro = "lldmacro";

    /// <summary>An APM instant to the nanosecond, written <c>YYYY-MM-DD hh:mm:ss.nnnnnnnnn</c> (UTC).</summary>
    public const string NanoTime = "nanotime";

    /// <summary>An OpenTelemetry trace id, 32 hex digits: <c>ActivityTraceId</c>.</summary>
    public const string TraceId = "traceid";

    /// <summary>An OpenTelemetry span id, 16 hex digits: <c>ActivitySpanId</c>.</summary>
    public const string SpanId = "spanid";

    /// <summary>A reply keyed by the ids the request named, then their object and the kind of each entry: <c>idmap:host:list:object:Script</c>.</summary>
    public const string IdMap = "idmap:";

    /// <summary>The hosts that may send to a trapper, as Zabbix's comma-separated list (<c>API_IP_RANGES</c>).</summary>
    public const string Peers = "list:peer";

    /// <summary>A get's <c>output</c> or <c>select</c> option, before the record whose fields it names.</summary>
    public const string Output = "output:";

    /// <summary>A get's <c>sortfield</c>, before the record whose fields it names.</summary>
    public const string SortFields = "list:field:";

    // The methods whose reply is keyed by the ids the request named: the scripts a user may run on each host, and on each
    // event (CScript.php 7.0: getScriptsByHosts and getScriptsByEvents key their result by host id and by event id).
    // The replies keyed by the ids their request named, and the object those ids are of.
    private static readonly Dictionary<string, string> s_idKeyedReplies = new(StringComparer.Ordinal) { ["script.getscriptsbyhosts"] = "host", ["script.getscriptsbyevents"] = "event" };

    // A select option whose name doesn't spell the member of the read record it fills: a graph's items are its gitems.
    private static readonly (string Object, string Select, string Member)[] s_selects =
    [
        ("graph", "selectGraphItems", "gitems"),
        ("graphprototype", "selectGraphItems", "gitems"),
    ];

    /// <summary><paramref name="api"/> with each field of a typed grammar given its kind.</summary>
    /// <param name="api">The description, its records not yet renamed.</param>
    public static ApiDescription Apply(ApiDescription api)
    {
        if (api is null) throw new ArgumentNullException(nameof(api));
        var types = new Dictionary<string, TypeDescription>(StringComparer.Ordinal);
        foreach (TypeDescription type in api.Types) types[type.Name] = type;
        return api with
        {
            Types = [.. api.Types.Select(type => type with { Fields = [.. type.Fields.Select(field => field with { Kind = KindOf(api, types, type, field) })] })],
            Services = [.. api.Services.Select(service => service with { Methods = [.. service.Methods.Select(method => method with { Result = ReplyOf(method) })] })],
        };
    }

    /// <summary>The record a get returns: its object's model, else the record its method answers.</summary>
    /// <param name="api">The description.</param>
    /// <param name="types">Its records by name.</param>
    /// <param name="get">A get's parameters.</param>
    internal static TypeDescription? RecordOf(ApiDescription api, IReadOnlyDictionary<string, TypeDescription> types, TypeDescription get)
    {
        if (get.Object is null || api.Services.FirstOrDefault(s => s.Object == get.Object) is not { } service) return null;
        if (service.Model is { } model && types.TryGetValue(model, out TypeDescription? read)) return read;
        string? result = service.Methods.FirstOrDefault(m => m.Parameters == "object:" + get.Name)?.Result;
        string? record = result is null ? null : result.StartsWith("list:object:", StringComparison.Ordinal) ? result.Substring(12) : result.StartsWith("object:", StringComparison.Ordinal) ? result.Substring(7) : null;
        return record is not null && types.TryGetValue(record, out TypeDescription? answered) ? answered : null;
    }

    private static string KindOf(ApiDescription api, IReadOnlyDictionary<string, TypeDescription> types, TypeDescription type, FieldDescription field)
    {
        if (field.Kind == "output") return Output + OutputTarget(api, types, type, field);
        if (type.Role == "get" && field.Wire == "sortfield" && field.Kind == "list:string")
            return SortFields + (RecordOf(api, types, type) is { } record ? "object:" + record.Name : "json");
        return field.Kind;
    }

    // A reply keyed by the ids its request named is keyed by those ids, not by their text.
    private static string ReplyOf(MethodDescription method)
        => s_idKeyedReplies.TryGetValue(method.Api, out string? keys) && method.Result.StartsWith("map:", StringComparison.Ordinal) ? IdMap + keys + ":" + method.Result.Substring(4) : method.Result;

    // The record an output or select option names the fields of: a get's output names its record's, a select the record
    // the member it fills holds, found by the select's name without "select", case and underscores aside
    // (selectHostGroups fills hostgroups, select_acknowledges acknowledges). JSON where that's a value, not a record: a
    // role's rules, an event's related object, whose kind its source decides, an image's data, a diagnostic's statistics.
    private static string OutputTarget(ApiDescription api, IReadOnlyDictionary<string, TypeDescription> types, TypeDescription type, FieldDescription field)
    {
        if (type.Role != "get" || RecordOf(api, types, type) is not { } record) return "json";
        if (field.Wire == "output") return "object:" + record.Name;
        if (!field.Wire.StartsWith("select", StringComparison.Ordinal)) return "json";
        string member = s_selects.FirstOrDefault(s => s.Object == type.Object && s.Select == field.Wire).Member ?? Plain(field.Wire.Substring(6));
        FieldDescription[] filled = [.. record.Fields.Where(f => Plain(f.Wire) == Plain(member))];
        if (filled.Length != 1) return "json";
        string kind = filled[0].Kind.StartsWith("list:", StringComparison.Ordinal) ? filled[0].Kind.Substring(5) : filled[0].Kind;
        return kind.StartsWith("object:", StringComparison.Ordinal) && types.ContainsKey(kind.Substring(7)) ? kind : "json";
    }

    // A name without its underscores, in lower case, for matching a select to the member it fills.
    private static string Plain(string name) => new string(name.Where(c => c != '_').Select(char.ToLowerInvariant).ToArray());
}
