// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// ADR 0018, section 5: templates, proxies, proxy groups and users open by name as hosts and host groups do. The indexer
/// makes no call; the node reads by name on its first read, and its update and delete read the id first. A read template
/// or host group links through the request's constructor that takes it.
/// </summary>
public sealed class NamedNodeTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Api(ZabbixClient Zabbix, FakeZabbixApi Script, ServiceProvider Provider) : IDisposable
    {
        public void Dispose() => Provider.Dispose();
    }

    private static Api Build(Func<FakeZabbixApi, FakeZabbixApi> script)
    {
        var services = new ServiceCollection();
        FakeZabbixApi fake = script(new FakeZabbixApi());
        services.AddSingleton(fake);
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(fake);
        ServiceProvider provider = services.BuildValidated();
        return new Api(provider.GetRequiredService<ZabbixClient>(), provider.GetRequiredService<FakeZabbixApi>(), provider);
    }

    [Fact]
    public void A_template_by_name_sends_nothing_and_has_a_name_and_no_id()
    {
        using Api api = Build(script => script);

        ZabbixUpdatableObjectNode<ZabbixTemplate, ZabbixTemplateId, ZabbixTemplateUpdateRequest> node = api.Zabbix.Templates["Linux by Zabbix agent"];

        Assert.Equal("Linux by Zabbix agent", node.Name);
        Assert.Null(node.Id);
        Assert.Empty(api.Script.Calls);
    }

    [Fact]
    public void A_node_by_id_has_its_id_and_no_name()
    {
        using Api api = Build(script => script);

        ZabbixUpdatableObjectNode<ZabbixTemplate, ZabbixTemplateId, ZabbixTemplateUpdateRequest> node = api.Zabbix.Templates[10001];

        Assert.Equal(10001UL, node.Id);
        Assert.Null(node.Name);
    }

    [Fact]
    public async Task A_template_s_first_read_is_one_get_filtered_by_its_technical_name()
    {
        using Api api = Build(script => script.On("template.get", """[{"templateid":"10001","host":"Linux by Zabbix agent"}]"""));

        ZabbixTemplate template = await api.Zabbix.Templates["Linux by Zabbix agent"].GetAsync(Cancel);

        Assert.Equal(10001UL, template.TemplateId);
        Assert.Equal("""{"host":"Linux by Zabbix agent"}""", Assert.Single(api.Script.ParamsOf("template.get")).GetProperty("filter").GetRawText());
    }

    [Fact]
    public async Task Proxies_proxy_groups_and_users_read_by_the_field_that_names_them()
    {
        using Api api = Build(script => script
            .On("proxy.get", """[{"proxyid":"3","name":"edge"}]""")
            .On("proxygroup.get", """[{"proxy_groupid":"4","name":"site-a"}]""")
            .On("user.get", """[{"userid":"1","username":"Admin"}]"""));

        Assert.Equal(3UL, (await api.Zabbix.Proxies["edge"].GetAsync(Cancel)).ProxyId);
        Assert.Equal(4UL, (await api.Zabbix.ProxyGroups["site-a"].GetAsync(Cancel)).ProxyGroupId);
        Assert.Equal(1UL, (await api.Zabbix.Users["Admin"].GetAsync(Cancel)).UserId);

        Assert.Equal("""{"name":"edge"}""", Assert.Single(api.Script.ParamsOf("proxy.get")).GetProperty("filter").GetRawText());
        Assert.Equal("""{"name":"site-a"}""", Assert.Single(api.Script.ParamsOf("proxygroup.get")).GetProperty("filter").GetRawText());
        Assert.Equal("""{"username":"Admin"}""", Assert.Single(api.Script.ParamsOf("user.get")).GetProperty("filter").GetRawText());
    }

    [Fact]
    public async Task A_missing_name_throws_on_the_first_read_and_does_not_exist()
    {
        using Api api = Build(script => script.On("template.get", "[]"));

        ZabbixNotFoundException missing = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => api.Zabbix.Templates["none"].GetAsync(Cancel));
        Assert.Equal("template", missing.ObjectType);
        Assert.Equal("none", missing.Name);
        Assert.False(await api.Zabbix.Templates["none"].ExistsAsync(Cancel));
        Assert.Null(await api.Zabbix.Templates["none"].FindAsync(Cancel));
    }

    [Fact]
    public async Task A_node_by_name_reads_the_id_then_updates_and_deletes_by_it()
    {
        using Api api = Build(script => script
            .On("template.get", """[{"templateid":"10001","host":"Linux by Zabbix agent"}]""")
            .On("template.update", """{"templateids":["10001"]}""")
            .On("template.delete", """{"templateids":["10001"]}"""));

        await api.Zabbix.Templates["Linux by Zabbix agent"].UpdateAsync(t => t.Description = "linked", Cancel);
        await api.Zabbix.Templates["Linux by Zabbix agent"].DeleteAsync(Cancel);

        Assert.Equal(2, api.Script.ParamsOf("template.get").Count());
        Assert.Equal("""{"templateid":"10001","description":"linked"}""", Assert.Single(api.Script.ParamsOf("template.update")).GetRawText());
        Assert.Equal("""["10001"]""", Assert.Single(api.Script.ParamsOf("template.delete")).GetRawText());
    }

    [Fact]
    public async Task A_node_by_a_missing_name_changes_nothing()
    {
        using Api api = Build(script => script.On("user.get", "[]"));

        await Assert.ThrowsAsync<ZabbixNotFoundException>(() => api.Zabbix.Users["nobody"].DeleteAsync(Cancel));
        await Assert.ThrowsAsync<ZabbixNotFoundException>(() => api.Zabbix.Users["nobody"].UpdateAsync(u => u.FirstName = "x", Cancel));

        Assert.Empty(api.Script.ParamsOf("user.delete"));
        Assert.Empty(api.Script.ParamsOf("user.update"));
    }

    [Fact]
    public void An_empty_name_is_refused()
    {
        using Api api = Build(script => script);

        Assert.Throws<ArgumentException>(() => api.Zabbix.Templates[" "]);
        Assert.Throws<ArgumentNullException>(() => api.Zabbix.Users[null!]);
    }

    [Fact]
    public void A_read_template_and_host_group_link_through_the_request_s_constructor()
    {
        var host = new ZabbixHostCreateRequest("web-01", [new(new ZabbixHostGroup { GroupId = 2 })]) { Templates = [new(new ZabbixTemplate { TemplateId = 10001 })] };

        Assert.Equal(2UL, Assert.Single(host.Groups).GroupId);
        Assert.Equal(10001UL, Assert.Single(host.Templates!).TemplateId);
    }

    [Fact]
    public void A_record_read_without_its_id_cannot_link()
    {
        ArgumentException template = Assert.Throws<ArgumentException>(() => new ZabbixHostTemplateRequest(new ZabbixTemplate { HostName = "t" }));
        ArgumentException group = Assert.Throws<ArgumentException>(() => new ZabbixHostGroupRequest(new ZabbixHostGroup { Name = "g" }));

        Assert.Equal("template", template.ParamName);
        Assert.Equal("group", group.ParamName);
        Assert.Throws<ArgumentNullException>(() => new ZabbixHostTemplateRequest((ZabbixTemplate)null!));
    }
}
