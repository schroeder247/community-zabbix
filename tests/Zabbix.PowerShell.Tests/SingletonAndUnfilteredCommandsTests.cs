// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Cmdlets outside the generated CRUD pattern: the singleton settings objects, <c>Get-ZbxApiInfo</c>, the
/// hand-written <c>Get-</c> cmdlets whose parameters record lacks <c>IZabbixGetParameters</c>,
/// and <c>New-ZbxNetworkDiscoveryCheck</c> with the SNMPv3 passphrases its rule's commands take.
/// </summary>
public sealed class SingletonAndUnfilteredCommandsTests
{
    [Fact]
    public async Task Get_ZbxHousekeeping_returns_the_one_settings_object()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("housekeeping.get", """{"hk_events_mode":"1","hk_history_global":"0"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHousekeeping");

        Assert.Empty(run.Errors);
        dynamic settings = Assert.Single(run.Output).BaseObject;
        Assert.True((bool)settings.HousekeepingEventsMode);
    }

    [Fact]
    public async Task Set_ZbxHousekeeping_sends_only_the_bound_fields()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("housekeeping.update", """["hk_events_mode"]""");             // CHousekeeping::update: the names it updated
        server.On("housekeeping.get", """{"hk_history":"31d"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHousekeeping -HousekeepingHistory '31d' -PassThru");

        Assert.Empty(run.Errors);
        var settings = Assert.IsType<ZabbixHousekeepingSettings>(Assert.Single(run.Output).BaseObject);
        Assert.Equal(ZabbixDuration.Parse("31d"), settings.HousekeepingHistory);
        JsonElement request = Assert.Single(server.ParamsOf("housekeeping.update"));
        Assert.Equal("31d", request.GetProperty("hk_history").GetString());
        Assert.False(request.TryGetProperty("hk_trends", out _));
    }

    [Fact]
    public async Task Set_ZbxHousekeeping_without_PassThru_writes_nothing_and_reads_nothing_back()
    {
        // Set-ZbxHousekeeping is a sink and writes nothing without -PassThru (Learn, "Support the PassThru Parameter").
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("housekeeping.update", """["hk_events_mode"]""");             // CHousekeeping::update: the names it updated
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHousekeeping -HousekeepingHistory '31d'");

        Assert.Empty(run.Errors);
        Assert.Empty(run.Output);
        Assert.Empty(server.ParamsOf("housekeeping.get"));
    }

    [Fact]
    public async Task Get_ZbxAuthentication_returns_the_one_settings_object()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("authentication.get", """{"authentication_type":"0"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxAuthentication");

        Assert.Empty(run.Errors);
        dynamic settings = Assert.Single(run.Output).BaseObject;
        Assert.Equal(ZabbixAuthenticationType.Internal, (ZabbixAuthenticationType)settings.AuthenticationType);
    }

    [Fact]
    public async Task Set_ZbxAuthentication_sends_only_the_bound_fields()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("authentication.update", """["authentication_type"]""");     // CAuthentication::update: the names it updated
        server.On("authentication.get", """{"mfa_status":"1"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxAuthentication -MfaStatus $true -PassThru");

        Assert.Empty(run.Errors);
        dynamic settings = Assert.Single(run.Output).BaseObject;
        Assert.True((bool)settings.MfaStatus);
        JsonElement request = Assert.Single(server.ParamsOf("authentication.update"));
        Assert.Equal("1", request.GetProperty("mfa_status").GetString());
        Assert.False(request.TryGetProperty("ldap_auth_enabled", out _));
    }

    [Fact]
    public async Task Get_ZbxAutoregistration_returns_the_one_settings_object()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("autoregistration.get", """{"tls_accept":"1"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxAutoregistration");

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
    }

    [Fact]
    public async Task Set_ZbxAutoregistration_decodes_the_secure_string_psk()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("autoregistration.update", "true");                          // CAutoregistration::update answers true
        server.On("autoregistration.get", """{"tls_psk_identity":"auto-id"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(
            "Set-ZbxAutoregistration -TlsPskIdentity 'auto-id' -TlsPsk (ConvertTo-SecureString 'deadbeef' -AsPlainText -Force)");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("autoregistration.update"));
        Assert.Equal("auto-id", request.GetProperty("tls_psk_identity").GetString());
        Assert.Equal("deadbeef", request.GetProperty("tls_psk").GetString());
    }

    [Fact]
    public async Task Set_ZbxAutoregistration_TlsAccept_ORs_an_array_of_modes_onto_one_bitmask_field()
    {
        // -TlsAccept is an array (ZabbixTlsAcceptModes[]) so both an array literal and a comma string bind
        // to it; BuildRequest ORs every given mode onto the request's single [Flags] field.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("autoregistration.update", "true");                          // CAutoregistration::update answers true
        server.On("autoregistration.get", """{"tls_accept":3}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxAutoregistration -TlsAccept Unencrypted,Psk");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("autoregistration.update"));
        Assert.Equal(3, request.GetProperty("tls_accept").GetInt32());
    }

    [Fact]
    public async Task Set_ZbxSetting_still_takes_the_typed_Request_cast_from_a_hashtable()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("settings.update", """["work_period"]""");                     // CSettings::update: the names it updated
        server.On("settings.get", """{"work_period":"1-5,09:00-18:00"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxSetting ([Community.Zabbix.Requests.ZabbixSettingsUpdateRequest]@{ WorkPeriod = '1-5,09:00-18:00' })");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("settings.update"));
        Assert.Equal("1-5,09:00-18:00", request.GetProperty("work_period").GetString());
    }

    [Fact]
    public async Task Get_ZbxApiInfo_carries_the_version_and_connection_details()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("apiinfo.version", "\"7.0.31\"");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxApiInfo");

        Assert.Empty(run.Errors);
        dynamic info = Assert.Single(run.Output).BaseObject;
        Assert.Equal(new Version(7, 0, 31), info.Version);
        Assert.Equal(server.Endpoint, info.Endpoint);
    }

    [Fact]
    public async Task Get_ZbxGraphItem_by_graph_sends_graphids()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("graphitem.get", """[{"gitemid":"1","itemid":"501"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxGraphItem -Graph 42");

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
        JsonElement request = Assert.Single(server.ParamsOf("graphitem.get"));
        Assert.Equal("42", Assert.Single(request.GetProperty("graphids").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData("Get-ZbxGraphItem 'CPU load'")]
    [InlineData("Get-ZbxGraph -Id 42 | Get-ZbxGraphItem")]
    [InlineData("(Get-ZbxGraph -Id 42).GraphId | Get-ZbxGraphItem")]
    [InlineData("[pscustomobject]@{ GraphId = 42 } | Get-ZbxGraphItem")]
    public async Task Get_ZbxGraphItem_takes_the_graph_as_every_command_takes_one(string command)
    {
        // -Id was the graph's id, on the one Get- whose -Id was not the object's own; a graph is a name, an id or the object.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("graph.get", """[{"graphid":"42","name":"CPU load"}]""").On("graphitem.get", """[{"gitemid":"1","itemid":"501"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
        Assert.Equal("""["42"]""", Assert.Single(server.ParamsOf("graphitem.get")).GetProperty("graphids").GetRawText());
        Assert.Null(typeof(Commands.GetZbxGraphItemCommand).GetProperty("Id"));
    }

    [Fact]
    public async Task Get_ZbxHANode_takes_several_names_and_matches_a_pattern_here()
    {
        // -Name took one exact name; hanode.get has no search, so the pattern is matched among the nodes read.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hanode.get", """[{"ha_nodeid":"a","name":"node-1","status":"3"},{"ha_nodeid":"b","name":"node-2","status":"0"},{"ha_nodeid":"c","name":"spare","status":"0"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHANode 'NODE-*' | ForEach-Object Name; Get-ZbxHANode node-1, spare | Out-Null");

        Assert.Empty(run.Errors);
        Assert.Equal(["node-1", "node-2"], run.Output.Select(o => (string)o.BaseObject));
        JsonElement[] sent = [.. server.ParamsOf("hanode.get")];
        Assert.False(sent[0].TryGetProperty("filter", out JsonElement filter) && filter.TryGetProperty("name", out _));
        Assert.Equal("""["node-1","spare"]""", sent[1].GetProperty("filter").GetProperty("name").GetRawText());
    }

    [Fact]
    public async Task Get_ZbxGraphItem_by_ItemId_sends_itemids()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("graphitem.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxGraphItem -ItemId 501");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("graphitem.get"));
        Assert.Equal("501", Assert.Single(request.GetProperty("itemids").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Get_ZbxGraphItem_SelectGraphs_extends_the_related_graphs()
    {
        // The -Include Graphs switch.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("graphitem.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxGraphItem 42 -Include Graphs");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("graphitem.get"));
        Assert.Equal("extend", request.GetProperty("selectGraphs").GetString());
    }

    [Fact]
    public async Task Get_ZbxHANode_filters_by_status()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hanode.get", """[{"ha_nodeid":"1","name":"node-1","status":"3"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHANode -Status Active");

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
        JsonElement request = Assert.Single(server.ParamsOf("hanode.get"));
        Assert.Equal(3, request.GetProperty("filter").GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Get_ZbxHANode_takes_cuid_ids_as_strings()
    {
        // An HA node's id is a CUID (ZBX_TYPE_CUID), a 25-character string: -Id takes it as text and sends it unchanged.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hanode.get", """[{"ha_nodeid":"ckr8jg5sa0000k6y5q11vcd2h","name":"node-1","status":"3"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHANode -Id ckr8jg5sa0000k6y5q11vcd2h");

        Assert.Empty(run.Errors);
        Assert.Equal("ckr8jg5sa0000k6y5q11vcd2h", Assert.Single(run.Output).Properties["HANodeId"].Value);
        JsonElement request = Assert.Single(server.ParamsOf("hanode.get"));
        Assert.Equal("ckr8jg5sa0000k6y5q11vcd2h", Assert.Single(request.GetProperty("ha_nodeids").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Get_ZbxAuditLog_selects_by_user_and_by_its_text_ids()
    {
        // An audit record's own id is a CUID string; its user is a reference parameter, not the record's key (the first
        // numeric id in the record is the user's, and must not be mistaken for the key).
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("auditlog.get", """[{"auditid":"ckr8jg5sa0000k6y5q11vcd2h","userid":"5","username":"Admin","clock":"1791589500","action":"8"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxAuditLog -User 5");
        Run byId = shell.Invoke("Get-ZbxAuditLog -User 5 | Get-ZbxAuditLog; Get-ZbxAuditLog -Id ckr8jg5sa0000k6y5q11vcd2h, ckr8jg5sa0001k6y5q11vcd2h");

        Assert.Empty(run.Errors);
        Assert.Equal("ckr8jg5sa0000k6y5q11vcd2h", Assert.Single(run.Output).Properties["AuditId"].Value);
        JsonElement[] requests = [.. server.ParamsOf("auditlog.get")];
        Assert.Equal("5", Assert.Single(requests[0].GetProperty("userids").EnumerateArray()).GetString());
        Assert.Empty(byId.Errors);
        Assert.Contains("ckr8jg5sa0000k6y5q11vcd2h", requests[2].GetProperty("filter").GetProperty("auditid").ToString(), StringComparison.Ordinal);
        Assert.Equal(["ckr8jg5sa0000k6y5q11vcd2h", "ckr8jg5sa0001k6y5q11vcd2h"], requests[3].GetProperty("filter").GetProperty("auditid").EnumerateArray().Select(id => id.GetString()));
    }

    [Fact]
    public async Task Get_ZbxHttpTest_resolves_the_host_then_gets_by_hostid()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01"}]""");
        server.On("httptest.get", """[{"httptestid":"1","name":"scenario-1"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHttpTest -Host web-01");

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
        JsonElement request = Assert.Single(server.ParamsOf("httptest.get"));
        Assert.Equal("10084", Assert.Single(request.GetProperty("hostids").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Get_ZbxTask_by_id_sends_taskids()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("task.get", """[{"taskid":"7","status":"1"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxTask -Id 7");

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
        JsonElement request = Assert.Single(server.ParamsOf("task.get"));
        Assert.Equal("7", Assert.Single(request.GetProperty("taskids").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Get_ZbxTrend_resolves_the_item_then_sends_the_time_window()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", """[{"itemid":"501","key_":"agent.ping","name":"agent.ping","hostid":"10084","hosts":[{"hostid":"10084","host":"web-01"}]}]""");
        server.On("trend.get", """[{"itemid":"501","clock":"1700000000","value_avg":"1.5"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxTrend agent.ping -From ([DateTimeOffset]::FromUnixTimeSeconds(1690000000)) -Till ([DateTimeOffset]::FromUnixTimeSeconds(1700000000)) -First 10");

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
        JsonElement request = Assert.Single(server.ParamsOf("trend.get"));
        Assert.Equal("501", Assert.Single(request.GetProperty("itemids").EnumerateArray()).GetString());
        Assert.Equal(1690000000, request.GetProperty("time_from").GetInt64());
        Assert.Equal(1700000000, request.GetProperty("time_till").GetInt64());
        Assert.Equal(10, request.GetProperty("limit").GetInt32());
    }

    [Fact]
    public void New_ZbxNetworkDiscoveryCheck_writes_the_fields_it_is_given_by_their_wire_names()
    {
        // A generated builder (cmdlets.builders): a hashtable keyed by the dcheck's wire fields, an enum as the number the
        // wire carries, and only the fields given.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            $icmp = New-ZbxNetworkDiscoveryCheck Icmp
            ($icmp.Keys -join ','), [string]$icmp.type
            $snmp = New-ZbxNetworkDiscoveryCheck SnmpV2c -CheckKey sysDescr.0 -Ports 161 -Unique
            (@($snmp.Keys | Sort-Object) -join ','), [string]$snmp.type, $snmp.key_, $snmp.ports, [string]$snmp.uniq
            """);

        Assert.Empty(run.Errors);
        Assert.Equal(["type", "12", "key_,ports,type,uniq", "11", "sysDescr.0", "161", "1"], run.Output.Select(o => o.ToString()));
    }

    [Fact]
    public void New_ZbxNetworkDiscoveryCheck_takes_no_passphrase_or_community_so_no_check_holds_one()
    {
        // A check is a plain value a script keeps, prints and pipes, so a passphrase or community it took was there in
        // clear: the rule's New- and Set- take the SNMP community and the SNMPv3 passphrases instead, as SecureStrings.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            (Get-Command New-ZbxNetworkDiscoveryCheck).Parameters.Values |
                Where-Object { $_.ParameterType -eq [securestring] -or $_.Name -like '*Passphrase*' -or $_.Name -like '*Community*' } | ForEach-Object Name
            """);

        Assert.Empty(run.Errors);
        Assert.Empty(run.Output);
    }

    [Fact]
    public async Task New_ZbxNetworkDiscoveryRule_sets_the_SNMPv3_passphrases_on_its_SNMPv3_checks_only()
    {
        // Decoded when the request is built, never into a check: an SNMPv3 check takes them, one that sets its own keeps
        // it, and a check of another type takes none.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("drule.create", """{"druleids":["3"]}""");
        server.On("drule.get", """[{"druleid":"3","name":"switches"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $auth = ConvertTo-SecureString 'auth-hush' -AsPlainText -Force
            $priv = ConvertTo-SecureString 'priv-hush' -AsPlainText -Force
            $v3 = New-ZbxNetworkDiscoveryCheck SnmpV3 -CheckKey sysName.0 -Ports 161 -Snmpv3SecurityName monitor -Snmpv3SecurityLevel AuthenticationAndPrivacy
            $own = @{ type = 13; key_ = 'sysDescr.0'; ports = '161'; snmpv3_authpassphrase = 'own-hush' }
            $agent = New-ZbxNetworkDiscoveryCheck ZabbixAgent -CheckKey system.uname -Ports 10050
            New-ZbxNetworkDiscoveryRule -Name switches -IPRange 10.0.0.1-10 -Check $v3, $own, $agent -Snmpv3AuthenticationPassphrase $auth -Snmpv3PrivacyPassphrase $priv -Confirm:$false | Out-Null
            $v3, $agent | ConvertTo-Json -Compress
            """);

        Assert.Empty(run.Errors);
        Assert.DoesNotContain("hush", Assert.Single(run.Output).ToString(), StringComparison.Ordinal);
        JsonElement[] checks = [.. Assert.Single(server.ParamsOf("drule.create")).GetProperty("dchecks").EnumerateArray()];
        Assert.Equal(3, checks.Length);
        Assert.Equal("auth-hush", checks[0].GetProperty("snmpv3_authpassphrase").GetString());
        Assert.Equal("priv-hush", checks[0].GetProperty("snmpv3_privpassphrase").GetString());
        Assert.Equal("own-hush", checks[1].GetProperty("snmpv3_authpassphrase").GetString());
        Assert.Equal("priv-hush", checks[1].GetProperty("snmpv3_privpassphrase").GetString());
        Assert.False(checks[2].TryGetProperty("snmpv3_authpassphrase", out _));
        Assert.False(checks[2].TryGetProperty("snmpv3_privpassphrase", out _));
    }

    [Fact]
    public async Task New_ZbxNetworkDiscoveryRule_sets_the_community_on_its_SNMPv1_and_SNMPv2c_checks_only()
    {
        // The community is a password in all but name: a SecureString of the rule's, decoded when the request is built, on
        // the checks that read one; an SNMPv3 check, an agent check and a check that sets its own take none of it.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("drule.create", """{"druleids":["3"]}""");
        server.On("drule.get", """[{"druleid":"3","name":"switches"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $community = ConvertTo-SecureString 'community-hush' -AsPlainText -Force
            $v1 = New-ZbxNetworkDiscoveryCheck SnmpV1 -CheckKey sysName.0 -Ports 161
            $v2 = New-ZbxNetworkDiscoveryCheck SnmpV2c -CheckKey sysDescr.0 -Ports 161
            $own = @{ type = 11; key_ = 'sysLocation.0'; ports = '161'; snmp_community = '{$SNMP_COMMUNITY}' }
            $v3 = New-ZbxNetworkDiscoveryCheck SnmpV3 -CheckKey sysName.0 -Ports 161 -Snmpv3SecurityName monitor
            $agent = New-ZbxNetworkDiscoveryCheck ZabbixAgent -CheckKey system.uname -Ports 10050
            New-ZbxNetworkDiscoveryRule -Name switches -IPRange 10.0.0.1-10 -Check $v1, $v2, $own, $v3, $agent -SnmpCommunity $community -Confirm:$false | Out-Null
            $v1, $v2 | ConvertTo-Json -Compress
            """);

        Assert.Empty(run.Errors);
        Assert.DoesNotContain("hush", Assert.Single(run.Output).ToString(), StringComparison.Ordinal);
        JsonElement[] checks = [.. Assert.Single(server.ParamsOf("drule.create")).GetProperty("dchecks").EnumerateArray()];
        Assert.Equal(5, checks.Length);
        Assert.Equal("community-hush", checks[0].GetProperty("snmp_community").GetString());
        Assert.Equal("community-hush", checks[1].GetProperty("snmp_community").GetString());
        Assert.Equal("{$SNMP_COMMUNITY}", checks[2].GetProperty("snmp_community").GetString());
        Assert.False(checks[3].TryGetProperty("snmp_community", out _));
        Assert.False(checks[4].TryGetProperty("snmp_community", out _));
    }

    [Fact]
    public async Task New_ZbxNetworkDiscoveryRule_refuses_a_community_that_no_check_takes()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("drule.create", """{"druleids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $community = ConvertTo-SecureString 'community-hush' -AsPlainText -Force
            New-ZbxNetworkDiscoveryRule -Name next-rule -IPRange 10.0.0.1-10 -Check (New-ZbxNetworkDiscoveryCheck SnmpV3 -CheckKey sysName.0) -SnmpCommunity $community -Confirm:$false
            """);

        Assert.StartsWith("ZabbixSecretUnused,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("SnmpV1 or SnmpV2c", run.Errors[0].Exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("drule.create"));
    }

    [Fact]
    public async Task Set_ZbxNetworkDiscoveryRule_sets_the_SNMPv3_passphrases_on_the_checks_it_sends()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("drule.update", """{"druleids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $auth = ConvertTo-SecureString 'auth-hush' -AsPlainText -Force
            Set-ZbxNetworkDiscoveryRule -Id 3 -Check (New-ZbxNetworkDiscoveryCheck SnmpV3 -CheckKey sysName.0 -Snmpv3SecurityName monitor) -Snmpv3AuthenticationPassphrase $auth
            """);

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("drule.update")).EnumerateArray().Single();
        JsonElement check = Assert.Single(request.GetProperty("dchecks").EnumerateArray());
        Assert.Equal("auth-hush", check.GetProperty("snmpv3_authpassphrase").GetString());
        Assert.False(check.TryGetProperty("snmpv3_privpassphrase", out _));
    }

    [Fact]
    public async Task New_ZbxNetworkDiscoveryRule_refuses_SNMPv3_passphrases_that_no_check_takes()
    {
        // Dropped silently, the rule would be created with SNMPv3 checks a later Set- adds and no passphrase on them.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("drule.create", """{"druleids":["3"]}""");
        server.On("drule.get", """[{"druleid":"3","name":"next-rule"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $auth = ConvertTo-SecureString 'auth-hush' -AsPlainText -Force
            New-ZbxNetworkDiscoveryRule -Name next-rule -IPRange 10.0.0.1-10 -Check (New-ZbxNetworkDiscoveryCheck Icmp) -Snmpv3AuthenticationPassphrase $auth -Confirm:$false
            """);

        Assert.StartsWith("ZabbixSecretUnused,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("drule.create"));
    }

    [Theory]
    [InlineData("-Check @(@{ type = 9; key_ = 'system.uname'; ports = 10050 })")]
    [InlineData("-Check @{ type = 9; key_ = 'system.uname'; ports = '10050' }")]
    [InlineData("-Check (New-ZbxNetworkDiscoveryCheck -Type ZabbixAgent -CheckKey system.uname -Ports 10050)")]
    public async Task New_ZbxNetworkDiscoveryRule_Checks_binds_a_hashtable_or_the_builders_output(string checks)
    {
        // -Check binds a hashtable and the builder's output alike (a bare JsonElement parameter binds neither).
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("drule.create", """{"druleids":["3"]}""");
        server.On("drule.get", """[{"druleid":"3","name":"next-rule"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke($"New-ZbxNetworkDiscoveryRule -Name next-rule -IPRange 10.0.0.1-10 {checks} -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement check = Assert.Single(Assert.Single(server.ParamsOf("drule.create")).GetProperty("dchecks").EnumerateArray());
        Assert.Equal(9, check.GetProperty("type").GetInt32());
        Assert.Equal("system.uname", check.GetProperty("key_").GetString());
        Assert.Equal("10050", check.GetProperty("ports").GetString());
    }

    [Fact]
    public async Task The_singleton_Sets_take_flags_as_a_list_and_AdditionalProperty_as_a_generated_Set_does()
    {
        // The hand-written singletons keep the generated Set-'s shape: a [Flags] field takes a list, and
        // -AdditionalProperty sends a field no parameter names.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("authentication.update", """["passwd_check_rules"]""").On("autoregistration.update", "true").On("housekeeping.update", """["hk_events_mode"]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            Set-ZbxAuthentication -PasswordCheckRules Case, Digits -Confirm:$false
            Set-ZbxAutoregistration -TlsAccept Unencrypted, Psk -Confirm:$false
            Set-ZbxHousekeeping -AdditionalProperty @{ hk_events_mode = 1 } -Confirm:$false
            """);

        Assert.Empty(run.Errors);
        Assert.Equal(((int)(ZabbixPasswordCheckRules.Case | ZabbixPasswordCheckRules.Digits)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Assert.Single(server.ParamsOf("authentication.update")).GetProperty("passwd_check_rules").ToString());
        Assert.Equal("3", Assert.Single(server.ParamsOf("autoregistration.update")).GetProperty("tls_accept").ToString());
        Assert.Equal("1", Assert.Single(server.ParamsOf("housekeeping.update")).GetProperty("hk_events_mode").ToString());
    }
}
