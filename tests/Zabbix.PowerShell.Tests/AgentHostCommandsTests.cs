// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;
using Community.Zabbix.PowerShell.Commands;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The per-session agent-host bookkeeping: <c>Initialize-/Publish-/Get-/Unpublish-ZbxAgentHost</c>
/// and <c>Export-ZbxAgentHost</c>, a running agent session's own host record, never a process-wide static.
/// </summary>
public sealed class AgentHostCommandsTests
{
    private const string CreatedHost = """{"hostids":["100"]}""";
    private const string CreatedGroup = """{"groupids":["50"]}""";
    private static string FullHost(string hostId, params (string ItemId, string Key)[] items)
    {
        string itemsJson = string.Join(',', items.Select(i => $$"""{"itemid":"{{i.ItemId}}","key_":"{{i.Key}}","hostid":"{{hostId}}"}"""));
        return $$"""[{"hostid":"{{hostId}}","host":"web-01","name":"web-01","items":[{{itemsJson}}],"interfaces":[{"interfaceid":"10","hostid":"{{hostId}}","type":1}]}]""";
    }

    private static int ScriptItemCreate(FakeZabbix server, string startId)
    {
        int next = int.Parse(startId, System.Globalization.CultureInfo.InvariantCulture);
        // One id per item asked for, as item.create answers a batch.
        server.On("item.create", parameters => $$"""{"itemids":[{{string.Join(',', Enumerable.Range(0, parameters.ValueKind == JsonValueKind.Array ? parameters.GetArrayLength() : 1).Select(_ => $"\"{next++}\""))}}]}""");
        return next;
    }

    // The items item.create was asked for: a call names its items in one array.
    private static JsonElement[] CreatedItems(FakeZabbix server) => [.. server.ParamsOf("item.create").SelectMany(call => call.EnumerateArray())];

    [Theory]
    [InlineData("Initialize-ZbxAgentHost probe -Confirm:$false -PassThru")]
    [InlineData("Get-ZbxPassiveAgent probe | Initialize-ZbxAgentHost -Confirm:$false -PassThru")]
    public async Task Initialize_ZbxAgentHost_creates_the_host_interface_and_one_item_per_handler_key(string script)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            Run run = shell.Invoke(script);

            Assert.Empty(run.Errors);
            var status = Assert.IsType<ZabbixAgentHostStatus>(Assert.Single(run.Output).BaseObject);
            Assert.Equal(100UL, status.Host.HostId);
            Assert.Equal(4, status.Items.Count);
            Assert.All(status.Items, item => Assert.True(item.HasLocalHandler));

            Assert.Contains(server.Calls, call => call.Method == "host.create");
            Assert.Equal(4, CreatedItems(server).Length);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Initialize_ZbxAgentHost_polls_a_passive_session_on_its_listener_through_the_interface_it_creates()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        var session = (ZabbixAgentSession)shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false -PassThru").Output[0].BaseObject;
        int port = ((System.Net.IPEndPoint)session.Listener!.LocalEndPoints[0]!).Port;
        try
        {
            Run run = shell.Invoke("Initialize-ZbxAgentHost probe -InterfaceAddress 'agents.example' -Confirm:$false");

            Assert.Empty(run.Errors);
            JsonElement agent = Assert.Single(Assert.Single(server.ParamsOf("host.create")).GetProperty("interfaces").EnumerateArray());
            Assert.Equal("agents.example", agent.GetProperty("dns").GetString());
            Assert.Equal("", agent.GetProperty("ip").GetString());
            Assert.Equal(0, agent.GetProperty("useip").GetInt32());
            Assert.Equal(port.ToString(System.Globalization.CultureInfo.InvariantCulture), agent.GetProperty("port").GetString());
            JsonElement[] items = CreatedItems(server);
            Assert.Equal(4, items.Length);
            Assert.All(items, item =>
            {
                Assert.Equal("10", item.GetProperty("interfaceid").GetString());
                Assert.Equal(0, item.GetProperty("type").GetInt32());
            });
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Theory]
    [InlineData("", 4)]
    [InlineData(" -ValueType Unsigned", 3)]
    public async Task Initialize_ZbxAgentHost_gives_the_built_in_keys_their_own_value_types_and_a_handler_key_ValueType(string valueType, int handlerValueType)
    {
        // agent.version answers "7.4.0": as Numeric (unsigned) the server turns the item unsupported. The built-in keys
        // are created as Zabbix's own agent templates create them, whatever -ValueType says; a handler key gets
        // -ValueType, Text (4) when omitted, which stores any answer.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Register-ZbxAgentHandler probe -KeyName 'app.health' -ScriptBlock { 'ok' }");
            Run run = shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false" + valueType);

            Assert.Empty(run.Errors);
            Dictionary<string, int> valueTypes = CreatedItems(server).ToDictionary(
                item => item.GetProperty("key_").GetString()!, item => item.GetProperty("value_type").GetInt32(), StringComparer.Ordinal);
            Assert.Equal(3, valueTypes["agent.ping"]);
            Assert.Equal(1, valueTypes["agent.version"]);
            Assert.Equal(1, valueTypes["agent.hostname"]);
            Assert.Equal(1, valueTypes["system.uname"]);
            Assert.Equal(handlerValueType, valueTypes["app.health"]);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Initialize_ZbxAgentHost_names_no_interface_on_an_active_check()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Initialize-ZbxAgentHost -HostName 'web-02' -Key 'app.health' -InterfaceAddress '10.0.0.7' -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement agent = Assert.Single(Assert.Single(server.ParamsOf("host.create")).GetProperty("interfaces").EnumerateArray());
        Assert.Equal("10.0.0.7", agent.GetProperty("ip").GetString());
        Assert.Equal(1, agent.GetProperty("useip").GetInt32());
        Assert.Equal("10050", agent.GetProperty("port").GetString());
        JsonElement item = Assert.Single(CreatedItems(server));
        Assert.False(item.TryGetProperty("interfaceid", out _));
        Assert.Equal(7, item.GetProperty("type").GetInt32());
    }

    [Fact]
    public async Task Initialize_ZbxAgentHost_reuses_an_existing_host_and_does_not_recreate_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : FullHost("100"));
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            Run run = shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");

            Assert.Empty(run.Errors);
            Assert.DoesNotContain(server.Calls, call => call.Method == "host.create");
            Assert.DoesNotContain(server.Calls, call => call.Method == "hostinterface.create");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Get_ZbxAgentHost_without_Initialize_first_is_one_non_terminating_error()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            Run run = shell.Invoke("Get-ZbxAgentHost probe");

            Assert.Contains("ZabbixAgentHostNotInitialized", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Get_ZbxAgentHost_reads_the_host_and_flags_which_items_have_a_local_handler()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"), ("5", "stale.key"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");

            Run run = shell.Invoke("Get-ZbxAgentHost probe");
            Run piped = shell.Invoke("Get-ZbxPassiveAgent probe | Get-ZbxAgentHost");

            Assert.Empty(run.Errors);
            Assert.Empty(piped.Errors);
            Assert.Equal(5, Assert.IsType<ZabbixAgentHostStatus>(Assert.Single(piped.Output).BaseObject).Items.Count);
            var status = Assert.IsType<ZabbixAgentHostStatus>(Assert.Single(run.Output).BaseObject);
            Assert.Equal(5, status.Items.Count);
            Assert.True(status.Items.Single(i => i.Key.ToString() == "agent.ping").HasLocalHandler);
            Assert.False(status.Items.Single(i => i.Key.ToString() == "stale.key").HasLocalHandler);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Unpublish_ZbxAgentHost_Stale_deletes_an_item_this_bookkeeping_created_for_a_key_no_longer_handled_and_keeps_the_host()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        server.On("item.delete", """{"itemids":["1"]}""");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");

            // No cmdlet unregisters a handler, but the same-assembly test project sees the
            // internal ZabbixAgentSession/ZabbixItemDictionary.Remove (both public within the assembly) directly, which
            // is the only way to simulate "the session no longer answers a key it used to" against the real command.
            Assert.True(shell.Context.Sessions.TryGet("probe", out ZabbixAgentSession? session));
            Assert.True(session!.Handlers.Remove("agent.ping"));

            Run unpublished = shell.Invoke("Unpublish-ZbxAgentHost probe -Stale -Confirm:$false");

            Assert.Empty(unpublished.Errors);
            Assert.Contains(server.Calls, call => call.Method == "item.delete");
            Assert.DoesNotContain(server.Calls, call => call.Method == "host.delete");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Unpublish_ZbxAgentHost_Stale_asks_at_high_impact_for_each_stale_item_by_name()
    {
        // A stale item's deletion takes its history with it, so it asks as every deletion does: at the default
        // $ConfirmPreference a host that cannot prompt deletes nothing. -WhatIf previews, and -Force deletes what it names.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        server.On("item.delete", """{"itemids":["1"]}""");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");
            Assert.True(shell.Context.Sessions.TryGet("probe", out ZabbixAgentSession? session));
            Assert.True(session!.Handlers.Remove("agent.ping"));
            Assert.True(session.Handlers.Remove("system.uname"));
            ulong ping = session.HostRecord!.ItemIds["agent.ping"];
            ulong uname = session.HostRecord.ItemIds["system.uname"];

            Run asked = shell.Invoke("Unpublish-ZbxAgentHost probe -Stale");
            Run previewed = shell.Invoke("Unpublish-ZbxAgentHost probe -Stale -WhatIf");

            Assert.NotEmpty(asked.Errors);
            Assert.Empty(previewed.Errors);
            Assert.Empty(server.ParamsOf("item.delete"));
            Assert.Equal(4, session.HostRecord.ItemIds.Count);

            Run forced = shell.Invoke("Unpublish-ZbxAgentHost probe -Stale -Force -Verbose");

            Assert.Empty(forced.Errors);
            Assert.Contains(forced.Verbose, line => line.Contains($"\"Remove stale agent host item\" on target \"item 'agent.ping' ({ping}) on host 'web-01'\" (-Force)", StringComparison.Ordinal));
            Assert.Contains(forced.Verbose, line => line.Contains($"\"Remove stale agent host item\" on target \"item 'system.uname' ({uname}) on host 'web-01'\" (-Force)", StringComparison.Ordinal));
            Assert.Equal(new[] { ping, uname }.Order(), Assert.Single(server.ParamsOf("item.delete")).EnumerateArray().Select(id => ulong.Parse(id.GetString()!, System.Globalization.CultureInfo.InvariantCulture)).Order());
            Assert.Equal(["agent.hostname", "agent.version"], session.HostRecord.ItemIds.Keys.Order(StringComparer.Ordinal));
            Assert.DoesNotContain(server.Calls, call => call.Method == "host.delete");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Publish_ZbxAgentHost_never_deletes_anything()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");
            Assert.True(shell.Context.Sessions.TryGet("probe", out ZabbixAgentSession? session));
            Assert.True(session!.Handlers.Remove("agent.ping"));

            Run published = shell.Invoke("Publish-ZbxAgentHost probe -Confirm:$false");

            Assert.Empty(published.Errors);
            Assert.DoesNotContain(server.Calls, call => call.Method == "item.delete");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Clear_ZbxAgentHost_deletes_the_items_and_the_host_it_created()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        server.On("item.delete", """{"itemids":["1","2","3","4"]}""");
        server.On("host.delete", """{"hostids":["100"]}""");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");

            Run run = shell.Invoke("Unpublish-ZbxAgentHost probe -Confirm:$false");

            Assert.Empty(run.Errors);
            Assert.Contains(server.Calls, call => call.Method == "item.delete");
            Assert.Contains(server.Calls, call => call.Method == "host.delete");

            // Cleared: a second Get finds nothing tracked.
            Run after = shell.Invoke("Get-ZbxAgentHost probe");
            Assert.Contains("ZabbixAgentHostNotInitialized", Assert.Single(after.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Clear_ZbxAgentHost_never_deletes_a_host_it_reused()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : FullHost("100"));
        server.On("item.get", "[]");
        server.On("item.delete", """{"itemids":["1","2","3","4"]}""");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");

            Run run = shell.Invoke("Unpublish-ZbxAgentHost probe -Confirm:$false");

            Assert.Empty(run.Errors);
            Assert.Contains(server.Calls, call => call.Method == "item.delete");
            Assert.DoesNotContain(server.Calls, call => call.Method == "host.delete");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    // The ids an item.delete call was asked to delete.
    private static string[] DeletedItemIds(FakeZabbix server)
        => [.. server.ParamsOf("item.delete").SelectMany(call => call.EnumerateArray()).Select(id => id.ToString()).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task Unpublish_ZbxAgentHost_never_deletes_an_item_the_host_already_had()
    {
        // A host linked to "Linux by Zabbix agent active" has agent.ping and agent.version from the template: the server
        // refuses to delete an inherited item ("cannot delete inherited item"), and an item of the host's own isn't the
        // session's to delete either. Only the two items Initialize created go.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("7", "agent.ping"), ("8", "agent.version"), ("20", "agent.hostname"), ("21", "system.uname"))
            : FullHost("100"));
        server.On("item.get", """[{"itemid":"7","key_":"agent.ping","hostid":"100"},{"itemid":"8","key_":"agent.version","hostid":"100"}]""");
        server.On("item.delete", """{"itemids":["20","21"]}""");
        ScriptItemCreate(server, "20");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");

            Run run = shell.Invoke("Unpublish-ZbxAgentHost probe -Confirm:$false");

            Assert.Empty(run.Errors);
            Assert.Equal(["agent.hostname", "system.uname"], CreatedItems(server).Select(item => item.GetProperty("key_").GetString()));
            Assert.Equal(["20", "21"], DeletedItemIds(server));
            Assert.DoesNotContain(server.Calls, call => call.Method == "host.delete");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Unpublish_ZbxAgentHost_Stale_never_deletes_an_item_the_host_already_had()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("7", "agent.ping"), ("20", "agent.version"), ("21", "agent.hostname"), ("22", "system.uname"))
            : FullHost("100"));
        server.On("item.get", """[{"itemid":"7","key_":"agent.ping","hostid":"100"}]""");
        server.On("item.delete", """{"itemids":[]}""");
        ScriptItemCreate(server, "20");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");
            Assert.True(shell.Context.Sessions.TryGet("probe", out ZabbixAgentSession? session));
            Assert.True(session!.Handlers.Remove("agent.ping"));

            Run run = shell.Invoke("Unpublish-ZbxAgentHost probe -Stale -Confirm:$false");

            Assert.Empty(run.Errors);
            Assert.DoesNotContain(server.Calls, call => call.Method == "item.delete");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Initialize_ZbxAgentHost_run_again_keeps_owning_what_its_first_run_created()
    {
        // The second run finds the host and the four items as existing. They're still the session's: Unpublish deletes
        // the items and the host, as it would after one run.
        bool hostCreated = false, itemsCreated = false;
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : Volatile.Read(ref hostCreated) ? FullHost("100") : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", _ =>
        {
            Volatile.Write(ref hostCreated, true);
            return CreatedHost;
        });
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", _ => Volatile.Read(ref itemsCreated)
            ? """[{"itemid":"1","key_":"agent.ping"},{"itemid":"2","key_":"agent.version"},{"itemid":"3","key_":"agent.hostname"},{"itemid":"4","key_":"system.uname"}]"""
            : "[]");
        server.On("item.create", _ =>
        {
            Volatile.Write(ref itemsCreated, true);
            return """{"itemids":["1","2","3","4"]}""";
        });
        server.On("item.delete", """{"itemids":["1","2","3","4"]}""");
        server.On("host.delete", """{"hostids":["100"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            Assert.Empty(shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false").Errors);
            Assert.Empty(shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false").Errors);

            Run run = shell.Invoke("Unpublish-ZbxAgentHost probe -Confirm:$false");

            Assert.Empty(run.Errors);
            Assert.Single(server.ParamsOf("item.create"));
            Assert.Equal(["1", "2", "3", "4"], DeletedItemIds(server));
            Assert.Contains(server.Calls, call => call.Method == "host.delete");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Initialize_ZbxAgentHost_of_an_unknown_session_is_one_binding_error()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Initialize-ZbxAgentHost nope -Confirm:$false");

        Assert.Contains("ParameterArgumentTransformationError", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Initialize_ZbxAgentHost_Key_spec_needs_no_running_session()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Initialize-ZbxAgentHost -Key 'a.b','c.d' -HostName web-01 -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal(2, CreatedItems(server).Length);
    }

    [Fact]
    public async Task Provisioning_creates_the_missing_items_in_one_call_each_naming_only_what_an_item_needs()
    {
        // One item.create carries every key that has no item yet, once each, and a key that has one is reused. An item
        // names its host, name, type, key, value type and interval: no unset master item, URL or SNMP OID beside them.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", """[{"itemid":"7","key_":"a.b","hostid":"100"}]""");
        ScriptItemCreate(server, "8");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Initialize-ZbxAgentHost -Key 'a.b','c.d','e.f','c.d' -HostName web-01 -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement[] items = [.. Assert.Single(server.ParamsOf("item.create")).EnumerateArray()];
        Assert.Equal(["c.d", "e.f"], items.Select(item => item.GetProperty("key_").GetString()));
        Assert.All(items, item =>
        {
            Assert.Equal("100", item.GetProperty("hostid").GetString());
            Assert.Equal("1m", item.GetProperty("delay").GetString());
            Assert.False(item.TryGetProperty("master_itemid", out _));
            Assert.False(item.TryGetProperty("url", out _));
            Assert.False(item.TryGetProperty("snmp_oid", out _));
        });
    }

    [Fact]
    public async Task Provisioning_says_when_item_create_answers_fewer_ids_than_the_items_it_was_asked_for()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        server.On("item.create", """{"itemids":["1"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Initialize-ZbxAgentHost -Key 'a.b','c.d' -HostName web-01 -Confirm:$false");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.IsType<InvalidDataException>(error.Exception);
        Assert.Equal("item.create answered 1 id(s) for the 2 item(s) it was asked to create.", error.Exception.Message);
    }

    [Fact]
    public async Task Get_ZbxAgentHost_of_a_host_deleted_since_it_was_provisioned_is_the_sdk_s_not_found()
    {
        // The absence is the one the SDK's host node answers, ZabbixNotFoundException with the id, as for any other read.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        int deleted = 0;
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _) && Volatile.Read(ref deleted) == 0
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            Assert.Empty(shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false").Errors);
            Volatile.Write(ref deleted, 1);

            Run run = shell.Invoke("Get-ZbxAgentHost probe");

            ErrorRecord error = Assert.Single(run.Errors);
            Assert.Equal(100UL, Assert.IsType<ZabbixNotFoundException>(error.Exception).Id);
            Assert.Equal(ErrorCategory.ObjectNotFound, error.CategoryInfo.Category);
            Assert.Empty(run.Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Export_ZbxAgentTemplate_exports_configuration_scoped_to_the_agent_host()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        server.On("configuration.export", JsonSerializer.Serialize("""{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01"}]}}"""));
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false");

            Run run = shell.Invoke("Export-ZbxAgentHost probe");

            Assert.Empty(run.Errors);
            string text = Assert.IsType<string>(Assert.Single(run.Output).BaseObject);
            Assert.Contains("web-01", text, StringComparison.Ordinal);
            Assert.Single(server.ParamsOf("configuration.export"), p => p.GetProperty("options").GetProperty("hosts")[0].GetString() == "100");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Removing_stale_items_is_unpublishing_at_high_impact_and_publishing_never_deletes()
    {
        // A stale item's deletion takes its history: it's asked for at the impact every deletion is, one prompt per item.
        CmdletAttribute unpublish = typeof(UnpublishZbxAgentHostCommand).GetCustomAttributes(typeof(CmdletAttribute), false).OfType<CmdletAttribute>().Single();
        CmdletAttribute publish = typeof(PublishZbxAgentHostCommand).GetCustomAttributes(typeof(CmdletAttribute), false).OfType<CmdletAttribute>().Single();

        Assert.Equal(ConfirmImpact.High, unpublish.ConfirmImpact);
        Assert.NotNull(typeof(UnpublishZbxAgentHostCommand).GetProperty(nameof(UnpublishZbxAgentHostCommand.Stale)));
        Assert.Equal(ConfirmImpact.Medium, publish.ConfirmImpact);
        Assert.Null(typeof(PublishZbxAgentHostCommand).GetProperty("RemoveStale"));
    }

    [Fact]
    public async Task An_agent_host_provisioned_on_one_server_is_refused_through_another_and_nothing_is_deleted_there()
    {
        // The record's ids are the first server's: through the second they name other objects, which Unpublish would delete.
        await using FakeZabbix first = await FakeZabbix.StartAsync();
        first.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        first.On("hostgroup.get", "[]");
        first.On("hostgroup.create", CreatedGroup);
        first.On("host.create", CreatedHost);
        first.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        first.On("item.get", "[]");
        ScriptItemCreate(first, "1");
        await using FakeZabbix second = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(first);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            Assert.Empty(shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false").Errors);
            shell.Connect(second);                                                        // the second server is current now

            Run run = shell.Invoke("Unpublish-ZbxAgentHost probe -Force");

            Assert.StartsWith("ZabbixAgentHostOtherServer", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.DoesNotContain(second.Calls, call => call.Method is "item.delete" or "host.delete");
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task An_agent_host_stays_usable_after_connecting_to_its_server_again()
    {
        // Connect-ZbxServer once more makes a new connection to the same server: the host's ids are still that server's.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
            ? FullHost("100", ("1", "agent.ping"), ("2", "agent.version"), ("3", "agent.hostname"), ("4", "system.uname"))
            : "[]");
        server.On("hostgroup.get", "[]");
        server.On("hostgroup.create", CreatedGroup);
        server.On("host.create", CreatedHost);
        server.On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""");
        server.On("item.get", "[]");
        ScriptItemCreate(server, "1");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false");
        try
        {
            Assert.Empty(shell.Invoke("Initialize-ZbxAgentHost probe -Confirm:$false").Errors);
            shell.Connect(server);                                                        // the same server, reached again

            Run run = shell.Invoke("Get-ZbxAgentHost probe");

            Assert.Empty(run.Errors);
            Assert.Single(run.Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }
}
