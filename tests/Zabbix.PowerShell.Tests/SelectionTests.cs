// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>Ids, references, the <c>Get-</c> base's parameter sets, and completion.</summary>
public sealed class SelectionTests
{
    [Fact]
    public async Task A_bad_id_fails_at_binding()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Id web01");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("CannotConvertArgumentNoMessage,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("web01", error.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("host.get"));
    }

    [Fact]
    public async Task Get_selects_by_id_by_name_by_wildcard_or_by_the_typed_parameters()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "Zabbix server")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            Get-ZbxHost -Id 10084, 10085
            Get-ZbxHost 'Zabbix server', web01
            Get-ZbxHost 'web*' -First 5
            Get-ZbxHost -Filter ([Community.Zabbix.Requests.ZabbixHostGetParameters]@{ Limit = 2 })
            Get-ZbxHost
            """);

        // web01 matched nothing: one ObjectNotFound naming it (Get-Service's rule for a name without a wildcard).
        Assert.Equal("web01", Assert.Single(run.Errors).TargetObject);
        Assert.Equal(5, run.Output.Count);
        JsonElement[] calls = [.. server.ParamsOf("host.get")];
        // -Id selects by the entity's own top-level *ids option (hostids), not
        // filter.hostid — host.get's own ZabbixEntityShape (used by both this hand-written Get-ZbxHost and
        // New-/Set-ZbxHost's readback) carries HostIds, same as every generated entity's shape does when it has one.
        Assert.Equal("""["10084","10085"]""", calls[0].GetProperty("hostids").GetRawText());
        Assert.False(calls[0].TryGetProperty("filter", out _));
        // Names with no wildcard are one filter, each matched exactly, as Zabbix stores it.
        Assert.Equal("""["Zabbix server","web01"]""", calls[1].GetProperty("filter").GetProperty("host").GetRawText());
        Assert.False(calls[1].TryGetProperty("search", out _));
        Assert.Equal("""["web*"]""", calls[2].GetProperty("search").GetProperty("host").GetRawText());
        Assert.True(calls[2].GetProperty("searchWildcardsEnabled").GetBoolean());
        Assert.Equal(5, calls[2].GetProperty("limit").GetInt32());
        Assert.Equal(2, calls[3].GetProperty("limit").GetInt32());
        Assert.False(calls[4].TryGetProperty("filter", out _));
        Assert.IsType<ZabbixHost>(run.Output[0].BaseObject);
    }

    [Fact]
    public async Task Host_names_complete_from_a_bounded_search_for_the_word_once_per_word()
    {
        // Completion asks for the names starting with the word (not for every host to offer a few names), at most
        // ZabbixCompletion.Limit of them, and keeps each word's answer for a minute.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "Zabbix server"), ("10085", "web01"), ("10086", "web02")));
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.StopTheClock();

        string[] first = Complete(shell, "Get-ZbxHost -Name we");
        string[] again = Complete(shell, "Get-ZbxHost -Name WE");
        string[] second = Complete(shell, "Get-ZbxHost -Name Zab");

        Assert.Equal(["web01", "web02"], first);
        Assert.Equal(first, again);
        Assert.Equal(["'Zabbix server'"], second);
        JsonElement[] fetches = [.. server.ParamsOf("host.get")];
        Assert.Equal(2, fetches.Length);
        Assert.Equal("""["hostid","host"]""", fetches[0].GetProperty("output").GetRawText());
        Assert.Equal("""["we"]""", fetches[0].GetProperty("search").GetProperty("host").GetRawText());
        Assert.True(fetches[0].GetProperty("startSearch").GetBoolean());
        Assert.Equal(ZabbixCompletion.Limit, fetches[0].GetProperty("limit").GetInt32());
        Assert.Equal("""["Zab"]""", fetches[1].GetProperty("search").GetProperty("host").GetRawText());
    }

    [Fact]
    public async Task A_completion_that_fails_offers_nothing_and_warns_on_the_next_command()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Error(-32500, "Application error.", "No permissions to call \\\"host.get\\\"."));
        using Shell shell = Shell.Open();
        shell.Connect(server);
        shell.StopTheClock();

        string[] offered = Complete(shell, "Get-ZbxHost -Name we");
        Run next = shell.Invoke("Get-ZbxApiInfo | ForEach-Object Version");

        Assert.Empty(offered);
        Assert.Contains(next.Warnings, warning => warning.StartsWith("Completing host names on", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Connection_names_complete_from_the_context()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server, "-Name prod");
        shell.Connect(server, "-Name test");

        Assert.Equal(["prod"], Complete(shell, "Get-ZbxHost -Connection pr"));
    }

    private static string[] Complete(Shell shell, string input)
    {
        CommandCompletion completion = shell.Complete(input);
        return [.. completion.CompletionMatches.Select(match => match.CompletionText)];
    }

    [Fact]
    public async Task First_is_the_servers_limit_and_Skip_passes_over_what_it_sent()
    {
        // The engine's paging: Get-ZbxItem | Select-Object -First 1 downloaded every item; -First 1 asks for one.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("1", "a"), ("2", "b"), ("3", "c"))).On("template.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run first = shell.Invoke("Get-ZbxHost -First 2");
        Run skipped = shell.Invoke("Get-ZbxTemplate -First 1 -Skip 2");
        Run host = shell.Invoke("Get-ZbxHost -Skip 1 | ForEach-Object HostId");

        Assert.Empty(first.Errors);
        Assert.Equal(2, server.ParamsOf("host.get").First().GetProperty("limit").GetInt32());
        Assert.Equal(3, server.ParamsOf("template.get").Single().GetProperty("limit").GetInt32());
        Assert.Empty(skipped.Errors);
        Assert.Equal(["2", "3"], host.Output.Select(o => o.BaseObject.ToString()));
    }

    [Fact]
    public async Task IncludeTotalCount_writes_the_count_of_the_whole_selection_before_the_objects()
    {
        // about_Functions_CmdletBindingAttribute: "the number of objects in the data set (an integer) followed by the
        // objects".
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", request => request.TryGetProperty("countOutput", out _) ? "\"42\"" : FakeZabbix.Hosts(("1", "a")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -First 1 -IncludeTotalCount");

        Assert.Empty(run.Errors);
        Assert.Equal(2, run.Output.Count);
        Assert.Equal(42UL, run.Output[0].BaseObject);
        Assert.IsType<ZabbixHost>(run.Output[1].BaseObject);
    }

    [Theory]
    [InlineData("Get-ZbxProxy -Id 0", false)]
    [InlineData("Get-ZbxProxy -Id 0, 0 -First 1", false)]
    [InlineData("$null | Get-ZbxProxy", true)]
    [InlineData("0 | Get-ZbxProxy", true)]
    [InlineData("0 | Get-ZbxProxy -First 1", true)]
    [InlineData("[pscustomobject]@{ ProxyId = 0 } | Get-ZbxProxy", true)]
    public async Task What_names_no_object_reads_none_never_every_object(string script, bool refused)
    {
        // 0 is Zabbix's id for none (a host the server monitors has proxyid 0): an -Id of zeros reads nothing, and a piped
        // $null, 0 or record whose ids are all 0 is refused as the binder refuses an object no parameter takes. Before,
        // each of them sent proxy.get {}, which answers every proxy.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("proxy.get", """[{"proxyid":"5","name":"proxy-01"},{"proxyid":"6","name":"proxy-02"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.Empty(server.ParamsOf("proxy.get"));
        Assert.Empty(run.Output);
        if (refused) Assert.StartsWith("InputObjectNotBound,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        else Assert.Empty(run.Errors);
    }

    [Fact]
    public async Task An_Id_of_zeros_counts_nothing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxProxy -Id 0 -IncludeTotalCount | ForEach-Object { $_.ToString() }");

        Assert.Empty(run.Errors);
        Assert.Equal("Total count: 0", Assert.Single(run.Output).BaseObject);
        Assert.Empty(server.ParamsOf("proxy.get"));
    }

    [Fact]
    public async Task The_proxy_of_a_host_the_server_monitors_is_none()
    {
        // The host's ProxyId 0 binds Get-ZbxProxy -Id by property name, and it is all the host says about a proxy.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01","name":"web-01","status":"0","monitored_by":"0","proxyid":"0","proxy_groupid":"0","assigned_proxyid":"0"}]""");
        server.On("proxy.get", """[{"proxyid":"5","name":"proxy-01"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost web-01 | Get-ZbxProxy");

        Assert.StartsWith("InputObjectNotBound,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(run.Output);
        Assert.Empty(server.ParamsOf("proxy.get"));
    }

    [Fact]
    public async Task Each_piped_record_selects_by_what_it_carries_not_by_what_the_one_before_carried()
    {
        // The engine resets a parameter a record bound by property name before the next record binds, but leaves its key
        // in MyInvocation.BoundParameters: the second row, which binds nothing, read as if it had bound -Id, and its
        // empty -Id read every host.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ HostId = '10084' }, [pscustomobject]@{ Name = 'web-02' } | Get-ZbxHost");

        Assert.Empty(run.Errors);
        JsonElement[] calls = [.. server.ParamsOf("host.get")];
        Assert.Equal(2, calls.Length);
        Assert.Equal("""["10084"]""", calls[0].GetProperty("hostids").GetRawText());
        Assert.Equal("""["web-02"]""", calls[1].GetProperty("filter").GetProperty("host").GetRawText());
        Assert.False(calls[1].TryGetProperty("hostids", out _));
    }

    [Fact]
    public async Task Get_ZbxHost_takes_every_object_filter_host_get_has_and_a_piped_proxy_selects_its_hosts()
    {
        // Get-ZbxHost is generated as every Get- is: a proxy piped to it binds -Proxy by its ProxyId, so it reads the hosts
        // behind the proxy, never the hosts named after it.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("proxy.get", """[{"proxyid":"5","name":"proxy-01"}]""").On("host.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxProxy -Id 5 | Get-ZbxHost; Get-ZbxHost -Template 10001");

        Assert.Empty(run.Errors);
        JsonElement[] calls = [.. server.ParamsOf("host.get")];
        Assert.Equal("""["5"]""", calls[0].GetProperty("proxyids").GetRawText());
        Assert.False(calls[0].TryGetProperty("filter", out _));
        Assert.Equal("""["10001"]""", calls[1].GetProperty("templateids").GetRawText());
    }

    [Fact]
    public async Task A_Zabbix_record_of_another_object_is_not_a_name_to_select_by()
    {
        // A user names a user: piped to Get-ZbxHost, which filters by no user, it binds nothing, and its Name is not a
        // host's to read. (A proxy, which Get-ZbxHost filters by, reads the hosts behind it.)
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10090", "jdoe")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[Community.Zabbix.ZabbixUser]@{ userid = '4'; username = 'jdoe' } | Get-ZbxHost");

        Assert.StartsWith("InputObjectNotBound,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("ZabbixUser", run.Errors[0].Exception.Message, StringComparison.Ordinal);
        Assert.Empty(run.Output);
        Assert.Empty(server.ParamsOf("host.get"));
    }

    [Fact]
    public async Task First_counts_the_objects_an_Id_selects()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("valuemap.get", """[{"valuemapid":"13","name":"a"},{"valuemapid":"14","name":"b"},{"valuemapid":"15","name":"c"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxValueMap -Id 13, 14, 15 -First 1");

        Assert.Empty(run.Errors);
        Assert.Equal(13UL, ((ZabbixValueMap)Assert.Single(run.Output).BaseObject).ValueMapId);
        Assert.Equal("""["13","14","15"]""", Assert.Single(server.ParamsOf("valuemap.get")).GetProperty("valuemapids").GetRawText());
    }

    [Fact]
    public async Task First_counts_across_every_piped_record()
    {
        // Each piped name is its own read: -First is what the whole command writes, and a record after it is reached is
        // not read at all. A read asks the server for no more than -First can still let through.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("valuemap.get", """[{"valuemapid":"13","name":"Alarm state"},{"valuemapid":"14","name":"APC Battery status"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'A*', 'C*' | Get-ZbxValueMap -First 1");

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
        JsonElement sent = Assert.Single(server.ParamsOf("valuemap.get"));
        Assert.Equal("""["A*"]""", sent.GetProperty("search").GetProperty("name").GetRawText());
        Assert.Equal(1, sent.GetProperty("limit").GetInt32());
    }

    [Theory]
    [InlineData("Mfa", "mfa", "mfaid")]
    [InlineData("UserDirectory", "userdirectory", "userdirectoryid")]
    public async Task A_name_the_gets_filter_refuses_is_searched_and_matched_exactly(string noun, string api, string idField)
    {
        // mfa.get and userdirectory.get refuse filter.name ("unexpected parameter"): a name is one search with wildcards
        // enabled, which compares the whole name ignoring case, and what it answers is narrowed here to the name as written.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On($"{api}.get", $$"""[{"{{idField}}":"1","name":"Duo"},{"{{idField}}":"2","name":"DUO"}]""")
            .On($"{api}.delete", $$"""{"{{idField}}s":["1"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run read = shell.Invoke($"Get-Zbx{noun} Duo | ForEach-Object Name");
        Run removed = shell.Invoke($"Remove-Zbx{noun} -Name Duo -Confirm:$false");

        Assert.Empty(read.Errors);
        Assert.Equal(["Duo"], read.Output.Select(o => o.BaseObject.ToString()));
        Assert.Empty(removed.Errors);
        Assert.Equal("""["1"]""", Assert.Single(server.ParamsOf($"{api}.delete")).GetRawText());
        JsonElement[] gets = [.. server.ParamsOf($"{api}.get")];
        Assert.Equal(2, gets.Length);
        Assert.All(gets, sent =>
        {
            Assert.False(sent.TryGetProperty("filter", out _));
            Assert.Equal("""["Duo"]""", sent.GetProperty("search").GetProperty("name").GetRawText());
            Assert.True(sent.GetProperty("searchWildcardsEnabled").GetBoolean());
            Assert.True(sent.GetProperty("searchByAny").GetBoolean());
        });
    }
}
