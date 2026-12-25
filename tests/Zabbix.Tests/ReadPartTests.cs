// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.Tests;

/// <summary>
/// The parts of an object as the server answers them: every field it sends is a member of the part's record, or stays in its
/// <see cref="IZabbixAdditionalFields"/>. The replies are what 7.0, 7.4 and 8.0 servers answered, shortened.
/// </summary>
public sealed class ReadPartTests
{
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, ZabbixJson.Options)!;

    [Fact]
    public void A_web_scenario_step_reads_its_lists_and_its_posts_as_text_or_as_form_fields()
    {
        ZabbixHttpTest scenario = Read<ZabbixHttpTest>("""
            {"httptestid":"2","name":"shop","headers":[{"name":"H","value":"1"}],"variables":[{"name":"{v}","value":"2"}],"steps":[
             {"httpstepid":"2","httptestid":"2","name":"form","no":"1","url":"http://x","posts":[{"name":"p","value":"2"}],"post_type":"1",
              "headers":[{"name":"A","value":"B"}],"variables":[{"name":"{z}","value":"1"}],"query_fields":[{"name":"q","value":"1"}]},
             {"httpstepid":"3","httptestid":"2","name":"raw","no":"2","url":"http://x","posts":"a=b","post_type":"0","headers":[],"variables":[],"query_fields":[]}]}
            """);

        Assert.Equal(("H", "1"), (scenario.Headers![0].Name, scenario.Headers[0].Value));
        Assert.Equal("{v}", scenario.Variables![0].Name);
        ZabbixHttpTestStep form = scenario.Steps![0], raw = scenario.Steps[1];
        Assert.Equal("p", form.Posts!.Value[0].GetProperty("name").GetString());
        Assert.Equal(("A", "{z}", "q"), (form.Headers![0].Name, form.Variables![0].Name, form.QueryFields![0].Name));
        Assert.Equal("a=b", raw.Posts!.Value.GetString());
    }

    [Fact]
    public void A_map_s_elements_say_what_they_represent_and_its_links_what_changes_them()
    {
        ZabbixMap map = Read<ZabbixMap>("""
            {"sysmapid":"3","selements":[{"selementid":"4","elementtype":"0","elements":[{"hostid":"10684"}],
             "urls":[{"sysmapelementurlid":"3","selementid":"4","name":"u","url":"http://u"}],"tags":[{"tag":"a","value":"b","operator":"1"}],"permission":2}],
             "links":[{"linkid":"2","selementid1":"4","selementid2":"5","linktriggers":[{"triggerid":"7","drawtype":"2","color":"DD0000"}],
             "thresholds":[{"threshold":"5","drawtype":"0","color":"00FF00"}],"highlights":[{"pattern":"x","sortorder":"1","drawtype":"0","color":"0000FF"}],"permission":3}]}
            """);

        ZabbixMapElement element = Assert.Single(map.Elements!);
        Assert.Equal(new ZabbixHostId(10684), Assert.Single(element.Elements!).HostId);
        Assert.Equal("http://u", Assert.Single(element.Urls!).Url);
        Assert.Equal(ZabbixTagOperator.Equal, Assert.Single(element.Tags!).Operator);
        Assert.Equal(ZabbixPermissionLevel.Read, element.Permission);
        ZabbixMapLink link = Assert.Single(map.Links!);
        Assert.Equal((new ZabbixTriggerId(7), ZabbixDrawType.BoldLine), (link.LinkTriggers![0].TriggerId!.Value, link.LinkTriggers[0].DrawType!.Value));
        Assert.Equal(("5", "x", ZabbixPermissionLevel.ReadWrite), (link.Thresholds![0].Threshold, link.Highlights![0].Pattern, link.Permission!.Value));
    }

    [Fact]
    public void A_discovery_override_reads_its_filter_and_its_operations()
    {
        ZabbixDiscoveryRuleOverride read = Read<ZabbixDiscoveryRuleOverride>("""
            {"name":"o","step":"1","stop":"0","filter":{"evaltype":"0","formula":"","eval_formula":"A","conditions":[{"macro":"{#TYPE}","operator":"8","value":"vsan|nfs","formulaid":"A"}]},
             "operations":[{"operationobject":"0","operator":"2","value":"Average","opdiscover":{"discover":"1"},"opperiod":{"delay":"1h"},"ophistory":{"history":"7d"},
             "optag":[{"tag":"a","value":"b"}],"optemplate":[{"templateid":"9"}],"opinventory":{"inventory_mode":"1"}}]}
            """);

        Assert.Equal("vsan|nfs", read.Filter!.Conditions![0].Value);
        ZabbixLowLevelDiscoveryReadOverrideOperation operation = Assert.Single(read.Operations!);
        Assert.Equal(ZabbixDiscoverMode.NoDiscover, operation.OperationDiscover!.Discover);
        Assert.Equal(("1h", "7d"), (operation.OperationPeriod!.Delay.ToString(), operation.OperationHistory!.History.ToString()));
        Assert.Equal(("a", new ZabbixTemplateId(9)), (operation.OperationTag![0].Tag, operation.OperationTemplate![0].TemplateId!.Value));
    }

    [Fact]
    public void A_trigger_s_function_has_its_name()
        => Assert.Equal("max", Read<ZabbixTrigger>("""{"triggerid":"1","functions":[{"functionid":"2","itemid":"3","triggerid":"1","parameter":"$,10m","function":"max"}]}""").Functions![0].Name);

    [Fact]
    public void What_a_select_adds_is_read_under_the_key_the_server_writes()
    {
        Assert.Equal("a", Read<ZabbixHostGroup>("""{"groupid":"1","groupDiscoveries":[{"name":"a","parent_group_prototypeid":"2"}]}""").GroupDiscoveries![0].Name);
        Assert.Equal("a", Read<ZabbixProxy>("""{"proxyid":"1","proxyGroup":{"proxy_groupid":"2","name":"a"}}""").ProxyGroup!.Name);
        Assert.Equal("a", Read<ZabbixUserGroup>("""{"usrgrpid":"1","proxy_groups":[{"proxy_groupid":"2","name":"a"}]}""").ProxyGroups![0].Name);
        ZabbixUserDirectoryProvisionGroup provisioned = Read<ZabbixUserDirectory>("""{"userdirectoryid":"1","provision_groups":[{"name":"a","roleid":"3","user_groups":[{"usrgrpid":"7"}]}]}""").ProvisionGroups![0];
        Assert.Equal(("a", new ZabbixUserGroupId(7)), (provisioned.Name, provisioned.UserGroups![0].UserGroupId!.Value));
    }

    [Fact]
    public void Every_record_of_a_reply_keeps_a_field_it_does_not_model()
    {
        Type[] records = [.. typeof(ZabbixHost).Assembly.GetExportedTypes().Where(type => type is { IsClass: true, IsAbstract: false, IsGenericType: false, Namespace: "Community.Zabbix" }
            && type.GetProperties().Any(property => property.IsDefined(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute), inherit: false))
            && ZabbixJson.Options.TryGetTypeInfo(type, out JsonTypeInfo? contract) && contract.Kind == JsonTypeInfoKind.Object)];

        string[] losing = [.. records.Where(type => (JsonSerializer.Deserialize("""{"of_a_newer_zabbix":"1"}""", type, ZabbixJson.Options) as IZabbixAdditionalFields)?.AdditionalFields?.ContainsKey("of_a_newer_zabbix") != true).Select(type => type.Name)];

        Assert.True(records.Length > 200, $"{records.Length} records");
        Assert.Empty(losing);
    }
}
