// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Xml.Linq;
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// What the release gates read from the built libraries: the AOT probe roots every library that claims trim and AOT
/// compatibility, and a text parameter that holds a URI or a route says so to the editor.
/// </summary>
public sealed partial class DesignConformanceTests
{
    /// <summary>
    /// The AOT probe (tests/probes/Zabbix.AotSmoke) lists every library whose build claims trimming and AOT
    /// compatibility as a <c>TrimmerRootAssembly</c>, so its publish analyses each whole library, not only what its
    /// program calls. The claim is read from the built assembly (the SDK stamps <c>IsTrimmable</c> on a library whose
    /// <c>IsAotCompatible</c> is true), so a new library joins the list or fails here.
    /// </summary>
    [Fact]
    public void The_aot_probe_roots_every_library_that_claims_aot_compatibility()
    {
        XDocument probe = XDocument.Load(Path.Combine(Repository.Root, "tests", "probes", "Zabbix.AotSmoke", "Zabbix.AotSmoke.csproj"));
        string[] rooted = [.. probe.Descendants("TrimmerRootAssembly").Select(root => (string)root.Attribute("Include")!).Order(StringComparer.Ordinal)];
        string[] claimed = [.. Libraries.All
            .Where(library => Directory.Exists(Path.Combine(Repository.Root, "src", Libraries.Folder(library))))
            .Where(library => library.GetCustomAttributes<AssemblyMetadataAttribute>().Any(metadata => metadata is { Key: "IsTrimmable", Value: "True" }))
            .Select(library => library.GetName().Name!)
            .Order(StringComparer.Ordinal)];

        Assert.NotEmpty(claimed);
        Assert.Equal(claimed, rooted);
    }

    /// <summary>
    /// A public text parameter or property named for a URI, an endpoint, a route or a pattern carries
    /// <c>[StringSyntax]</c>, so the editor colours and checks what is typed there, as the BCL's
    /// <c>Uri</c> and <c>Regex</c> parameters do. The exceptions are values Zabbix reads, not .NET: a URL field may
    /// hold a user macro, and a pattern is a PCRE expression the agent or server evaluates, which .NET's regex
    /// colouring would mislead about.
    /// </summary>
    [Fact]
    public void A_public_uri_route_or_pattern_text_says_its_syntax()
    {
        AssertNone(TextWithoutSyntax(Libraries.PublicTypes).Where(offender => !ZabbixReadText(offender)));
    }

    private static bool ZabbixReadText(string offender)
        // The generated request records hold Zabbix's own fields (a URL with macros, a PCRE pattern); the item keys, the
        // connector's URL and an item test's URL and JMX endpoint (whose default is built from {HOST.CONN} and
        // {HOST.PORT}) are read by the agent and the server.
        => offender.StartsWith("Community.Zabbix.Api ", StringComparison.Ordinal)
            || offender.Contains(" Community.Zabbix.ZabbixItemTestItem.", StringComparison.Ordinal)
            || offender.Contains(" Community.Zabbix.ZabbixItemKeys", StringComparison.Ordinal)
            || offender.Contains(" Community.Zabbix.ZabbixConnectorClient.CreateAsync(url)", StringComparison.Ordinal);

    private static IEnumerable<string> TextWithoutSyntax(IEnumerable<Type> types)
    {
        foreach (Type type in types)
        {
            string assembly = type.Assembly.GetName().Name!;
            const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (MethodBase method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)).Where(method => !method.IsSpecialName || method is ConstructorInfo))
            {
                foreach (ParameterInfo parameter in method.GetParameters().Where(parameter => parameter.ParameterType == typeof(string) && NamesSyntax(parameter.Name!)))
                {
                    if (parameter.GetCustomAttribute<StringSyntaxAttribute>() is null)
                        yield return $"{assembly} {type.FullName}.{(method is ConstructorInfo ? type.Name : method.Name)}({parameter.Name})";
                }
            }
            foreach (PropertyInfo property in type.GetProperties(Declared).Where(property => property.PropertyType == typeof(string) && property.SetMethod is { IsPublic: true } && NamesSyntax(property.Name)))
            {
                if (property.GetCustomAttribute<StringSyntaxAttribute>() is null)
                    yield return $"{assembly} {type.FullName}.{property.Name}";
            }
        }
    }

    private static bool NamesSyntax(string name)
        => name.EndsWith("uri", StringComparison.OrdinalIgnoreCase) || name.EndsWith("url", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("endpoint", StringComparison.OrdinalIgnoreCase) || name.EndsWith("route", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("pattern", StringComparison.OrdinalIgnoreCase);
}
