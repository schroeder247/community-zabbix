// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// What a piped object selects, and what a command does with what the command line adds to it: a written selector beside a
/// piped selection, a record of another object, a name for an object no name identifies, an empty CSV cell, and the
/// commands that end or write nothing when what they were given selects nothing.
/// </summary>
public sealed class PipedSelectionTests
{
    [Fact]
    public async Task A_written_filter_beside_piped_ids_is_refused_and_nothing_is_read()
    {
        // The piped ids would select on their own and drop the filter without a word: piped on to Remove-, an object the
        // filter left out would be removed.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("101", "web-01"), ("102", "web-02")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'101', '102' | Get-ZbxHost -Filter @{ status = 1 }");

        Assert.StartsWith("ZabbixTargetConflict", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(run.Output);
        Assert.Empty(server.ParamsOf("host.get"));
    }

    [Fact]
    public async Task A_piped_typed_id_selects_by_id_on_its_own_objects_Get()
    {
        // What a record's HostId holds and what Remove-ZbxHost -PassThru writes: Get- takes it as it takes the number.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("101", "web-01")));
        server.On("host.delete", """{"hostids":["101"]}""");
        server.On("item.get", """[{"itemid":"501","key_":"agent.ping","name":"agent.ping","hostid":"101"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $h = Get-ZbxHost -Name web-01
            $h.HostId | Get-ZbxHost | ForEach-Object HostName
            [Community.Zabbix.ZabbixItemId]501, [Community.Zabbix.ZabbixItemId]502 | Get-ZbxItem | ForEach-Object Name
            Remove-ZbxHost -Name web-01 -PassThru -Confirm:$false | Get-ZbxHost | ForEach-Object HostName
            """);

        Assert.Empty(run.Errors);
        Assert.Equal(["web-01", "agent.ping", "web-01"], run.Output.Select(o => o.ToString()));
        Assert.Equal(["""["101"]""", """["101"]"""], server.ParamsOf("host.get").Where(request => request.TryGetProperty("hostids", out _)).Select(request => request.GetProperty("hostids").GetRawText()));
        Assert.Equal("""["501","502"]""", Assert.Single(server.ParamsOf("item.get")).GetProperty("itemids").GetRawText());
    }

    [Fact]
    public async Task A_piped_typed_id_of_another_object_goes_to_that_objects_filter_or_is_refused()
    {
        // An id is typed so that it is never read as another object's: a host's id piped to Get-ZbxItem reads the host's
        // items, as the host itself piped does, and an item's id piped to Get-ZbxHostGroup, which has no item filter, binds nothing.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", """[{"itemid":"501","key_":"agent.ping","name":"agent.ping","hostid":"101"}]""");
        server.On("hostgroup.get", """[{"groupid":"7","name":"Web servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[Community.Zabbix.ZabbixHostId]101 | Get-ZbxItem | ForEach-Object Name; [Community.Zabbix.ZabbixItemId]7 | Get-ZbxHostGroup");

        Assert.Equal(["agent.ping"], run.Output.Select(o => o.ToString()));
        JsonElement items = Assert.Single(server.ParamsOf("item.get"));
        Assert.Equal("""["101"]""", items.GetProperty("hostids").GetRawText());
        Assert.False(items.TryGetProperty("itemids", out _));
        System.Management.Automation.ErrorRecord refused = Assert.Single(run.Errors);
        Assert.StartsWith("InputObjectNotBound", refused.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("ZabbixItemId is not the id of a host group", refused.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("hostgroup.get"));
    }

    [Fact]
    public async Task First_counts_what_the_command_writes_across_every_piped_pattern()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("101", "web-01"), ("201", "db-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'web-0?', 'db-0?' | Get-ZbxHost -First 1 | ForEach-Object HostName");

        // -First is the engine's paging over everything the command writes: the second pattern sends no query.
        Assert.Empty(run.Errors);
        Assert.Equal(["web-01"], run.Output.Select(o => o.ToString()));
        Assert.Single(server.ParamsOf("host.get"));
    }

    [Fact]
    public async Task A_piped_discovery_rule_reads_its_prototypes_and_never_selects_by_its_own_ids()
    {
        // A discovery rule's id is its ItemId, which the binder would put in -Id (an item prototype's id) and its HostId in
        // -Host: the rule goes to -Discovery, the filter of its own object.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("itemprototype.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[Community.Zabbix.ZabbixDiscoveryRule]@{ ItemId = 500; HostId = 10084 } | Get-ZbxItemPrototype");

        Assert.Empty(run.Errors);
        JsonElement asked = Assert.Single(server.ParamsOf("itemprototype.get"));
        Assert.Equal("500", asked.GetProperty("discoveryids")[0].ToString());
        Assert.False(asked.TryGetProperty("itemids", out _));
        Assert.False(asked.TryGetProperty("hostids", out _));
    }

    [Fact]
    public async Task A_piped_item_s_template_item_id_is_not_taken_for_a_template_s_id()
    {
        // An item's TemplateId is the template item it came from: Get-ZbxTemplate reads the templates that hold the item.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("template.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[Community.Zabbix.ZabbixItem]@{ ItemId = 501; TemplateId = 201 } | Get-ZbxTemplate");

        Assert.Empty(run.Errors);
        JsonElement asked = Assert.Single(server.ParamsOf("template.get"));
        Assert.Equal("501", asked.GetProperty("itemids")[0].ToString());
        Assert.False(asked.TryGetProperty("templateids", out _));
    }

    [Fact]
    public async Task A_piped_name_is_refused_by_a_command_whose_object_no_name_identifies()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'High CPU' | Confirm-ZbxProblem -Confirm:$false");

        Assert.Contains("no name identifies a problem", Assert.Single(run.Errors).ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(server.Calls, call => call.Method is "problem.get" or "event.acknowledge");
    }

    [Fact]
    public async Task An_empty_csv_cell_of_a_reference_creates_the_row_without_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.create", """{"itemids":["700"]}""");
        server.On("item.get", """[{"itemid":"700","hostid":"10084","name":"Uptime","key_":"system.uptime"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ HostId = '10084'; Name = 'Uptime'; Key = 'system.uptime'; Type = 'Trapper'; ValueType = 'Unsigned'; InterfaceId = '' } | New-ZbxItem");

        Assert.Empty(run.Errors);
        JsonElement create = Assert.Single(server.ParamsOf("item.create"));
        JsonElement created = create.ValueKind == JsonValueKind.Array ? create[0] : create;
        Assert.False(created.TryGetProperty("interfaceid", out _));                      // not "0": a trapper item has no interface to name
    }

    [Fact]
    public async Task A_tag_written_as_the_shell_shows_one_is_one_tag()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.update", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHost -Id 10084 -Tag @{ Name = 'env'; Value = 'prod' }");

        Assert.Empty(run.Errors);
        JsonElement update = Assert.Single(server.ParamsOf("host.update"));
        JsonElement tags = (update.ValueKind == JsonValueKind.Array ? update[0] : update).GetProperty("tags");
        JsonElement tag = Assert.Single(tags.EnumerateArray());
        Assert.Equal(("env", "prod"), (tag.GetProperty("tag").GetString(), tag.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task An_export_whose_named_objects_are_not_found_writes_nothing_over_the_file()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        string path = Path.Combine(Path.GetTempPath(), $"zbx-export-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, "kept", TestContext.Current.CancellationToken);
        try
        {
            using Shell shell = Shell.Open();
            shell.Connect(server);

            Run run = shell.Invoke("Export-ZbxConfiguration -HostReference 'web-0l' -Path $path -Force", new Dictionary<string, object?> { ["path"] = path });

            Assert.NotEmpty(run.Errors);
            Assert.Equal("kept", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
            Assert.DoesNotContain(server.Calls, call => call.Method == "configuration.export");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_connect_that_fails_ends_the_command_so_a_script_s_catch_sees_it()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("try { Connect-ZbxServer -Uri 'http://127.0.0.1:1/' -ApiToken (ConvertTo-SecureString 't' -AsPlainText -Force) -TimeoutSec 5; 'went on' } catch { 'caught' }");

        Assert.Equal(["caught"], run.Output.Select(o => o.ToString()));
    }
}
