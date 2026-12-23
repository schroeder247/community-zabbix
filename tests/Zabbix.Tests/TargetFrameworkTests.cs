// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.CompilerServices;
using Community.Zabbix.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Community.Zabbix.Tests;

/// <summary>
/// What the two builds of a package do differently (docs/adr/0029-target-frameworks.md). Each test runs on both target
/// frameworks, against the build of the packages for the one it runs on.
/// </summary>
public sealed class TargetFrameworkTests
{
    /// <summary>One public type of each package that compiles async methods.</summary>
    public static TheoryData<string> Packages =>
    [
        typeof(ZabbixClientOptions).Assembly.GetName().Name!,                     // Community.Zabbix.Abstractions
        typeof(ZabbixClient).Assembly.GetName().Name!,                            // Community.Zabbix.Sdk
        typeof(IZabbixConnectionBuilder).Assembly.GetName().Name!,                // Community.Zabbix.Wire
        typeof(ZabbixComponentHealthCheck).Assembly.GetName().Name!,              // Community.Zabbix.Agent
        typeof(ZabbixConnectorEndpointConventionBuilder).Assembly.GetName().Name!, // Community.Zabbix.Proxy
        typeof(FakeZabbixApi).Assembly.GetName().Name!,                           // Community.Zabbix.Testing
    ];

    // The net11.0 build is compiled with runtime-async=on, as .NET 11's own libraries are: an async method runs on the
    // runtime's own suspension, with no state machine type behind it. An async iterator keeps the compiler's, which runtime
    // async doesn't replace. The net10.0 build has a state machine behind every async method, which .NET 10 needs.
    [Theory]
    [MemberData(nameof(Packages))]
    public void A_package_s_async_methods_have_state_machines_on_dotnet_10_and_the_runtime_s_async_on_dotnet_11(string package)
    {
        Assembly assembly = Assembly.Load(package);
        string[] machines = [.. assembly.GetTypes()
            .Where(type => typeof(IAsyncStateMachine).IsAssignableFrom(type) && !IsAsyncIterator(type))
            .Select(type => type.FullName!)];

#if NET11_0_OR_GREATER
        Assert.Equal([], machines);
#else
        Assert.NotEmpty(machines);
#endif
    }

    // The durable store's package builds against EF Core 10 on both targets, its floor. EF Core 11 ships net11.0 only, so an
    // application on .NET 11 that takes EF Core 11 anywhere binds the store's net11.0 build to it: the net11.0 run takes the
    // providers' 11.0 releases, and the store's SQLite and PostgreSQL tests run on EF Core 11 there and on EF Core 10 on
    // net10.0 (docs/adr/0029-target-frameworks.md, amendment).
    [Fact]
    public void The_store_s_tests_run_on_EF_Core_10_on_dotnet_10_and_on_EF_Core_11_on_dotnet_11()
    {
        int[] majors = [.. new[] { typeof(DbContext), typeof(SqliteDbContextOptionsBuilder), typeof(NpgsqlDbContextOptionsBuilder) }
            .Select(type => type.Assembly.GetName().Version!.Major)];

#if NET11_0_OR_GREATER
        Assert.Equal([11, 11, 11], majors);
#else
        Assert.Equal([10, 10, 10], majors);
#endif
    }

    // An async iterator's state machine is its enumerator too, whether the method returns the enumerable or the enumerator.
    private static bool IsAsyncIterator(Type type)
        => type.GetInterfaces().Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IAsyncEnumerator<>));
}
