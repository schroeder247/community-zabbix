// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// A <c>Get-</c>'s <c>-Name</c> is a name, matched exactly as Zabbix stores it (one <c>filter</c>), or a PowerShell
/// wildcard pattern (<c>*</c>, <c>?</c>, backtick escapes, case-insensitive; brackets literal), declared with
/// <c>[SupportsWildcards]</c>, sent as one <c>search</c>, and narrowed on this side where Zabbix's <c>search</c> cannot say it.
/// </summary>
public sealed class NamePatternTests
{
    [Theory]
    [InlineData("web01", "web01", true)]
    [InlineData("web*", "web*", true)]
    [InlineData("web**01", "web*01", true)]
    [InlineData("web0?", "web0*", false)]
    [InlineData("a`*b", "a*b", false)]
    [InlineData("a`?b", "a?b", true)]
    [InlineData("Proxy [a]*", "Proxy [a]*", true)]
    [InlineData("50%_off", "50%_off", true)]
    public void A_written_name_becomes_the_server_pattern_Zabbix_can_search(string written, string server, bool precise)
    {
        ZabbixNamePattern pattern = ZabbixNamePattern.Parse(written);

        Assert.Equal((server, precise), (pattern.Server, pattern.Precise));
    }

    [Theory]
    [InlineData("web0?", "WEB01", true)]
    [InlineData("web0?", "web001", false)]
    [InlineData("Proxy [a]*", "Proxy [a] down", true)]
    [InlineData("Proxy [a]*", "Proxy a down", false)]
    [InlineData("a`*b", "a*b", true)]
    [InlineData("a`*b", "axb", false)]
    [InlineData("web01", "web01", true)]
    [InlineData("web01", "WEB01", false)]
    public void IsMatch_is_PowerShells_own_match_with_literal_brackets(string written, string name, bool matches)
    {
        Assert.Equal(matches, ZabbixNamePattern.Parse(written).IsMatch(name));
    }

    [Fact]
    public void Every_Get_Name_that_takes_a_pattern_declares_SupportsWildcards()
    {
        string[] offenders = [.. ModuleUnderTest.All.SelectMany(module => module.Assembly.GetExportedTypes())
            .Where(t => !t.IsAbstract && t.GetCustomAttribute<CmdletAttribute>() is { VerbName: "Get" })
            .Select(t => (Type: t, Name: t.GetProperty("Name")))
            .Where(c => c.Name?.GetCustomAttributes<ParameterAttribute>().Any(p => p.ParameterSetName == ZabbixParameterSets.ByName) == true
                && c.Name.GetCustomAttribute<SupportsWildcardsAttribute>() is null)
            .Select(c => c.Type.Name)];

        Assert.Empty(offenders);
    }

    [Fact]
    public async Task An_exact_name_is_matched_as_Zabbix_stores_it_in_one_filter()
    {
        // One rule for a name, everywhere: exact, as Zabbix stores it (filter), as the SDK's tree selects a name. The
        // stand-in answers as a server does, the name as stored only.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", request => request.TryGetProperty("filter", out JsonElement filter) && filter.GetProperty("name")[0].GetString() == "Linux servers"
            ? """[{"groupid":"2","name":"Linux servers"}]""" : "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run exact = shell.Invoke("Get-ZbxHostGroup 'Linux servers' -First 3");
        Run other = shell.Invoke("Get-ZbxHostGroup 'linux servers'");

        Assert.Empty(exact.Errors);
        Assert.Single(exact.Output);
        JsonElement sent = server.ParamsOf("hostgroup.get").First();
        Assert.Equal("""["Linux servers"]""", sent.GetProperty("filter").GetProperty("name").GetRawText());
        Assert.Equal(3, sent.GetProperty("limit").GetInt32());
        Assert.False(sent.TryGetProperty("search", out _));
        Assert.Empty(other.Output);
        Assert.StartsWith("ZabbixNameNotFound,", Assert.Single(other.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_name_beside_a_pattern_is_matched_here_exactly_and_the_pattern_ignores_case()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"1","name":"LINUX SERVERS"},{"groupid":"2","name":"Linux servers"},{"groupid":"3","name":"Web nodes"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup 'Linux servers', 'web*'");

        Assert.Empty(run.Errors);
        Assert.Equal(["Linux servers", "Web nodes"], run.Output.Select(o => ((ZabbixHostGroup)o.BaseObject).Name));
        Assert.Equal("""["Linux servers","web*"]""", Assert.Single(server.ParamsOf("hostgroup.get")).GetProperty("search").GetProperty("name").GetRawText());
    }

    [Fact]
    public async Task A_name_resolves_as_Zabbix_stores_it_and_another_case_names_nothing()
    {
        // The resolution compares the names the server answers as stored: WEB-01 does not name web-01.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxHost 'WEB-01' -Confirm:$false");

        Assert.StartsWith("ZabbixReferenceNotFound,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal("""["WEB-01"]""", Assert.Single(server.ParamsOf("host.get")).GetProperty("filter").GetProperty("host").GetRawText());
        Assert.Empty(server.ParamsOf("host.delete"));
    }

    [Fact]
    public async Task A_name_on_a_server_without_the_method_is_refused_before_anything_is_sent()
    {
        // The stand-in is 7.0, and ceprule.get came in 8.0: a name resolves through the typed client, whose version gate
        // refuses, as -Id does, rather than sending the method for the server to refuse.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxCepRule -Name r1 -Confirm:$false; Remove-ZbxCepRule -Id 5 -Confirm:$false");

        Assert.Equal(2, run.Errors.Count);
        Assert.All(run.Errors, error => Assert.StartsWith("ZabbixApi.VersionUnsupported,", error.FullyQualifiedErrorId, StringComparison.Ordinal));
        Assert.Empty(server.ParamsOf("ceprule.get"));
        Assert.Empty(server.ParamsOf("ceprule.delete"));
    }

    [Fact]
    public async Task A_question_mark_widens_the_search_and_is_matched_here_with_Limit_counted_here()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"1","name":"web001"},{"groupid":"2","name":"web01"},{"groupid":"3","name":"web02"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup 'web0?' -First 1");

        Assert.Empty(run.Errors);
        Assert.Equal(["web01"], run.Output.Select(o => ((ZabbixHostGroup)o.BaseObject).Name));
        JsonElement sent = Assert.Single(server.ParamsOf("hostgroup.get"));
        Assert.Equal("""["web0*"]""", sent.GetProperty("search").GetProperty("name").GetRawText());
        // the server's limit is a page of the read (ADR 0033), never the caller's -First, which counts matches here
        Assert.Equal(5_000, sent.GetProperty("limit").GetInt32());
    }

    [Fact]
    public async Task A_name_beside_a_search_parameter_is_matched_here_so_both_must_hold()
    {
        // zbx_db_search joins every field and every pattern with one glue: -Name OR-ed across names would OR the
        // search parameter too. So the server gets the search parameter alone and the names are matched here.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"1","host":"db-01","name":"db-01","description":"linux"},{"hostid":"2","host":"web-01","name":"web-01","description":"linux"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost 'web*' -Description linux");

        Assert.Empty(run.Errors);
        Assert.Equal(["web-01"], run.Output.Select(o => ((ZabbixHost)o.BaseObject).HostName));
        JsonElement sent = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("linux", sent.GetProperty("search").GetProperty("description").GetString());
        Assert.False(sent.GetProperty("search").TryGetProperty("host", out _));
        Assert.False(sent.TryGetProperty("searchByAny", out _));
    }

    [Fact]
    public async Task IncludeTotalCount_beside_a_name_the_server_cannot_match_is_an_estimate()
    {
        // The server counts what it selects (web0*), an upper bound of what 'web0?' matches here: the engine's accuracy
        // below 1 writes it as an estimate.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", "\"4\"");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup 'web0?' -IncludeTotalCount -First 0 | ForEach-Object { $_.ToString() }");

        Assert.Empty(run.Errors);
        Assert.Equal("Estimated total count: 4", Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public async Task Get_ZbxHttpTest_Name_is_searched_by_the_server_as_every_generated_Get_searches_a_name()
    {
        // httptest.get reads searchWildcardsEnabled as every get does (zbx_db_search), so the server matches the pattern.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.get", """[{"httptestid":"1","name":"Login check"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHttpTest 'log* check'");

        Assert.Empty(run.Errors);
        Assert.Equal(["Login check"], run.Output.Select(o => ((ZabbixHttpTest)o.BaseObject).Name));
        JsonElement sent = Assert.Single(server.ParamsOf("httptest.get"));
        Assert.Equal("log* check", sent.GetProperty("search").GetProperty("name")[0].GetString());
        Assert.True(sent.GetProperty("searchWildcardsEnabled").GetBoolean());
        Assert.False(sent.TryGetProperty("filter", out _));
    }

    [Fact]
    public async Task Get_ZbxUserDirectory_Name_is_the_directory_name_not_its_LDAP_host()
    {
        // A directory's name is its name, never its LDAP host (userdirectory.get refuses "host" as a search field on 7.0.31
        // and 8.0.0rc1). Its filter refuses "name" too, so the name is searched and compared here.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("userdirectory.get", """[{"userdirectoryid":"1","name":"corp-ldap","host":"ldap.example"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxUserDirectory corp-ldap");

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("userdirectory.get"));
        Assert.False(sent.TryGetProperty("filter", out _));
        Assert.Equal("""["corp-ldap"]""", sent.GetProperty("search").GetProperty("name").GetRawText());
        Assert.False(sent.GetProperty("search").TryGetProperty("host", out _));
        Assert.Equal("corp-ldap", Assert.IsType<ZabbixUserDirectory>(Assert.Single(run.Output).BaseObject).Name);
    }
}
