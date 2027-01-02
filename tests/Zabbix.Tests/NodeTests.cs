// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The nodes as ADR 0013 (section 4) shapes them: a host reached by id or by name is one node type with the same members, and
/// so is a host group; a host's items open by key, <c>host.Items.ByKey("system.uptime")</c>; a <c>Get…Async</c> throws when there's
/// nothing and its <c>Find…Async</c> returns <see langword="null"/>. And the client the container hands out is shared
/// (section 1): a caller's dispose leaves it running.
/// </summary>
public sealed class NodeTests
{
    private const string WebItems = """
        [
          {"itemid":"1","hostid":"10084","key_":"system.cpu.load[all,avg1]","value_type":"0","lastvalue":"0.42","lastclock":"1700000000","lastns":"0","hosts":[{"hostid":"10084","host":"web-01"}]},
          {"itemid":"2","hostid":"10084","key_":"agent.ping","value_type":"3","lastvalue":"1","lastclock":"1700000001","lastns":"0","hosts":[{"hostid":"10084","host":"web-01"}]}
        ]
        """;

    private static string WebItemsFor(System.Text.Json.JsonElement request)
    {
        if (!request.TryGetProperty("filter", out var filter)) return WebItems;
        string? key = filter.GetProperty("key_").GetString();
        using var data = System.Text.Json.JsonDocument.Parse(WebItems);
        return "[" + string.Join(",", data.RootElement.EnumerateArray().Where(row => row.GetProperty("key_").GetString() == key).Select(row => row.GetRawText())) + "]";
    }

    private sealed record Nodes(ZabbixClient Zabbix, FakeZabbixApi Api, ServiceProvider Provider) : IDisposable
    {
        public void Dispose() => Provider.Dispose();
    }

    private static Nodes Build(Func<FakeZabbixApi, FakeZabbixApi> script)
    {
        var services = new ServiceCollection();
        FakeZabbixApi fake = script(new FakeZabbixApi());
        services.AddSingleton(fake);
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(fake);
        ServiceProvider provider = services.BuildValidated();
        return new Nodes(provider.GetRequiredService<ZabbixClient>(), provider.GetRequiredService<FakeZabbixApi>(), provider);
    }

    [Fact]
    public async Task Direct_reads_keep_an_exact_numeric_name_distinct_from_a_typed_id()
    {
        using Nodes nodes = Build(api => api.On("host.get", """[{"hostid":"10084","host":"00042"}]"""));
        CancellationToken token = TestContext.Current.CancellationToken;
        ZabbixHostClient hosts = nodes.Zabbix.Hosts;

        Assert.Equal("00042", (await hosts.GetAsync(10084, token)).HostName);
        Assert.Equal(10084UL, (await hosts.GetByNameAsync("00042", token)).HostId);
        Assert.Single(await hosts.ListAsync(new() { Limit = 1 }, token));
        Assert.NotNull(await hosts.FindByNameAsync("00042", p => p.SelectTags = ZabbixOutput.Extend, token));
        Assert.NotNull(await hosts.FindAsync(10084, p => p.SelectItems = ZabbixOutput.Extend, token));

        var sent = nodes.Api.ParamsOf("host.get").ToArray();
        Assert.Equal(5, sent.Length);
        Assert.Equal("extend", sent[3].GetProperty("selectTags").GetString());
        Assert.Equal("00042", sent[3].GetProperty("filter").GetProperty("host").GetString());
        Assert.Equal("extend", sent[4].GetProperty("selectItems").GetString());
        Assert.Equal("10084", sent[4].GetProperty("hostids")[0].GetString());
        Assert.Equal("10084", sent[0].GetProperty("hostids")[0].ToString());
        Assert.Equal("00042", sent[1].GetProperty("filter").GetProperty("host").GetString());
        Assert.Equal("1", sent[2].GetProperty("limit").ToString());
    }

    [Fact]
    public async Task Direct_reads_distinguish_absence_from_an_invalid_name()
    {
        using Nodes nodes = Build(api => api.On("host.get", "[]").On("template.get", "[]"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentException>(() => nodes.Zabbix.Templates.GetByNameAsync(" ", token));
        Assert.Empty(nodes.Api.Calls);
        Assert.Null(await nodes.Zabbix.Hosts.FindAsync(42, token));
        Assert.Null(await nodes.Zabbix.Templates.FindByNameAsync("missing", token));
        ZabbixNotFoundException id = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => nodes.Zabbix.Hosts.GetAsync(42, token));
        ZabbixNotFoundException name = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => nodes.Zabbix.Templates.GetByNameAsync("missing", token));
        Assert.Equal(42UL, id.Id);
        Assert.Equal("missing", name.Name);
        Assert.Equal(4, nodes.Api.Calls.Count);
    }

    [Fact]
    public async Task Ambiguous_names_never_select_a_record_for_a_write()
    {
        using Nodes nodes = Build(api => api
            .On("host.get", """[{"hostid":"1","host":"web"},{"hostid":"2","host":"web"}]""")
            .On("proxy.get", """[{"proxyid":"1","name":"edge"},{"proxyid":"2","name":"edge"}]"""));
        CancellationToken token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidDataException>(() => nodes.Zabbix.Hosts.ByName("web").DeleteAsync(token));
        await Assert.ThrowsAsync<InvalidDataException>(() => nodes.Zabbix.Proxies.ByName("edge").DeleteAsync(token));
        Assert.Empty(nodes.Api.ParamsOf("host.delete"));
        Assert.Empty(nodes.Api.ParamsOf("proxy.delete"));
    }

    [Fact]
    public async Task An_item_opened_by_id_can_read_its_latest_value_without_a_host_lookup()
    {
        using Nodes nodes = Build(api => api.On("item.get", """[{"itemid":"2","hostid":"10084","key_":"agent.ping","value_type":"3","lastvalue":"1","lastclock":"1700000001","lastns":"0","hosts":[{"hostid":"10084","host":"web-01"}]}]"""));
        ZabbixItemResource item = nodes.Zabbix.Items.ById(2);
        ZabbixHostItemResource scoped = nodes.Zabbix.HostGroups.ByName("Linux").Hosts.ById(10084).Items.ByKey("agent.ping");
        Assert.Equal("agent.ping", scoped.Key.ToString());
        Assert.Empty(nodes.Api.Calls);

        ZabbixValue value = await item.GetLastAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("1", "web-01"), (value.Value, value.HostName));
        Assert.Equal("2", Assert.Single(nodes.Api.ParamsOf("item.get")).GetProperty("itemids")[0].ToString());
        Assert.Empty(nodes.Api.ParamsOf("host.get"));
    }

    [Fact]
    public void Every_resource_uses_named_methods_without_navigation_indexers()
    {
        Type[] clients = [.. typeof(ZabbixClient).GetProperties().Select(p => p.PropertyType).Where(t => t.Name.EndsWith("Client", StringComparison.Ordinal))];
        Assert.Equal(61, clients.Count(t => t.GetMethods().Any(m => m.Name == "ListAsync")));
        int ids = 0;
        int names = 0;
        foreach (Type type in clients.Append(typeof(ZabbixClient)).Append(typeof(ZabbixHostCollection)).Append(typeof(ZabbixItemCollection)))
            Assert.DoesNotContain(type.GetProperties(), p => p.GetIndexParameters().Length > 0);
        foreach (Type client in clients)
        {
            foreach (MethodInfo factory in client.GetMethods().Where(m => m.Name is "ByName" or "ById"))
            {
                Type key = Assert.Single(factory.GetParameters()).ParameterType;
                bool name = factory.Name == "ByName";
                if (name) names++;
                else ids++;
                Assert.True(factory.IsVirtual);
                Assert.True(name ? key == typeof(string) : IdTypes.IsId(key));
                MethodInfo get = Assert.IsType<MethodInfo>(client.GetMethod(name ? "GetByNameAsync" : "GetAsync", [key, typeof(CancellationToken)]), exactMatch: false);
                MethodInfo find = Assert.IsType<MethodInfo>(client.GetMethod(name ? "FindByNameAsync" : "FindAsync", [key, typeof(CancellationToken)]), exactMatch: false);
                Assert.Equal(find.ReturnType, get.ReturnType);
                Assert.True(get.IsVirtual && find.IsVirtual);
            }
        }
        Assert.Equal(51, ids);
        Assert.Equal(23, names);
    }

    // ----- one node type by id and by name -------------------------------------------------------------------------------

    [Fact]
    public void A_host_and_a_host_group_by_id_are_the_nodes_their_names_reach_with_the_same_members()
    {
        using Nodes nodes = Build(api => api);

        ZabbixHostResource byId = nodes.Zabbix.Hosts.ById(10084);
        ZabbixHostResource byName = nodes.Zabbix.Hosts.ByName("web-01");
        ZabbixHostGroupResource groupById = nodes.Zabbix.HostGroups.ById(5);
        ZabbixHostGroupResource groupByName = nodes.Zabbix.HostGroups.ByName("Linux servers");

        Assert.Equal(byName.GetType(), byId.GetType());
        Assert.Equal(groupByName.GetType(), groupById.GetType());
        Assert.Equal(typeof(ZabbixHostClient).GetMethod("ByName", [typeof(string)])!.ReturnType, typeof(ZabbixHostClient).GetMethod("ById", [typeof(ZabbixHostId)])!.ReturnType);
        Assert.Equal(typeof(ZabbixHostGroupClient).GetMethod("ByName", [typeof(string)])!.ReturnType, typeof(ZabbixHostGroupClient).GetMethod("ById", [typeof(ZabbixHostGroupId)])!.ReturnType);
        Assert.Equal((10084UL, (string?)null), (byId.Id, byId.HostName));
        Assert.Equal(((ulong?)null, "web-01"), (byName.Id, byName.HostName));
        Assert.Equal((5UL, (string?)null), (groupById.Id, groupById.Name));
        Assert.Empty(nodes.Api.Calls);                                                             // no call until asked
        string[] verbs = ["GetAsync", "FindAsync", "UpdateAsync", "DeleteAsync", "GetLastAsync", "FindLastAsync", "EnumerateHistoryAsync", "EnumerateItemsAsync", "EnumerateLastValuesAsync"];
        Assert.All(verbs, verb => Assert.NotEmpty(typeof(ZabbixHostResource).GetMember(verb, BindingFlags.Public | BindingFlags.Instance)));
        Assert.NotNull(typeof(ZabbixHostResource).GetProperty(nameof(ZabbixHostResource.Items)));
    }

    [Fact]
    public async Task A_host_s_read_takes_what_to_read_and_keeps_which_host()
    {
        using Nodes nodes = Build(api => api
            .On("hostgroup.get", """[{"groupid":"5","name":"Linux servers"}]""")
            .On("host.get", """[{"hostid":"10084","host":"web-01","tags":[{"tag":"env","value":"prod"}]}]"""));

        // A projection must make changing the scope impossible, even through future additions to the request.
        Assert.All(typeof(ZabbixHostReadOptions).GetProperties(), field =>
            Assert.True(field.Name is "Output" or "LimitSelects" || field.Name.StartsWith("Select", StringComparison.Ordinal)));
        ZabbixHost host = await nodes.Zabbix.HostGroups.ById(5).Hosts.ByName("web-01").GetAsync(
            get => get.SelectTags = ZabbixOutput.Extend,
            TestContext.Current.CancellationToken);

        Assert.Equal("env", Assert.Single(host.Tags!).Tag);
        System.Text.Json.JsonElement sent = Assert.Single(nodes.Api.ParamsOf("host.get"));
        Assert.Equal("\"extend\"", sent.GetProperty("selectTags").GetRawText());
        Assert.Equal("2", sent.GetProperty("limit").GetRawText());
        Assert.Equal("""["5"]""", sent.GetProperty("groupids").GetRawText());
        Assert.Contains("web-01", sent.GetProperty("filter").GetRawText(), StringComparison.Ordinal);
        Assert.False(sent.TryGetProperty("hostids", out _));
    }

    [Fact]
    public async Task Adding_tags_to_a_host_keeps_the_tags_it_has_and_sends_nothing_when_it_has_them()
    {
        using Nodes nodes = Build(api => api
            .On("host.get", """[{"hostid":"10084","tags":[{"tag":"env","value":"prod"}]}]""")
            .On("host.update", """{"hostids":["10084"]}"""));
        CancellationToken cancel = TestContext.Current.CancellationToken;
        var env = new ZabbixTagRequest { Tag = "env", Value = "prod" };

        await nodes.Zabbix.Hosts.ByName("web-01").AddTagsAsync([env], cancel);
        Assert.Empty(nodes.Api.ParamsOf("host.update"));

        await nodes.Zabbix.Hosts.ByName("web-01").AddTagsAsync([env, new ZabbixTagRequest { Tag = "role", Value = "web" }], cancel);
        Assert.Equal(
            """{"hostid":"10084","tags":[{"tag":"env","value":"prod"},{"tag":"role","value":"web"}]}""",
            Assert.Single(nodes.Api.ParamsOf("host.update")).GetRawText());
    }

    [Fact]
    public async Task A_host_by_id_reads_changes_and_deletes_by_its_id_without_a_lookup()
    {
        using Nodes nodes = Build(api => api
            .On("host.get", """[{"hostid":"10084","host":"web-01","name":"Web 01","status":"0"}]""")
            .On("host.update", """{"hostids":["10084"]}""")
            .On("host.delete", """{"hostids":["10084"]}""")
            .On("item.get", WebItemsFor));
        ZabbixHostResource host = nodes.Zabbix.Hosts.ById(10084);

        ZabbixHost read = await host.GetAsync(TestContext.Current.CancellationToken);
        await host.UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled, TestContext.Current.CancellationToken);
        double load = await host.GetLastAsync(ZabbixItemKeys.Cpu.Load(), TestContext.Current.CancellationToken);
        await host.DeleteAsync(TestContext.Current.CancellationToken);

        Assert.Equal("web-01", read.HostName);
        Assert.Equal(0.42, load);
        Assert.Equal("10084", Assert.Single(nodes.Api.ParamsOf("host.get")).GetProperty("hostids")[0].ToString());   // the read, and no other
        Assert.Equal("10084", Assert.Single(nodes.Api.ParamsOf("host.update")).GetProperty("hostid").ToString());
        Assert.Equal("10084", Assert.Single(nodes.Api.ParamsOf("host.delete"))[0].ToString());
        Assert.Equal("10084", Assert.Single(nodes.Api.ParamsOf("item.get")).GetProperty("filter").GetProperty("hostid").ToString());
    }

    [Fact]
    public async Task A_host_by_name_reads_its_id_first_to_change_or_delete_it()
    {
        using Nodes nodes = Build(api => api
            .On("host.get", """[{"hostid":"10084","host":"web-01"}]""")
            .On("host.update", """{"hostids":["10084"]}""")
            .On("host.delete", """{"hostids":["10084"]}"""));
        ZabbixHostResource host = nodes.Zabbix.Hosts.ByName("web-01");

        await host.UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled, TestContext.Current.CancellationToken);
        await host.DeleteAsync(TestContext.Current.CancellationToken);

        Assert.All(nodes.Api.ParamsOf("host.get"), sent => Assert.Equal("web-01", sent.GetProperty("filter").GetProperty("host").GetString()));
        Assert.Equal(2, nodes.Api.ParamsOf("host.get").Count());
        Assert.Equal("10084", Assert.Single(nodes.Api.ParamsOf("host.update")).GetProperty("hostid").ToString());
        Assert.Equal("10084", Assert.Single(nodes.Api.ParamsOf("host.delete"))[0].ToString());
    }

    [Fact]
    public async Task A_host_group_by_id_reaches_its_hosts_and_changes_and_deletes_by_its_id()
    {
        using Nodes nodes = Build(api => api
            .On("hostgroup.get", """[{"groupid":"5","name":"Linux servers"}]""")
            .On("host.get", """[{"hostid":"10084","host":"web-01"}]""")
            .On("hostgroup.update", """{"groupids":["5"]}""")
            .On("hostgroup.delete", """{"groupids":["5"]}"""));
        ZabbixHostGroupResource group = nodes.Zabbix.HostGroups.ById(5);

        List<ZabbixHostResource> hosts = await group.Hosts.ToListAsync(TestContext.Current.CancellationToken);
        await group.UpdateAsync(g => g.Name = "Linux", TestContext.Current.CancellationToken);
        await group.DeleteAsync(TestContext.Current.CancellationToken);

        Assert.Equal((10084UL, "web-01"), (Assert.Single(hosts).Id, hosts[0].HostName));
        Assert.Equal("5", Assert.Single(nodes.Api.ParamsOf("hostgroup.get")).GetProperty("groupids")[0].ToString());
        Assert.Equal("5", Assert.Single(nodes.Api.ParamsOf("host.get")).GetProperty("groupids")[0].ToString());
        Assert.Equal("5", Assert.Single(nodes.Api.ParamsOf("hostgroup.update")).GetProperty("groupid").ToString());
        Assert.Equal("5", Assert.Single(nodes.Api.ParamsOf("hostgroup.delete"))[0].ToString());
    }

    // ----- items by key ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_host_s_items_open_by_key_text_or_key_and_support_enumeration()
    {
        using Nodes nodes = Build(api => api.On("item.get", WebItemsFor));
        ZabbixHostResource host = nodes.Zabbix.Hosts.ByName("web-01");

        ZabbixHostItemResource byText = host.Items.ByKey("system.cpu.load[all,avg1]");
        ZabbixHostItemResource byKey = host.Items.ByKey(ZabbixItemKeys.Cpu.Load());
        Assert.Empty(nodes.Api.Calls);                                                             // no call until asked
        ZabbixValue value = await byText.GetLastAsync(TestContext.Current.CancellationToken);
        List<ZabbixHostItemResource> all = await host.Items.ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(byText.Key, byKey.Key);
        Assert.Same(host, byKey.Host);
        Assert.Equal("0.42", value.Value);
        Assert.Equal(["system.cpu.load[all,avg1]", "agent.ping"], all.Select(item => item.Key.ToString()));
        Assert.Equal("system.cpu.load[all,avg1]", nodes.Api.ParamsOf("item.get").First().GetProperty("filter").GetProperty("key_").GetString());
        Assert.Throws<FormatException>(() => host.Items.ByKey("not a key["));
    }

    [Fact]
    public async Task An_item_of_a_host_by_id_reads_by_the_host_s_id()
    {
        const string ping = """[{"itemid":"2","hostid":"10084","key_":"agent.ping","value_type":"3","lastvalue":"1","lastclock":"1700000001","lastns":"0","hosts":[{"hostid":"10084","host":"web-01"}]}]""";
        using Nodes nodes = Build(api => api.On("item.get", ping).On("host.get", "[]"));

        ZabbixValue value = await nodes.Zabbix.Hosts.ById(10084).Items.ByKey("agent.ping").GetLastAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("1", "web-01"), (value.Value, value.HostName));
        Assert.Equal("10084", Assert.Single(nodes.Api.ParamsOf("item.get")).GetProperty("filter").GetProperty("hostid").ToString());
    }

    // ----- Get throws, Find returns null ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_get_of_nothing_throws_not_found_and_its_find_returns_null()
    {
        using Nodes nodes = Build(api => api.On("host.get", "[]").On("hostgroup.get", "[]").On("item.get", "[]"));

        Assert.Null(await nodes.Zabbix.Hosts.ById(10084).FindAsync(TestContext.Current.CancellationToken));
        Assert.Null(await nodes.Zabbix.Hosts.ByName("nope").FindAsync(TestContext.Current.CancellationToken));
        Assert.Null(await nodes.Zabbix.HostGroups.ById(5).FindAsync(TestContext.Current.CancellationToken));
        Assert.Null(await nodes.Zabbix.Hosts.ByName("nope").Items.ByKey("agent.ping").FindAsync(TestContext.Current.CancellationToken));
        ZabbixNotFoundException byId = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => nodes.Zabbix.Hosts.ById(10084).GetAsync(TestContext.Current.CancellationToken));
        ZabbixNotFoundException byName = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => nodes.Zabbix.Hosts.ByName("nope").GetAsync(TestContext.Current.CancellationToken));
        ZabbixNotFoundException group = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => nodes.Zabbix.HostGroups.ById(5).GetAsync(TestContext.Current.CancellationToken));
        ZabbixNotFoundException item = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => nodes.Zabbix.Hosts.ById(10084).Items.ByKey("agent.ping").GetAsync(TestContext.Current.CancellationToken));
        ZabbixNotFoundException byIdItems = await Assert.ThrowsAsync<ZabbixNotFoundException>(async () => await nodes.Zabbix.Hosts.ById(10084).Items.ToListAsync(TestContext.Current.CancellationToken));

        Assert.Equal(("host", 10084UL, (string?)null), (byId.ObjectType, byId.Id, byId.Name));
        Assert.Equal(("host", (ulong?)null, "nope"), (byName.ObjectType, byName.Id, byName.Name));
        Assert.Equal(("hostgroup", 5UL), (group.ObjectType, group.Id));
        Assert.Equal(("host", 10084UL), (item.ObjectType, item.Id));                                  // the host, not the key, is what's absent
        Assert.Equal(("host", 10084UL), (byIdItems.ObjectType, byIdItems.Id));
        Assert.Contains("with the id 10084", byId.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_a_present_host_does_not_have_is_found_null_and_got_as_not_found()
    {
        using Nodes nodes = Build(api => api.On("host.get", """[{"hostid":"10084"}]""").On("item.get", "[]"));
        ZabbixHostItemResource absent = nodes.Zabbix.Hosts.ById(10084).Items.ByKey("no.such.key");

        Assert.Null(await absent.FindAsync(TestContext.Current.CancellationToken));
        ZabbixNotFoundException got = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => absent.GetAsync(TestContext.Current.CancellationToken));
        ZabbixNotFoundException last = await Assert.ThrowsAsync<ZabbixNotFoundException>(() => absent.GetLastAsync(TestContext.Current.CancellationToken));

        Assert.Equal(("item", "no.such.key"), (got.ObjectType, got.Name));
        Assert.Equal(("item", "no.such.key"), (last.ObjectType, last.Name));
        Assert.Contains("host with the id 10084", got.Message, StringComparison.Ordinal);
    }

    // ----- the generated user.login and user.logout ----------------------------------------------------------------------

    [Fact]
    public async Task User_login_and_logout_are_log_on_and_log_off_as_the_client_s_own_is()
    {
        using Nodes nodes = Build(api => api.On("user.logout", "true"));

        await nodes.Zabbix.Users.LogOffAsync(TestContext.Current.CancellationToken);

        Assert.Single(nodes.Api.ParamsOf("user.logout"));
        string[] names = [.. typeof(ZabbixUserClient).GetMethods().Concat(typeof(ZabbixClient).GetMethods()).Select(method => method.Name)];
        Assert.Contains(nameof(ZabbixUserClient.LogOnAsync), names);
        Assert.Contains(nameof(ZabbixUserClient.LogOffAsync), names);
        Assert.Contains(nameof(ZabbixClient.LogOffAsync), names);
        Assert.DoesNotContain(names, name => name is "LoginAsync" or "LogoutAsync" or "LogInAsync" or "LogOutAsync");
    }

    // ----- a shared client survives a caller's dispose -------------------------------------------------------------------

    [Fact]
    public async Task A_client_from_the_container_or_its_factory_survives_a_caller_s_dispose_and_the_container_releases_it()
    {
        using Nodes nodes = Build(api => api.On("host.get", "[]"));
        ZabbixClient injected = nodes.Zabbix;
        ZabbixClient created = nodes.Provider.GetRequiredService<IZabbixClientFactory>().CreateClient(Microsoft.Extensions.Options.Options.DefaultName);

#pragma warning disable CA1849 // both disposals are what this pins
        injected.Dispose();
#pragma warning restore CA1849
        await created.DisposeAsync();
        await injected.Hosts.ListAsync(TestContext.Current.CancellationToken);                      // still running
        Assert.Same(injected, created);
        Assert.Single(nodes.Api.ParamsOf("host.get"));

        await nodes.Provider.DisposeAsync();                                                       // the container releases it

        Assert.Throws<ObjectDisposedException>(() => injected.AllHosts);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => injected.GetApiVersionAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_named_client_from_the_factory_survives_a_caller_s_dispose()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient("prod").WithEndpoint("https://zabbix.example/").WithToken("token");
        using ServiceProvider provider = services.BuildValidated();
        ZabbixClient prod = provider.GetRequiredService<IZabbixClientFactory>().CreateClient("prod");

        using (prod)
        {
        }

        Assert.Equal("prod", prod.Name);
        Assert.NotNull(prod.AllHosts);
    }

    [Fact]
    public async Task A_client_the_caller_builds_or_constructs_is_disposed_by_the_caller()
    {
        ZabbixClient built = ZabbixClient.CreateBuilder().WithEndpoint("https://zabbix.example/").WithToken("token").Build();
        ZabbixClient constructed = new("https://zabbix.example/", "token");

#pragma warning disable CA1849 // both disposals are what this pins
        built.Dispose();
#pragma warning restore CA1849
        await constructed.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => built.AllHosts);
        Assert.Throws<ObjectDisposedException>(() => constructed.AllHosts);
    }
}
