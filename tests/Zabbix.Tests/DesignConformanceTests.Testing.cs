// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// The testing packages are built on the other packages' public API only (docs/adr/0022-testing.md, section 3): no library
/// grants them its internals, so a patch to one never breaks them, and they grant none, so the repository's tests reach
/// them as an application's do. Each takes what its fake stands in for and nothing more, as Microsoft's fakes ship per
/// subject (the record's amendment): the API's fake the API client, the server's fake the listener.
/// </summary>
public sealed partial class DesignConformanceTests
{
    private static readonly string[] TestingPackages = ["Community.Zabbix.Testing", "Community.Zabbix.Testing.Server"];

    [Fact]
    public void No_library_grants_a_testing_package_its_internals()
    {
        Assert.All(TestingPackages, package => Assert.Contains(Conformance.Libraries.All, library => library.GetName().Name == package));
        Assert.Equal([], [.. Conformance.Libraries.All
            .Where(library => library.GetCustomAttributes<InternalsVisibleToAttribute>().Any(grant => TestingPackages.Contains(grant.AssemblyName.Split(',')[0].Trim())))
            .Select(library => library.GetName().Name)]);
    }

    /// <summary>
    /// The fake API takes the API client and nothing of the wire, the agent, the listener or ASP.NET Core: a test of code
    /// that calls the API restores and runs on the graph the application has, with no shared framework but .NET's.
    /// </summary>
    [Fact]
    public void The_fake_api_s_package_takes_the_sdk_and_no_listener_shared_framework_or_test_framework()
    {
        IReadOnlyList<string> closure = Closure("Zabbix.Testing");

        Assert.Contains("Community.Zabbix.Sdk", closure);
        Assert.Equal([], [.. closure.Where(name => name.StartsWith("Community.Zabbix.Proxy", StringComparison.Ordinal) || name.StartsWith("Community.Zabbix.Agent", StringComparison.Ordinal)
            || name.StartsWith("Community.Zabbix.Wire", StringComparison.Ordinal) || name.StartsWith("BouncyCastle", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) || IsTestFramework(name))]);
        Assert.Equal(["Microsoft.NETCore.App"], SharedFrameworks("Zabbix.Testing"));
    }

    /// <summary>
    /// The fake server takes the listener it is made of, which brings the agent, the wire and the ASP.NET Core shared
    /// framework, and not the API client: a test of an agent or a sender needs no HTTP pipeline.
    /// </summary>
    [Fact]
    public void The_fake_server_s_package_takes_the_listener_and_no_api_client_or_test_framework()
    {
        IReadOnlyList<string> closure = Closure("Zabbix.Testing.Server");

        Assert.Contains("Community.Zabbix.Proxy", closure);
        Assert.DoesNotContain("Community.Zabbix.Sdk", closure);
        Assert.DoesNotContain("Community.Zabbix.Testing", closure);
        Assert.Equal([], [.. closure.Where(IsTestFramework)]);
        Assert.Equal(["Microsoft.AspNetCore.App", "Microsoft.NETCore.App"], SharedFrameworks("Zabbix.Testing.Server"));
    }

    [Fact]
    public void The_testing_packages_grant_no_internals()
        => Assert.All(TestingPackages, package => Assert.Empty(Assembly.Load(package).GetCustomAttributes<InternalsVisibleToAttribute>()));

    private static bool IsTestFramework(string name)
        => name.StartsWith("xunit", StringComparison.OrdinalIgnoreCase) || name.StartsWith("NUnit", StringComparison.Ordinal)
            || name.StartsWith("MSTest", StringComparison.Ordinal) || name.StartsWith("Microsoft.Testing", StringComparison.Ordinal)
            || name is "Moq" or "NSubstitute" or "FakeItEasy";

    /// <summary>
    /// The shared frameworks a library's restore graph runs on, on any target: its own framework references and those its
    /// project references pass on, which a package passes on as well (a consumer's runtimeconfig.json then names them).
    /// </summary>
    private static List<string> SharedFrameworks(string library)
    {
        using JsonDocument assets = Assets(library);
        IEnumerable<string> own = assets.RootElement.GetProperty("project").GetProperty("frameworks").EnumerateObject()
            .SelectMany(framework => framework.Value.TryGetProperty("frameworkReferences", out JsonElement references)
                ? references.EnumerateObject().Select(reference => reference.Name)
                : []);
        IEnumerable<string> passedOn = assets.RootElement.GetProperty("targets").EnumerateObject()
            .SelectMany(target => target.Value.EnumerateObject())
            .SelectMany(entry => entry.Value.TryGetProperty("frameworkReferences", out JsonElement references)
                ? references.EnumerateArray().Select(reference => reference.GetString()!)
                : []);
        return [.. own.Concat(passedOn).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }
}
