// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.CompilerServices;
using Community.Zabbix.Tests.Conformance;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// Every health check the SDK adds takes, after its component's name, the list Microsoft's <c>AddCheck</c> takes:
/// <c>name</c>, <c>failureStatus</c>, <c>tags</c>, <c>timeout</c>, in that order, and a component with thresholds takes
/// <c>configure</c> after them. No verb borrows a name Microsoft.Extensions gives a registration on another receiver:
/// <c>services.AddHealthChecks()</c> registers checks, so the verb that makes the reports items is another word.
/// </summary>
public sealed partial class DesignConformanceTests
{
    private static readonly string[] CheckParameters = ["name", "failureStatus", "tags", "timeout"];

    private static readonly string[] RegistrationNames = ["AddHealthChecks", "AddMetrics", "AddLogging", "AddOptions", "AddHttpClient"];

    [Fact]
    public void Every_health_check_extension_takes_name_failure_status_tags_and_timeout_after_its_component_s_name()
    {
        MethodInfo[] checks = [.. Libraries.PublicTypes
            .Where(type => type.IsAbstract && type.IsSealed)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(ExtensionAttribute), false) && method.GetParameters() is [{ ParameterType: var receiver }, ..] && receiver == typeof(IHealthChecksBuilder))];

        Assert.True(checks.Length >= 7, string.Join(", ", checks.Select(method => method.Name)));
        AssertNone(checks
            .Where(method => !method.GetParameters()[2..6].Select(parameter => parameter.Name).SequenceEqual(CheckParameters)
                             || method.GetParameters()[2..].Any(parameter => !parameter.IsOptional)
                             || method.GetParameters()[6..] is var rest && rest.Any(parameter => parameter.Name != "configure"))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}({string.Join(", ", method.GetParameters().Skip(1).Select(parameter => parameter.Name))})"));
    }

    [Fact]
    public void No_verb_takes_a_name_microsoft_gives_a_registration_on_another_receiver()
        => AssertNone(Libraries.PublicTypes
            .Where(type => type.IsAbstract && type.IsSealed)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(ExtensionAttribute), false) && RegistrationNames.Contains(method.Name)
                             && method.GetParameters() is [{ ParameterType: var receiver }, ..] && receiver != typeof(IServiceCollection))
            .Select(method => $"{method.DeclaringType!.FullName}.{method.Name}"));
}
