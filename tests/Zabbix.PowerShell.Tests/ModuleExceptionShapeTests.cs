// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The modules' public exceptions read as the SDK's do: the first <see cref="string"/> a public constructor takes is its
/// message, the standard constructors take a nullable message and inner exception, and no two constructors differ only by
/// one reference-typed parameter in the same place. Data whose first text isn't the message takes a factory
/// (<see cref="ZabbixParameterException.ForParameter"/>).
/// </summary>
public sealed class ModuleExceptionShapeTests
{
    [Fact]
    public void Every_public_exception_of_the_modules_takes_its_message_first()
    {
        var nullability = new NullabilityInfoContext();
        List<string> offenders = [];
        foreach (Type type in ModuleUnderTest.All.SelectMany(module => module.Assembly.GetExportedTypes()).Where(type => typeof(Exception).IsAssignableFrom(type) && !type.IsAbstract))
        {
            ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            foreach (ConstructorInfo constructor in constructors)
            {
                ParameterInfo[] parameters = constructor.GetParameters();
                if (parameters.FirstOrDefault(parameter => parameter.ParameterType == typeof(string)) is { } text && text.Name != "message")
                    offenders.Add($"{type.FullName}({string.Join(", ", parameters.Select(parameter => parameter.Name))}): its first text is {text.Name}");
                bool standard = parameters.Length is 1 or 2 && parameters[0].ParameterType == typeof(string)
                    && (parameters.Length == 1 || parameters[1].ParameterType == typeof(Exception));
                if (standard)
                {
                    offenders.AddRange(parameters.Where(parameter => nullability.Create(parameter).WriteState != NullabilityState.Nullable)
                        .Select(parameter => $"{type.FullName}: {parameter.Name} is not nullable"));
                }
            }

            foreach ((ConstructorInfo first, ConstructorInfo second) in constructors.SelectMany((first, i) => constructors.Skip(i + 1).Select(second => (first, second))))
            {
                ParameterInfo[] a = first.GetParameters(), b = second.GetParameters();
                if (a.Length != b.Length) continue;
                int[] differing = [.. Enumerable.Range(0, a.Length).Where(k => a[k].ParameterType != b[k].ParameterType)];
                if (differing is [int place] && !a[place].ParameterType.IsValueType && !b[place].ParameterType.IsValueType)
                    offenders.Add($"{type.FullName}: two constructors differ only at {a[place].Name}");
            }
        }

        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void The_parameter_factory_sets_the_id_and_the_parameter()
    {
        ZabbixParameterException refused = ZabbixParameterException.ForParameter("ZabbixReferenceNotFound", "Host", "No host is named web-01.");

        Assert.Equal(("ZabbixReferenceNotFound", "Host"), (refused.ErrorId, refused.ParamName));
        Assert.StartsWith("No host is named web-01.", refused.Message, StringComparison.Ordinal);
        Assert.Null(new ZabbixParameterException("m", null).InnerException);
        Assert.Throws<ArgumentException>(() => ZabbixParameterException.ForParameter(" ", "Host", "m"));
    }
}
