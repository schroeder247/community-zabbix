// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Community.Zabbix.Tests;

/// <summary>
/// The testing package is built on the other packages' public API only (docs/adr/0022-testing.md, section 3): no library
/// grants it its internals, so a patch to one never breaks it, and it grants none, so the repository's tests reach it as
/// an application's do.
/// </summary>
public sealed partial class DesignConformanceTests
{
    private const string TestingPackage = "Community.Zabbix.Testing";

    [Fact]
    public void No_library_grants_the_testing_package_its_internals()
    {
        Assert.Contains(Conformance.Libraries.All, library => library.GetName().Name == TestingPackage);
        Assert.Equal([], [.. Conformance.Libraries.All
            .Where(library => library.GetCustomAttributes<InternalsVisibleToAttribute>().Any(grant => grant.AssemblyName.Split(',')[0].Trim() == TestingPackage))
            .Select(library => library.GetName().Name)]);
    }

    /// <summary>
    /// It takes the API client and the listener, which brings the agent and the wire, and no test framework or mocking
    /// library: it records, and a test asserts with the framework it has.
    /// </summary>
    [Fact]
    public void The_testing_package_takes_the_sdk_and_the_listener_and_no_test_framework()
    {
        IReadOnlyList<string> closure = Closure("Zabbix.Testing");

        Assert.Contains("Community.Zabbix.Sdk", closure);
        Assert.Contains("Community.Zabbix.Proxy", closure);
        Assert.Equal([], [.. closure.Where(name => name.StartsWith("xunit", StringComparison.OrdinalIgnoreCase) || name.StartsWith("NUnit", StringComparison.Ordinal)
            || name.StartsWith("MSTest", StringComparison.Ordinal) || name.StartsWith("Microsoft.Testing", StringComparison.Ordinal)
            || name is "Moq" or "NSubstitute" or "FakeItEasy")]);
    }

    [Fact]
    public void The_testing_package_grants_no_internals()
        => Assert.Empty(Assembly.Load(TestingPackage).GetCustomAttributes<InternalsVisibleToAttribute>());
}
