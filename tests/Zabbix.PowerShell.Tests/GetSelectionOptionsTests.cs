// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Every generated <c>Get-Zbx&lt;Entity&gt;</c> (<c>hostgroup</c> here: small, it
/// carries <c>SelectHosts</c>/<c>Editable</c>, and it is also the pick of
/// <see cref="GeneratedCrudCommandsTests"/>) and the hand-written <c>Get-ZbxHost</c> carry the <c>-Select*</c>
/// switches, <c>-SortField</c>/<c>-SortOrder</c>, the typed search parameters (<c>-Description</c>, <c>-IP</c>) and
/// <c>-IncludeTotalCount</c> — all folding onto the exact same request object <c>-Filter</c> builds
/// (<see cref="ZabbixGetCmdlet{TEntity,TParameters}.ApplyEntityFilters"/>).
/// </summary>
public sealed class GetSelectionOptionsTests
{
    [Theory]
    [InlineData("Get-ZbxItem -Filter @{filter=@{lastvalue='absent'}} -IncludeTotalCount", "item.get")]
    [InlineData("Get-ZbxItem -Filter @{search=@{prevvalue='absent'}}", "item.get")]
    [InlineData("Get-ZbxUser -Filter @{filter=@{provisioned=1}}", "user.get")]
    [InlineData("Get-ZbxUserGroup -Filter @{filter=@{proxy_mode=1}}", "usergroup.get")]
    [InlineData("Get-ZbxProxy -TlsIssuer 'abc*'", "proxy.get")]
    [InlineData("Get-ZbxProxy -TlsIssuer 'abc*','def*'", "proxy.get")]
    [InlineData("Get-ZbxRegularExpression -Description 'abc*'", "regexp.get")]
    [InlineData("Get-ZbxEvent -SortField rowscount", "event.get")]
    public async Task Unsupported_selections_report_one_error_and_never_read(string command, string method)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        // Connect verifies its token with user.get. Only count new requests from the command.
        int initial = server.ParamsOf(method).Count();
        Run run = shell.Invoke(command);
        Assert.Empty(run.Output);
        var error = Assert.Single(run.Errors);
        if (error.Exception is ZabbixVersionException)
        {
            Assert.StartsWith("ZabbixApi.VersionUnsupported,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Contains("Zabbix 8.0", error.ErrorDetails!.RecommendedAction, StringComparison.Ordinal);
        }
        Assert.Empty(server.ParamsOf(method).Skip(initial));
    }

    [Theory]
    [InlineData("LastValue", "lastvalue")]
    [InlineData("PreviousValue", "prevvalue")]
    public async Task A_named_history_value_matches_before_paging_without_sending_a_computed_search(string parameter, string field)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", """[{"itemid":"1","lastvalue":"no"},{"itemid":"2","lastvalue":"yes"},{"itemid":"3","lastvalue":"yes"}]""".Replace("lastvalue", field, StringComparison.Ordinal));
        using Shell shell = Shell.Open();
        shell.Connect(server);
        Run run = shell.Invoke($"Get-ZbxItem -{parameter} yes -Skip 1 -First 1 -IncludeTotalCount");
        Assert.Empty(run.Errors);
        Assert.Equal(2, run.Output.Count);
        Assert.Equal(2UL, run.Output[0].BaseObject);
        Assert.Equal(new ZabbixItemId(3), ((ZabbixItem)run.Output[1].BaseObject).ItemId);
        Assert.All(server.ParamsOf("item.get"), request =>
            Assert.False(request.TryGetProperty("search", out JsonElement search) && search.TryGetProperty(field, out _)));
    }

    [Fact]
    public async Task Get_ZbxHostGroup_SelectHosts_sends_selectHosts_extend()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"1","name":"Linux servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup -Include Hosts");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("hostgroup.get"));
        Assert.Equal("extend", request.GetProperty("selectHosts").GetString());
    }

    [Fact]
    public async Task Get_ZbxHostGroup_SortField_and_SortOrder_compose_with_Name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"1","name":"Linux servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup -SortField Name -SortOrder Descending");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("hostgroup.get"));
        Assert.Equal("""["name"]""", request.GetProperty("sortfield").GetRawText());
        Assert.Equal("""["DESC"]""", request.GetProperty("sortorder").GetRawText());
    }

    [Fact]
    public async Task Get_ZbxHostGroup_Editable_sends_editable_true()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"1","name":"Linux servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup -Editable");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("hostgroup.get"));
        Assert.True(request.GetProperty("editable").GetBoolean());
    }

    // ----- the hand-written Get-ZbxHost gets the same set by hand -----------------------------------------------

    [Fact]
    public async Task Get_ZbxHost_SelectInterfaces_sends_selectInterfaces_extend()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Include Interfaces");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("extend", request.GetProperty("selectInterfaces").GetString());
    }

    [Fact]
    public async Task Get_ZbxHost_SortField_and_SortOrder_send_the_wire_arrays()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -SortField VisibleName -SortOrder Ascending");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("""["name"]""", request.GetProperty("sortfield").GetRawText());
        Assert.Equal("""["ASC"]""", request.GetProperty("sortorder").GetRawText());
    }

    [Fact]
    public async Task A_search_parameter_sends_one_pattern_as_a_wildcard_search_and_matches_the_whole_value()
    {
        // Zabbix's search is a substring that ignores case: "prod*" finds "staging prod" too, which -like does not match.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"1","host":"a","name":"a","description":"Prod web"},{"hostid":"2","host":"b","name":"b","description":"staging prod"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Description 'prod*'");

        Assert.Empty(run.Errors);
        Assert.Equal("a", ((ZabbixHost)Assert.Single(run.Output).BaseObject).HostName);
        JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("prod*", request.GetProperty("search").GetProperty("description").GetString());
        Assert.True(request.GetProperty("searchWildcardsEnabled").GetBoolean());
        Assert.False(request.TryGetProperty("searchByAny", out _));
    }

    [Fact]
    public async Task A_field_given_several_patterns_is_matched_here_because_Zabbix_would_AND_them()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"1","host":"a","name":"a","description":"alpha"},{"hostid":"2","host":"b","name":"b","description":"beta"},{"hostid":"3","host":"c","name":"c","description":"gamma"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Description alpha, BETA");

        Assert.Empty(run.Errors);
        Assert.Equal(["a", "b"], run.Output.Select(item => ((ZabbixHost)item.BaseObject).HostName));
        Assert.False(Assert.Single(server.ParamsOf("host.get")).TryGetProperty("search", out _));
    }

    [Fact]
    public async Task A_search_parameter_on_an_interface_field_reads_the_interfaces_and_matches_any_of_them()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"1","host":"a","name":"a","interfaces":[{"interfaceid":"1","ip":"127.0.0.1"},{"interfaceid":"2","ip":"10.0.0.5"}]},{"hostid":"2","host":"b","name":"b","interfaces":[{"interfaceid":"3","ip":"10.1.0.5"}]}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -IP 10.0.0.*");

        Assert.Empty(run.Errors);
        Assert.Equal("a", ((ZabbixHost)Assert.Single(run.Output).BaseObject).HostName);
        JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("extend", request.GetProperty("selectInterfaces").GetString());
        Assert.Equal("10.0.0.*", request.GetProperty("search").GetProperty("ip").GetString());
    }

    [Fact]
    public async Task A_Key_with_a_wildcard_is_a_search_with_literal_brackets_and_one_without_is_exact()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")))
            .On("item.get", """[{"itemid":"1","hostid":"10084","key_":"system.cpu.load[all,avg1]"},{"itemid":"2","hostid":"10084","key_":"app.system.cpu"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxItem -Host web-01 -Key 'system.cpu.load[*]'; Get-ZbxItem -Host web-01 -Key 'system.cpu.load[all,avg1]'; Get-ZbxItem -Host web-01 -Key 'not a key'");

        // The pattern is matched here (item 2 is only a substring match); the exact key is the server's filter, and the
        // fake answers it with both items.
        Assert.Equal(new ZabbixItemId?[] { 1UL, 1UL, 2UL }, run.Output.Select(item => ((ZabbixItem)item.BaseObject).ItemId));
        JsonElement[] gets = [.. server.ParamsOf("item.get")];
        Assert.Equal("system.cpu.load[*]", gets[0].GetProperty("search").GetProperty("key_").GetString());
        Assert.Equal("system.cpu.load[all,avg1]", gets[1].GetProperty("filter").GetProperty("key_")[0].GetString());
        Assert.Equal(2, gets.Length);
        Assert.StartsWith("ParameterArgumentTransformationError,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IncludeTotalCount_with_First_0_counts_on_the_server_and_writes_no_object()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "\"7\"");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -IncludeTotalCount -First 0 | ForEach-Object { $_.ToString() }");

        Assert.Empty(run.Errors);
        Assert.Equal("Total count: 7", Assert.Single(run.Output).BaseObject);
        Assert.True(Assert.Single(server.ParamsOf("host.get")).GetProperty("countOutput").GetBoolean());
    }

    [Fact]
    public void No_Get_has_a_hashtable_search_or_a_count_switch()
    {
        Assert.Empty(ModuleUnderTest.Zabbix.Cmdlets
            .Where(type => type.GetCustomAttribute<System.Management.Automation.CmdletAttribute>()?.VerbName == System.Management.Automation.VerbsCommon.Get)
            .SelectMany(type => type.GetProperties().Where(property => property.Name is "Search" or "SearchByAny" or "StartSearch" or "ExcludeSearch" or "SearchWildcardsEnabled" or "CountOutput")
                .Select(property => type.Name + "." + property.Name)));
    }

    [Fact]
    public async Task Get_ZbxProblem_Recent_sends_recent_true()
    {
        // The -Recent switch (problem.get's "recent" apibool), emitted the
        // same way -Editable/-Global are (ZabbixCmdletEmitter.EmitGet).
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("problem.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxProblem -Recent");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("problem.get"));
        Assert.True(request.GetProperty("recent").GetBoolean());
    }

    // -Filter is TParameters-typed, so a bare hashtable would reach PowerShell's own built-in hashtable-to-object
    // binder, which is case-insensitive but underscore-blind. ZabbixFilterAttribute<T> (ZabbixPropertyOverrides.cs)
    // routes a Hashtable -Filter argument through ZabbixPropertyOverrides.Apply itself, so a wire-named key like
    // with_hosts binds too.

    [Fact]
    public async Task Get_ZbxHostGroup_Filter_with_hosts_wire_name_binds_the_generated_entitys_WithHosts_property()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"1","name":"Linux servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup -Filter @{ with_hosts = $true }");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("hostgroup.get"));
        Assert.True(request.GetProperty("with_hosts").GetBoolean());
    }

    [Fact]
    public async Task Get_ZbxHost_Filter_ipmi_authtype_a_host_field_goes_into_the_apis_filter_object()
    {
        // A top-level "ipmi_authtype" is not a host.get parameter at all: the server ignores it and returns every host.
        // ipmi_authtype is a HOST field, so the meaning is filter.ipmi_authtype.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Filter @{ ipmi_authtype = 2 }");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("2", request.GetProperty("filter").GetProperty("ipmi_authtype").ToString());
        Assert.False(request.TryGetProperty("ipmi_authtype", out _));
    }

    [Fact]
    public async Task Get_ZbxHost_Filter_host_sends_filter_host_not_a_dropped_key()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Filter @{ host = 'web01-x' }");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("""{"host":"web01-x"}""", request.GetProperty("filter").GetRawText());
    }

    [Fact]
    public async Task Get_ZbxCorrelation_Filter_name_reaches_filter_although_the_read_record_is_not_named_after_the_stem()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("correlation.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxCorrelation -Filter @{ name = 'c1' }");

        Assert.Empty(run.Errors);
        Assert.Equal("""{"name":"c1"}""", Assert.Single(server.ParamsOf("correlation.get")).GetProperty("filter").GetRawText());
    }

    [Fact]
    public async Task Get_ZbxHost_Filter_merges_entity_field_keys_with_an_explicit_filter_entry()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Filter @{ host = 'web01-x'; filter = @{ status = '0' }; limit = 5 }");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("web01-x", request.GetProperty("filter").GetProperty("host").GetString());
        Assert.Equal("0", request.GetProperty("filter").GetProperty("status").ToString());
        Assert.Equal(5, request.GetProperty("limit").GetInt32());
    }

    [Fact]
    public async Task Get_ZbxHost_Filter_with_a_key_neither_the_parameters_nor_the_host_know_is_an_error_naming_the_key()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Filter @{ nosuchkey = 'x' }");

        System.Management.Automation.ErrorRecord error = Assert.Single(run.Errors);
        Assert.Contains("nosuchkey", error.ToString(), StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("host.get"));
    }

    [Fact]
    public async Task Get_ZbxHostGroup_Filter_with_an_already_typed_object_still_works_unchanged()
    {
        // ZabbixFilterAttribute<T> only intercepts a genuine Hashtable argument — an already-typed TParameters
        // value (the typed calling convention) must still pass through untouched.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"1","name":"Linux servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $typed = New-Object Community.Zabbix.Requests.ZabbixHostGroupGetParameters
            $typed.WithHosts = $true
            Get-ZbxHostGroup -Filter $typed
            """);

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("hostgroup.get"));
        Assert.True(request.GetProperty("with_hosts").GetBoolean());
    }

    [Fact]
    public async Task A_service_status_rules_Type_reads_back_as_the_rule_type_enum()
    {
        // The read record's status_rules.type is the same enum the request takes (ZabbixServiceStatusRuleType), not an
        // int: overlay.json's fieldEnums "service.type" names the same family for both.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("service.get", """[{"serviceid":"3","name":"next-s","status_rules":[{"type":"0","limit_value":"1","limit_status":"2","new_status":"3"}]}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("(Get-ZbxService -Id 3 -Include StatusRules).StatusRules[0].Type");

        Assert.Empty(run.Errors);
        Assert.Equal(ZabbixServiceStatusRuleType.AtLeastNWithStatusOrAbove, Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public void Get_ZbxHost_offers_every_current_select_option_host_get_takes()
    {
        // The hand-written Get-ZbxHost offers every select option, DiscoveryData and DiscoveryRules included,,
        // as every generated Get- does from its parameters record. Deprecated options (Obsolete) are the generated cmdlets' only.
        string[] options = [.. typeof(ZabbixHostGetParameters).GetProperties()
            .Where(p => p.Name.StartsWith("Select", StringComparison.Ordinal) && !p.IsDefined(typeof(ObsoleteAttribute), inherit: false)
                && !p.IsDefined(typeof(ZabbixUnsupportedAttribute), inherit: false))
            .Select(p => p.Name)];
        string[] includes = [.. typeof(Community.Zabbix.PowerShell.Commands.GetZbxHostCommand).GetProperty("Include")!
            .GetCustomAttributes(typeof(System.Management.Automation.ValidateSetAttribute), inherit: false)
            .Cast<System.Management.Automation.ValidateSetAttribute>().SelectMany(set => set.ValidValues).Select(name => "Select" + name)];

        Assert.Empty(options.Except(includes));
    }
}
