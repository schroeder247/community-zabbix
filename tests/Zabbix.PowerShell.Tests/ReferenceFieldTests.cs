// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// A request field that names other objects (<c>-Template</c>, <c>-Group</c>) is sent whole or not at all (on
/// 7.0.31 and 8.0.0): the field REPLACES the object's list on the server, so a name that
/// resolves to nothing must stop the change, never send the part that resolved.
/// </summary>
public sealed class ReferenceFieldTests
{
    [Fact]
    public async Task Set_with_a_template_name_that_matches_nothing_changes_nothing()
    {
        // ZabbixReferenceNotFound is written and no host.update follows: templates [] would unlink every template.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"))).On("template.get", "[]").On("host.update", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHost web-01 -Template 'No such template' -Confirm:$false");

        Assert.StartsWith("ZabbixReferenceNotFound,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("-Template", run.Errors[0].Exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("host.update"));
    }

    [Fact]
    public async Task Set_with_one_group_of_two_unresolved_changes_nothing()
    {
        // -Group 'Linux servers','No such group' must not silently set the host's groups to the one that resolved.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"))).On("hostgroup.get", """[{"groupid":"2","name":"Linux servers"}]""")
              .On("host.update", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHost web-01 -Group 'Linux servers','No such group' -Confirm:$false");

        Assert.Single(run.Errors);
        Assert.Equal(System.Management.Automation.ErrorCategory.ObjectNotFound, run.Errors[0].CategoryInfo.Category);
        Assert.Empty(server.ParamsOf("host.update"));
    }

    [Fact]
    public async Task New_with_a_group_name_that_matches_nothing_creates_nothing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", "[]").On("host.create", """{"hostids":["10090"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxHost zbx-web -Group 'No such group' -Confirm:$false");

        Assert.StartsWith("ZabbixReferenceNotFound,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("host.create"));
    }

    [Fact]
    public async Task One_unresolved_record_of_a_pipeline_stops_only_that_records_change()
    {
        // Per record: the record whose -Group resolves goes ahead, the other one does not.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", parameters => parameters.GetRawText().Contains("Linux servers", StringComparison.Ordinal) ? """[{"groupid":"2","name":"Linux servers"}]""" : "[]")
              .On("host.update", """{"hostids":["1"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            [pscustomobject]@{ HostId = '1'; Group = 'Linux servers' }, [pscustomobject]@{ HostId = '2'; Group = 'No such group' } |
                Set-ZbxHost -Confirm:$false
            """);

        Assert.Single(run.Errors);
        JsonElement update = Assert.Single(server.ParamsOf("host.update"));
        JsonElement request = Assert.Single(update.EnumerateArray());
        Assert.Equal("1", request.GetProperty("hostid").GetString());
        Assert.Equal("2", request.GetProperty("groups").EnumerateArray().Single().GetProperty("groupid").GetString());
    }

    [Fact]
    public async Task Remove_ZbxUserMacro_resolves_a_macro_by_the_macro_itself()
    {
        // Resolution matches the macro, not the description (which would answer "no usermacro is named '{$APP.PORT}'").
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", """[{"hostmacroid":"6","macro":"{$APP.PORT}","description":"the port"}]""")
              .On("usermacro.delete", """{"hostmacroids":["6"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxUserMacro '{$APP.PORT}' -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement lookup = Assert.Single(server.ParamsOf("usermacro.get"));
        Assert.Equal("{$APP.PORT}", lookup.GetProperty("filter").GetProperty("macro").EnumerateArray().Single().GetString());
        Assert.Equal("""["6"]""", Assert.Single(server.ParamsOf("usermacro.delete")).GetRawText());
    }

    [Fact]
    public async Task An_empty_list_given_is_sent_as_an_empty_list()
    {
        // Set-ZbxProxy -Host @() sends the empty list (it clears the proxy's hosts); it is not dropped as if unbound.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("proxy.update", """{"proxyids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxProxy -Id 5 -Host @() -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(Assert.Single(server.ParamsOf("proxy.update")).EnumerateArray());
        Assert.Equal("[]", request.GetProperty("hosts").GetRawText());
    }

    [Fact]
    public async Task A_proxy_named_on_Set_ZbxHost_is_resolved_and_sent_as_its_id()
    {
        // An id field of a globally named object is a reference: -Proxy takes the proxy's name (the host by -Name, as
        // ever), resolved in one proxy.get before host.update.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"))).On("proxy.get", """[{"proxyid":"7","name":"proxy-01"}]""")
              .On("host.update", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHost -Name web-01 -Proxy proxy-01 -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement update = Assert.Single(Assert.Single(server.ParamsOf("host.update")).EnumerateArray());
        Assert.Equal("7", update.GetProperty("proxyid").GetString());
        Assert.Equal("proxy-01", Assert.Single(Assert.Single(server.ParamsOf("proxy.get")).GetProperty("filter").GetProperty("name").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task A_proxy_name_that_matches_nothing_changes_nothing_and_an_id_needs_no_lookup()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"))).On("proxy.get", "[]").On("host.update", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run missing = shell.Invoke("Set-ZbxHost -Id 10084 -Proxy 'No such proxy' -Confirm:$false");
        int lookups = server.ParamsOf("proxy.get").Count();
        // The id field's own name is the alias the pipeline binds; it still takes an id, which needs no proxy.get.
        Run byId = shell.Invoke("Set-ZbxHost -Id 10084 -ProxyId 9 -Confirm:$false");

        Assert.StartsWith("ZabbixReferenceNotFound,", Assert.Single(missing.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("-Proxy", missing.Errors[0].Exception.Message, StringComparison.Ordinal);
        Assert.Empty(byId.Errors);
        Assert.Equal(lookups, server.ParamsOf("proxy.get").Count());
        Assert.Equal("9", Assert.Single(Assert.Single(server.ParamsOf("host.update")).EnumerateArray()).GetProperty("proxyid").GetString());
    }

    [Fact]
    public async Task A_piped_proxy_is_the_proxy_of_the_host_New_ZbxHost_creates_and_a_piped_hosts_proxy_is_not_sent_back()
    {
        // A record binds a reference only to its own object (ZabbixPipedRecord): a proxy's ProxyId is its proxy, a host's
        // ProxyId is the host's field, which Set-ZbxHost must not send back as a change.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"2","name":"Linux servers"}]""").On("host.create", """{"hostids":["10090"]}""")
              .On("host.get", """[{"hostid":"10084","host":"web-01","proxyid":"7"}]""").On("host.update", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run created = shell.Invoke("[Community.Zabbix.ZabbixProxy]@{ proxyid = '7'; name = 'proxy-01' } | New-ZbxHost -Name web-09 -Group 'Linux servers' -Confirm:$false");
        Run changed = shell.Invoke("Get-ZbxHost -Name web-01 | Set-ZbxHost -Description d -Confirm:$false");

        Assert.Empty(created.Errors);
        Assert.Empty(changed.Errors);
        Assert.Equal("7", Assert.Single(server.ParamsOf("host.create")).GetProperty("proxyid").GetString());
        JsonElement update = Assert.Single(Assert.Single(server.ParamsOf("host.update")).EnumerateArray());
        Assert.False(update.TryGetProperty("proxyid", out _), update.GetRawText());
    }

    [Fact]
    public async Task An_owner_is_taken_as_a_user_by_name_and_an_id_through_its_alias_needs_no_lookup()
    {
        // A dashboard's, a map's and a report's owner is -Owner, the frontend's label: -User is the users they are shared
        // with or sent to. A name is resolved in one user.get that filters by it (Connect-ZbxServer's credential check is
        // a user.get of its own); UserId, the alias a piped record binds, still takes an id.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("user.get", """[{"userid":"4","username":"jdoe"}]""").On("map.create", """{"sysmapids":["3"]}""")
              .On("map.get", """[{"sysmapid":"3","name":"Office map"}]""").On("report.get", """[{"reportid":"5","name":"Weekly ops summary"}]""")
              .On("report.update", """{"reportids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run created = shell.Invoke("New-ZbxMap -Name 'Office map' -Width 800 -Height 600 -Owner jdoe -Confirm:$false");
        Run changed = shell.Invoke("Set-ZbxReport -Id 5 -UserId 9 -Confirm:$false");

        Assert.Empty(created.Errors);
        Assert.Empty(changed.Errors);
        JsonElement lookup = Assert.Single(server.ParamsOf("user.get"), call => call.TryGetProperty("filter", out JsonElement filter) && filter.TryGetProperty("username", out _));
        Assert.Equal("jdoe", Assert.Single(lookup.GetProperty("filter").GetProperty("username").EnumerateArray()).GetString());
        Assert.Equal("4", Assert.Single(server.ParamsOf("map.create")).GetProperty("userid").GetString());
        Assert.Equal("9", Assert.Single(Assert.Single(server.ParamsOf("report.update")).EnumerateArray()).GetProperty("userid").GetString());
    }

    [Fact]
    public async Task A_piped_user_owns_the_dashboard_New_creates_and_a_piped_maps_owner_is_not_sent_back()
    {
        // A user record binds -Owner by its UserId, its own id; a map's UserId is the map's field, which Set-ZbxMap must
        // not send back as a change (ZabbixPipedRecord).
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("dashboard.create", """{"dashboardids":["6"]}""").On("dashboard.get", """[{"dashboardid":"6","name":"Ops overview","userid":"4"}]""")
              .On("map.get", """[{"sysmapid":"3","name":"Office map","userid":"7"}]""").On("map.update", """{"sysmapids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run created = shell.Invoke("[Community.Zabbix.ZabbixUser]@{ userid = '4'; username = 'jdoe' } | New-ZbxDashboard -Name 'Ops overview' -Page @{} -Confirm:$false");
        Run changed = shell.Invoke("Get-ZbxMap -Name 'Office map' | Set-ZbxMap -Width 1200 -Confirm:$false");

        Assert.Empty(created.Errors);
        Assert.Empty(changed.Errors);
        Assert.Equal("4", Assert.Single(server.ParamsOf("dashboard.create")).GetProperty("userid").GetString());
        Assert.DoesNotContain(server.ParamsOf("user.get"), call => call.TryGetProperty("filter", out JsonElement filter) && filter.TryGetProperty("username", out _));
        JsonElement update = Assert.Single(Assert.Single(server.ParamsOf("map.update")).EnumerateArray());
        Assert.Equal(1200, update.GetProperty("width").GetInt32());
        Assert.False(update.TryGetProperty("userid", out _), update.GetRawText());
    }

    [Fact]
    public async Task New_ZbxUser_takes_its_role_by_name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("role.get", """[{"roleid":"1","name":"User role"}]""").On("usergroup.get", """[{"usrgrpid":"8","name":"Operators"}]""")
              .On("user.create", """{"userids":["4"]}""").On("user.get", """[{"userid":"4","username":"jdoe"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxUser -UserName jdoe -Password (ConvertTo-SecureString 'Chang3-me!' -AsPlainText -Force) -Role 'User role' -UserGroup Operators -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal("1", Assert.Single(server.ParamsOf("user.create")).GetProperty("roleid").GetString());
    }

    [Theory]
    [InlineData("'web-01'", null, "web-01")]
    [InlineData("'10084'", 10084UL, null)]
    [InlineData("'+10084'", null, "+10084")]
    [InlineData("' 10084 '", null, " 10084 ")]
    [InlineData("'10084' + [char]0", null, "10084\0")]
    [InlineData("10084", 10084UL, null)]
    [InlineData("[pscustomobject]@{ HostId = 7 }", 7UL, null)]
    public void A_reference_casts_from_a_name_an_id_or_a_row_carrying_the_id(string value, ulong? id, string? name)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"[Community.Zabbix.PowerShell.ZabbixReference[Community.Zabbix.ZabbixHost]]({value})");

        Assert.Empty(run.Errors);
        var reference = Assert.IsType<ZabbixReference<ZabbixHost>>(Assert.Single(run.Output).BaseObject);
        Assert.Equal(id, reference.Id);
        Assert.Equal(name, reference.Name);
    }

    [Fact]
    public async Task A_script_function_takes_a_reference_by_name_or_by_the_object()
    {
        // The type is in every syntax line, so a function that wraps a command declares it and takes what the command takes.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            function Show-Target { param([Community.Zabbix.PowerShell.ZabbixReference[Community.Zabbix.ZabbixHost]] $Target) "$Target" }
            Show-Target web-01
            Show-Target (Get-ZbxHost -Id 10084)
            """);

        Assert.Empty(run.Errors);
        Assert.Equal(["'web-01'", "10084"], run.Output.Select(o => o.ToString()));
    }
}
