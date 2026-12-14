// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Community.Zabbix.Tests.Conformance;
using Community.Zabbix.Tests.NamespaceProbes;

namespace Community.Zabbix.Tests;

/// <summary>
/// The root namespace holds every type a caller names to use the SDK, and a layer namespace only what a handler or a
/// pipeline receives (ADR 0021 §1 and §3). A caller names an exception to catch it, a class of constants to read them, a
/// verb's class to see the verb, and every type in an entry point's signature: its parameters, the parameters and the
/// result of a handler it takes (C# makes a lambda type all its parameters once it types one, which a handler with
/// services does), and their type arguments; and what a root type a caller builds takes in its constructors and holds in its
/// settable properties, with their type arguments. The requests stay one level down by ADR 0021 §2.
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void Every_type_a_caller_names_is_in_the_root_namespace()
        => AssertNone(Waivers.Outstanding(nameof(Every_type_a_caller_names_is_in_the_root_namespace), NamedOutsideTheRoot(Libraries.PublicTypes, Libraries.RootNamespace)));

    [Fact]
    public void The_namespace_rule_finds_an_exception_constants_a_verb_class_and_what_a_handler_names_below_the_root()
    {
        List<string> found = [.. NamedOutsideTheRoot(
            [typeof(ProbeLayerException), typeof(ProbeNames), typeof(ProbeBuilderExtensions), typeof(ProbeTask), typeof(NamespaceProbeEntries), typeof(NamespaceProbePage)], "Community.Zabbix.Tests")];

        Assert.Contains($"{typeof(ProbeLayerException).FullName}: an exception", found);
        Assert.Contains($"{typeof(ProbeNames).FullName}: a class of constants", found);
        Assert.Contains($"{typeof(ProbeBuilderExtensions).FullName}: declares extension members", found);
        Assert.Contains($"{typeof(ProbeTask).FullName}: named by NamespaceProbeEntries.AddProbe", found);
        Assert.Contains($"{typeof(ProbeResult).FullName}: named by NamespaceProbeEntries.AddProbe", found);
        Assert.Contains($"{typeof(ProbeOptions).FullName}: named by NamespaceProbeEntries.AddProbe", found);
        Assert.Contains($"{typeof(ProbeRecord).FullName}: named by NamespaceProbeEntries.AddProbe", found);
        Assert.Contains($"{typeof(ProbeRow).FullName}: named by NamespaceProbePage's constructor", found);
        Assert.Contains($"{typeof(ProbeProgress).FullName}: named by NamespaceProbePage.Progress", found);
        Assert.DoesNotContain(found, offender => offender.StartsWith(typeof(ProbeSeen).FullName!, StringComparison.Ordinal));
        Assert.Empty(NamedOutsideTheRoot([typeof(ZabbixClient), typeof(ZabbixApiException), typeof(ZabbixClientServiceCollectionExtensions)], Libraries.RootNamespace));
    }

    [Fact]
    public void The_verb_rule_reads_a_verb_over_a_generic_builder()
        => Assert.Equal([$"{typeof(ProbeBuilderExtensions).FullName}.AddProbe"], VerbsOutsideTheRoot([typeof(ProbeBuilderExtensions)], Libraries.RootNamespace));

    /// <summary>
    /// A guide or a sample that imports a namespace below the root names a type from it: a type that moved to the root
    /// leaves no import behind, and an import names a namespace that exists.
    /// </summary>
    [Fact]
    public void Every_namespace_a_guide_or_sample_imports_below_the_root_is_one_it_uses()
    {
        ILookup<string, string> byNamespace = Libraries.PublicTypes.Where(type => type.Namespace is not null)
            .ToLookup(type => type.Namespace!, type => type.Name.Split('`')[0], StringComparer.Ordinal);
        IEnumerable<string> files = Directory.EnumerateFiles(Path.Combine(Repository.Root, "docs"), "*.md", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}adr{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}reference{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Concat(Directory.EnumerateFiles(Path.Combine(Repository.Root, "samples"), "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                               && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)));

        List<string> offenders = [];
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string imported in LayerImport().Matches(text).Select(match => match.Groups["namespace"].Value).Distinct(StringComparer.Ordinal))
            {
                if (!byNamespace[imported].Any(name => Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\b", RegexOptions.None, TimeSpan.FromSeconds(1))))
                    offenders.Add($"{Path.GetRelativePath(Repository.Root, file)}: using {imported}; names none of its types");
            }
        }

        AssertNone(offenders);
    }

    [GeneratedRegex(@"^\s*using (?<namespace>Community\.Zabbix\.[A-Za-z.]+);", RegexOptions.Multiline)]
    private static partial Regex LayerImport();

    internal static IEnumerable<string> VerbsOutsideTheRoot(IEnumerable<Type> types, string root)
        => types
            .Where(type => type.IsAbstract && type.IsSealed)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(ExtensionAttribute), false)
                             && method.GetParameters() is [{ ParameterType: var receiver }, ..]
                             && (receiver.IsGenericParameter ? receiver.GetGenericParameterConstraints() : [receiver]).Any(IsBuilder)
                             && method.DeclaringType!.Namespace != root)
            .Select(method => $"{method.DeclaringType!.FullName}.{method.Name}")
            .Distinct();

    // A builder is a public interface named IZabbix…Builder.
    private static bool IsBuilder(Type type)
        => type.IsInterface && type.Name.StartsWith("IZabbix", StringComparison.Ordinal) && type.Name.EndsWith("Builder", StringComparison.Ordinal);

    internal static IEnumerable<string> NamedOutsideTheRoot(IEnumerable<Type> types, string root)
    {
        List<Type> all = [.. types];
        string requests = root + ".Requests";
        bool Below(Type type) => type.Namespace is { } name && name.StartsWith(root + ".", StringComparison.Ordinal) && name != requests;

        HashSet<string> offenders = new(StringComparer.Ordinal);
        foreach (Type type in all.Where(Below))
        {
            if (typeof(Exception).IsAssignableFrom(type)) offenders.Add($"{type.FullName}: an exception");
            if (!(type.IsAbstract && type.IsSealed)) continue;
            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (methods.Any(method => method.IsDefined(typeof(ExtensionAttribute), false))) offenders.Add($"{type.FullName}: declares extension members");
            else if (type.GetFields(BindingFlags.Public | BindingFlags.Static) is { Length: > 0 } fields && fields.All(field => field.IsLiteral)) offenders.Add($"{type.FullName}: a class of constants");
        }

        IEnumerable<MethodInfo> entries = all
            .Where(type => type.Namespace == root && type.IsAbstract && type.IsSealed)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(ExtensionAttribute), false));
        foreach (MethodInfo entry in entries)
        {
            foreach (Type named in entry.GetParameters().Skip(1).SelectMany(parameter => Named(parameter.ParameterType, 0)).Where(Below))
                offenders.Add($"{named.FullName}: named by {entry.DeclaringType!.Name}.{entry.Name}");
        }

        // A root type a caller builds makes the caller write what its constructors take and what its settable properties
        // hold, with their type arguments: a page's history rows, a context's progress.
        foreach (Type built in all.Where(type => type.Namespace == root && !(type.IsAbstract && type.IsSealed) && !typeof(Delegate).IsAssignableFrom(type)))
        {
            foreach (ConstructorInfo constructor in built.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                foreach (Type named in constructor.GetParameters().SelectMany(parameter => Named(parameter.ParameterType, 0)).Where(Below))
                    offenders.Add($"{named.FullName}: named by {built.Name}'s constructor");
            }
            foreach (PropertyInfo property in built.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(property => property.SetMethod is { IsPublic: true }))
            {
                foreach (Type named in Named(property.PropertyType, 0).Where(Below))
                    offenders.Add($"{named.FullName}: named by {built.Name}.{property.Name}");
            }
        }

        return offenders.Order(StringComparer.Ordinal);
    }

    // The types a signature makes its caller write: the type, its element, its type arguments, and a delegate's parameters
    // and result. Bounded, as a delegate can name itself.
    private static IEnumerable<Type> Named(Type type, int depth)
    {
        if (depth > 6 || type.IsGenericParameter) yield break;
        if (type.HasElementType)
        {
            foreach (Type element in Named(type.GetElementType()!, depth + 1)) yield return element;
            yield break;
        }
        yield return type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        if (type.IsGenericType)
        {
            foreach (Type argument in type.GetGenericArguments().SelectMany(argument => Named(argument, depth + 1))) yield return argument;
        }
        if (typeof(Delegate).IsAssignableFrom(type) && type.GetMethod("Invoke") is { } invoke)
        {
            foreach (Type part in invoke.GetParameters().Select(parameter => parameter.ParameterType).Append(invoke.ReturnType).SelectMany(part => Named(part, depth + 1)))
                yield return part;
        }
    }
}
