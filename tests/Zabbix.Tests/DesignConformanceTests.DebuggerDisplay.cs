// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Reflection;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// A watch window shows a client, a node, a builder, a component and a fake by what tells them apart, not by their type
/// name (the debugger display guidance of Visual Studio): a <see cref="DebuggerDisplayAttribute"/> over a private property,
/// as the BCL writes it, so the attribute's text stays one expression and the property is compiled and tested. A
/// credential's secret never shows.
/// </summary>
public sealed partial class DesignConformanceTests
{
    private static readonly Type[] Displayed =
    [
        typeof(ZabbixClient), typeof(ZabbixHostResource), typeof(ZabbixObjectResource<,>), typeof(ZabbixComponent),
        typeof(ZabbixClientBuilder), typeof(ZabbixWireClientBuilder), typeof(ZabbixPushAgentBuilder), typeof(ZabbixActiveAgentBuilder),
        typeof(ZabbixPassiveAgentBuilder), typeof(ZabbixActiveProxyBuilder), typeof(ZabbixPassiveProxyBuilder), typeof(ZabbixListenerBuilder),
        typeof(FakeZabbixApi), typeof(FakeZabbixServer),
    ];

    [Fact]
    public void The_clients_nodes_builders_components_and_fakes_show_in_the_debugger_through_a_private_property()
        => AssertNone(Displayed.Where(type => type.GetCustomAttribute<DebuggerDisplayAttribute>()?.Value != "{DebuggerDisplay,nq}"
                                              || type.GetProperty("DebuggerDisplay", BindingFlags.NonPublic | BindingFlags.Instance) is not { PropertyType: var shown } || shown != typeof(string))
            .Select(type => type.FullName!));

    [Fact]
    public void A_client_shows_its_name_endpoint_and_credential_kind_and_never_its_token()
    {
        const string Token = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        using var client = new ZabbixClient("https://zabbix.example/", Token);

        string shown = Display(client);

        Assert.Contains("https://zabbix.example/", shown, StringComparison.Ordinal);
        Assert.Contains(nameof(ZabbixApiTokenCredential), shown, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, shown, StringComparison.Ordinal);
        Assert.Equal("host web-01", Display(client.Hosts.ByName("web-01")));
        Assert.Equal("ZabbixPushAgentBuilder web-01", Display(ZabbixPushAgent.CreateBuilder("web-01")));
    }

    private static string Display(object value)
        => (string)value.GetType().GetProperty("DebuggerDisplay", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(value)!;
}
