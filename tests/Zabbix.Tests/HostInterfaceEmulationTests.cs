// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The 8.0 stand-ins for the interface writes 8.0 removed (<c>ZabbixHostInterfaceClient.Emulation.cs</c>): 8.0 keeps only
/// <c>hostinterface.get</c>, so a create or a mass add is a <c>host.massadd</c>, a mass remove a <c>host.massremove</c>,
/// and an update or a delete a <c>host.update</c> with the host's interfaces, each with the reads that find the ids the
/// removed method answered with. The exact calls each sends show it is not one transaction, and the refusals are the
/// removed method's own.
/// </summary>
public sealed class HostInterfaceEmulationTests
{
    private static (ZabbixClient Server, FakeZabbixApi Api) Build(FakeZabbixApi api)
    {
        var services = new ServiceCollection();
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(api);
        ServiceProvider provider = services.BuildValidated();
        return (provider.GetRequiredService<ZabbixClient>(), api);
    }

    // hostinterface.get answers the host's interfaces before the write and after it, in that order.
    private static Func<JsonElement, string> BeforeThenAfter(string before, string after)
    {
        int reads = 0;
        return _ => reads++ == 0 ? before : after;
    }

    // A new agent interface on host 10084 as hostinterface.get reads it back: what a create or a mass add tells its own by.
    private static string Agent(string id, string ip, string host = "10084")
        => $$"""{"interfaceid":"{{id}}","hostid":"{{host}}","type":"1","ip":"{{ip}}","dns":"","port":"10050"}""";

    private static IEnumerable<string?> Texts(JsonElement list, string member) => list.EnumerateArray().Select(e => e.GetProperty(member).GetString());

    // A member as its text, whether the JSON holds it as a string or a number (the API takes both).
    private static string Value(JsonElement row, string member)
        => row.GetProperty(member) is { ValueKind: JsonValueKind.String } text ? text.GetString()! : row.GetProperty(member).GetRawText();

    [Fact]
    public async Task An_interface_created_on_8_0_is_a_host_massadd_between_two_reads_and_answers_with_the_id_the_host_gained()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", BeforeThenAfter("""[{"interfaceid":"30","hostid":"10084"}]""", """[{"interfaceid":"30","hostid":"10084"},""" + Agent("31", "10.0.0.2") + "]"))
            .On("host.massadd", """{"hostids":["10084"]}""");
        (ZabbixClient client, _) = Build(api);

        var id = await client.HostInterfaces.CreateAsync(10084, ZabbixInterface.Agent(IPAddress.Parse("10.0.0.2")), TestContext.Current.CancellationToken);

        Assert.Equal(31UL, id);
        Assert.Equal(["apiinfo.version", "hostinterface.get", "host.massadd", "hostinterface.get"], api.Calls.Select(c => c.Method.Name));
        JsonElement add = api.ParamsOf("host.massadd").Single();
        Assert.Equal(["10084"], Texts(add.GetProperty("hosts"), "hostid"));
        JsonElement created = Assert.Single(add.GetProperty("interfaces").EnumerateArray());
        Assert.Equal("10.0.0.2", created.GetProperty("ip").GetString());
        Assert.False(created.TryGetProperty("hostid", out _));
        Assert.Empty(api.ParamsOf("hostinterface.create"));
    }

    [Fact]
    public async Task An_interface_updated_on_8_0_is_one_host_update_naming_the_host_s_other_interfaces_by_id_alone()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", p => p.TryGetProperty("interfaceids", out _)
                ? """[{"interfaceid":"31","hostid":"10084","type":"2","main":"1"}]"""
                : """[{"interfaceid":"31","hostid":"10084"},{"interfaceid":"30","hostid":"10084"}]""")
            .On("host.update", """{"hostids":["10084"]}""");
        (ZabbixClient client, _) = Build(api);

        var id = await client.HostInterfaces.UpdateAsync(new ZabbixHostInterfaceUpdateRequest(31) { Port = 10051 }, TestContext.Current.CancellationToken);

        Assert.Equal(31UL, id);
        Assert.Equal(["apiinfo.version", "hostinterface.get", "hostinterface.get", "host.update"], api.Calls.Select(c => c.Method.Name));
        Assert.True(api.ParamsOf("hostinterface.get").First().GetProperty("editable").GetBoolean());
        JsonElement host = Assert.Single(api.ParamsOf("host.update").Single().EnumerateArray());
        Assert.Equal("10084", host.GetProperty("hostid").GetString());
        JsonElement[] interfaces = [.. host.GetProperty("interfaces").EnumerateArray()];
        Assert.Equal(["30", "31"], interfaces.Select(i => i.GetProperty("interfaceid").GetString()));
        Assert.Single(interfaces[0].EnumerateObject());
        Assert.Equal("10051", interfaces[1].GetProperty("port").GetString());
        // The stored type and main go with the change: without them host.update checks the defaults on stored values.
        Assert.Equal("2", Value(interfaces[1], "type"));
        Assert.Equal("1", Value(interfaces[1], "main"));
    }

    [Fact]
    public async Task A_new_default_on_8_0_goes_with_the_stored_type_so_the_server_checks_it_against_the_old_default()
    {
        // Upstream checks an interface that names no type or no main with its stored values (CHostInterface.php 8.0:837-866):
        // a main alone would be checked as the stored "not default", and the host would end with two defaults of a type.
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", p => p.TryGetProperty("interfaceids", out _)
                ? """[{"interfaceid":"31","hostid":"10084","type":"1","main":"0"}]"""
                : """[{"interfaceid":"30","hostid":"10084"},{"interfaceid":"31","hostid":"10084"}]""")
            .On("host.update", """{"hostids":["10084"]}""");
        (ZabbixClient client, _) = Build(api);

        await client.HostInterfaces.UpdateAsync(new ZabbixHostInterfaceUpdateRequest(31) { Main = ZabbixInterfacePriority.Primary }, TestContext.Current.CancellationToken);

        JsonElement changed = api.ParamsOf("host.update").Single()[0].GetProperty("interfaces")[1];
        Assert.Equal("31", changed.GetProperty("interfaceid").GetString());
        Assert.Equal("1", Value(changed, "main"));
        Assert.Equal("1", Value(changed, "type"));
    }

    [Fact]
    public async Task An_update_that_moves_an_interface_to_another_host_is_refused_on_8_0_as_the_removed_method_refused_it()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", """[{"interfaceid":"31","hostid":"10084"}]""");
        (ZabbixClient client, _) = Build(api);

        ZabbixApiException refused = await Assert.ThrowsAsync<ZabbixApiException>(() => client.HostInterfaces.UpdateAsync(new ZabbixHostInterfaceUpdateRequest(31) { HostId = 10085 }, TestContext.Current.CancellationToken));

        Assert.Equal(ZabbixApiErrorKind.Validation, refused.Kind);
        Assert.Equal(-32602, refused.Code);
        Assert.Equal("hostinterface.update", refused.Method);
        Assert.Equal("Cannot switch host for interface.", refused.Detail);
        Assert.Empty(api.ParamsOf("host.update"));
    }

    [Fact]
    public async Task Several_updates_on_8_0_are_one_host_update_so_a_swap_of_the_default_is_checked_whole()
    {
        // hostinterface.update checked its batch whole; one update after another would refuse the first half of a swap
        // (two defaults of a type), so the batch is one host.update for every host it touches.
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", p => p.TryGetProperty("interfaceids", out _)
                ? """[{"interfaceid":"30","hostid":"10084","type":"1","main":"1"},{"interfaceid":"31","hostid":"10084","type":"1","main":"0"},{"interfaceid":"40","hostid":"10085","type":"2","main":"1"}]"""
                : """[{"interfaceid":"30","hostid":"10084"},{"interfaceid":"31","hostid":"10084"},{"interfaceid":"40","hostid":"10085"},{"interfaceid":"41","hostid":"10085"}]""")
            .On("host.update", """{"hostids":["10084","10085"]}""");
        (ZabbixClient client, _) = Build(api);

        var ids = await client.HostInterfaces.UpdateAsync(
            [
                new ZabbixHostInterfaceUpdateRequest(31) { Main = ZabbixInterfacePriority.Primary },
                new ZabbixHostInterfaceUpdateRequest(40) { Port = 161 },
                new ZabbixHostInterfaceUpdateRequest(30) { Main = ZabbixInterfacePriority.Secondary },
            ],
            TestContext.Current.CancellationToken);

        Assert.Equal<ulong>([31, 40, 30], [.. ids.Select(id => id.Value)]);
        Assert.Equal(["apiinfo.version", "hostinterface.get", "hostinterface.get", "host.update"], api.Calls.Select(c => c.Method.Name));
        Assert.Equal(["30", "31", "40"], api.ParamsOf("hostinterface.get").First().GetProperty("interfaceids").EnumerateArray().Select(e => e.GetString()).Order(StringComparer.Ordinal));
        JsonElement[] hosts = [.. api.ParamsOf("host.update").Single().EnumerateArray()];
        Assert.Equal(["10084", "10085"], hosts.Select(h => h.GetProperty("hostid").GetString()));
        JsonElement[] first = [.. hosts[0].GetProperty("interfaces").EnumerateArray()];
        Assert.Equal(["30", "31"], first.Select(i => i.GetProperty("interfaceid").GetString()));
        Assert.Equal(["0", "1"], first.Select(i => Value(i, "main")));
        JsonElement[] second = [.. hosts[1].GetProperty("interfaces").EnumerateArray()];
        Assert.Equal(["40", "41"], second.Select(i => i.GetProperty("interfaceid").GetString()));
        Assert.Equal("161", second[0].GetProperty("port").GetString());
        Assert.Single(second[1].EnumerateObject());
        Assert.Empty(api.ParamsOf("hostinterface.update"));
    }

    [Fact]
    public async Task Several_creates_on_8_0_are_one_host_massadd_a_host_and_answer_with_each_request_s_id_in_order()
    {
        // The server numbers a host.massadd's interfaces in the order they were sent (DB::insert), so the ids each host
        // gained, in order, are its requests' ids, in order.
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", BeforeThenAfter(
                """[{"interfaceid":"30","hostid":"10084"}]""",
                """[{"interfaceid":"33","hostid":"10085","type":"2","ip":"10.0.1.2","dns":"","port":"161"},{"interfaceid":"30","hostid":"10084"},{"interfaceid":"32","hostid":"10084","type":"2","ip":"10.0.0.3","dns":"","port":"161"},{"interfaceid":"31","hostid":"10084","type":"2","ip":"10.0.0.2","dns":"","port":"161"}]"""))
            .On("host.massadd", p => $$"""{"hostids":["{{p.GetProperty("hosts")[0].GetProperty("hostid").GetString()}}"]}""");
        (ZabbixClient client, _) = Build(api);

        ZabbixHostInterfaceCreateRequest One(ulong host, string ip, ZabbixInterfacePriority main) => new()
        {
            HostId = host,
            Type = ZabbixInterfaceType.Snmp,
            Main = main,
            UseIP = ZabbixHostInterfaceUseIP.IP,
            IP = ip,
            Dns = "",
            Port = 161,
            Details = new ZabbixHostInterfaceDetailRequest { Version = ZabbixSnmpVersion.V2c, Community = "{$SNMP_COMMUNITY}" },
        };
        var ids = await client.HostInterfaces.CreateAsync(
            [One(10084, "10.0.0.2", ZabbixInterfacePriority.Primary), One(10085, "10.0.1.2", ZabbixInterfacePriority.Primary), One(10084, "10.0.0.3", ZabbixInterfacePriority.Secondary)],
            TestContext.Current.CancellationToken);

        Assert.Equal<ulong>([31, 33, 32], [.. ids.Select(id => id.Value)]);
        JsonElement[] adds = [.. api.ParamsOf("host.massadd")];
        Assert.Equal(2, adds.Length);
        Assert.Equal(["10084"], Texts(adds[0].GetProperty("hosts"), "hostid"));
        Assert.Equal(["10.0.0.2", "10.0.0.3"], Texts(adds[0].GetProperty("interfaces"), "ip"));
        Assert.Equal(["10085"], Texts(adds[1].GetProperty("hosts"), "hostid"));
        Assert.Equal(["10.0.1.2"], Texts(adds[1].GetProperty("interfaces"), "ip"));
        Assert.Empty(api.ParamsOf("hostinterface.create"));
    }

    [Fact]
    public async Task A_create_on_8_0_answers_with_its_own_interface_not_another_writer_s_new_one()
    {
        // Another writer's interface lands between the reads with the lower id; type, address and port tell them apart.
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", BeforeThenAfter("""[]""", "[" + Agent("31", "10.0.0.9") + "," + Agent("32", "10.0.0.2") + "]"))
            .On("host.massadd", """{"hostids":["10084"]}""");
        (ZabbixClient client, _) = Build(api);

        Assert.Equal(32UL, await client.HostInterfaces.CreateAsync(10084, ZabbixInterface.Agent(IPAddress.Parse("10.0.0.2")), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_create_on_8_0_that_finds_another_identical_new_interface_on_the_host_says_so_rather_than_guess()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", BeforeThenAfter("""[]""", "[" + Agent("31", "10.0.0.2") + "," + Agent("32", "10.0.0.2") + "]"))
            .On("host.massadd", """{"hostids":["10084"]}""");
        (ZabbixClient client, _) = Build(api);

        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.HostInterfaces.CreateAsync(10084, ZabbixInterface.Agent(IPAddress.Parse("10.0.0.2")), TestContext.Current.CancellationToken));

        Assert.Contains("another change to its interfaces", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Interfaces_deleted_on_8_0_are_one_host_update_with_the_interfaces_each_host_keeps()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", p => p.TryGetProperty("interfaceids", out _)
                ? """[{"interfaceid":"31","hostid":"10084"},{"interfaceid":"40","hostid":"10085"}]"""
                : """[{"interfaceid":"30","hostid":"10084"},{"interfaceid":"31","hostid":"10084"},{"interfaceid":"40","hostid":"10085"}]""")
            .On("host.update", """{"hostids":["10084","10085"]}""");
        (ZabbixClient client, _) = Build(api);

        var deleted = await client.HostInterfaces.DeleteAsync([31, 40], TestContext.Current.CancellationToken);

        Assert.Equal<ulong>([31, 40], [.. deleted.Select(id => id.Value)]);
        Assert.Equal(["apiinfo.version", "hostinterface.get", "hostinterface.get", "host.update"], api.Calls.Select(c => c.Method.Name));
        JsonElement[] hosts = [.. api.ParamsOf("host.update").Single().EnumerateArray()];
        Assert.Equal(["10084", "10085"], hosts.Select(h => h.GetProperty("hostid").GetString()));
        Assert.Equal(["30"], Texts(hosts[0].GetProperty("interfaces"), "interfaceid"));
        Assert.Empty(hosts[1].GetProperty("interfaces").EnumerateArray());
        Assert.Empty(api.ParamsOf("hostinterface.delete"));
    }

    [Fact]
    public async Task Deleting_an_interface_that_is_not_there_is_refused_on_8_0_before_anything_is_written()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", "[]");
        (ZabbixClient client, _) = Build(api);

        ZabbixApiException refused = await Assert.ThrowsAsync<ZabbixApiException>(() => client.HostInterfaces.DeleteAsync(31, TestContext.Current.CancellationToken));

        // The removed method's own answer, code and all (ZBX_API_ERROR_PERMISSIONS, measured), so a caller handles a 7.x
        // server and an 8.0 server alike.
        Assert.Equal(ZabbixApiErrorKind.PermissionOrNotFound, refused.Kind);
        Assert.Equal((-32500, "Application error."), (refused.Code, refused.ServerMessage));
        Assert.Equal("hostinterface.delete", refused.Method);
        Assert.Equal("No permissions to referred object or it does not exist!", refused.Detail);
        Assert.Equal(["apiinfo.version", "hostinterface.get"], api.Calls.Select(c => c.Method.Name));
    }

    [Fact]
    public async Task Updating_an_interface_that_is_not_there_is_refused_on_8_0_with_the_removed_methods_permission_error()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", "[]");
        (ZabbixClient client, _) = Build(api);

        ZabbixApiException refused = await Assert.ThrowsAsync<ZabbixApiException>(() => client.HostInterfaces.UpdateAsync(new ZabbixHostInterfaceUpdateRequest(31) { Port = 10051 }, TestContext.Current.CancellationToken));

        // 7.x answers it as -32500 "Application error.", not as a parameter error: a handler that tells the two apart by
        // code sees the same on 8.0.
        Assert.Equal(ZabbixApiErrorKind.PermissionOrNotFound, refused.Kind);
        Assert.Equal((-32500, "Application error."), (refused.Code, refused.ServerMessage));
        Assert.Equal("hostinterface.update", refused.Method);
        Assert.Empty(api.ParamsOf("host.update"));
    }

    [Fact]
    public async Task A_mass_add_on_8_0_is_a_host_massadd_of_the_same_request_and_answers_with_the_interfaces_it_created_not_another_writer_s()
    {
        // 34 is another writer's, which lands on 10084 between the reads: a mass add tells its own apart as a create does.
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", BeforeThenAfter("""[{"interfaceid":"30"}]""", "[" + Agent("33", "10.0.0.9", "10085") + """,{"interfaceid":"30"},""" + Agent("32", "10.0.0.9") + "," + Agent("34", "10.0.0.7") + "]"))
            .On("host.massadd", """{"hostids":["10084","10085"]}""");
        (ZabbixClient client, _) = Build(api);

        var ids = await client.HostInterfaces.MassAddAsync(new ZabbixHostInterfaceMassAddRequest
        {
            Hosts = [new ZabbixHostInterfaceMassAddHostRequest { HostId = 10084 }, new ZabbixHostInterfaceMassAddHostRequest { HostId = 10085 }],
            Interfaces = [new ZabbixHostInterfaceMassAddInterfaceRequest { Type = ZabbixInterfaceType.Agent, Main = ZabbixInterfacePriority.Secondary, UseIP = ZabbixHostInterfaceUseIP.IP, IP = "10.0.0.9", Dns = "", Port = 10050 }],
        }, TestContext.Current.CancellationToken);

        Assert.Equal<ulong>([32, 33], [.. ids.Select(id => id.Value)]);
        JsonElement add = api.ParamsOf("host.massadd").Single();
        Assert.Equal(["10084", "10085"], Texts(add.GetProperty("hosts"), "hostid"));
        Assert.Equal(["10.0.0.9"], Texts(add.GetProperty("interfaces"), "ip"));
        Assert.Equal(["10084", "10085"], api.ParamsOf("hostinterface.get").First().GetProperty("hostids").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task A_mass_add_on_8_0_that_finds_another_identical_new_interface_fails_as_a_create_does()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", BeforeThenAfter("""[]""", "[" + Agent("32", "10.0.0.9") + "," + Agent("34", "10.0.0.9") + "]"))
            .On("host.massadd", """{"hostids":["10084"]}""");
        (ZabbixClient client, _) = Build(api);

        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(() => client.HostInterfaces.MassAddAsync(new ZabbixHostInterfaceMassAddRequest
        {
            Hosts = [new ZabbixHostInterfaceMassAddHostRequest { HostId = 10084 }],
            Interfaces = [new ZabbixHostInterfaceMassAddInterfaceRequest { Type = ZabbixInterfaceType.Agent, Main = ZabbixInterfacePriority.Secondary, UseIP = ZabbixHostInterfaceUseIP.IP, IP = "10.0.0.9", Dns = "", Port = 10050 }],
        }, TestContext.Current.CancellationToken));

        Assert.Contains("another change to its interfaces", failure.Message, StringComparison.Ordinal);
        Assert.Single(api.ParamsOf("host.massadd"));
    }

    [Fact]
    public async Task A_mass_remove_on_8_0_is_a_host_massremove_of_the_same_request_and_answers_with_the_interfaces_the_hosts_lost()
    {
        var api = new FakeZabbixApi()
            .On("apiinfo.version", "\"8.0.0\"")
            .On("hostinterface.get", BeforeThenAfter("""[{"interfaceid":"30"},{"interfaceid":"31"},{"interfaceid":"40"}]""", """[{"interfaceid":"30"}]"""))
            .On("host.massremove", """{"hostids":["10084","10085"]}""");
        (ZabbixClient client, _) = Build(api);

        var ids = await client.HostInterfaces.MassRemoveAsync(new ZabbixHostInterfaceMassRemoveRequest
        {
            HostIds = [10084, 10085],
            Interfaces = [new ZabbixHostInterfaceMassRemoveInterfaceRequest { IP = "10.0.0.9", Dns = "", Port = 10050 }],
        }, TestContext.Current.CancellationToken);

        Assert.Equal<ulong>([31, 40], [.. ids.Select(id => id.Value)]);
        JsonElement remove = api.ParamsOf("host.massremove").Single();
        Assert.Equal(["10084", "10085"], remove.GetProperty("hostids").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["10.0.0.9"], Texts(remove.GetProperty("interfaces"), "ip"));
        Assert.Empty(api.ParamsOf("hostinterface.massremove"));
    }

    [Fact]
    public async Task A_delete_is_sent_as_itself_where_the_server_has_it()
    {
        var api = new FakeZabbixApi().On("apiinfo.version", "\"7.4.16\"").On("hostinterface.delete", """{"interfaceids":["31"]}""");
        (ZabbixClient client, _) = Build(api);

        await client.HostInterfaces.DeleteAsync(31, TestContext.Current.CancellationToken);

        Assert.Equal(["apiinfo.version", "hostinterface.delete"], api.Calls.Select(c => c.Method.Name));
        Assert.Equal(["31"], api.ParamsOf("hostinterface.delete").Single().EnumerateArray().Select(e => e.GetString()));
    }
}
