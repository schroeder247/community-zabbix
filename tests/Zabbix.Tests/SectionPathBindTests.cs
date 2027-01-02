// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests;

/// <summary>
/// <c>Bind(path)</c> reads the host's configuration, which a standalone builder's container doesn't hold: it's refused at the
/// call, naming the verb that takes a section, rather than failing later inside the options' binding.
/// </summary>
public sealed class SectionPathBindTests
{
    public static TheoryData<string, Action> Builders => new()
    {
        { "Zabbix:PushAgents:a", () => ZabbixPushAgent.CreateBuilder("a").BindConfiguration("Zabbix:PushAgents:a") },
        { "Zabbix:ActiveAgents:a", () => ZabbixActiveAgent.CreateBuilder("a").BindConfiguration("Zabbix:ActiveAgents:a") },
        { "Zabbix:PassiveAgents:a", () => ZabbixPassiveAgent.CreateBuilder("a").BindConfiguration("Zabbix:PassiveAgents:a") },
        { "Zabbix:Proxies:a", () => ZabbixActiveProxy.CreateBuilder("a").BindConfiguration("Zabbix:Proxies:a") },
        { "Zabbix:Proxies:b", () => ZabbixPassiveProxy.CreateBuilder("b").BindConfiguration("Zabbix:Proxies:b") },
        { "Zabbix:Listeners:a", () => ZabbixListener.CreateBuilder().BindConfiguration("Zabbix:Listeners:a") },
        { "Zabbix:WireClients:a", () => ZabbixWireClient.CreateBuilder().BindConfiguration("Zabbix:WireClients:a") },
        { "Zabbix:Clients:a", () => ZabbixClient.CreateBuilder().BindConfiguration("Zabbix:Clients:a") },
    };

    [Theory]
    [MemberData(nameof(Builders))]
    public void A_standalone_builder_refuses_a_section_path_naming_Bind_with_a_section(string path, Action bind)
    {
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(bind);

        Assert.Contains($"Bind(\"{path}\")", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Bind(configuration.GetSection(", refused.Message, StringComparison.Ordinal);
    }
}
