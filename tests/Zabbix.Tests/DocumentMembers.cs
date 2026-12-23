// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Community.Zabbix.Tests;

/// <summary>
/// The members a guide names in its text are there. A guide writes a member with its type, <c>`ZabbixSample&lt;T&gt;.Clock`</c>
/// or <c>`ZabbixClientOptions.GetApiEndpoint`</c>, wherever the type isn't plain from the sentence: each such name is
/// looked up in the built libraries, the type among their public types and the member on it, on what it inherits, and
/// among the libraries' extension methods for it. A member's own member, <c>`ZabbixPushAgent.Status.Held`</c>, is followed
/// through the type of each step.
/// </summary>
internal static partial class DocumentMembers
{
    /// <summary>The names in a guide's text that name a public type of the libraries and a member it doesn't have.</summary>
    public static IReadOnlyList<string> Unknown(string text, IReadOnlyList<MetadataReference> references)
    {
        Index index = Index.Of(references);
        string prose = Fence().Replace(text, string.Empty);
        List<string> unknown = [];
        foreach (Match code in InlineCode().Matches(prose))
        {
            Match name = Qualified().Match(code.Groups[1].Value);
            if (!name.Success || !index.Types.TryGetValue(name.Groups["type"].Value, out List<INamedTypeSymbol>? types)) continue;
            string[] members = [.. name.Groups["member"].Captures.Select(capture => capture.Value)];
            if (!types.Any(type => index.Has(type, members))) unknown.Add(code.Groups[1].Value);
        }

        unknown.AddRange(UnknownInTables(prose, index));
        return unknown;
    }

    // A table headed Member or Option lists the members of the types its introduction names ("Every read and watch
    // yields a `ZabbixValue`, with these members:"): each name in a row's first cell is a member of one of them. A table
    // whose introduction names no type of the libraries can't be judged, and isn't.
    private static IEnumerable<string> UnknownInTables(string prose, Index index)
    {
        foreach (Match table in MemberTable().Matches(prose))
        {
            List<INamedTypeSymbol> types = [.. InlineCode().Matches(table.Groups["introduction"].Value)
                .Select(code => TypeName().Match(code.Groups[1].Value))
                .Where(name => name.Success && index.Types.ContainsKey(name.Groups["type"].Value))
                .SelectMany(name => index.Types[name.Groups["type"].Value])];
            if (types.Count == 0) continue;
            foreach (Match row in TableRow().Matches(table.Groups["rows"].Value))
            {
                foreach (Match code in InlineCode().Matches(row.Groups["first"].Value))
                {
                    Match member = MemberName().Match(code.Groups[1].Value);
                    if (member.Success && !types.Any(type => index.Has(type, [member.Groups["member"].Value])))
                        yield return $"{code.Groups[1].Value} (a row of the table after \"{table.Groups["introduction"].Value.Trim()}\")";
                }
            }
        }
    }

    private sealed class Index
    {
        private static readonly Lock s_gate = new();
        private static Index? s_index;

        private readonly Dictionary<string, List<IMethodSymbol>> _extensions = new(StringComparer.Ordinal);

        public Dictionary<string, List<INamedTypeSymbol>> Types { get; } = new(StringComparer.Ordinal);

        public static Index Of(IReadOnlyList<MetadataReference> references)
        {
            lock (s_gate)
            {
                if (s_index is not null) return s_index;
                var index = new Index();
                var compilation = CSharpCompilation.Create("DocumentMembers", references: references);
                foreach (IAssemblySymbol assembly in compilation.References.Select(compilation.GetAssemblyOrModuleSymbol).OfType<IAssemblySymbol>()
                    .Where(assembly => assembly.Name.StartsWith("Community.Zabbix", StringComparison.Ordinal)))
                    index.Add(assembly.GlobalNamespace);
                return s_index = index;
            }
        }

        // The member on the type, or on what it inherits, or an extension method of the libraries; then the rest on that member's type.
        public bool Has(ITypeSymbol type, ReadOnlySpan<string> members)
        {
            if (members.IsEmpty) return true;
            string name = members[0];
            List<ISymbol> found = [.. Self(type).Concat(type.AllInterfaces).SelectMany(owner => owner.GetMembers(name)).Where(member => member.DeclaredAccessibility == Accessibility.Public)];
            if (found.Count == 0 && type is INamedTypeSymbol { IsGenericType: true } generic) found.AddRange(generic.TypeParameters.Where(parameter => parameter.Name == name));
            if (found.Count == 0 && _extensions.TryGetValue(name, out List<IMethodSymbol>? extensions)) found.AddRange(extensions);
            if (found.Count == 0) return false;
            if (members.Length == 1) return true;

            // A step whose type can't be told (a method's result, an extension) ends the walk: what follows it isn't judged.
            foreach (ISymbol member in found)
            {
                ITypeSymbol? next = member switch
                {
                    IPropertySymbol property => property.Type,
                    IFieldSymbol field => field.Type,
                    INamedTypeSymbol nested => nested,
                    _ => null,
                };
                if (next is null or ITypeParameterSymbol || Has(next, members[1..])) return true;
            }

            return false;
        }

        private static IEnumerable<ITypeSymbol> Self(ITypeSymbol type)
        {
            for (ITypeSymbol? current = type; current is not null; current = current.BaseType) yield return current;
        }

        private void Add(INamespaceSymbol @namespace)
        {
            foreach (INamedTypeSymbol type in @namespace.GetTypeMembers().Where(type => type.DeclaredAccessibility == Accessibility.Public))
            {
                if (!Types.TryGetValue(type.Name, out List<INamedTypeSymbol>? named)) Types[type.Name] = named = [];
                named.Add(type);
                foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>().Where(method => method.IsExtensionMethod && method.DeclaredAccessibility == Accessibility.Public))
                {
                    if (!_extensions.TryGetValue(method.Name, out List<IMethodSymbol>? methods)) _extensions[method.Name] = methods = [];
                    methods.Add(method);
                }
            }

            foreach (INamespaceSymbol child in @namespace.GetNamespaceMembers()) Add(child);
        }
    }

    [GeneratedRegex(@"^```.*?^```", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Fence();

    [GeneratedRegex(@"`([^`\n]+)`")]
    private static partial Regex InlineCode();

    // The paragraph before a table, the table's header whose first cell is Member or Option, its rule, and its rows.
    [GeneratedRegex(@"(?<introduction>^[^\n|][^\n]*\n(?:[^\n|][^\n]*\n)*)\n\|\s*(?:Member|Option)\s*\|[^\n]*\n\|[\s:|-]+\n(?<rows>(?:\|[^\n]*\n)+)", RegexOptions.Multiline)]
    private static partial Regex MemberTable();

    [GeneratedRegex(@"^\|(?<first>(?:[^|\\\n]|\\.)*)\|", RegexOptions.Multiline)]
    private static partial Regex TableRow();

    // A type as a sentence names it: `ZabbixValue`, `ZabbixStoreEntry<T>`, `ZabbixValue(HostName, Key, Value, Clock)`.
    [GeneratedRegex(@"^(?<type>I?Zabbix[A-Za-z0-9]*)(?:<[^>]*>)?(?:\(.*\))?$")]
    private static partial Regex TypeName();

    // A member as a table's first cell names it: `Clock`, `As<T>()`, `WithTimeout(duration)`. Not `Type.Member`, which is judged on its own.
    [GeneratedRegex(@"^(?<member>[A-Z][A-Za-z0-9]*)(?:<[^>]*>)?(?:\(.*\))?$")]
    private static partial Regex MemberName();

    // `Type.Member`, `Type<T>.Member.Member`, `Type.Method(arguments)`: the type, then each member up to the first call.
    [GeneratedRegex(@"^(?<type>[A-Z][A-Za-z0-9]*)(?:<[^>]*>)?(?:\.(?<member>[A-Z][A-Za-z0-9]*))+(?:<[^>]*>)?(?:\(.*)?$")]
    private static partial Regex Qualified();
}
