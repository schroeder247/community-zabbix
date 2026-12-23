// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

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
}
