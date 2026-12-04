// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// A public constructor of the client libraries takes no default arguments: the shorter forms are overloads that call the
/// longest one, as the Framework Design Guidelines' member overloading asks ("DO make only the longest overload virtual",
/// "DO allow null to be passed for optional arguments"). A default value is compiled into the caller, so changing it, or
/// adding a parameter after it, breaks a compiled caller; an overload does neither.
/// </summary>
public sealed partial class DesignConformanceTests
{
    // Zabbix.Agent joins when the bundled items' classes take overloads (docs/design/decisions.md, "Documented divergences").
    private static readonly HashSet<string> OverloadedLibraries = new(StringComparer.Ordinal)
    {
        "Community.Zabbix.Abstractions", "Community.Zabbix.Api", "Community.Zabbix.Sdk", "Community.Zabbix.Wire", "Community.Zabbix.Proxy",
        "Community.Zabbix.Agent.Storage.EntityFrameworkCore", "Community.Zabbix.Agent.Plugins", "Community.Zabbix.Agent.DotNet", "Community.Zabbix.Testing",
    };

    [Fact]
    public void No_public_constructor_of_a_client_library_takes_a_default_argument()
        => AssertNone(DefaultedConstructors(Libraries.PublicTypes.Where(type => OverloadedLibraries.Contains(type.Assembly.GetName().Name!))));

    [Fact]
    public void The_overload_rule_finds_a_defaulted_constructor()
        => Assert.Equal(["DefaultedConstructorProbe(System.String, System.Int32)"], DefaultedConstructors([typeof(DefaultedConstructorProbe)]));

    // The libraries whose methods the rule reads: every client library, and Zabbix.Agent, whose divergence is its
    // constructors only.
    private static readonly HashSet<string> MethodRuleLibraries = new(OverloadedLibraries, StringComparer.Ordinal) { "Community.Zabbix.Agent" };

    // The methods whose defaults stay, each with its reason:
    // - the item-key catalogue, ZabbixItemKeys and its nested classes: a documented divergence (docs/design/decisions.md,
    //   "Documented divergences"), where an omitted argument stays out of the key;
    // - the health-check registrations, which keep the shape of Microsoft's own AddCheck(name, failureStatus = null,
    //   tags = null, timeout = null) that a health-checks builder's caller already knows (Microsoft.Extensions.Diagnostics.HealthChecks).
    private static readonly HashSet<string> DefaultedMethodTypes = new(StringComparer.Ordinal)
    {
        "Community.Zabbix.ZabbixItemKeys", "Community.Zabbix.ZabbixClientHealthChecksBuilderExtensions", "Community.Zabbix.ZabbixAgentHealthChecksBuilderExtensions", "Community.Zabbix.ZabbixProxyHealthChecksBuilderExtensions",
    };

    /// <summary>
    /// The constructor rule's reason holds for every member a caller compiles against: a public or protected method of the
    /// client libraries, an extension method included, takes no default argument but its <see cref="CancellationToken"/>,
    /// which is optional on every overload (ADR 0013, section 6). An override of a member the BCL declares keeps the BCL's
    /// signature (<c>ChannelWriter&lt;T&gt;.TryComplete(Exception? error = null)</c>); the types the rule leaves out are
    /// listed above with their reasons.
    /// </summary>
    [Fact]
    public void No_public_method_of_a_client_library_takes_a_default_argument_but_its_token()
        => AssertNone(DefaultedMethods(Libraries.PublicTypes.Where(type => MethodRuleLibraries.Contains(type.Assembly.GetName().Name!))));

    [Fact]
    public void The_overload_rule_finds_a_defaulted_method_and_spares_a_token()
        => Assert.Equal(["DefaultedConstructorProbe.FindAsync(System.String, System.Int32, System.Threading.CancellationToken)"], DefaultedMethods([typeof(DefaultedConstructorProbe)]));

    internal static IEnumerable<string> DefaultedMethods(IEnumerable<Type> types)
        => types
            .Where(type => !type.Name.StartsWith('<') && !type.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute)) && !IsDefaultedMethodType(type))
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly) && !method.IsSpecialName)
            .Where(method => method.GetBaseDefinition().DeclaringType is not { } origin || Libraries.Contains(origin.Assembly) || origin.Assembly == method.DeclaringType!.Assembly)
            .Where(method => method.GetParameters().Any(parameter => parameter.HasDefaultValue && parameter.ParameterType != typeof(CancellationToken)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType))})")
            .Distinct()
            .Order(StringComparer.Ordinal);

    private static bool IsDefaultedMethodType(Type type)
        => DefaultedMethodTypes.Contains(type.FullName!) || (type.DeclaringType is { } outer && IsDefaultedMethodType(outer));

    internal static IEnumerable<string> DefaultedConstructors(IEnumerable<Type> types)
        => types
            .SelectMany(type => type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            .Where(constructor => !constructor.DeclaringType!.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute)))
            .Where(constructor => !IsRecordPrimaryConstructor(constructor))
            .Where(constructor => constructor.GetParameters().Any(parameter => parameter.HasDefaultValue))
            .Select(constructor => $"{constructor.DeclaringType!.Name}({string.Join(", ", constructor.GetParameters().Select(parameter => parameter.ParameterType))})")
            .Order(StringComparer.Ordinal);

    // A positional record's primary constructor is its deconstruction's mirror; its defaults are the record's shape.
    private static bool IsRecordPrimaryConstructor(ConstructorInfo constructor)
        => constructor.DeclaringType!.GetMethod("<Clone>$") is not null
            && constructor.DeclaringType.GetMethod("Deconstruct") is { } deconstruct
            && deconstruct.GetParameters().Length == constructor.GetParameters().Length;
}

/// <summary>A constructor the overload rule must find: a defaulted parameter.</summary>
public sealed class DefaultedConstructorProbe
{
    /// <summary>Initializes the probe.</summary>
    /// <param name="name">A name.</param>
    /// <param name="port">A port.</param>
    public DefaultedConstructorProbe(string name, int port = 0) => (Name, Port) = (name, port);

    /// <summary>Gets the name.</summary>
    public string Name { get; }

    /// <summary>Gets the port.</summary>
    public int Port { get; }

    /// <summary>A method the rule must find: a defaulted parameter beside the token.</summary>
    /// <param name="name">A name.</param>
    /// <param name="port">A port.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The port.</returns>
    public Task<int> FindAsync(string name, int port = 0, CancellationToken cancellationToken = default) => Task.FromResult(port);

    /// <summary>A method the rule must spare: only the token is optional.</summary>
    /// <param name="name">A name.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The port.</returns>
    public Task<int> CountAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult(Port);
}
