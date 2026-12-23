// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.CompilerServices;
using Community.Zabbix.Protocol;
using Community.Zabbix.Tests.Conformance;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// The connection verbs are written once (ADR 0013, section 1): every builder of a component that speaks to a server, or that
/// a server connects to (a listener, a passive agent), is an <see cref="IZabbixConnectionBuilder"/> and takes them from <see cref="ZabbixConnectionBuilderExtensions"/>, so no such
/// builder declares <c>WithPsk</c>, <c>WithCertificate</c>, <c>WithPeerCertificateIssuer</c>,
/// <c>WithPeerCertificateSubject</c>, <c>WithTimeout</c> or <c>WithCompression</c> of its own: as a member, or as an
/// extension of its own.
/// </summary>
public sealed partial class DesignConformanceTests
{
    private static readonly HashSet<string> ConnectionVerbs = new(StringComparer.Ordinal)
    {
        "WithPsk", "WithCertificate", "WithPeerCertificateIssuer", "WithPeerCertificateSubject", "WithTimeout", "WithCompression",
    };

    [Fact]
    public void No_builder_declares_its_own_copy_of_a_connection_verb()
        => AssertNone(ConnectionVerbCopies(Libraries.PublicTypes));

    [Fact]
    public void The_connection_verb_rule_finds_a_builder_s_own_member_and_an_extension_of_its_own()
        => Assert.Equal(
            ["ConnectionProbe.WithTimeout", "ConnectionProbeExtensions.WithPsk"],
            ConnectionVerbCopies([typeof(ConnectionProbe), typeof(ConnectionProbeExtensions)]).Order(StringComparer.Ordinal));

    [Fact]
    public void Every_builder_of_a_component_that_speaks_to_a_server_is_a_connection_builder()
    {
        Type[] builders =
        [
            typeof(ZabbixWireClientBuilder), typeof(IZabbixWireClientBuilder),
            typeof(ZabbixPushAgentBuilder), typeof(IZabbixPushAgentBuilder),
            typeof(ZabbixActiveAgentBuilder), typeof(IZabbixActiveAgentBuilder),
            typeof(ZabbixActiveProxyBuilder), typeof(IZabbixActiveProxyBuilder),
            typeof(ZabbixPassiveProxyBuilder), typeof(IZabbixPassiveProxyBuilder),
            typeof(ZabbixListenerBuilder), typeof(IZabbixListenerBuilder),
            typeof(ZabbixPassiveAgentBuilder), typeof(IZabbixPassiveAgentBuilder),
        ];

        Assert.All(builders, builder => Assert.True(typeof(IZabbixConnectionBuilder).IsAssignableFrom(builder), $"{builder.Name} isn't an IZabbixConnectionBuilder"));
        Assert.Equal(ConnectionVerbs.Order(StringComparer.Ordinal), typeof(ZabbixConnectionBuilderExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.IsDefined(typeof(ExtensionAttribute), false))
            .Select(method => method.Name).Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The resilience verbs are written once too (docs/adr/0014-connection-resilience.md, section 5): every builder of a
    /// component that connects to a server and retries, the wire client, the push and active agents and the active proxy, is
    /// an <see cref="IZabbixResilienceBuilder"/>, and a builder of something a server connects to is not, since it has nothing
    /// to retry.
    /// </summary>
    [Fact]
    public void Every_builder_of_a_component_that_connects_to_a_server_is_a_resilience_builder_and_no_other_is()
    {
        Type[] connecting =
        [
            typeof(ZabbixWireClientBuilder), typeof(IZabbixWireClientBuilder),
            typeof(ZabbixPushAgentBuilder), typeof(IZabbixPushAgentBuilder),
            typeof(ZabbixActiveAgentBuilder), typeof(IZabbixActiveAgentBuilder),
            typeof(ZabbixActiveProxyBuilder), typeof(IZabbixActiveProxyBuilder),
        ];
        Type[] connectedTo =
        [
            typeof(ZabbixPassiveProxyBuilder), typeof(IZabbixPassiveProxyBuilder),
            typeof(ZabbixListenerBuilder), typeof(IZabbixListenerBuilder),
            typeof(ZabbixPassiveAgentBuilder), typeof(IZabbixPassiveAgentBuilder),
        ];

        Assert.All(connecting, builder => Assert.True(typeof(IZabbixResilienceBuilder).IsAssignableFrom(builder), $"{builder.Name} isn't an IZabbixResilienceBuilder"));
        Assert.All(connectedTo, builder => Assert.False(typeof(IZabbixResilienceBuilder).IsAssignableFrom(builder), $"{builder.Name} is an IZabbixResilienceBuilder"));
        Assert.Equal(["AddResilience", "ConfigureResilience"], typeof(ZabbixResilienceBuilderExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.IsDefined(typeof(ExtensionAttribute), false))
            .Select(method => method.Name).Distinct().Order(StringComparer.Ordinal));
    }

    // A connection verb a type declares: an instance member of a connection builder, or an extension whose receiver is one.
    internal static IEnumerable<string> ConnectionVerbCopies(IEnumerable<Type> types)
    {
        foreach (Type type in types.Where(type => type != typeof(ZabbixConnectionBuilderExtensions) && !IsCompilerGenerated(type)
                     && !type.Name.Contains('<', StringComparison.Ordinal) && !type.Name.Contains('$', StringComparison.Ordinal)))
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                         .Where(method => ConnectionVerbs.Contains(method.Name)))
            {
                bool copy = method.IsStatic
                    ? method.IsDefined(typeof(ExtensionAttribute), false) && method.GetParameters() is [{ ParameterType: var receiver }, ..] && Connects(receiver)
                    : typeof(IZabbixConnectionBuilder).IsAssignableFrom(type);
                if (copy) yield return $"{type.Name}.{method.Name}";
            }
        }
    }

    // The receiver is a connection builder, or a type parameter constrained to one.
    private static bool Connects(Type receiver)
        => typeof(IZabbixConnectionBuilder).IsAssignableFrom(receiver)
           || (receiver.IsGenericParameter && receiver.GetGenericParameterConstraints().Any(constraint => typeof(IZabbixConnectionBuilder).IsAssignableFrom(constraint)));
}

// ---- probes the connection verb rule must find ----

/// <summary>A connection builder with a verb of its own.</summary>
internal sealed class ConnectionProbe : IZabbixConnectionBuilder
{
    public string Name => "probe";

    public IServiceCollection Services { get; } = new ServiceCollection();

    void IZabbixConnectionBuilder.ConfigureConnection(ZabbixConnectionSetting setting) => _ = setting;

    public ConnectionProbe WithTimeout(TimeSpan timeout)
    {
        _ = timeout;
        return this;
    }
}

/// <summary>An extension of the probe's own, and one on something that isn't a builder.</summary>
internal static class ConnectionProbeExtensions
{
    public static TBuilder WithPsk<TBuilder>(this TBuilder builder, string identity)
        where TBuilder : IZabbixConnectionBuilder
    {
        _ = identity;
        return builder;
    }

    public static string WithCompression(this string text, bool enabled) => enabled ? text : string.Empty;
}
