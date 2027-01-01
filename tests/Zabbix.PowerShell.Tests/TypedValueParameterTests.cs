// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The parameters that take one of Zabbix's grammars as text: <c>-Delay</c> an update interval, <c>-History</c>,
/// <c>-Trends</c> and <c>-Timeout</c> a length, <c>-TrapperHosts</c> the allowed hosts, <c>-InterfacePort</c> a port. A
/// script writes the text as Zabbix does, unquoted too, and the server gets it as written; a time span, a typed value or a
/// list becomes the text Zabbix writes; text outside the grammar is a binding error that names the parameter, before any
/// call. The sort, given as <c>-SortField</c> and <c>-SortOrder</c>, is one direction per field on the wire.
/// </summary>
public sealed class TypedValueParameterTests
{
    [Fact]
    public async Task New_ZbxItem_sends_the_interval_the_lengths_and_the_allowed_hosts_as_written()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.create", """{"itemids":["55"]}""");
        server.On("item.get", """[{"itemid":"55","hostid":"10084","name":"Trap","key_":"trap.key"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxItem -HostId 10084 -Name 'Trap' -Type Trapper -Key 'trap.key' -ValueType Unsigned -Delay '1m;10s/1-5,09:00-18:00' -History '{$HISTORY}' -Trends 0 -Timeout '' -TrapperHosts '10.0.0.0/8, ::1,{HOST.CONN}' -Force");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("item.create"));
        Assert.Equal("1m;10s/1-5,09:00-18:00", request.GetProperty("delay").GetString());
        Assert.Equal("{$HISTORY}", request.GetProperty("history").GetString());
        Assert.Equal("0", request.GetProperty("trends").GetString());
        Assert.Equal(string.Empty, request.GetProperty("timeout").GetString());
        Assert.Equal("10.0.0.0/8,::1,{HOST.CONN}", request.GetProperty("trapper_hosts").GetString());
    }

    [Fact]
    public async Task An_unquoted_length_reaches_the_wire_as_it_was_typed()
    {
        // In argument mode PowerShell reads 90d as the decimal 90, 1y as an sbyte and 30s as a short; a string parameter
        // binds the text the script was written in, so the server gets 90 days, not 90 seconds.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.create", """{"itemids":["55"]}""");
        server.On("item.get", """[{"itemid":"55","hostid":"10084","name":"Trap","key_":"trap.key"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxItem -HostId 10084 -Name 'Trap' -Type Trapper -Key 'trap.key' -ValueType Unsigned -History 90d -Trends 1y -Timeout 30s -Force");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("item.create"));
        Assert.Equal("90d", request.GetProperty("history").GetString());
        Assert.Equal("1y", request.GetProperty("trends").GetString());
        Assert.Equal("30s", request.GetProperty("timeout").GetString());
    }

    [Theory]
    [InlineData("-History (New-TimeSpan -Days 90)", "history", "90d")]
    [InlineData("-Delay ([timespan]::FromMinutes(5))", "delay", "5m")]
    [InlineData("-Delay ([Community.Zabbix.ZabbixInterval]::Parse('1m;wd1-5h9'))", "delay", "1m;wd1-5h9")]
    [InlineData("-Delay 60", "delay", "60")]
    [InlineData("-TrapperHosts '10.0.0.0/8','::1'", "trapper_hosts", "10.0.0.0/8,::1")]
    [InlineData("-TrapperHosts ([ipaddress]'192.0.2.1'), ([System.Net.IPNetwork]::Parse('10.0.0.0/8')), 'monitor.example'", "trapper_hosts", "192.0.2.1,10.0.0.0/8,monitor.example")]
    public async Task A_time_span_a_typed_value_or_a_list_is_sent_as_the_text_Zabbix_writes(string parameter, string field, string wire)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.create", """{"itemids":["55"]}""");
        server.On("item.get", """[{"itemid":"55","hostid":"10084","name":"Trap","key_":"trap.key"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke($"New-ZbxItem -HostId 10084 -Name 'Trap' -Type Trapper -Key 'trap.key' -ValueType Unsigned {parameter} -Force");

        Assert.Empty(run.Errors);
        Assert.Equal(wire, Assert.Single(server.ParamsOf("item.create")).GetProperty(field).GetString());
    }

    [Theory]
    [InlineData("New-ZbxItem -HostId 10084 -Name 'Trap' -Type Trapper -Key 'trap.key' -ValueType Unsigned -Delay '5 minutes' -Force", "Delay", "isn't an interval Zabbix takes")]
    [InlineData("New-ZbxItem -HostId 10084 -Name 'Trap' -Type Trapper -Key 'trap.key' -ValueType Unsigned -History '90 days' -Force", "History", "isn't a length of time Zabbix takes")]
    [InlineData("New-ZbxItem -HostId 10084 -Name 'Trap' -Type Trapper -Key 'trap.key' -ValueType Unsigned -TrapperHosts '10.0.0.0/33' -Force", "TrapperHosts", "isn't an allowed host Zabbix takes")]
    [InlineData("Set-ZbxItem -Id 55 -Key 'trap.key[' -Force", "Key", "The text is not a Zabbix item key")]
    [InlineData("New-ZbxHost -Host web-01 -Group 7 -InterfacePort 'http' -Confirm:$false", "InterfacePort", "isn't a port Zabbix takes")]
    [InlineData("Set-ZbxHousekeeping -HousekeepingHistory '90 days' -Force", "HousekeepingHistory", "isn't a length of time Zabbix takes")]
    [InlineData("Set-ZbxHttpTest -Id 5 -Delay 'often' -Force", "Delay", "isn't a length of time Zabbix takes")]
    [InlineData("New-ZbxHttpTestStep -Name 'Home' -Url 'https://web-01.example/' -Timeout 'soon'", "Timeout", "isn't a length of time Zabbix takes")]
    public async Task Text_outside_the_grammar_fails_at_binding_naming_the_parameter_before_any_call(string script, string parameter, string message)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        int connected = server.Calls.Count;

        Run run = shell.Invoke(script);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ParameterArgumentTransformationError,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal(parameter, Assert.IsAssignableFrom<ParameterBindingException>(error.Exception).ParameterName);
        Assert.Contains(message, error.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(run.Output);
        Assert.Equal(connected, server.Calls.Count);
    }

    [Fact]
    public async Task A_time_span_that_is_not_whole_seconds_fails_at_binding_before_any_call()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        int connected = server.Calls.Count;

        Run run = shell.Invoke("New-ZbxItem -HostId 10084 -Name 'Trap' -Type Trapper -Key 'trap.key' -ValueType Unsigned -Delay ([timespan]::FromMilliseconds(1500)) -Force");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ParameterArgumentTransformationError,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal("Delay", Assert.IsAssignableFrom<ParameterBindingException>(error.Exception).ParameterName);
        Assert.Contains("whole seconds", error.Exception.Message, StringComparison.Ordinal);
        Assert.Equal(connected, server.Calls.Count);
    }

    [Fact]
    public async Task New_ZbxHost_InterfacePort_takes_a_macro()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.create", """{"hostids":["10084"]}""");
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxHost -Host web-01 -Group @('7') -InterfaceType Agent -InterfaceIP '127.0.0.1' -InterfacePort '{$AGENT_PORT}' -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement iface = Assert.Single(Assert.Single(server.ParamsOf("host.create")).GetProperty("interfaces").EnumerateArray());
        Assert.Equal("{$AGENT_PORT}", iface.GetProperty("port").GetString());
    }

    [Fact]
    public async Task A_SortOrder_shorter_than_SortField_sends_the_rest_ascending()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -SortField VisibleName, HostId -SortOrder Descending");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("""["name","hostid"]""", request.GetProperty("sortfield").GetRawText());
        Assert.Equal("""["DESC","ASC"]""", request.GetProperty("sortorder").GetRawText());
    }
}
