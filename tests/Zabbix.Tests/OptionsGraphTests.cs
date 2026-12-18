// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// The options graph is one composition root — every named <c>Add*</c> verb across the SDK's
/// libraries writes a row a document section reaches (<see cref="ZabbixConfigurationSections"/>, <see cref="ZabbixProxiesServiceCollectionExtensions"/>),
/// or says why no section does, and every secret-shaped member on a section is classified so it never renders.
/// </summary>
public sealed class OptionsGraphTests
{
    private static readonly IReadOnlyList<Assembly> Libraries = Conformance.Libraries.All;

    /// <summary>
    /// A named verb — <c>Add*(this IServiceCollection, string name, …)</c> — is exactly a row in the graph: the name is
    /// the options name, the configuration key, the keyed service key. Every one this reflection finds must be a key of
    /// this table, and the table names the section (<see cref="ZabbixConfigurationSections"/> or <see cref="ZabbixProxiesServiceCollectionExtensions"/>)
    /// that binds it from a document. Add a row here with a new named verb, or this test explains why not.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> DocumentSectionOf = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["AddZabbixClient"] = ZabbixConfigurationSections.Clients,                    // Zabbix
        ["AddZabbixWireClient"] = ZabbixConfigurationSections.WireClients,            // Zabbix.Wire
        ["AddZabbixPushAgent"] = ZabbixConfigurationSections.PushAgents,                // Zabbix
        ["AddZabbixActiveAgent"] = ZabbixConfigurationSections.ActiveAgents,    // Zabbix
        ["AddZabbixPassiveAgent"] = ZabbixConfigurationSections.PassiveAgents,  // Zabbix.Proxy
        ["AddZabbixActiveProxy"] = ZabbixConfigurationSections.Proxies,               // Zabbix.Proxy, ZabbixProxyOptions.Mode == Active
        ["AddZabbixPassiveProxy"] = ZabbixConfigurationSections.Proxies,        // Zabbix.Proxy, ZabbixProxyOptions.Mode == Passive
    };

    /// <summary>
    /// The named verbs that write the graph with no section of the document, each with why. Their options still bind from
    /// configuration, through the builder's own <c>Bind(section)</c>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> WithoutADocumentSection = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["AddZabbixConnector"] = "A connector's endpoint is mapped in code, MapZabbixConnector, which a document can't hold; its options bind through AddZabbixConnector(name, section).",   // Zabbix.Proxy
        ["AddZabbixListener"] = "A listener answers with code, OnRequest, which a document can't hold, so no document root registers one; its options bind through its builder's Bind, or from the row Zabbix:Listeners:{name} on the host builder.",   // Zabbix.Proxy
    };

    private static IEnumerable<MethodInfo> NamedAddExtensions()
        => Libraries.SelectMany(library => library.GetExportedTypes())
            .Where(type => type.IsAbstract && type.IsSealed)                                  // static classes
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(ExtensionAttribute), false)
                             && method.Name.StartsWith("Add", StringComparison.Ordinal)
                             && method.GetParameters() is [{ ParameterType: var receiver }, { ParameterType: var second }, ..]
                             && receiver == typeof(IServiceCollection) && second == typeof(string));

    [Fact]
    public void Every_add_extension_writes_the_options_graph()
    {
        string[] found = [.. NamedAddExtensions().Select(method => method.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        string[] documented = [.. DocumentSectionOf.Keys.Concat(WithoutADocumentSection.Keys).Order(StringComparer.Ordinal)];

        Assert.Equal(documented, found);
    }

    /// <summary>Every section this table names actually exists as a constant on the document that is supposed to bind it.</summary>
    [Theory]
    [InlineData(ZabbixConfigurationSections.Clients)]
    [InlineData(ZabbixConfigurationSections.WireClients)]
    [InlineData(ZabbixConfigurationSections.PushAgents)]
    [InlineData(ZabbixConfigurationSections.ActiveAgents)]
    [InlineData(ZabbixConfigurationSections.PassiveAgents)]
    [InlineData(ZabbixConfigurationSections.Proxies)]
    [InlineData(ZabbixConfigurationSections.Listeners)]
    public void Every_documented_section_is_a_real_key(string section) => Assert.False(string.IsNullOrWhiteSpace(section));

    /// <summary>
    /// Every options type a named verb writes: a member whose name says it carries a credential is classified
    /// (<see cref="ZabbixSecretAttribute"/>) — the rule that keeps it out of a log applies uniformly across
    /// every section, not only <see cref="ZabbixClientOptions.ApiToken"/>.
    /// </summary>
    [Fact]
    public void A_secret_in_a_document_binds_as_classified()
    {
        Type[] sections = [typeof(ZabbixClientOptions), typeof(ZabbixPushAgentOptions), typeof(ZabbixActiveAgentOptions), typeof(ZabbixPassiveAgentOptions), typeof(ZabbixProxyOptions), typeof(ZabbixListenerOptions), typeof(Community.Zabbix.ZabbixConnectorOptions), typeof(ZabbixWireClientOptions)];
        string[] secretShaped = ["Token", "Psk", "Password", "PreSharedKey", "PreSharedKeys", "Secret"];

        List<string> unclassified = [];
        foreach (Type section in sections)
        {
            foreach (PropertyInfo property in section.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                bool looksSecret = secretShaped.Any(word => property.Name.Contains(word, StringComparison.Ordinal));
                bool isString = property.PropertyType == typeof(string) || property.PropertyType == typeof(IDictionary<string, string>);
                if (looksSecret && isString && !property.IsDefined(typeof(ZabbixSecretAttribute), inherit: true))
                    unclassified.Add($"{section.Name}.{property.Name}");
            }
        }

        Assert.Empty(unclassified);
    }

    /// <summary>The known secret-bearing members stay classified: a locked list, not just the pattern above.</summary>
    [Theory]
    [InlineData(typeof(ZabbixClientOptions), nameof(ZabbixClientOptions.ApiToken))]
    [InlineData(typeof(ZabbixListenerOptions), nameof(ZabbixListenerOptions.AllowedPsks))]
    public void A_known_secret_member_is_classified(Type section, string property)
        => Assert.True(section.GetProperty(property)!.IsDefined(typeof(ZabbixSecretAttribute), inherit: true), $"{section.Name}.{property} lost its [ZabbixSecret] classification");

    /// <summary>
    /// The members the generated configuration binder may leave unbound, each with why. The Proxy package silences the
    /// binder's "can't bind this type" warnings (SYSLIB1100, SYSLIB1101) for this list alone, so the test below is what
    /// catches any other option that a document can't reach.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> UnboundByDesign = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ZabbixListenerOptions.EndPoints"] = "The endpoints are code's, as Kestrel's Listen endpoints are: a document says Address and Port, Zabbix's ListenIP and ListenPort, and the binder can't make an IPEndPoint.",
    };

    /// <summary>
    /// Every public option of the proxy, the listener and the passive agent, nested options included, binds from a document
    /// through the builder's <c>Bind</c>: the test writes a value other than the default for each one, binds, and reads each
    /// back. A delegate is code's and is passed over; a member of a type the test can't write fails it, as one the binder
    /// can't bind would.
    /// </summary>
    [Fact]
    public void Every_public_option_of_the_proxy_the_listener_and_the_passive_agent_binds_from_a_document()
    {
        List<string> unbound =
        [
            .. UnboundOptions<ZabbixProxyOptions>((services, section) => services.AddZabbixActiveProxy("row").Bind(section)),
            .. UnboundOptions<ZabbixListenerOptions>((services, section) => services.AddZabbixListener("row").Bind(section)),
            .. UnboundOptions<ZabbixPassiveAgentOptions>((services, section) => services.AddZabbixPassiveAgent("row").Bind(section)),
        ];

        Assert.Empty(unbound);
    }

    private sealed record Leaf(PropertyInfo[] Path, string Key, object Expected);

    private static List<string> UnboundOptions<TOptions>(Action<IServiceCollection, IConfiguration> bind)
        where TOptions : class, new()
    {
        var document = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        List<Leaf> leaves = [];
        List<string> unbound = [];
        Write(typeof(TOptions), new TOptions(), [], document, leaves, unbound);

        var services = new ServiceCollection();
        bind(services, new ConfigurationBuilder().AddInMemoryCollection(document).Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        // The registered setups alone, the Bind among them: the validators would refuse the made-up values, and they are
        // not what this test reads.
        TOptions bound = new OptionsFactory<TOptions>(provider.GetServices<IConfigureOptions<TOptions>>(), []).Create("row");

        foreach (Leaf leaf in leaves)
        {
            object? value = bound;
            foreach (PropertyInfo property in leaf.Path)
                value = value is null ? null : property.GetValue(value);
            bool holds = value switch
            {
                IDictionary<string, string> map => leaf.Expected is KeyValuePair<string, string> pair && map.TryGetValue(pair.Key, out string? text) && text == pair.Value,
                IList<string> list => list.Contains((string)leaf.Expected),
                _ => Equals(value, leaf.Expected),
            };
            if (!holds)
                unbound.Add($"{typeof(TOptions).Name}.{leaf.Key.Replace(':', '.')}");
        }

        return unbound;
    }

    private static void Write(Type type, object current, PropertyInfo[] path, Dictionary<string, string?> document, List<Leaf> leaves, List<string> unbound)
    {
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.GetMethod is not { IsPublic: true } || typeof(Delegate).IsAssignableFrom(property.PropertyType))
                continue;
            if (UnboundByDesign.ContainsKey($"{property.DeclaringType!.Name}.{property.Name}"))
                continue;

            PropertyInfo[] at = [.. path, property];
            string key = string.Join(':', at.Select(member => member.Name));
            bool settable = property.SetMethod is { IsPublic: true };
            Type propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            object? value = property.GetValue(current);
            int n = leaves.Count + 7;

            if (propertyType == typeof(IDictionary<string, string>))
            {
                document[$"{key}:key{n}"] = $"value{n}";
                leaves.Add(new Leaf(at, key, new KeyValuePair<string, string>($"key{n}", $"value{n}")));
            }
            else if (propertyType == typeof(IList<string>))
            {
                document[$"{key}:0"] = $"value{n}";
                leaves.Add(new Leaf(at, key, $"value{n}"));
            }
            else if (settable && TryChoose(propertyType, value, n, out string? text, out object? expected))
            {
                document[key] = text;
                leaves.Add(new Leaf(at, key, expected));
            }
            else if (propertyType.IsClass && propertyType != typeof(string) && !typeof(IEnumerable).IsAssignableFrom(propertyType)
                     && propertyType.GetConstructor(Type.EmptyTypes) is not null)
            {
                Write(propertyType, value ?? Activator.CreateInstance(propertyType)!, at, document, leaves, unbound);
            }
            else if (settable || typeof(IEnumerable).IsAssignableFrom(propertyType))
            {
                unbound.Add($"{type.Name}.{property.Name} ({property.PropertyType.Name}: no value the test can write)");
            }
        }
    }

    private static bool TryChoose(Type type, object? current, int n, out string? text, out object expected)
    {
        if (type == typeof(string))
            expected = $"value{n}";
        else if (type == typeof(bool))
            expected = !(current is true);
        else if (type == typeof(int))
            expected = current is int same && same == n ? n + 1 : n;
        else if (type == typeof(long))
            expected = current is long same && same == n ? n + 1L : (long)n;
        else if (type == typeof(TimeSpan))
            expected = current is TimeSpan same && same == TimeSpan.FromSeconds(n) ? TimeSpan.FromSeconds(n + 1) : TimeSpan.FromSeconds(n);
        else if (type.IsEnum)
            expected = Enum.GetValues(type).Cast<object>().First(member => !Equals(member, current));
        else
        {
            (text, expected) = (null, null!);
            return false;
        }

        text = expected is TimeSpan span ? span.ToString("c", CultureInfo.InvariantCulture) : Convert.ToString(expected, CultureInfo.InvariantCulture);
        return true;
    }
}
