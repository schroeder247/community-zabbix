// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>One shape for one idea across the generated commands: a name, a flag, a color and a web scenario are written the same way on every verb.</summary>
public sealed class ConsistentShapeTests
{
    [Theory]
    [InlineData("-DisplayName 'Web*'")]
    [InlineData("-VisibleName 'Web*'")]
    public async Task Get_takes_the_visible_name_by_the_name_New_and_Set_take_it_by(string parameter)
    {
        // Get- had -VisibleName where New- and Set- have -DisplayName; the record's own member stays as the alias.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost " + parameter + " -SortField DisplayName");

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("Web*", Text(sent.GetProperty("search").GetProperty("name")));
        Assert.Equal("name", Text(sent.GetProperty("sortfield")));
    }

    [Theory]
    [InlineData("Set-ZbxTrigger -Id 5 -ManualClose $true -Confirm:$false", "1")]
    [InlineData("Set-ZbxTrigger -Id 5 -ManualClose $false -Confirm:$false", "0")]
    [InlineData("Set-ZbxTrigger -Id 5 -ManualClose:$true -Confirm:$false", "1")]
    public async Task A_flag_on_Set_takes_a_Boolean_as_every_other_Set_flag_does(string command, string wire)
    {
        // -ManualClose was the one switch on a Set-, so -ManualClose $true gave $true to -Name.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trigger.update", """{"triggerids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("trigger.update"));
        Assert.Equal(wire, Text((sent.ValueKind == JsonValueKind.Array ? sent[0] : sent).GetProperty("manual_close")));
    }

    [Fact]
    public void No_Set_command_has_a_switch_for_a_field_and_no_New_command_a_Boolean()
    {
        // The one rule: a flag is a switch where the object is created and a Boolean where one that exists is changed.
        string[] exempt = ["Force", "PassThru", "WhatIf", "Confirm"];
        foreach (Type type in ModuleUnderTest.AllCmdlets)
        {
            CmdletAttribute cmdlet = (CmdletAttribute)Attribute.GetCustomAttribute(type, typeof(CmdletAttribute))!;
            if (ParameterShapeTests.RequestOf(type) is not { } request) continue;
            foreach (System.Reflection.PropertyInfo parameter in type.GetProperties())
            {
                if (!Attribute.IsDefined(parameter, typeof(ParameterAttribute), true) || exempt.Contains(parameter.Name)) continue;
                if (request.GetProperty(parameter.Name) is null) continue;
                if (cmdlet.VerbName == VerbsCommon.Set)
                    Assert.False(parameter.PropertyType == typeof(SwitchParameter), $"Set-{cmdlet.NounName} -{parameter.Name} is a switch");
                if (cmdlet.VerbName == VerbsCommon.New)
                    Assert.False((Nullable.GetUnderlyingType(parameter.PropertyType) ?? parameter.PropertyType) == typeof(bool), $"New-{cmdlet.NounName} -{parameter.Name} is a Boolean");
            }
        }
    }

    [Fact]
    public async Task A_Boolean_written_after_a_switch_is_refused_saying_so()
    {
        // The binder gives the stray $true to the first positional parameter, -Name, whose error named neither the switch nor the cause.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxHost -Force $true");

        string message = Assert.Single(run.Errors).ToString();
        Assert.Contains("is a Boolean", message, StringComparison.Ordinal);
        Assert.Contains("written after a switch", message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("host.delete"));
        Assert.Empty(server.ParamsOf("host.get"));
    }

    [Fact]
    public async Task New_takes_several_names_where_the_object_is_only_its_name()
    {
        // Remove-ZbxHostGroup -Name took several and New-ZbxHostGroup -Name one.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.create", parameters => JsonSerializer.Serialize(new { groupids = Enumerable.Range(11, parameters.ValueKind == JsonValueKind.Array ? parameters.GetArrayLength() : 1).Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)) }));
        server.On("hostgroup.get", """[{"groupid":"11","name":"Web"},{"groupid":"12","name":"Databases"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxHostGroup -Name Web, Databases -Confirm:$false | ForEach-Object Name");

        Assert.Empty(run.Errors);
        Assert.Equal(["Web", "Databases"], run.Output.Select(o => (string)o.BaseObject));
        string[] sent = [.. server.ParamsOf("hostgroup.create").SelectMany(p => p.ValueKind == JsonValueKind.Array ? p.EnumerateArray() : new[] { p }.AsEnumerable()).Select(p => p.GetProperty("name").GetString()!)];
        Assert.Equal(["Web", "Databases"], sent);
    }

    [Fact]
    public async Task A_color_name_inside_a_hashtable_built_record_becomes_its_hex_as_on_a_color_parameter()
    {
        // The name reached the server, which refused it: only a -...Color parameter converted it.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("graph.create", """{"graphids":["7"]}""").On("graph.get", """[{"graphid":"7","name":"CPU"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxGraph -Name CPU -GraphItem @{ itemid = 23; color = 'Red' }, @{ itemid = 24; color = '1a7c11' } -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("graph.create"));
        JsonElement items = (sent.ValueKind == JsonValueKind.Array ? sent[0] : sent).GetProperty("gitems");
        Assert.Equal(ZabbixNamedValues.MapColors["Red"], items[0].GetProperty("color").GetString());
        Assert.Equal("1a7c11", items[1].GetProperty("color").GetString(), ignoreCase: true);
    }

    [Fact]
    public async Task A_text_that_is_no_color_inside_a_hashtable_is_refused_before_the_server_sees_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxGraph -Name CPU -GraphItem @{ itemid = 23; color = 'Reddish' } -Confirm:$false");

        Assert.Contains("'Reddish' is not a color", Assert.Single(run.Errors).ToString(), StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("graph.create"));
    }

    [Fact]
    public async Task A_discovery_check_writes_its_flags_and_name_sources_typed()
    {
        // uniq and allow_redirect were numbers to look up, host_source and name_source codes.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$c = New-ZbxNetworkDiscoveryCheck Icmp -Unique -AllowRedirect:$false -HostSource Dns -NameSource IP; $c");

        Assert.Empty(run.Errors);
        using JsonDocument check = JsonDocument.Parse(ZabbixJsonShape.FromShell(new System.Collections.Hashtable { ["part"] = Assert.Single(run.Output) }).GetProperty("part").GetRawText());
        Assert.Equal("1", Text(check.RootElement.GetProperty("uniq")));
        Assert.Equal("0", Text(check.RootElement.GetProperty("allow_redirect")));
        Assert.Equal("1", Text(check.RootElement.GetProperty("host_source")));
        Assert.Equal("2", Text(check.RootElement.GetProperty("name_source")));
        Assert.Equal(typeof(SwitchParameter), typeof(Commands.NewZbxNetworkDiscoveryCheckCommand).GetProperty("Unique")!.PropertyType);
        Assert.Equal(typeof(ZabbixDiscoveredNameSource?), typeof(Commands.NewZbxNetworkDiscoveryCheckCommand).GetProperty("HostSource")!.PropertyType);
        Assert.Equal(typeof(bool?), typeof(ZabbixNetworkDiscoveryCheck).GetProperty("Unique")!.PropertyType);
        Assert.Equal(typeof(ZabbixDiscoveredNameSource?), typeof(ZabbixNetworkDiscoveryCheck).GetProperty("NameSource")!.PropertyType);
    }

    private static string? Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => string.Join(",", value.EnumerateArray().Select(Text)),
        JsonValueKind.String => value.GetString(),
        _ => value.GetRawText(),
    };
}
