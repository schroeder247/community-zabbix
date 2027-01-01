// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Community.Zabbix.Tests.Conformance;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// One concept, one spelling, fixed for good by the parameter-name rule of package validation once a version ships (the
/// framework design guidelines' naming of parameters and members): a configuration is <c>configuration</c> where the method
/// navigates it and <c>section</c> where it is the component's own section; a component's identity is the same parameter
/// on every door; an instant of Zabbix's is <c>Clock</c> and any other <c>Timestamp</c>, never <c>Time</c> or <c>At</c>;
/// a <c>Parse</c> that refuses text throws <see cref="FormatException"/>, as <c>IPAddress.Parse</c> does (a JSON document's
/// <c>Parse</c> throws its reader's <c>JsonException</c>); and every door on
/// the service collection has its twin on the host builder (ADR 0017 §1).
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void Every_configuration_parameter_is_named_configuration_or_section()
        => AssertNone(PublicMethods()
            .SelectMany(method => method.GetParameters().Where(parameter => parameter.ParameterType == typeof(IConfiguration) && parameter.Name is not ("configuration" or "section"))
                .Select(parameter => $"{method.DeclaringType!.FullName}.{method.Name}: {parameter.Name}")));

    [Fact]
    public void Every_create_builder_names_its_component_as_its_container_door_does()
    {
        List<string> offenders = [];
        foreach (MethodInfo create in Libraries.PublicTypes.Select(type => type.GetMethod("CreateBuilder", BindingFlags.Public | BindingFlags.Static, [typeof(string)])).OfType<MethodInfo>())
        {
            string door = "Add" + create.DeclaringType!.Name;
            MethodInfo[] doors = [.. Libraries.PublicTypes.Where(type => type.Namespace == Libraries.RootNamespace && type.IsAbstract && type.IsSealed)
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(method => method.Name == door && method.GetParameters() is [{ ParameterType: var receiver }, { ParameterType: var named }, ..]
                                 && named == typeof(string) && (receiver == typeof(IServiceCollection) || receiver == typeof(IHostApplicationBuilder)))];
            if (doors.Length == 0) offenders.Add($"{create.DeclaringType.FullName}.CreateBuilder: no {door}(services, string) beside it");
            string name = create.GetParameters()[0].Name!;
            offenders.AddRange(doors.Where(method => method.GetParameters()[1].Name != name)
                .Select(method => $"{create.DeclaringType.FullName}.CreateBuilder({name}) and {method.DeclaringType!.Name}.{door}({method.GetParameters()[1].Name})"));
        }

        AssertNone(offenders);
    }

    [Fact]
    public void No_public_instant_is_named_time_or_at()
        => AssertNone(Libraries.PublicTypes
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(property => (property.PropertyType == typeof(DateTimeOffset) || property.PropertyType == typeof(DateTimeOffset?) || property.PropertyType == typeof(DateTime))
                               && property.Name is "Time" or "At")
            .Select(property => $"{property.DeclaringType!.FullName}.{property.Name}"));

    [Fact]
    public void Every_public_parse_of_text_documents_a_format_exception()
    {
        List<string> offenders = [];
        foreach (Assembly library in Libraries.All)
        {
            Dictionary<string, XElement> members = XDocument.Load(Path.ChangeExtension(library.Location, ".xml")).Descendants("member")
                .Where(member => member.Attribute("name") is not null)
                .ToDictionary(member => member.Attribute("name")!.Value, StringComparer.Ordinal);
            foreach (MethodInfo parse in library.GetExportedTypes()
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(method => method.Name == "Parse" && method.GetParameters() is [{ ParameterType: var text }, ..] && (text == typeof(string) || text == typeof(ReadOnlySpan<char>))))
            {
                if (!members.TryGetValue(DocumentationId(parse), out XElement? doc) || doc.Element("inheritdoc") is not null) continue;
                // Text that isn't a value is a FormatException, as IPAddress.Parse throws; a JSON document's reader throws its own.
                if (!doc.Elements("exception").Any(exception => exception.Attribute("cref")?.Value is "T:System.FormatException" or "T:System.Text.Json.JsonException"))
                    offenders.Add($"{parse.DeclaringType!.FullName}.Parse({string.Join(", ", parse.GetParameters().Select(parameter => parameter.ParameterType.Name))})");
            }
        }

        AssertNone(offenders);
    }

    [Fact]
    public void Zabbix_end_point_parse_refuses_text_with_a_format_exception()
    {
        Assert.Throws<FormatException>(() => ZabbixEndPoint.Parse("web-01:port"));
        Assert.Throws<FormatException>(() => ZabbixEndPoint.Parse(" "));
        Assert.Throws<ArgumentNullException>(() => ZabbixEndPoint.Parse((string)null!));
    }

    [Fact]
    public void Every_service_collection_door_has_a_host_builder_twin()
        => AssertNone(Waivers.Outstanding(nameof(Every_service_collection_door_has_a_host_builder_twin), DoorsWithoutATwin(Libraries.PublicTypes, Libraries.RootNamespace)));

    // A door is an AddZabbix… extension on the service collection that registers a component: one that returns its builder,
    // or takes its name, or the configuration document. Its twin is the same name on the host builder, taking the name when
    // the door takes one, and nothing else.
    internal static IEnumerable<string> DoorsWithoutATwin(IEnumerable<Type> types, string root)
    {
        MethodInfo[] extensions = [.. types.Where(type => type.Namespace == root && type.IsAbstract && type.IsSealed)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(ExtensionAttribute), false) && method.Name.StartsWith("AddZabbix", StringComparison.Ordinal))];
        HashSet<string> twins = [.. extensions.Where(method => method.GetParameters()[0].ParameterType == typeof(IHostApplicationBuilder))
            .Select(method => method.Name + "(" + string.Join(", ", method.GetParameters().Skip(1).Select(parameter => parameter.ParameterType.Name)) + ")")];
        foreach (MethodInfo door in extensions.Where(method => method.GetParameters()[0].ParameterType == typeof(IServiceCollection)))
        {
            ParameterInfo[] parameters = door.GetParameters();
            bool named = parameters is [_, { ParameterType: var first, Name: "name" }, ..] && first == typeof(string);
            bool component = named || door.ReturnType.Name.StartsWith("IZabbix", StringComparison.Ordinal) || parameters.Any(parameter => parameter.ParameterType == typeof(IConfiguration));
            if (!component) continue;
            string twin = door.Name + (named ? "(String)" : "()");
            if (!twins.Contains(twin)) yield return $"{door.DeclaringType!.Name}.{door.Name}({string.Join(", ", parameters.Skip(1).Select(parameter => parameter.ParameterType.Name))}): no IHostApplicationBuilder.{twin}";
        }
    }

    private static IEnumerable<MethodBase> PublicMethods()
        => Libraries.PublicTypes.SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly).Cast<MethodBase>()
            .Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)));
}
