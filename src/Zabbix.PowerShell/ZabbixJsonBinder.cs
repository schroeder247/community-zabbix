// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Management.Automation;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Binds a loose PowerShell value to any SDK request or parameters type through that type's own JSON contract.
/// </summary>
/// <remarks>
/// <see cref="RemapKeys"/> renames every <see cref="Hashtable"/> key (a C# property name, case-insensitive, or a wire
/// name) to the wire name the target type declares, recursively; <c>ZabbixJsonShape.FromShell</c> then turns the value
/// into one <see cref="JsonElement"/>, deserialized once through the <see cref="JsonTypeInfo{T}"/> the wire uses, so
/// every converter and nested list or record is handled by the contract that (de)serializes the wire.
/// <see cref="LanguagePrimitives.ConvertTo(object,Type)"/> is not used: it matches keys by C# name only
/// (<c>"ipmi_username"</c> does not bind <c>IpmiUserName</c>) and cannot populate an <c>IReadOnlyList&lt;T&gt;</c>
/// property at any depth. Every member is a pure function of its arguments. <see cref="ZabbixRecordConverter"/> wraps
/// <see cref="Bind(object?, JsonTypeInfo)"/>, so <c>[ZabbixHostCreateRequest]@{...}</c> binds through PowerShell's own
/// parameter binder.
/// </remarks>
internal static class ZabbixJsonBinder
{
    // Cached once per type: every public instance property's own wire name (JsonPropertyNameAttribute), keyed
    // case-insensitively — the same lookup the type's own JSON contract uses to read/write, so a hashtable key like
    // "ipmi_username" and the wire agree on what it means.
    private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>> s_wirePropertiesByType = new();

    /// <summary>
    /// Converts <paramref name="value"/> to <typeparamref name="T"/> through <paramref name="typeInfo"/> — the
    /// entry point a cmdlet calls (<see cref="ZabbixRecordConverter"/> calls the non-generic form). An already-<typeparamref name="T"/>
    /// argument passes straight through, unchanged (no round trip through JSON at all). A <see cref="Hashtable"/>,
    /// any other <see cref="IDictionary"/>, or a <c>[pscustomobject]</c> has its keys remapped to the wire name first
    /// (<see cref="RemapKeys"/>, recursively); everything else is handed to <c>ZabbixJsonShape.FromShell</c> as given.
    /// </summary>
    public static T Bind<T>(object? value, JsonTypeInfo<T> typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        return (T)Bind(value, (JsonTypeInfo)typeInfo)!;
    }

    /// <summary>
    /// <see cref="Bind{T}"/>'s own non-generic form, for a caller that only has a <see cref="JsonTypeInfo"/> (not the
    /// closed <see cref="JsonTypeInfo{T}"/>) — <see cref="ZabbixRecordConverter"/>, which resolves the target type at
    /// run time from whatever destination type PowerShell's own binder asks for, one shared reflection-built index
    /// rather than a generic method per closed type.
    /// </summary>
    internal static object? Bind(object? value, JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        object? unwrapped = Unwrap(value);
        if (typeInfo.Type.IsInstanceOfType(unwrapped)) return unwrapped;
        if (IsRequestRecord(unwrapped)) return FromRecord(unwrapped!, typeInfo);
        if (unwrapped is not null && ZabbixParts.TryRequestsOf(unwrapped.GetType(), out Type[]? requests)) return FromPart(unwrapped, requests, typeInfo);
        object? shaped = AsHashtable(unwrapped) is { } table ? RemapKeys(table, typeInfo.Type) : unwrapped;
        JsonElement element = ZabbixJsonShape.FromShell(shaped);
        return element.Deserialize(typeInfo)
            ?? throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"'{value}' does not shape a {typeInfo.Type.Name}"));
    }

    /// <summary>
    /// Whether <paramref name="value"/> is one of the SDK's request records, what a <c>New-Zbx*</c> builder writes: it
    /// binds to another request's record of the same shape (a dashboard page for a create to the page of an update). A
    /// record read from the server is not one: it binds where it is the same part (<see cref="ZabbixParts"/>), or says so
    /// itself where it may become a request (<c>ToRequest</c>).
    /// </summary>
    /// <param name="value">The unwrapped value.</param>
    internal static bool IsRequestRecord([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] object? value)
        => value?.GetType() is { IsClass: true, Namespace: "Community.Zabbix.Requests" } type && ZabbixContracts.TryFind(type, out _);

    // A request record as another of the same shape, through the wire form both share. A member the target doesn't have,
    // or has as another enum (whose numbers mean something else), is refused rather than dropped or misread.
    private static object FromRecord(object record, JsonTypeInfo target)
    {
        Dictionary<string, PropertyInfo> source = WireMap(record.GetType()), taken = WireMap(target.Type);
        JsonElement element = ZabbixJsonShape.FromShell(record);
        foreach (JsonProperty member in element.EnumerateObject())
        {
            if (member.Value.ValueKind == JsonValueKind.Null || !source.TryGetValue(member.Name, out PropertyInfo? from)) continue;
            if (!taken.TryGetValue(member.Name, out PropertyInfo? to) || !SameMeaning(from, to))
                throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"a {record.GetType().Name} is not a {target.Type.Name}: its {from.Name} has no place there"));
        }
        return element.Deserialize(target)!;

        static Type ValueType(PropertyInfo property) => Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        static bool SameMeaning(PropertyInfo from, PropertyInfo to) => !ValueType(from).IsEnum || ValueType(from) == ValueType(to);
    }

    // A part read from the server as the request record that sends the same part (a dashboard's page for New-ZbxDashboard):
    // the fields both have, by the wire form they share. What only the read record has (its own id, its owner's, what the
    // server works out) is not sent. To another owner's record of the same shape it goes through its own request record.
    private static object FromPart(object part, Type[] requests, JsonTypeInfo target)
    {
        if (!requests.Contains(target.Type) && ZabbixContracts.TryFind(requests[0], out JsonTypeInfo? own)) return FromRecord(FromPart(part, requests, own), target);
        return ZabbixParts.ToRequest(ZabbixJsonShape.FromShell(part), target);
    }

    /// <summary>
    /// <paramref name="properties"/> as the JSON object <paramref name="targetType"/>'s own contract reads: its keys
    /// remapped to wire names (<see cref="RemapKeys"/>), the values written by <c>ZabbixJsonShape.FromShell</c>. The
    /// <c>-AdditionalProperty</c> half of <see cref="ZabbixPropertyOverrides.Apply{TRequest}"/>.
    /// </summary>
    /// <exception cref="ArgumentException">See <see cref="RemapKeys"/>.</exception>
    internal static JsonObject ToJsonObject(Hashtable properties, Type targetType)
    {
        JsonElement element = ZabbixJsonShape.FromShell(RemapKeys(properties, targetType));
        return element.ValueKind == JsonValueKind.Object ? JsonObject.Create(element)! : [];
    }

    /// <summary>
    /// PowerShell's own "this is really the wrapped value, not an object with members" unwrap: every value here that
    /// arrives from the pipeline or a parameter may be a <see cref="PSObject"/>, but a <see cref="PSObject"/> whose
    /// <see cref="PSObject.BaseObject"/> is the <see cref="PSCustomObject"/> marker holds its real data in the
    /// <see cref="PSObject"/>'s own members (<c>[pscustomobject]@{...}</c>) — unwrapping THAT would lose them, so it
    /// is left wrapped for <see cref="ZabbixJsonShape.FromShell"/> (the only place that knows how to read a
    /// <see cref="PSObject"/>'s members) to shape directly.
    /// </summary>
    internal static object? Unwrap(object? value) => value is PSObject { BaseObject: not PSCustomObject } wrapped ? wrapped.BaseObject : value;

    /// <summary>
    /// Every key of <paramref name="properties"/>, renamed from its C# property name (case-insensitive) or its own
    /// wire name to the wire name <paramref name="targetType"/> declares for it — recursively: a value that is
    /// itself a <see cref="Hashtable"/> (or a list of them) destined for a nested record/record-list property gets
    /// ITS OWN keys remapped against the nested type first, at any depth. A key naming no property of
    /// <paramref name="targetType"/>: on a <c>*GetParameters</c> record, a field of the entity itself goes into
    /// <c>filter</c> (<c>-Filter @{ host = 'web-01' }</c> sends <c>filter.host</c>); on a record with an
    /// extension-data bag it passes through unchanged (the bag, at deserialize time); anything else is refused. Returns
    /// a <see cref="Hashtable"/>, not a <see cref="JsonNode"/>: the remapped structure still goes through
    /// <c>ZabbixJsonShape.FromShell</c> once, at the top, for its enum/number/<c>PSCustomObject</c> shaping.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Two distinct keys in <paramref name="properties"/> resolve to the same wire field with different values — an
    /// ambiguous call (e.g. <c>@{ ipmi_username = 'a'; IpmiUserName = 'b' }</c>), refused rather than silently
    /// picking one. Or a key names nothing <paramref name="targetType"/> (or, for a get, its entity) knows — refused,
    /// naming the key, rather than dropped by the JSON contract or ignored by the server. A key that starts with a capital
    /// names a property, so one the record does not have is refused too, never sent as a field of that spelling.
    /// </exception>
    public static Hashtable RemapKeys(Hashtable properties, Type targetType)
    {
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentNullException.ThrowIfNull(targetType);
        var result = new Hashtable(StringComparer.Ordinal);
        var originalKeyOf = new Dictionary<string, string>(StringComparer.Ordinal);
        Dictionary<string, PropertyInfo> wireProperties = WireMap(targetType);
        Hashtable? folded = null;
        foreach (DictionaryEntry entry in properties)
        {
            string key = entry.Key switch
            {
                string s => s,
                null => throw new ArgumentException("an -AdditionalProperty/-Filter key cannot be null", nameof(properties)),
                _ => entry.Key.ToString() ?? throw new ArgumentException("an -AdditionalProperty/-Filter key cannot be null", nameof(properties)),
            };
            PropertyInfo? property = targetType.GetProperty(key, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (property is null) wireProperties.TryGetValue(key, out property);
            bool routed = property is not null && !string.Equals(property.Name, "AdditionalFields", StringComparison.Ordinal);
            if (!routed && UnknownKey(targetType, key) is { } filterField)
            {
                folded ??= new Hashtable(StringComparer.Ordinal);
                folded[filterField] = Unwrap(entry.Value);
                continue;
            }
            string wireKey = routed ? (WireName(property!) ?? property!.Name) : key;
            object? value = !routed ? entry.Value
                : IsConditions(property!.PropertyType) ? RemapConditions(entry.Value, property.PropertyType, ReadRecordOf(targetType))
                : RemapValue(entry.Value, property.PropertyType);
            if (result.ContainsKey(wireKey))
            {
                if (!ValuesEqual(result[wireKey], value))
                    throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                        $"'{originalKeyOf[wireKey]}' and '{key}' both resolve to wire field '{wireKey}' with different values — give it once"));
                continue;
            }
            result[wireKey] = value;
            originalKeyOf[wireKey] = key;
        }
        if (folded is not null)
        {
            // -Filter @{ host = 'web-01' } is the API's filter object. Merged with an explicit filter entry the caller
            // also gave (-Filter @{ filter = @{...}; host = '...' }), the explicit one winning a key both name.
            // The folded values take what a filter written out takes: a member's name for an enum, and so on.
            var filter = new Hashtable(StringComparer.Ordinal);
            Type? conditions = targetType.GetProperty("Filter", BindingFlags.Public | BindingFlags.Instance)?.PropertyType;
            object? typed = conditions is not null && IsConditions(conditions) ? RemapConditions(folded, conditions, ReadRecordOf(targetType)) : folded;
            foreach (DictionaryEntry entry in (Hashtable)typed!) filter[entry.Key] = entry.Value;
            if (result["filter"] is object explicitFilter && AsHashtable(Unwrap(explicitFilter)) is { } given)
                foreach (DictionaryEntry entry in given) filter[entry.Key] = entry.Value;
            result["filter"] = filter;
        }
        return result;
    }

    // A key naming no member of targetType. On a *GetParameters record, a key naming a field of the entity itself
    // (ZabbixHostGetParameters → ZabbixHost's own wire fields) belongs in the API's filter object — returns that
    // field's wire name. On a record that carries an extension-data bag it is sent as given (null: the caller's escape hatch for a field a newer Zabbix added).
    // Anything else would be dropped by the JSON contract, or (a get's bag) sent as a top-level parameter the server
    // ignores without an error (host.get on 7.0.31 and 8.0.0: {"host":"zzz"} returns every host) — so it is refused,
    // naming the key.
    private static string? UnknownKey(Type targetType, string key)
    {
        bool isGet = typeof(global::Community.Zabbix.IZabbixGetParameters).IsAssignableFrom(targetType);
        if (isGet)
        {
            if (ReadRecordOf(targetType) is { } read)
            {
                PropertyInfo? field = read.GetProperty(key, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (field is null) WireMap(read).TryGetValue(key, out field);
                if (field is not null && WireName(field) is { } wire) return wire;
            }
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"'{key}' is neither a parameter of {targetType.Name} nor a field of {ReadRecordOf(targetType)?.Name ?? "the entity"} it can filter on"));
        }
        // The bag sends a key as it is written, and the API's own names never start with a capital (no field of any
        // version does): a key that does is a property name this record does not have. Sent as written it would be a field
        // the server does not know, which the older services drop without an error (host.create took
        // @{ Inventory = @{ Location = 'x' } } and stored no inventory), so it is refused here, naming the key.
        if (targetType.GetProperty("AdditionalFields", BindingFlags.Public | BindingFlags.Instance) is not null && !(key.Length > 0 && char.IsUpper(key[0]))) return null;
        throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
            $"'{key}' is not a property of {targetType.Name}; a field the record does not model is given by the API's own name for it, which is lower case"));
    }

    // The entity a get's parameters record selects, from the registry of entity shapes, which carries both (the overlay's
    // model names diverge from the stems: correlation.get reads ZabbixCorrelation).
    private static Type? ReadRecordOf(Type parametersType) => ZabbixEntities.EntityOfParameters(parametersType);

    // Structural equality over RemapValue's own output shapes (Hashtable/List<object?>/scalar) — NOT
    // ZabbixJsonShape.FromShell (a bare string there means "this is already JSON text to parse", not "this is a
    // string VALUE"; calling it on a plain scalar like "root" throws). Used only to tell whether two -AdditionalProperty
    // keys resolving to the same wire field genuinely conflict, or just happen to repeat the same value.
    private static bool ValuesEqual(object? a, object? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a is Hashtable ha && b is Hashtable hb)
        {
            if (ha.Count != hb.Count) return false;
            foreach (DictionaryEntry entry in ha)
                if (!hb.ContainsKey(entry.Key!) || !ValuesEqual(entry.Value, hb[entry.Key!])) return false;
            return true;
        }
        if (a is List<object?> la && b is List<object?> lb)
        {
            if (la.Count != lb.Count) return false;
            for (int i = 0; i < la.Count; i++) if (!ValuesEqual(la[i], lb[i])) return false;
            return true;
        }
        return Equals(a, b);
    }

    // A value bound for a nested record/record-list property: a Hashtable (or a list of them) gets its own keys
    // remapped via RemapKeys, recursively; everything else (a scalar, an enum, a string, an already-typed CLR
    // instance) is left as-is — ZabbixJsonShape.FromShell's own walk handles it at the top, once, the same way it
    // would a value that needed no remapping at all.
    private static object? RemapValue(object? value, Type targetType)
    {
        // A filter or a search reached without the get it belongs to (a conditions value nested in a list): kept as given.
        if (IsConditions(targetType)) return value;
        object? unwrapped = Unwrap(value);
        if (unwrapped is null) return null;
        // One value where the record models a list is the list of that value, as PowerShell promotes a scalar for a T[]
        // parameter and the API itself accepts either (-Filter @{ itemids = $item.ItemId } binds rather than failing with
        // "could not be converted to IReadOnlyList`1[String]").
        if (ListElementType(targetType) is { } listElement && (unwrapped is string || unwrapped is not IEnumerable || AsHashtable(unwrapped) is not null))
            return new List<object?> { RemapValue(unwrapped, listElement) };
        Type elementType = ListElementType(targetType) ?? targetType;
        if (elementType.IsClass && elementType != typeof(string) && AsHashtable(unwrapped) is { } table)
            return RemapKeys(table, elementType);
        // A set of flags takes what a parameter of its type takes, by PowerShell's own conversion: one name, several
        // separated by commas ('High, Disaster'), an array of names, or the number. The JSON contract reads one name or a
        // number, so a set written as a parameter takes it (-Month January, March) would be refused inside a hashtable.
        if (ListElementType(targetType) is null && IsFlags(elementType) && (unwrapped is string || unwrapped is IEnumerable))
            return ConvertTyped(unwrapped, Nullable.GetUnderlyingType(elementType) ?? elementType);
        // An already-typed SDK record VALUE nested inside a hashtable ([ImportRuleRequest]@{ Hosts =
        // [ImportRuleHostRequest]@{...} }) stays the record: ZabbixJsonShape.FromShell writes it through its OWN
        // source-generated contract (wire names, converters), not its C# property names.
        if (ZabbixContracts.TryFind(unwrapped.GetType(), out JsonTypeInfo? contract) && contract.Kind == JsonTypeInfoKind.Object)
            return unwrapped;
        if (unwrapped is not string && unwrapped is IEnumerable many && ListElementType(targetType) is not null)
        {
            var list = new List<object?>();
            foreach (object? item in many) list.Add(RemapValue(item, elementType));
            return list;
        }
        // Zabbix's own wire convention: many "numeric" fields (ids, durations, timestamps) are transmitted as JSON
        // strings, not numbers (the PHP API's own type juggling) — modelled here as a plain `string` property. A
        // PowerShell caller naturally types an unquoted number for one of these (-AdditionalProperty @{ period = 3600 }),
        // which ZabbixJsonShape.FromShell would otherwise write as a JSON
        // number — strict deserialization to `string` then fails ("Cannot get the value of a token type 'Number' as
        // a string"). Stringify here, where the field's DECLARED type is known, rather than guessing at
        // every numeric-looking value regardless of its destination.
        // A color inside a hashtable-built record takes what a -...Color parameter takes: a color's name becomes its
        // hex, and a text that is no color is refused here, by name, before the server sees it.
        if ((Nullable.GetUnderlyingType(elementType) ?? elementType) == typeof(global::Community.Zabbix.ZabbixColor) && unwrapped is string color)
            return ZabbixMapColorAttribute.TryHex(color, out string? hex) ? hex : throw new ArgumentException(ZabbixMapColorAttribute.Refusal(color));
        if (elementType == typeof(string) && unwrapped is not string && IsJsonScalarNumberOrBool(unwrapped))
            return Convert.ToString(unwrapped, CultureInfo.InvariantCulture);
        return unwrapped;
    }

    private static bool IsConditions(Type type) => typeof(global::Community.Zabbix.ZabbixGetConditions).IsAssignableFrom(type);

    private static bool IsFlags(Type type) => (Nullable.GetUnderlyingType(type) ?? type) is { IsEnum: true } scalar && scalar.IsDefined(typeof(FlagsAttribute), inherit: false);

    // PowerShell's own conversion to a parameter's type, so a hashtable's value and a parameter's are read by one rule.
    private static object ConvertTyped(object value, Type type)
    {
        try
        {
            return LanguagePrimitives.ConvertTo(value, type, CultureInfo.InvariantCulture);
        }
        catch (PSInvalidCastException refused)
        {
            string shown = value is string ? (string)value : string.Join(", ", ((IEnumerable)value).Cast<object?>());
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"'{shown}' is not a {type.Name}: use {string.Join(", ", Enum.GetNames(type))}, or the number"), refused);
        }
    }

    // A get's filter or search written as a hashtable: each key is a property of the object the get reads (Severity,
    // case-insensitive) or the API's own name for the field (priority), sent under the API's name; a filter's values
    // are converted as the typed member of that name takes them, so an enum is written by its member's name
    // (@{ Action = 'Login' }) or its number. A key that names no property of the object is kept as written: a field of
    // one of the object's lists (a host's interfaces' ip), or of a newer Zabbix. The conditions record itself refuses a
    // filter on a field the server would skip (ZabbixGetConditions' indexer).
    private static object? RemapConditions(object? value, Type conditionsType, Type? entity)
    {
        if (AsHashtable(Unwrap(value)) is not { } table) return value;
        var result = new Hashtable(StringComparer.Ordinal);
        var originalKeyOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in table)
        {
            string key = Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? throw new ArgumentException("a filter's or search's key cannot be null", nameof(value));
            PropertyInfo? field = entity?.GetProperty(key, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (field is null && entity is not null) WireMap(entity).TryGetValue(key, out field);
            string wire = field is not null && WireName(field) is { } named ? named : key;
            // As in a record's bag: a field the entity does not model is given by the API's own name, which never starts
            // with a capital, so a key that does is a property name the entity does not have. The server skips a condition
            // on a field it does not know without an error and answers with every object, so the key is refused here.
            if (field is null && entity is not null && key.Length > 0 && char.IsUpper(key[0]))
                throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                    $"'{key}' is not a property of {entity.Name}; a field the record does not model is given by the API's own name for it, which is lower case"));
            object? condition = Unwrap(entry.Value);
            // The member that types the field: a list of its values in a filter (one text in a search).
            Type? element = field is null ? null
                : (conditionsType.GetProperty(field.Name, BindingFlags.Public | BindingFlags.Instance) ?? conditionsType.GetProperty(field.Name + "Value", BindingFlags.Public | BindingFlags.Instance))?.PropertyType is { } member
                    ? ListElementType(member) : null;
            if (element is { IsEnum: true } && condition is not null)
            {
                condition = condition is string || condition is not IEnumerable
                    ? ConvertEnum(condition, element)
                    : ((IEnumerable)condition).Cast<object?>().Select(one => Unwrap(one) is { } given ? ConvertEnum(given, element) : null).ToList();
            }
            if (result.ContainsKey(wire))
                throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"'{originalKeyOf[wire]}' and '{key}' both name the field '{wire}': give it once"));
            result[wire] = condition;
            originalKeyOf[wire] = key;
        }
        return result;
    }

    // One value of a filter on an enum field: a number as it is (the API's own form, and a code a newer Zabbix added), a
    // member's name as the member.
    private static object ConvertEnum(object value, Type type)
        => value is string text && !long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? ConvertTyped(text, type) : value;

    // Every record-shaped loose value, as the Hashtable RemapKeys walks: a Hashtable as is, any other IDictionary
    // ([ordered]@{...}) copied into one, and a [pscustomobject] flattened from its own properties — which
    // LanguagePrimitives.ConvertTo(pscustomobject, typeof(Hashtable)) does NOT do (PSInvalidCastException:
    // the IDictionary→Hashtable conversion only fires when the source already IS an IDictionary). null for anything
    // else (a scalar, an already-typed record, a list).
    private static Hashtable? AsHashtable(object? value)
    {
        switch (value)
        {
            case Hashtable table:
                return table;
            case IDictionary dictionary:
                return new Hashtable(dictionary);
            case PSObject { BaseObject: PSCustomObject } custom:
                var flattened = new Hashtable();
                foreach (PSPropertyInfo property in custom.Properties) flattened[property.Name] = property.Value;
                return flattened;
            default:
                return null;
        }
    }

    private static bool IsJsonScalarNumberOrBool(object value)
        => value is bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;

    // The element type of a generic list-shaped interface a generated request models a nested-record-list field as
    // (ZabbixApiEmitter only ever emits IReadOnlyList<T> for these, but IList/ICollection/IEnumerable<T> are handled
    // too), OR a concrete T[]/List<T> (ZabbixRecordConverter's own use: a cmdlet or record property may declare a
    // record-list parameter either way). null for anything else (a scalar field, a single nested record).
    internal static Type? ListElementType(Type type)
    {
        if (type.IsArray) return type.GetElementType();
        if (!type.IsGenericType) return null;
        Type definition = type.GetGenericTypeDefinition();
        if (definition != typeof(IReadOnlyList<>) && definition != typeof(IReadOnlyCollection<>)
            && definition != typeof(IList<>) && definition != typeof(ICollection<>) && definition != typeof(IEnumerable<>)
            && definition != typeof(List<>))
            return null;
        return type.GetGenericArguments()[0];
    }

    // The public properties by wire name, then the wire members the contract includes that no public property names: a
    // get's sortorder, which its public Sort sends with sortfield.
    private static Dictionary<string, PropertyInfo> WireMap(Type t) => s_wirePropertiesByType.GetOrAdd(t, static type =>
    {
        Dictionary<string, PropertyInfo> map = type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => (Property: p, Wire: p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name))
            .Where(p => p.Wire is not null)
            .ToDictionary(p => p.Wire!, p => p.Property, StringComparer.OrdinalIgnoreCase);
        foreach (PropertyInfo included in type.GetProperties(BindingFlags.NonPublic | BindingFlags.Instance).Where(p => p.GetCustomAttribute<JsonIncludeAttribute>() is not null))
            if (WireName(included) is { } wire) map.TryAdd(wire, included);
        return map;
    });

    private static string? WireName(PropertyInfo property) => property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;
}
