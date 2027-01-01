// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// An exception's constructors read one way (the overload rules of the framework design guidelines, and the runtime's
/// nullability guideline for exceptions): the first <see cref="string"/> a constructor takes is its message, the message and
/// the inner exception of the standard constructors are nullable, as <see cref="Exception"/>'s are, and no two
/// constructors differ only by one reference-typed parameter in the same place, where a test's <c>null</c> would bind
/// neither. Data that doesn't fit takes a factory (<see cref="ZabbixNotFoundException.ForName"/>).
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void Exception_constructors_take_the_message_first_and_never_differ_by_one_nullable_place()
        => AssertNone(Waivers.Outstanding("Exception_constructors_take_the_message_first_and_never_differ_by_one_nullable_place",
            MisreadExceptionConstructors(Libraries.PublicTypes)));

    [Fact]
    public void The_constructor_rule_finds_a_data_first_string_an_ambiguous_null_and_a_non_nullable_message()
    {
        List<string> found = [.. MisreadExceptionConstructors([typeof(MisreadProbeException)])];
        string name = typeof(MisreadProbeException).FullName!;

        Assert.Contains(found, offender => offender.StartsWith(name + "(String objectType, String name): its first text is objectType", StringComparison.Ordinal));
        Assert.Contains(found, offender => offender.StartsWith(name + "(String message, Exception innerException) and (String message, Version serverVersion)", StringComparison.Ordinal)
            || offender.StartsWith(name + "(String message, Version serverVersion) and (String message, Exception innerException)", StringComparison.Ordinal));
        Assert.Contains(found, offender => offender == name + "(String message): message is not nullable");
        Assert.Empty(MisreadExceptionConstructors([typeof(ZabbixVersionException), typeof(ZabbixNotFoundException), typeof(ZabbixApiException)]));
    }

    internal static IEnumerable<string> MisreadExceptionConstructors(IEnumerable<Type> types)
    {
        var nullability = new NullabilityInfoContext();
        foreach (Type type in types.Where(type => typeof(Exception).IsAssignableFrom(type) && !type.IsAbstract))
        {
            ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            foreach (ConstructorInfo constructor in constructors)
            {
                ParameterInfo[] parameters = constructor.GetParameters();
                if (parameters.FirstOrDefault(parameter => parameter.ParameterType == typeof(string)) is { } text && text.Name != "message")
                    yield return $"{type.FullName}{Shape(parameters)}: its first text is {text.Name}, not the message; take the message first, or make it a factory";

                // The standard constructors, as System.Exception declares them: (string? message), (string? message, Exception? innerException).
                bool standard = parameters.Length is 1 or 2 && parameters[0].ParameterType == typeof(string)
                    && (parameters.Length == 1 || parameters[1].ParameterType == typeof(Exception));
                if (!standard) continue;
                foreach (ParameterInfo parameter in parameters)
                {
                    if (nullability.Create(parameter).WriteState != NullabilityState.Nullable)
                        yield return $"{type.FullName}{Shape(parameters)}: {parameter.Name} is not nullable";
                }
            }

            for (int i = 0; i < constructors.Length; i++)
            {
                for (int j = i + 1; j < constructors.Length; j++)
                {
                    ParameterInfo[] first = constructors[i].GetParameters();
                    ParameterInfo[] second = constructors[j].GetParameters();
                    if (first.Length != second.Length) continue;
                    int[] differing = [.. Enumerable.Range(0, first.Length).Where(k => first[k].ParameterType != second[k].ParameterType)];
                    if (differing is [int place] && TakesNull(first[place].ParameterType) && TakesNull(second[place].ParameterType))
                        yield return $"{type.FullName}{Shape(first)} and {Shape(second)} differ only at {first[place].Name}, where null binds neither";
                }
            }
        }

        static bool TakesNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
        static string Shape(ParameterInfo[] parameters) => "(" + string.Join(", ", parameters.Select(parameter => $"{parameter.ParameterType.Name} {parameter.Name}")) + ")";
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "A probe that breaks the rule.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2208:Instantiate argument exceptions correctly", Justification = "A probe that breaks the rule.")]
    internal sealed class MisreadProbeException : InvalidOperationException
    {
        public MisreadProbeException(string message) : base(message)
        {
        }

        public MisreadProbeException(string? message, Exception? innerException) : base(message, innerException)
        {
        }

        public MisreadProbeException(string? message, Version serverVersion) : base(message) => ServerVersion = serverVersion;

        public MisreadProbeException(string objectType, string name, int id) : base(objectType + name + id)
        {
        }

        public MisreadProbeException(string objectType, string name) : base(objectType + name)
        {
        }

        public Version? ServerVersion { get; }
    }
}
