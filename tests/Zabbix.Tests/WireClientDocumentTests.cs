// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// The configuration document's <c>WireClients</c> map (<see cref="ZabbixConfigurationSections.WireClients"/>), which
/// <c>AddZabbixWireClients</c> reads as <c>AddZabbixClients</c> reads <c>Servers</c>: a named wire client per row, bound to
/// its row, from the <c>Zabbix</c> section or from the host's whole configuration, and a call of the same name in code adds
/// to the client a row declares.
/// </summary>
public sealed class WireClientDocumentTests
{
    private const string Json = """
        { "Zabbix": { "WireClients": {
            "trapper": { "Server": "zbx-server-01;zbx-server-02:10052", "Token": "tok-wire", "Connection": { "Timeout": "00:00:04" } },
            "dmz": { "Server": "zbx-dmz" } } } }
        """;

    private static IConfigurationRoot Root() => new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(Json))).Build();

    private static void AssertTheRows(ServiceProvider provider)
    {
        IZabbixWireClientFactory factory = provider.GetRequiredService<IZabbixWireClientFactory>();
        ZabbixWireClientOptions trapper = factory.CreateClient("trapper").Options;

        Assert.Equal(("zbx-server-01;zbx-server-02:10052", "tok-wire", TimeSpan.FromSeconds(4)), (trapper.Server, trapper.Token, trapper.Connection.Timeout));
        Assert.Equal("zbx-dmz", provider.GetRequiredKeyedService<ZabbixWireClient>("dmz").Options.Server);
        Assert.False(factory.TryCreateClient("prod", out _));
    }

    [Fact]
    public void Each_wire_clients_row_registers_a_named_client_bound_to_it()
    {
        var services = new ServiceCollection();
        services.AddZabbixWireClients(Root().GetSection(ZabbixConfigurationSections.Section));
        using ServiceProvider provider = services.BuildValidated();

        AssertTheRows(provider);
    }

    [Fact]
    public void Given_the_host_s_whole_configuration_it_reads_the_zabbix_section()
    {
        var services = new ServiceCollection();
        services.AddZabbixWireClients(Root());
        using ServiceProvider provider = services.BuildValidated();

        AssertTheRows(provider);
    }

    [Fact]
    public void A_call_of_the_same_name_in_code_adds_to_the_client_its_row_declares()
    {
        var services = new ServiceCollection();
        services.AddZabbixWireClients(Root());
        services.AddZabbixWireClient("dmz").WithCompression();
        using ServiceProvider provider = services.BuildValidated();
        ZabbixWireClientOptions dmz = provider.GetRequiredService<IZabbixWireClientFactory>().CreateClient("dmz").Options;

        Assert.Equal(("zbx-dmz", true), (dmz.Server, dmz.Connection.Compress));
        Assert.Single(services, descriptor => descriptor.IsKeyedService && descriptor.ServiceType == typeof(ZabbixWireClient) && Equals(descriptor.ServiceKey, "dmz"));
    }
}
