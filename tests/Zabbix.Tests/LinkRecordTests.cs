// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// A read record links where its id would go (ADR 0018, section 5): every link request whose one field is the linked
/// object's id takes the record too, so a caller writes <c>[new(group)]</c> and never <c>GroupId!.Value</c>; and an item is
/// created under a host node by its name, the host's id read once.
/// </summary>
public sealed class LinkRecordTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // Each request whose one field is a required id, and the record its constructor takes. The generator picks the record by
    // the id's wire name; these rows hold the choice where two records share one (groupid, triggerid).
    public static TheoryData<Type, Type> Links() => new()
    {
        { typeof(ZabbixHostGroupRequest), typeof(ZabbixHostGroup) },
        { typeof(ZabbixHostTemplateRequest), typeof(ZabbixTemplate) },
        { typeof(ZabbixMaintenanceGroupRequest), typeof(ZabbixHostGroup) },
        { typeof(ZabbixMaintenanceHostRequest), typeof(ZabbixHost) },
        { typeof(ZabbixMaintenanceTriggerRequest), typeof(ZabbixTrigger) },
        { typeof(ZabbixTemplateGroupRequest), typeof(ZabbixTemplateGroup) },
        { typeof(ZabbixTemplateMassAddGroupRequest), typeof(ZabbixTemplateGroup) },
        { typeof(ZabbixHostMassAddGroupRequest), typeof(ZabbixHostGroup) },
        { typeof(ZabbixHostPrototypeGroupLinkRequest), typeof(ZabbixHostGroup) },
        { typeof(ZabbixUserGroupRequest), typeof(ZabbixUserGroup) },
        { typeof(ZabbixUserGroupUserRequest), typeof(ZabbixUser) },
        { typeof(ZabbixUserGroupProxyGroupRequest), typeof(ZabbixProxyGroup) },
        { typeof(ZabbixProxyHostRequest), typeof(ZabbixHost) },
        { typeof(ZabbixTriggerDependencyRequest), typeof(ZabbixTrigger) },
        { typeof(ZabbixServiceParentRequest), typeof(ZabbixService) },
        { typeof(ZabbixActionOperationCommandRequest), typeof(ZabbixScript) },
    };

    [Theory]
    [MemberData(nameof(Links))]
    public void A_link_request_takes_the_record_it_links(Type request, Type record)
        => Assert.NotNull(request.GetConstructor([record]));

    [Fact]
    public void Every_link_request_whose_one_field_is_an_id_takes_a_record()
    {
        List<string> without = [];
        int links = 0;
        foreach (Type request in typeof(ZabbixHostGroupRequest).Assembly.GetExportedTypes()
            .Where(type => type.Namespace == "Community.Zabbix.Requests" && type.GetConstructors().Any(constructor => constructor.GetParameters() is [{ ParameterType: var id }] && IdTypes.IsId(id))))
        {
            PropertyInfo[] members = request.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.Name != "EqualityContract").ToArray();
            if (members is not [{ PropertyType: var id }] || !IdTypes.IsId(id)) continue;
            links++;
            if (!request.GetConstructors().Any(constructor => constructor.GetParameters() is [{ ParameterType: { IsClass: true } taken }] && taken.Namespace == "Community.Zabbix"))
                without.Add(request.Name);
        }

        Assert.Empty(without);
        Assert.InRange(links, 60, int.MaxValue);
    }

    [Fact]
    public void A_maintenance_links_a_read_group_and_refuses_one_read_without_its_id()
    {
        var maintenance = new ZabbixMaintenanceCreateRequest("Patch night", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(6), [])
        {
            Groups = [new(new ZabbixHostGroup { GroupId = 4 })],
            Hosts = [new(new ZabbixHost { HostId = 10084 })],
        };

        Assert.Equal(4UL, Assert.Single(maintenance.Groups!).GroupId);
        Assert.Equal(10084UL, Assert.Single(maintenance.Hosts!).HostId);
        Assert.Equal("group", Assert.Throws<ArgumentException>(() => new ZabbixMaintenanceGroupRequest(new ZabbixHostGroup { Name = "Web" })).ParamName);
        Assert.Throws<ArgumentNullException>(() => new ZabbixMaintenanceHostRequest((ZabbixHost)null!));
    }

    private sealed record Api(ZabbixClient Zabbix, FakeZabbixApi Script, ServiceProvider Provider) : IDisposable
    {
        public void Dispose() => Provider.Dispose();
    }

    private static Api Build(Func<FakeZabbixApi, FakeZabbixApi> script)
    {
        var services = new ServiceCollection();
        FakeZabbixApi fake = script(new FakeZabbixApi());
        services.AddZabbixClient().UseFakeApi(fake);
        ServiceProvider provider = services.BuildValidated();
        return new Api(provider.GetRequiredService<ZabbixClient>(), fake, provider);
    }

    [Fact]
    public async Task An_item_created_under_a_host_by_name_reads_the_host_once_and_creates_with_its_id()
    {
        using Api api = Build(script => script
            .On("host.get", """[{"hostid":"10084","host":"web-01"}]""")
            .On("item.create", """{"itemids":["4711"]}"""));

        var created = await api.Zabbix.Hosts.ByName("web-01").Items.CreateAsync(new ZabbixItemKey<double>("app.orders.rate"), ZabbixItemType.Trapper, Cancel);

        Assert.Equal(4711UL, created);
        Assert.Equal(["host.get", "item.create"], api.Script.Calls.Select(call => call.Method.Name));
        Assert.Equal("web-01", Assert.Single(api.Script.ParamsOf("host.get")).GetProperty("filter").GetProperty("host")[0].GetString());
        System.Text.Json.JsonElement item = Assert.Single(api.Script.ParamsOf("item.create"));
        Assert.Equal("10084", item.GetProperty("hostid").ToString());
        Assert.Equal("app.orders.rate", item.GetProperty("key_").GetString());
    }

    [Fact]
    public async Task An_item_under_a_missing_host_throws_not_found_and_creates_nothing()
    {
        using Api api = Build(script => script.On("host.get", "[]"));

        await Assert.ThrowsAsync<ZabbixNotFoundException>(() => api.Zabbix.Hosts.ByName("gone").Items.CreateAsync(new ZabbixItemKey<double>("app.orders.rate"), ZabbixItemType.Trapper, i => i.Name = "Rate", Cancel));

        Assert.DoesNotContain(api.Script.Calls, call => call.Method.Name == "item.create");
    }
}
