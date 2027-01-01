// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Reflection;
using System.Xml.Linq;
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// The values with a text form share one contract, the one <see cref="IPAddress"/> has, and every public struct is safe
/// at <c>default</c> (ADR 0018 §1 and §2).
/// </summary>
public sealed partial class DesignConformanceTests
{
    // The six values with a text form (ADR 0018 §1).
    private static readonly Type[] TextValues =
        [typeof(ZabbixPort), typeof(ZabbixDuration), typeof(ZabbixInterval), typeof(ZabbixPeer), typeof(ZabbixItemKey), typeof(ZabbixApiMethod)];

    /// <summary>
    /// Each value with a text form implements the formatting and parsing interfaces <see cref="IPAddress"/> implements, and
    /// no other, with <see cref="IEquatable{T}"/> beside them; it is a plain struct, not a record struct, so it has no
    /// synthesized member to escape the contract.
    /// </summary>
    [Fact]
    public void Every_value_with_a_text_form_implements_the_ip_address_set_and_no_other()
    {
        List<string> offenders = [];
        foreach (Type type in TextValues)
        {
            string[] expected = [.. typeof(IPAddress).GetInterfaces().Select(face => Name(face, typeof(IPAddress), type)).Append($"IEquatable<{type.Name}>").Order(StringComparer.Ordinal)];
            string[] actual = [.. type.GetInterfaces().Select(face => Name(face, type, type)).Order(StringComparer.Ordinal)];
            if (!expected.SequenceEqual(actual)) offenders.Add($"{type.Name}: {string.Join(", ", actual)}; expected {string.Join(", ", expected)}");
            if (type.GetMethod("PrintMembers", BindingFlags.Instance | BindingFlags.NonPublic) is not null) offenders.Add($"{type.Name}: a record struct");
            if (type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(method => method.Name is "ToString" or "TryFormat" or "Parse" or "TryParse")
                .FirstOrDefault(method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(IFormatProvider) || parameter.Name == "format")) is { } extra)
                offenders.Add($"{type.Name}: a public member takes a format or a provider: {extra}");
        }

        AssertNone(offenders);

        static string Name(Type face, Type self, Type value)
            => face.IsGenericType
                ? $"{face.Name[..face.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", face.GetGenericArguments().Select(argument => argument == self ? value.Name : argument.Name))}>"
                : face.Name;
    }

    /// <summary>
    /// Every public struct is usable at <c>default</c>, which arrays and fields create without a constructor: its
    /// <see cref="object.ToString"/>, <see cref="object.Equals(object?)"/> and <see cref="object.GetHashCode"/> answer, its
    /// properties read without throwing, and a property that isn't annotated nullable isn't null. A generic struct is
    /// closed over <see cref="string"/>, the reference type that shows a null.
    /// </summary>
    [Fact]
    public void Every_public_struct_is_safe_at_default()
    {
        List<string> offenders = [];
        int checkedStructs = 0;
        var nullability = new NullabilityInfoContext();
        foreach (Type open in Libraries.PublicTypes.Where(type => type.IsValueType && !type.IsEnum))
        {
            Type? type = Closed(open);
            if (type is null)
            {
                offenders.Add($"{open.FullName}: can't be closed over string or int");
                continue;
            }
            checkedStructs++;
            object value = Activator.CreateInstance(type)!;
            try
            {
                _ = value.ToString();
                _ = value.GetHashCode();
                if (!value.Equals(Activator.CreateInstance(type))) offenders.Add($"{open.Name}: default isn't equal to default");
            }
            catch (Exception exception) when (exception is NullReferenceException or InvalidOperationException or ArgumentException or FormatException or IndexOutOfRangeException)
            {
                offenders.Add($"{open.Name}: {exception.GetType().Name} from ToString, Equals or GetHashCode");
                continue;
            }
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.GetIndexParameters().Length == 0 && property.GetMethod is { IsPublic: true }))
            {
                object? read;
                try
                {
                    read = property.GetValue(value);
                }
                catch (TargetInvocationException exception)
                {
                    offenders.Add($"{open.Name}.{property.Name}: {exception.InnerException?.GetType().Name} at default");
                    continue;
                }
                PropertyInfo declared = open.GetProperty(property.Name, BindingFlags.Public | BindingFlags.Instance)!;
                if (read is null && !property.PropertyType.IsValueType && !declared.PropertyType.IsGenericParameter
                    && nullability.Create(declared).ReadState != NullabilityState.Nullable)
                    offenders.Add($"{open.Name}.{property.Name}: null at default, and not annotated nullable");
            }
        }

        AssertNone(Waivers.Outstanding(nameof(Every_public_struct_is_safe_at_default), offenders));
        // Seventeen when ADR 0018 was built: the eighteenth, the token request context, became a class.
        Assert.True(checkedStructs >= 17, $"only {checkedStructs} public structs were checked");

        static Type? Closed(Type type)
        {
            if (!type.IsGenericTypeDefinition) return type;
            foreach (Type argument in new[] { typeof(string), typeof(int) })
            {
                try
                {
                    return type.MakeGenericType([.. type.GetGenericArguments().Select(_ => argument)]);
                }
                catch (ArgumentException)
                {
                }
            }
            return null;
        }
    }

    /// <summary>
    /// A <c>~</c> line is a member whose nullability a caller's analysis can't see. The only ones allowed are a data
    /// struct's synthesized <c>Equals(object)</c> and <c>ToString()</c>, and each is listed by name in
    /// <c>Directory.Build.targets</c>: a new one fails here until it is listed, and a listed one that went away fails too.
    /// </summary>
    [Fact]
    public void The_only_nullable_oblivious_api_lines_are_the_listed_ones()
    {
        string root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(DesignConformanceTests).Assembly.Location)!)!;
        while (!File.Exists(Path.Combine(root, "Directory.Build.targets"))) root = Path.GetDirectoryName(root)!;
        string listed = XDocument.Load(Path.Combine(root, "Directory.Build.targets")).Descendants("ZabbixObliviousApi").Single().Value;
        string[] allowed = [.. listed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Order(StringComparer.Ordinal)];
        string[] found = [.. Directory.GetFiles(Path.Combine(root, "src"), "PublicAPI.*.txt", SearchOption.AllDirectories)
            .SelectMany(File.ReadLines)
            .Where(line => line.StartsWith('~'))
            .Order(StringComparer.Ordinal)];

        Assert.Equal(allowed, found);
        Assert.All(found, line => Assert.Matches(@"^~override [\w.<>, ]+\.(Equals\(object obj\) -> bool|ToString\(\) -> string)$", line));
    }
}
