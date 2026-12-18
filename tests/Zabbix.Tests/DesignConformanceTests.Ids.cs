// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Text.RegularExpressions;
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// One id shape: a Zabbix object id is its object's id type (<see cref="IZabbixId{TSelf}"/>, docs/adr/0034-typed-ids.md)
/// or, where no object owns it, a <see cref="ulong"/>, on every public member of every package, so an id is never text or
/// a signed number. A member is an id by its name (<c>HostId</c>,
/// <c>ItemIds</c>, <c>Id</c>); the exemptions are computed from the member, never listed: a secret (a session's id is a
/// credential, not an object's key), and a name the API description types as something else (an OAuth client's
/// <c>ClientId</c>, a trace's <c>TraceId</c>, a log's <c>LogEventId</c>). The generated records follow the description's
/// kinds by construction, so the rule reads the hand-written packages and takes those names from the generated ones.
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void Every_public_id_is_a_typed_id_or_a_ulong()
    {
        Assembly described = typeof(ZabbixHost).Assembly;
        HashSet<string> notIds = [.. IdsOfAnotherType(described.GetExportedTypes(), []).Select(offender => offender[(offender.IndexOf('.', StringComparison.Ordinal) + 1)..offender.IndexOf(':', StringComparison.Ordinal)])];

        AssertNone(IdsOfAnotherType(Libraries.PublicTypes.Where(type => type.Assembly != described), notIds));
    }

    // The raw ids a typed id can't replace, each listed: each names an object whose kind another member says (an event's
    // objectid and object, a page target's kind and id, an audit entry's resourceid and resourcetype, a map element's
    // elementid and elementtype, a not-found error's object type and id). Every other id an object owns is its object's id
    // type, and a new raw one fails the build's tests until it is typed or listed here.
    private static readonly HashSet<string> s_rawIds =
    [
        "ZabbixAlertGetParameters.ObjectIds: IReadOnlyList`1",
        "ZabbixAlertWhere.ObjectId: ZabbixListField`2",
        "ZabbixAuditLogWhere.ResourceId: ZabbixFilterField`2",
        "ZabbixEventWhere.ObjectId: ZabbixFilterField`2",
        "ZabbixProblemWhere.ObjectId: ZabbixFilterField`2",
        "ZabbixAuditLogEntry.ResourceId: Nullable`1",
        "ZabbixAuditLogGetFilter.ResourceId: IReadOnlyList`1",
        "ZabbixEvent.ObjectId: Nullable`1",
        "ZabbixEventGetFilter.ObjectId: IReadOnlyList`1",
        "ZabbixEventGetParameters.ObjectIds: IReadOnlyList`1",
        "ZabbixInheritedTag.ObjectId: Nullable`1",
        "ZabbixMapElement.ElementId: Nullable`1",
        "ZabbixNotFoundException.Id: Nullable`1",
        "ZabbixPageTarget.Id: UInt64",
        "ZabbixProblem.ObjectId: Nullable`1",
        "ZabbixProblemGetFilter.ObjectId: IReadOnlyList`1",
        "ZabbixProblemGetParameters.ObjectIds: IReadOnlyList`1",
        "ZabbixTriggerLastEvent.ObjectId: Nullable`1",
    ];

    [Fact]
    public void Every_public_id_an_object_owns_is_its_objects_id_type()
        => AssertNone(RawIds(Libraries.PublicTypes).Where(offender => !s_rawIds.Contains(offender)));

    [Fact]
    public void Every_listed_raw_id_is_still_a_raw_id()
        => Assert.Empty(s_rawIds.Except(RawIds(Libraries.PublicTypes)));

    [Fact]
    public void The_raw_id_rule_sees_a_number_a_number_list_and_a_parameter_and_passes_a_typed_one()
        => Assert.Equal(
            ["RawIdProbe.Fetch(hostIds): IEnumerable`1", "RawIdProbe.GroupId: UInt64", "RawIdProbe.ObjectId: ZabbixFilterField`2", "RawIdProbe.TemplateIds: IReadOnlyList`1"],
            RawIds([typeof(RawIdProbe)]).Order(StringComparer.Ordinal));

    // The id members typed as a bare number (ulong, a ulong list). A FromUInt64 is the conversion from a number that sits beside
    // a typed id's own (ZabbixHostGroupRequest.FromUInt64, as its implicit operator), not an id member.
    internal static IEnumerable<string> RawIds(IEnumerable<Type> types)
    {
        foreach (Type type in types.Where(type => !IsCompilerGenerated(type) && !typeof(IZabbixId).IsAssignableFrom(type)))
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (IsId(property.Name) && !IsSecret(property) && IsRawId(property.PropertyType))
                    yield return $"{type.Name}.{property.Name}: {property.PropertyType.Name}";
            }
            foreach (MethodBase method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => !method.IsSpecialName && method.Name != "FromUInt64")
                .Cast<MethodBase>()
                .Concat(type.GetConstructors()))
            {
                foreach (ParameterInfo parameter in method.GetParameters())
                {
                    if (parameter.Name is { } name && IsId(name) && !IsSecret(parameter) && IsRawId(parameter.ParameterType)
                        && !(type.GetProperty(char.ToUpperInvariant(name[0]) + name[1..]) is { } own && IsRawId(own.PropertyType)))   // a raw property says it once
                        yield return $"{type.Name}.{(method is ConstructorInfo ? ".ctor" : method.Name)}({name}): {parameter.ParameterType.Name}";
                }
            }
        }
    }

    private static bool IsRawId(Type type)
    {
        Type element = Nullable.GetUnderlyingType(type) ?? type;
        if (element == typeof(ulong)) return true;
        if (element.IsArray) return IsRawId(element.GetElementType()!);
        // a query's Where field: ZabbixFilterField<ZabbixEvent, ulong> compares a raw id
        if (element.IsGenericType && element.GetGenericArguments() is [_, { } compared] && element.Name.EndsWith("Field`2", StringComparison.Ordinal)) return IsRawId(compared);
        return element.IsGenericType && element.GetGenericArguments() is [{ } argument] && typeof(IEnumerable<>).MakeGenericType(argument).IsAssignableFrom(element) && IsRawId(argument);
    }

    [Fact]
    public void The_id_rule_sees_a_text_id_a_number_list_and_a_parameter()
        => Assert.Equal(
            ["IdProbe.Fetch(itemIds): IEnumerable`1", "IdProbe.HostId: String", "IdProbe.ProxyIds: IReadOnlyList`1"],
            IdsOfAnotherType([typeof(IdProbe)], ["ClientId"]).Order(StringComparer.Ordinal));

    internal static IEnumerable<string> IdsOfAnotherType(IEnumerable<Type> types, HashSet<string> notIds)
    {
        foreach (Type type in types.Where(type => !IsCompilerGenerated(type)))
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (IsId(property.Name) && !notIds.Contains(property.Name) && !IsSecret(property) && !CarriesZabbixId(property.PropertyType))
                    yield return $"{type.Name}.{property.Name}: {property.PropertyType.Name}";
            }
            foreach (MethodBase method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => !method.IsSpecialName)
                .Cast<MethodBase>()
                .Concat(type.GetConstructors()))
            {
                foreach (ParameterInfo parameter in method.GetParameters())
                {
                    if (parameter.Name is { } name && IsId(name) && !notIds.Contains(char.ToUpperInvariant(name[0]) + name[1..]) && !IsSecret(parameter) && !CarriesZabbixId(parameter.ParameterType)
                        && type.GetProperty(char.ToUpperInvariant(name[0]) + name[1..]) is null)       // a record's own parameter is its property's
                        yield return $"{type.Name}.{(method is ConstructorInfo ? ".ctor" : method.Name)}({name}): {parameter.ParameterType.Name}";
                }
            }
        }
    }

    // A word ending the name in Id or Ids, in either case of its first letter: HostId, hostIds, Id, ids.
    private static bool IsId(string name) => IdName().IsMatch(name);

    private static bool IsSecret(ICustomAttributeProvider member) => member.IsDefined(typeof(ZabbixSecretAttribute), inherit: false);

    private static bool CarriesZabbixId(Type type)
    {
        Type element = Nullable.GetUnderlyingType(type) ?? type;
        if (element == typeof(ulong) || element.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IZabbixId<>))) return true;
        if (element.IsArray) return CarriesZabbixId(element.GetElementType()!);
        return element.IsGenericType && element.GetGenericArguments() is [{ } argument] && typeof(IEnumerable<>).MakeGenericType(argument).IsAssignableFrom(element) && CarriesZabbixId(argument);
    }

    [GeneratedRegex("(^|[a-z0-9])(Id|Ids)$|^(id|ids)$", RegexOptions.CultureInvariant)]
    private static partial Regex IdName();

    private sealed class RawIdProbe
    {
        public ulong GroupId { get; init; }

        public IReadOnlyList<ulong>? TemplateIds { get; init; }

        public ZabbixFilterField<ZabbixEvent, ulong>? ObjectId { get; init; }

        public ZabbixHostId? HostId { get; init; }

        public IReadOnlyList<ZabbixItemId>? ItemIds { get; init; }

        [ZabbixSecret]
        public ulong SessionId { get; init; }

        public static void Fetch(IEnumerable<ulong> hostIds, IEnumerable<ZabbixProxyId> proxyIds) => _ = (hostIds, proxyIds);
    }

    private sealed class IdProbe
    {
        public string? HostId { get; init; }

        public ulong GroupId { get; init; }

        public IReadOnlyList<long>? ProxyIds { get; init; }

        public IReadOnlyList<ulong>? TemplateIds { get; init; }

        [ZabbixSecret]
        public string? SessionId { get; init; }

        public string? Uuid { get; init; }

        public string? ClientId { get; init; }

        public static void Fetch(IEnumerable<string> itemIds, IEnumerable<ulong> hostIds) => _ = (itemIds, hostIds);
    }
}
