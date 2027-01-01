// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// A hashtable given to <c>-AdditionalProperty</c>, <c>-Filter</c> or a record parameter is written in the words the
/// objects are read in: a key is a property name in any letter case (or the API's own name), a value of an enumeration
/// is its member name (or its number), and a key that names nothing is an error and never a value quietly left out.
/// </summary>
public sealed class PropertyNameKeysTests
{
    [Theory]
    [InlineData("-AdditionalProperty @{ Inventory = @{ Location = 'Riga'; SerialNoA = 'SN-1' } }")]
    [InlineData("-AdditionalProperty @{ inventory = @{ location = 'Riga'; serialno_a = 'SN-1' } }")]
    [InlineData("-AdditionalProperty @{ INVENTORY = @{ LOCATION = 'Riga'; serialNoA = 'SN-1' } }")]
    [InlineData("-Inventory @{ Location = 'Riga'; SerialNoA = 'SN-1' }")]
    [InlineData("-Inventory ([Community.Zabbix.Requests.ZabbixHostInventoryRequest]@{ Location = 'Riga'; SerialNoA = 'SN-1' })")]
    public async Task A_host_s_inventory_reaches_the_server_by_property_names_or_the_API_s_names(string inventory)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.create", """{"hostids":["10600"]}""");
        server.On("host.get", FakeZabbix.Hosts(("10600", "web-09")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxHost -Name web-09 -Group 2 " + inventory + " -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal("""{"location":"Riga","serialno_a":"SN-1"}""", Sorted(Assert.Single(server.ParamsOf("host.create")).GetProperty("inventory")));
    }

    [Theory]
    [InlineData("New-ZbxHost -Name web-09 -Group 2 -AdditionalProperty @{ Inventori = @{ Location = 'Riga' } } -Confirm:$false", "Inventori", "host.create")]
    [InlineData("New-ZbxHost -Name web-09 -Group 2 -AdditionalProperty @{ Inventory = @{ Locatoin = 'Riga' } } -Confirm:$false", "Locatoin", "host.create")]
    [InlineData("Set-ZbxHost -Id 10600 -Inventory @{ Lokation = 'Riga' } -Confirm:$false", "Lokation", "host.update")]
    public async Task A_key_written_as_a_property_name_that_is_none_is_an_error_and_nothing_is_sent(string command, string key, string method)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On(method, """{"hostids":["10600"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.Contains("'" + key + "'", error.ToString(), StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf(method));
    }

    [Fact]
    public async Task A_field_the_record_does_not_model_still_goes_out_under_the_API_s_own_name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.create", """{"groupids":["77"]}""");
        server.On("hostgroup.get", """[{"groupid":"77","name":"Cache servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxHostGroup -Name 'Cache servers' -AdditionalProperty @{ a_future_api_field = 1 } -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal(1, Assert.Single(server.ParamsOf("hostgroup.create")).GetProperty("a_future_api_field").GetInt32());
    }

    [Theory]
    [InlineData("@{ Filter = @{ Action = 'LoginSuccess' } }", """{"action":8}""")]
    [InlineData("@{ filter = @{ action = 8 } }", """{"action":8}""")]
    [InlineData("@{ Filter = @{ Action = 'LoginSuccess', 'Logout'; ResourceType = 'User' } }", """{"action":[8,4],"resourcetype":0}""")]
    [InlineData("@{ Action = 'LoginSuccess' }", """{"action":8}""")]
    [InlineData("@{ ACTION = 'loginsuccess'; UserName = 'Admin' }", """{"action":8,"username":"Admin"}""")]
    public async Task A_filter_takes_property_names_and_member_names_as_well_as_the_API_s_names_and_codes(string filter, string sent)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("auditlog.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxAuditLog -Filter " + filter);

        Assert.Empty(run.Errors);
        Assert.Equal(sent, Sorted(Assert.Single(server.ParamsOf("auditlog.get")).GetProperty("filter")));
    }

    [Theory]
    [InlineData("Get-ZbxAuditLog -Filter @{ Filter = @{ Action = 'Lgoin' } }", "Lgoin")]
    [InlineData("Get-ZbxAuditLog -Filter @{ Filter = @{ Acton = 'LoginSuccess' } }", "Acton")]
    public async Task A_filter_condition_that_names_no_property_or_no_member_is_an_error_and_nothing_is_asked(string command, string named)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("auditlog.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.Contains(named, error.ToString(), StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("auditlog.get"));
    }

    [Theory]
    [InlineData("Get-ZbxTrigger -Filter @{ Filter = @{ Description = 'disk' } }")]
    [InlineData("Get-ZbxTrigger -Filter @{ Description = 'disk' }")]
    [InlineData("Get-ZbxTrigger -Filter @{ filter = @{ comments = 'disk' } }")]
    public async Task A_filter_on_a_field_the_server_skips_is_refused_rather_than_answered_with_every_object(string command)
    {
        // trigger.get skips a filter on comments (a text column) without an error and returns every trigger.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trigger.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);
        Run searched = shell.Invoke("Get-ZbxTrigger -Description 'disk'");

        Assert.Contains("'comments'", Assert.Single(run.Errors).ToString(), StringComparison.Ordinal);
        Assert.Empty(searched.Errors);
        Assert.Equal("disk", Assert.Single(server.ParamsOf("trigger.get")).GetProperty("search").GetProperty("comments").GetString());
    }

    [Theory]
    [InlineData("'High, Disaster'")]
    [InlineData("'High', 'Disaster'")]
    [InlineData("48")]
    [InlineData("([Community.Zabbix.ZabbixSeverities]'High, Disaster')")]
    public async Task A_set_of_severities_in_a_hashtable_is_written_by_its_member_names(string severity)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("user.update", """{"userids":["7"]}""");
        server.On("user.get", """[{"userid":"7","username":"ops"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxUser -Id 7 -Media @{ MediaTypeId = 1; SendTo = 'ops@example.com'; Severity = " + severity + " } -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("user.update"));
        if (sent.ValueKind == JsonValueKind.Array) sent = Assert.Single(sent.EnumerateArray());
        Assert.Equal(48, Assert.Single(sent.GetProperty("medias").EnumerateArray()).GetProperty("severity").GetInt32());
    }

    [Fact]
    public async Task An_icon_map_s_inventory_field_and_every_month_are_named_and_Unique_is_a_switch()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            $mapping = [Community.Zabbix.Requests.ZabbixIconMapMappingRequest]@{ IconId = 2; Expression = 'server'; InventoryLink = 'Type' }
            [int]$mapping.InventoryLink
            [int][Community.Zabbix.ZabbixMonths]'All'
            [int][Community.Zabbix.ZabbixWeekdays]'All'
            [int][Community.Zabbix.ZabbixSeverities]'All'
            [int](New-ZbxMaintenanceTimePeriod -TimePeriodType Monthly -Every 1 -Month All).Month
            (Get-Command New-ZbxNetworkDiscoveryCheck).Parameters['Unique'].ParameterType.Name
            """);

        Assert.Empty(run.Errors);
        Assert.Equal(["1", "4095", "127", "63", "4095", "SwitchParameter"], run.Output.Select(o => o.ToString()));
    }

    private static string Sorted(JsonElement value)
        => "{" + string.Join(",", value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => "\"" + p.Name + "\":" + p.Value.GetRawText())) + "}";
}
