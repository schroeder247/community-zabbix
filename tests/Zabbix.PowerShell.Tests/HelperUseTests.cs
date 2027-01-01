// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// What the helpers' objects do where they are used: tags on every kind of object that has them, a tag filter and import
/// rules as the server gets them, a secret given as its macro, and session names across the kinds.
/// </summary>
public sealed class HelperUseTests
{
    /// <summary>Every object with tags: its noun, its API object and its id field.</summary>
    public static TheoryData<string, string, string> Tagged => new()
    {
        { "Host", "host", "hostid" }, { "Template", "template", "templateid" }, { "Item", "item", "itemid" }, { "Trigger", "trigger", "triggerid" },
        { "HttpTest", "httptest", "httptestid" }, { "Service", "service", "serviceid" }, { "ItemPrototype", "itemprototype", "itemid" },
        { "TriggerPrototype", "triggerprototype", "triggerid" }, { "HostPrototype", "hostprototype", "hostid" },
    };

    [Theory]
    [MemberData(nameof(Tagged))]
    public async Task A_tag_is_added_to_and_removed_from_each_piped_object_and_its_others_stay(string noun, string api, string id)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On(api + ".get", $$"""[{"{{id}}":"11","tags":[{"tag":"env","value":"prod"}]},{"{{id}}":"12","tags":[{"tag":"env","value":"test"},{"tag":"team","value":"db"}]}]""")
            .On(api + ".update", $$"""{"{{id}}s":["11","12"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run added = shell.Invoke($"Get-Zbx{noun} | Add-ZbxTag team web -Confirm:$false");
        Run removed = shell.Invoke($"Get-Zbx{noun} | Remove-ZbxTag env -Confirm:$false");

        Assert.Empty(added.Errors);
        Assert.Empty(removed.Errors);
        Assert.Equal(
            [
                """11 [{"tag":"env","value":"prod"},{"tag":"team","value":"web"}]""",
                """12 [{"tag":"env","value":"test"},{"tag":"team","value":"db"},{"tag":"team","value":"web"}]""",
                "11 []",
                """12 [{"tag":"team","value":"db"}]""",
            ],
            server.ParamsOf(api + ".update").SelectMany(sent => sent.ValueKind == JsonValueKind.Array ? sent.EnumerateArray().ToArray() : [sent])
                .Select(sent => sent.GetProperty(id).GetString() + " " + sent.GetProperty("tags").GetRawText()));
    }

    [Fact]
    public async Task Objects_of_several_kinds_are_tagged_in_one_pipeline_and_one_without_tags_is_its_own_error()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"11","tags":[]}]""").On("item.get", """[{"itemid":"21","tags":[]}]""").On("hostgroup.get", """[{"groupid":"31","name":"g"}]""")
            .On("host.update", """{"hostids":["11"]}""").On("item.update", """{"itemids":["21"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("@(Get-ZbxHost; Get-ZbxHostGroup; Get-ZbxItem) | Add-ZbxTag env prod -Confirm:$false");

        Assert.StartsWith("ZabbixNotTaggable", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Single(server.ParamsOf("host.update"));
        Assert.Single(server.ParamsOf("item.update"));
    }

    [Fact]
    public async Task A_tag_filter_goes_to_the_server_with_its_operator()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Tag (New-ZbxTagFilter env pro -Operator Like), (New-ZbxTagFilter old -Operator NotExists); Get-ZbxHost -Tag @{ env = 'prod' }; Get-ZbxHost -Tag env");

        Assert.Empty(run.Errors);
        Assert.Equal(
            ["""[{"tag":"env","operator":0,"value":"pro"},{"tag":"old","operator":5}]""", """[{"tag":"env","operator":1,"value":"prod"}]""", """[{"tag":"env","operator":4}]"""],
            server.ParamsOf("host.get").Select(sent => sent.GetProperty("tags").GetRawText()));
    }

    [Fact]
    public async Task Import_rules_name_only_the_kinds_given_and_an_impossible_one_is_refused()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("configuration.import", "true");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Import-ZbxConfiguration -Source '{\"zabbix_export\":{\"version\":\"7.0\"}}' -Format Json -Rules (New-ZbxImportRule -CreateMissing Hosts, Items -UpdateExisting Items) -Confirm:$false");
        Run refused = shell.Invoke("New-ZbxImportRule -DeleteMissing Hosts");

        Assert.Empty(run.Errors);
        Assert.Equal("""{"hosts":{"createMissing":true},"items":{"createMissing":true,"updateExisting":true}}""", Assert.Single(server.ParamsOf("configuration.import")).GetProperty("rules").GetRawText());
        Assert.StartsWith("ZabbixImportRuleNotSupported", Assert.Single(refused.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public void A_secret_of_a_part_is_the_macro_that_holds_it()
    {
        using Shell shell = Shell.Open();

        Run macro = shell.Invoke("(New-ZbxSnmpDetail -Version V2c -Community '{$SNMP_COMMUNITY}').Community");
        Run text = shell.Invoke("'public', 'SNMP_COMMUNITY' | ForEach-Object { New-ZbxSnmpDetail -Version V2c -Community $_ }");

        Assert.Empty(macro.Errors);
        Assert.Equal("{$SNMP_COMMUNITY}", Assert.Single(macro.Output).ToString());
        Assert.Empty(text.Output);
        Assert.Contains("user macro", text.Errors[0].Exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_agent_and_a_proxy_may_share_a_name_and_two_proxies_may_not()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveAgent web 127.0.0.1 -HostName web-01 -Port 0 -Confirm:$false; Start-ZbxPassiveProxy web 127.0.0.1 -Address 127.0.0.1 -Port 0 -Confirm:$false");
            Run second = shell.Invoke("Start-ZbxActiveProxy web zbx-proxy 127.0.0.1:1 -Confirm:$false");
            Run kinds = shell.Invoke("@(Get-ZbxSession web).Count; Get-ZbxSession web -Kind PassiveAgent | ForEach-Object { $_.GetType().Name }; Stop-ZbxSession web -Kind PassiveProxy -Confirm:$false; Get-ZbxSession | ForEach-Object { $_.GetType().Name }");

            Assert.Empty(started.Errors);
            Assert.StartsWith("ZabbixActiveProxyNameInUse", Assert.Single(second.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Empty(kinds.Errors);
            Assert.Equal(["2", "ZabbixAgentSession", "ZabbixAgentSession"], kinds.Output.Select(value => value.ToString()));
        }
        finally
        {
            shell.Invoke("Get-ZbxSession | Stop-ZbxSession -Confirm:$false");
        }
    }

    /// <summary>A helper call, and the wire form of the part it builds: the server refuses each without the fields filled in.</summary>
    public static TheoryData<string, string> Completed => new()
    {
        { "New-ZbxInterface", """{"type":1,"ip":"127.0.0.1","dns":"","port":"10050","useip":1,"main":1}""" },
        { "New-ZbxInterface Agent -IP 10.0.0.1", """{"type":1,"ip":"10.0.0.1","dns":"","port":"10050","useip":1,"main":1}""" },
        { "New-ZbxInterface Ipmi -Dns web -Main Secondary", """{"type":3,"ip":"","dns":"web","port":"623","useip":0,"main":0}""" },
        { "New-ZbxInterface Jmx -IP 10.0.0.1 -Dns web -Port 9999", """{"type":4,"ip":"10.0.0.1","dns":"web","port":"9999","useip":1,"main":1}""" },
        { "New-ZbxInterface Snmp -Dns web", """{"type":2,"ip":"","dns":"web","port":"161","useip":0,"main":1,"details":{"version":2,"community":"{$SNMP_COMMUNITY}"}}""" },
        { "New-ZbxInterface -InterfaceId 7 -Port 10060", """{"interfaceid":"7","port":"10060"}""" },
        { "New-ZbxPreprocessingStep JsonPath '$.a'", """{"type":12,"params":"$.a","error_handler":0}""" },
        { "New-ZbxPreprocessingStep JsonPath '$.a' -ErrorHandler SetValue -ErrorHandlerParameters 0", """{"type":12,"params":"$.a","error_handler":2,"error_handler_params":"0"}""" },
        { "New-ZbxPreprocessingStep ValidateNotSupported '-1'", """{"type":26,"params":"-1"}""" },
        { "New-ZbxActionMessage 'Down' 'It is down'", """{"subject":"Down","message":"It is down","default_msg":"0"}""" },
        { "New-ZbxActionMessage", "{}" },
        { "New-ZbxActionMessage -DefaultMessage", """{"default_msg":"1"}""" },
    };

    [Theory]
    [MemberData(nameof(Completed))]
    public void A_helper_fills_in_what_the_server_requires_and_changes_nothing_given(string script, string expected)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke(script);

        Assert.Empty(run.Errors);
        object part = Assert.Single(run.Output).BaseObject;
        JsonNode sent = JsonNode.Parse(JsonSerializer.Serialize(part, ZabbixJson.Options.GetTypeInfo(part.GetType())))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), sent), sent.ToJsonString());
    }

    [Fact]
    public async Task Web_scenario_steps_are_numbered_by_position_on_create_and_update_and_an_existing_step_keeps_its_own()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.get", """[{"httptestid":"5","name":"Shop"}]""").On("httptest.update", """{"httptestids":["5"]}""").On("httptest.create", """{"httptestids":["6"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run built = shell.Invoke("$steps = (New-ZbxHttpTestStep Home https://a), (New-ZbxHttpTestStep Cart https://a/cart); New-ZbxHttpTest -Name Shop -Host 1 -Step $steps -Confirm:$false; Set-ZbxHttpTest -Id 5 -Step $steps -Confirm:$false");
        Run mixed = shell.Invoke("Set-ZbxHttpTest -Id 5 -Step @{ httpstepid = 9; name = 'Home' }, @{ name = 'Cart'; url = 'https://a/cart' }, @{ StepNumber = 7; name = 'Pay'; url = 'https://a/pay' } -Confirm:$false");

        Assert.Empty(built.Errors);
        Assert.Empty(mixed.Errors);
        Assert.Equal(
            ["1,2", "1,2", ",2,7"],
            server.ParamsOf("httptest.create").Concat(server.ParamsOf("httptest.update"))
                .Select(sent => sent.ValueKind == JsonValueKind.Array ? sent[0] : sent)
                .Select(sent => string.Join(',', sent.GetProperty("steps").EnumerateArray().Select(step => step.TryGetProperty("no", out JsonElement no) ? no.GetRawText().Trim('"') : string.Empty))));
    }

    [Fact]
    public async Task A_dashboards_share_is_a_maps_too_with_the_user_and_the_group_it_names()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usergroup.get", """[{"usrgrpid":"8","name":"Operators"}]""").On("map.create", """{"sysmapids":["3"]}""").On("map.get", """[{"sysmapid":"3","name":"Office"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxMap -Name Office -Width 600 -Height 300 -UserGroup (Get-ZbxUserGroup | New-ZbxDashboardUserGroup -Permission Read) -User (New-ZbxDashboardUser 4 ReadWrite) -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("map.create"));
        if (sent.ValueKind == JsonValueKind.Array) sent = sent[0];
        Assert.Equal(("8", "4"), (sent.GetProperty("userGroups")[0].GetProperty("usrgrpid").GetString(), sent.GetProperty("users")[0].GetProperty("userid").GetString()));
    }

    /// <summary>A read object, and the helper that takes its id under another name or type.</summary>
    public static TheoryData<string, string, string, string> Referenced => new()
    {
        { "itemprototype.get", """[{"itemid":"21"},{"itemid":"22"}]""", "Get-ZbxItemPrototype | New-ZbxGraphItem -Color DD0000 | ForEach-Object { $_.ItemId.Value }", "21,22" },
        { "item.get", """[{"itemid":"21"},{"itemid":"22"}]""", "Get-ZbxItem | New-ZbxGraphItem -Color DD0000 | ForEach-Object { $_.ItemId.Value }", "21,22" },
        { "image.get", """[{"imageid":"5"},{"imageid":"6"}]""", "Get-ZbxImage | New-ZbxIconMapping -InventoryLink Os -Expression Linux | ForEach-Object { $_.IconId.Value }", "5,6" },
    };

    [Theory]
    [MemberData(nameof(Referenced))]
    public async Task A_read_object_gives_a_helper_its_id_whatever_the_part_calls_it(string method, string answer, string script, string expected)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On(method, answer);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.Empty(run.Errors);
        Assert.Equal(expected, string.Join(',', run.Output));
    }
}
