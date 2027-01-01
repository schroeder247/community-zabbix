// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.PowerShell.Commands;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>The active-proxy client: <c>Start-ZbxActiveProxy</c>, <c>Get-/Stop-ZbxSession</c>, <c>Get-ZbxSessionLog</c>, <c>Receive-ZbxProxyConfig</c>, <c>Send-ZbxProxyData</c>, the history/data constructors, and the PowerShellProxy sample's session.</summary>
public sealed class ProxyClientCommandsTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Start_ZbxActiveProxy_starts_a_session_Get_ZbxActiveProxy_finds_by_name()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        TaskCompletionSource<string> arrived = server.ExpectArrival();
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false -PassThru");
            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            Assert.Equal("probe", session.Name);
            Assert.Equal("zbx-proxy", session.ProxyName);

            Assert.Contains("\"request\":\"proxy config\"", await arrived.Task.WaitAsync(Guard, TestContext.Current.CancellationToken), StringComparison.Ordinal);

            Run found = shell.Invoke("Get-ZbxSession probe");
            Assert.Same(session, Assert.Single(found.Output).BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Set_ZbxActiveProxy_retunes_the_running_sessions_refresh_interval()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -RefreshInterval 00:01:00 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            Assert.Equal(TimeSpan.FromMinutes(1), session.RefreshInterval);

            Run retuned = shell.Invoke("Set-ZbxActiveProxy probe 5 -Confirm:$false -PassThru");

            Assert.Empty(retuned.Errors);
            Assert.Same(session, Assert.Single(retuned.Output).BaseObject);
            Assert.Equal(TimeSpan.FromSeconds(5), session.RefreshInterval);
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Set_ZbxActiveProxy_of_an_unknown_name_is_one_non_terminating_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Set-ZbxActiveProxy nope 5 -Confirm:$false");

        Assert.Contains("ZabbixActiveProxyNotFound", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_ZbxActiveProxy_removes_the_session_so_Get_ZbxActiveProxy_no_longer_finds_it()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false");

            Run stopped = shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            Assert.Empty(stopped.Errors);

            Run after = shell.Invoke("Get-ZbxSession probe");
            Assert.Contains("ZabbixSessionNotFound", Assert.Single(after.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void Get_ZbxActiveProxy_of_an_unknown_name_is_one_non_terminating_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Get-ZbxSession nope");

        Assert.Empty(run.Output);
        Assert.Contains("ZabbixSessionNotFound", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_ZbxActiveProxyLog_returns_the_session_s_ring_buffer_after_a_pull()
    {
        FakeTrapper server = FakeTrapper.Start();
        // A reply that actually changes the held configuration (a bare "{}" merges to nothing and logs nothing): the
        // uplink logs ProxyConfigReceived only when the merge produced something different from what was held.
        server.On("proxy config", """{"data":{"hosts":[{"hostid":1,"host":"h1","name":"h1","status":0}]}}""");
        TaskCompletionSource<string> arrived = server.ExpectArrival();
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -Confirm:$false");
            await arrived.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);

            // The session's own loop runs off any command's pipeline: poll until its log line lands (bounded by Guard).
            DateTime deadline = DateTime.UtcNow + Guard;
            Run log;
            do
            {
                log = shell.Invoke("Get-ZbxSessionLog probe");
            } while (log.Output.Count == 0 && DateTime.UtcNow < deadline);

            Assert.Empty(log.Errors);
            Assert.NotEmpty(log.Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Receive_ZbxProxyConfig_pulls_the_configuration_once_with_no_session()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        using Shell shell = Shell.Open();
        try
        {
            Run run = shell.Invoke($"Receive-ZbxProxyConfig zbx-proxy '127.0.0.1:{server.Port}'");

            Assert.Empty(run.Errors);
            var config = Assert.IsType<ZabbixProxyConfiguration>(Assert.Single(run.Output).BaseObject);
            Assert.Equal(0, config.ConfigurationRevision);
            using JsonDocument revision = JsonDocument.Parse("""{"config_revision":17,"data":{}}""");
            var held = config.Merge(revision.RootElement);
            Run next = shell.Invoke($"Receive-ZbxProxyConfig zbx-proxy '127.0.0.1:{server.Port}' -Held $held",
                new Dictionary<string, object?> { ["held"] = held });
            Assert.Empty(next.Errors);
            Assert.Equal(17, Assert.IsType<ZabbixProxyConfiguration>(Assert.Single(next.Output).BaseObject).ConfigurationRevision);
            Assert.Equal([0L, 17L], server.FramesOf("proxy config").Select(frame => frame.GetProperty("config_revision").GetInt64()));
            Assert.Empty(shell.Context.Sessions.All);                       // no session: one call, no bookkeeping left behind
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Send_ZbxProxyData_pushes_history_and_returns_the_server_s_answer()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy data", """{"response":"success","info":"processed: 1; failed: 0; total: 1; seconds spent: 0.000100"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run run = shell.Invoke($"""
                $item = New-ZbxProxyHistoryItem -ItemId 42 -Value '7'
                Send-ZbxProxyData zbx-proxy '127.0.0.1:{server.Port}' $item
                """);

            Assert.Empty(run.Errors);
            var response = Assert.IsType<ZabbixProxyResponse>(Assert.Single(run.Output).BaseObject);
            Assert.True(response.IsSuccess);
            Assert.Single(server.FramesOf("proxy data"));
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Send_ZbxProxyData_Version_announces_that_version()
    {
        // A fixed 7.4 announcement is refused by 7.0.31, "current proxy version is not supported by server".
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy data", """{"response":"success","info":"processed: 1; failed: 0; total: 1; seconds spent: 0.000100"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run run = shell.Invoke($"""
                New-ZbxProxyHistoryItem -ItemId 42 -Value '7' | Send-ZbxProxyData zbx-proxy '127.0.0.1:{server.Port}' -Version 7.0.0
                """);

            Assert.Empty(run.Errors);
            Assert.Equal("7.0.0", Assert.Single(server.FramesOf("proxy data")).GetProperty("version").GetString());
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Send_ZbxProxyData_WhatIf_sends_nothing()
    {
        // It writes values into the server's history, so it takes -WhatIf like Send-ZbxData.
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy data", """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run run = shell.Invoke($"""
                $item = New-ZbxProxyHistoryItem -ItemId 42 -Value '7'
                Send-ZbxProxyData zbx-proxy '127.0.0.1:{server.Port}' $item -WhatIf
                """);

            Assert.Empty(run.Errors);
            Assert.Empty(run.Output);
            Assert.Empty(server.FramesOf("proxy data"));
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void New_ZbxHistoryValue_builds_a_history_item_with_the_given_id_and_value()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("New-ZbxProxyHistoryItem -ItemId 100 -Value '42' -Clock 1000 -Ns 500 -Id 1");

        var item = Assert.IsType<ZabbixProxyHistoryItem>(Assert.Single(run.Output).BaseObject);
        Assert.Equal((100UL, "42", DateTimeOffset.FromUnixTimeSeconds(1000).AddTicks(5), 1L), (item.ItemId, item.Value, item.Clock, item.Sequence));
    }

    [Fact]
    public void New_ZbxHistoryDataEntry_auto_assigns_a_sequence_id_when_omitted()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("1..3 | ForEach-Object { New-ZbxProxyHistoryItem -ItemId 1 -Value \"$_\" }");

        var items = run.Output.Select(o => (ZabbixProxyHistoryItem)o.BaseObject).ToArray();
        Assert.Equal(3, items.Length);
        Assert.Equal(3, items.Select(i => i.Sequence).Distinct().Count());  // each entry gets its own sequence
    }

    [Fact]
    public void New_ZbxProxyHistoryItem_never_stamps_two_entries_alike_across_calls()
    {
        // History keys a value on (itemid, clock, ns): on a frozen clock, each call of the runspace still gets its own
        // instant, from the stamp Send-ZbxData and Write-ZbxProxyHistory take theirs from.
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_790_000_000));
        using Shell shell = Shell.Open();
        shell.Context.Time = clock;

        DateTimeOffset[] stamps = [.. Enumerable.Range(0, 3).Select(i =>
            Assert.IsType<ZabbixProxyHistoryItem>(Assert.Single(shell.Invoke($"New-ZbxProxyHistoryItem -ItemId 1 -Value {i}").Output).BaseObject).Clock)];

        Assert.Equal(3, stamps.Distinct().Count());
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_790_000_000), stamps[0]);
    }

    [Fact]
    public void New_ZbxProxyData_builds_a_page_of_the_given_history()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            $item = New-ZbxProxyHistoryItem -ItemId 1 -Value 'x' -Clock 1 -Ns 0 -Id 1
            New-ZbxProxyData @($item)
            """);

        Assert.Empty(run.Errors);
        var page = Assert.IsType<ZabbixProxyDataPage>(Assert.Single(run.Output).BaseObject);
        Assert.Equal("x", Assert.Single(page.History!).Value);
        Assert.Null(page.Discovery);
    }

    [Fact]
    public async Task Register_ZbxProxyDataProvider_of_an_active_proxy_s_page_reaches_the_server_on_the_next_refresh_tick()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        server.On("proxy data", """{"response":"success"}""");
        TaskCompletionSource<string> arrived = server.ExpectArrival();
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -RefreshInterval 00:00:00.050 -Confirm:$false");
            await arrived.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);

            Run registered = shell.Invoke("""
                Register-ZbxProxyDataProvider probe { [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new(1, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), 'provided'))) } -PassThru
                """);
            Assert.Empty(registered.Errors);

            JsonElement frame = await WaitForAsync(server, "proxy data", static frame => frame.TryGetProperty("history data", out _));
            Assert.Equal("provided", frame.GetProperty("history data")[0].GetProperty("value").GetString());
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task An_active_proxy_session_whose_uploads_the_server_disables_holds_and_probes_without_asking_its_providers()
    {
        // The SDK's active proxy behind the session: upload: disabled holds the uploads and probes with an empty page until
        // the server enables them, rather than sending a full page every tick, refused every time. The server disables them at
        // the first page with a value, and not at an empty page sent before the provider is registered.
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        server.On("proxy data", frame => frame.TryGetProperty("history data", out _)
            ? """{"upload":"disabled","response":"failed"}"""
            : server.FramesOf("proxy data").Any(static earlier => earlier.TryGetProperty("history data", out _))
                ? """{"upload":"disabled","response":"success"}"""
                : """{"upload":"enabled","response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -RefreshInterval 00:00:00.050 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            shell.Invoke("Register-ZbxProxyDataProvider probe { [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new(1, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), 'refused'))) }");

            await WaitForAsync(server, "proxy data", static frame => frame.TryGetProperty("history data", out _));
            // The proxy can poll before registration. Only an empty poll after the refused page proves it is held.
            await WaitForAsync(server, "proxy data", static frame => !frame.TryGetProperty("history data", out _),
                after: static frame => frame.TryGetProperty("history data", out _));

            Assert.True(session.IsHeld);
            Assert.Single(server.FramesOf("proxy data"), static frame => frame.TryGetProperty("history data", out _));
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Register_ZbxProxyDataProvider_of_an_active_proxy_hands_ArgumentList_to_the_scriptblock_after_the_configuration()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        server.On("proxy data", """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -RefreshInterval 00:00:00.050 -Confirm:$false");
            Run registered = shell.Invoke("""
                Register-ZbxProxyDataProvider probe {
                    param($config, $value)
                    [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new(1, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), "$($config.GetType().Name): $value")))
                } -ArgumentList 'handed over'
                """);
            Assert.Empty(registered.Errors);

            JsonElement frame = await WaitForAsync(server, "proxy data", static frame => frame.TryGetProperty("history data", out _));
            Assert.Equal("ZabbixProxyConfiguration: handed over", frame.GetProperty("history data")[0].GetProperty("value").GetString());
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Theory]
    // A property the checks don't read, holding a typographic quote (PowerShell's too) and a subexpression.
    [InlineData("""{"name":"web","url":"https://web.example/","note":"’$($env:ZBX_SAMPLE_INJECTED=1)’"}""")]
    // An address with a typographic quote, which [uri] takes.
    [InlineData("""{"name":"web","url":"https://web.example/it’s"}""")]
    public async Task The_proxy_sample_reads_its_inventory_as_data_and_runs_none_of_it(string site)
    {
        // samples/PowerShellProxy/CustomProxy.ps1 against a server of the test's, whose configuration holds the sample's
        // discovery rule: the rule's value is the inventory's site, and nothing in the file ran or broke the provider.
        string folder = Directory.CreateTempSubdirectory("zbx-sample-proxy-").FullName;
        string inventory = Path.Combine(folder, "inventory.json");
        await File.WriteAllTextAsync(inventory, $$"""{"sites":[{{site}}]}""", TestContext.Current.CancellationToken);
        string sample = Path.Combine(ModuleUnderTest.RepositoryRoot, "samples", "PowerShellProxy", "CustomProxy.ps1");
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", """
            {"full_sync":1,"config_revision":1,"data":{
            "hosts":{"fields":["hostid","host","status","name"],"data":[[100,"sites",0,"sites"]]},
            "items":{"fields":["itemid","type","hostid","key_","delay","status","timeout"],"data":[[1,10,100,"sites.discovery","1m",0,""]]}}}
            """);
        server.On("proxy data", """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"& '{sample}' -Server '127.0.0.1:{server.Port}' -ProxyName probe -Inventory '{inventory}' -RefreshInterval 00:00:00.050");
            Assert.Empty(started.Errors);

            JsonElement frame = await WaitForAsync(server, "proxy data", static frame => frame.TryGetProperty("history data", out _));
            Assert.Equal("""[{"{#SITE}":"web"}]""", frame.GetProperty("history data")[0].GetProperty("value").GetString());
            Assert.Null(Environment.GetEnvironmentVariable("ZBX_SAMPLE_INJECTED"));
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("site.http.status[web]")]
    [InlineData("site.http.time[web]")]
    public async Task The_proxy_sample_reports_a_site_it_cannot_reach_as_not_supported_with_the_reason_as_its_C_sharp_twin_does(string key)
    {
        // samples/CustomProxy answers ZabbixAgentAnswer.NotSupported with the failure's message when the request throws; the
        // script's row for the same site is not supported too (state 1) and carries the reason, never a status of 0.
        string folder = Directory.CreateTempSubdirectory("zbx-sample-proxy-").FullName;
        string inventory = Path.Combine(folder, "inventory.json");
        await File.WriteAllTextAsync(inventory, "{\"sites\":[{\"name\":\"web\",\"url\":\"http://127.0.0.1:" + ClosedPorts.Next() + "/\"}]}", TestContext.Current.CancellationToken);
        string sample = Path.Combine(ModuleUnderTest.RepositoryRoot, "samples", "PowerShellProxy", "CustomProxy.ps1");
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", $$"""
            {"full_sync":1,"config_revision":1,"data":{
            "hosts":{"fields":["hostid","host","status","name"],"data":[[100,"sites",0,"sites"]]},
            "items":{"fields":["itemid","type","hostid","key_","delay","status","timeout"],"data":[[1,10,100,"{{key}}","1m",0,""]] } } }
            """);
        server.On("proxy data", """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke($"& '{sample}' -Server '127.0.0.1:{server.Port}' -ProxyName probe -Inventory '{inventory}' -RefreshInterval 00:00:00.050");
            Assert.Empty(started.Errors);

            JsonElement frame = await WaitForAsync(server, "proxy data", static frame => frame.TryGetProperty("history data", out _));
            JsonElement row = frame.GetProperty("history data")[0];
            Assert.Equal(1, row.GetProperty("state").GetInt32());
            Assert.NotEqual("0", row.GetProperty("value").GetString());
            Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("value").GetString()));
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task The_proxy_sample_s_setup_creates_its_proxy_host_rule_and_prototypes_through_the_module()
    {
        // samples/PowerShellProxy/CustomProxy.ps1 -Setup against an API of the test's: every command of it binds, and the
        // rule and its prototypes are external checks of the host the proxy monitors.
        string sample = Path.Combine(ModuleUnderTest.RepositoryRoot, "samples", "PowerShellProxy", "CustomProxy.ps1");
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        // The setup creates only what the server doesn't have: each get finds nothing until its create has run.
        HashSet<string> created = [];
        string Create(string kind, string reply)
        {
            lock (created) created.Add(kind);
            return reply;
        }
        string Get(string kind, string rows)
        {
            lock (created) return created.Contains(kind) ? rows : "[]";
        }
        api.On("proxy.create", _ => Create("proxy", """{"proxyids":["7"]}""")).On("proxy.get", _ => Get("proxy", """[{"proxyid":"7","name":"sample_sites","operating_mode":"0"}]"""))
           .On("hostgroup.create", _ => Create("group", """{"groupids":["9"]}""")).On("hostgroup.get", _ => Get("group", """[{"groupid":"9","name":"SDK samples/Sites"}]"""))
           .On("host.create", _ => Create("host", """{"hostids":["100"]}""")).On("host.get", _ => Get("host", """[{"hostid":"100","host":"sample-sites","name":"sample-sites"}]"""))
           .On("discoveryrule.create", _ => Create("rule", """{"itemids":["200"]}""")).On("discoveryrule.get", _ => Get("rule", """[{"itemid":"200","hostid":"100","name":"Sites","key_":"sites.discovery"}]"""))
           .On("itemprototype.create", parameters => Create("prototype", parameters.GetRawText().Contains("site.http.status", StringComparison.Ordinal) ? """{"itemids":["201"]}""" : """{"itemids":["202"]}"""))
           .On("itemprototype.get", _ => Get("prototype", """[{"itemid":"201","hostid":"100","name":"x","key_":"site.http.status[{#SITE}]"}]"""))
           .On("triggerprototype.create", _ => Create("trigger", """{"triggerids":["300"]}""")).On("triggerprototype.get", _ => Get("trigger", """[{"triggerid":"300","description":"x"}]"""));
        using Shell shell = Shell.Open();
        shell.Connect(api);

        Run run = shell.Invoke($"& '{sample}' -Setup");

        Assert.True(run.Errors.Count == 0, string.Join("; ", run.Errors.Select(error => error.FullyQualifiedErrorId + " " + error.Exception.Message)));
        System.Management.Automation.PSObject ids = Assert.Single(run.Output);
        Assert.Equal(("7", "9", "100", "200"), ($"{ids.Properties["ProxyId"].Value}", $"{ids.Properties["GroupId"].Value}", $"{ids.Properties["HostId"].Value}", $"{ids.Properties["RuleId"].Value}"));
        static JsonElement One(JsonElement sent) => sent.ValueKind == JsonValueKind.Array ? sent[0] : sent;
        JsonElement host = One(Assert.Single(api.ParamsOf("host.create")));
        Assert.Equal(("7", "9"), (host.GetProperty("proxyid").GetString(), host.GetProperty("groups")[0].GetProperty("groupid").GetString()));
        JsonElement rule = One(Assert.Single(api.ParamsOf("discoveryrule.create")));
        Assert.Equal(("100", "sites.discovery", 10), (rule.GetProperty("hostid").GetString(), rule.GetProperty("key_").GetString(), rule.GetProperty("type").GetInt32()));
        JsonElement[] prototypes = [.. api.ParamsOf("itemprototype.create").Select(One)];
        Assert.Equal(["site.http.status[{#SITE}]", "site.http.time[{#SITE}]"], prototypes.Select(prototype => prototype.GetProperty("key_").GetString()));
        Assert.All(prototypes, prototype => Assert.Equal(("100", "200"), (prototype.GetProperty("hostid").GetString(), prototype.GetProperty("ruleid").GetString())));
        Assert.Contains("site.http.status[{#SITE}]", One(Assert.Single(api.ParamsOf("triggerprototype.create"))).GetProperty("expression").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Register_ZbxProxyTaskHandler_of_an_active_proxy_runs_a_task_from_the_ack_and_uploads_its_result()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        int replies = 0;
        // The task answers the first upload that carries the provider's page: the session also uploads on its interval,
        // and an answer to one of those, before the handler is registered, would hand the task to no handler.
        server.On("proxy data", frame => frame.TryGetProperty("history data", out _) && Interlocked.Increment(ref replies) == 1
            ? """{"response":"success","tasks":[{"type":2,"clock":9,"ttl":0,"command_type":0,"command":"ls","execute_on":1,"parent_taskid":3}]}"""
            : """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -RefreshInterval 00:00:00.050 -Confirm:$false");
            // The handler first: the provider's page is what makes the session upload, and the first upload's answer
            // carries the task; a handler registered after it races the task.
            Run registered = shell.Invoke("Register-ZbxProxyTaskHandler probe { param($task) 'handled: ' + $task.Command } -PassThru");
            Assert.Empty(registered.Errors);
            shell.Invoke("Register-ZbxProxyDataProvider probe { [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new(1, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), 'kick'))) }");

            JsonElement frame = await WaitForAsync(server, "proxy data", static frame => frame.TryGetProperty("tasks", out _));
            Assert.Equal("handled: ls", frame.GetProperty("tasks")[0].GetProperty("info").GetString());
            Assert.Equal(3, frame.GetProperty("tasks")[0].GetProperty("parent_taskid").GetInt64());
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Register_ZbxProxyTaskHandler_of_an_active_proxy_reports_a_command_that_throws_as_failed_with_its_message()
    {
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        int replies = 0;
        // The task answers the first upload that carries the provider's page: the session also uploads on its interval,
        // and an answer to one of those, before the handler is registered, would hand the task to no handler.
        server.On("proxy data", frame => frame.TryGetProperty("history data", out _) && Interlocked.Increment(ref replies) == 1
            ? """{"response":"success","tasks":[{"type":2,"clock":9,"ttl":0,"command_type":0,"command":"ls","execute_on":1,"parent_taskid":3}]}"""
            : """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -RefreshInterval 00:00:00.050 -Confirm:$false");
            // The handler first: the provider's page is what makes the session upload, and the first upload's answer
            // carries the task; a handler registered after it races the task.
            Run registered = shell.Invoke("Register-ZbxProxyTaskHandler probe { param($task) throw 'no ' + $task.Command } -PassThru");
            Assert.Empty(registered.Errors);
            shell.Invoke("Register-ZbxProxyDataProvider probe { [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new(1, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), 'kick'))) }");

            JsonElement frame = await WaitForAsync(server, "proxy data", static frame => frame.TryGetProperty("tasks", out _));
            Assert.Equal((1, "no ls"), (frame.GetProperty("tasks")[0].GetProperty("status").GetInt32(), frame.GetProperty("tasks")[0].GetProperty("info").GetString()));
            Assert.Equal(3, frame.GetProperty("tasks")[0].GetProperty("parent_taskid").GetInt64());
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task An_active_proxy_session_sends_a_provider_s_rows_with_ids_that_rise_whatever_the_provider_numbered_them()
    {
        // The server drops a row at or below the last id it took in the session: a provider's second row, numbered 1 after
        // one numbered from the clock, would be lost; the session sends it with the next id.
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        server.On("proxy data", """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -RefreshInterval 00:00:00.050 -Confirm:$false");
            Run registered = shell.Invoke("""
                Register-ZbxProxyDataProvider probe {
                    $global:zbxAsked = 1 + [int]$global:zbxAsked
                    $id = if ($global:zbxAsked -eq 1) { 1700000000000 } else { 1 }
                    [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new($id, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), "row $global:zbxAsked")))
                } -PassThru
                """);
            Assert.Empty(registered.Errors);

            JsonElement first = await WaitForAsync(server, "proxy data", static frame => Value(frame) == "row 1");
            JsonElement second = await WaitForAsync(server, "proxy data", static frame => Value(frame) == "row 2");

            Assert.Equal(1_700_000_000_000L, first.GetProperty("history data")[0].GetProperty("id").GetInt64());
            Assert.Equal(1_700_000_000_001L, second.GetProperty("history data")[0].GetProperty("id").GetInt64());
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }

        static string? Value(JsonElement frame) => frame.TryGetProperty("history data", out JsonElement rows) ? rows[0].GetProperty("value").GetString() : null;
    }

    [Fact]
    public async Task Register_ZbxProxyTaskHandler_of_an_active_proxy_runs_a_check_now_task_and_reports_nothing()
    {
        // A check-now task has no result in Zabbix's protocol (tm_process_check_now).
        FakeTrapper server = FakeTrapper.Start();
        server.On("proxy config", "{}");
        int replies = 0;
        server.On("proxy data", _ => Interlocked.Increment(ref replies) == 1
            ? """{"response":"success","tasks":[{"type":6,"clock":9,"ttl":3600,"itemid":42}]}"""
            : """{"response":"success"}""");
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy '127.0.0.1:{server.Port}' -RefreshInterval 00:00:00.050 -Confirm:$false");
            Run registered = shell.Invoke("Register-ZbxProxyTaskHandler probe { param($task) 'checked ' + $task.ItemId } -PassThru");
            Assert.Empty(registered.Errors);
            shell.Invoke("Register-ZbxProxyDataProvider probe { [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new(1, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), 'kick'))) }");

            // The first upload's answer carries the task; the uploads after it are the ones its result would have joined.
            await WaitForAsync(server, "proxy data", _ => Volatile.Read(ref replies) >= 3);

            Assert.DoesNotContain(server.FramesOf("proxy data"), frame => frame.TryGetProperty("tasks", out _));
        }
        finally
        {
            shell.Invoke("Stop-ZbxSession probe -Confirm:$false");
            await server.DisposeAsync();
        }
    }

    /// <summary>
    /// Waits for a <paramref name="request"/> frame satisfying <paramref name="matches"/> without polling: arms
    /// <see cref="FakeTrapper.ExpectArrival"/> (any later arrival resolves it, and <c>Frames.Enqueue</c> always
    /// happens-before the resulting <c>TrySetResult</c> in <see cref="FakeTrapper"/>, so a frame that lands between
    /// arming and the scan is still caught by the scan) before scanning the frames already recorded, so no arrival
    /// can be missed between the scan and the wait. Bounded as a whole, not per arrival: a proxy that keeps sending
    /// frames that never match would otherwise re-arm the wait for ever.
    /// </summary>
    private static async Task<JsonElement> WaitForAsync(FakeTrapper server, string request, Func<JsonElement, bool> matches,
        Func<JsonElement, bool>? after = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(Guard);
        while (true)
        {
            TaskCompletionSource<string> next = server.ExpectArrival();
            bool ready = after is null;
            foreach (JsonElement frame in server.FramesOf(request))
            {
                if (ready && matches(frame)) return frame;
                ready = ready || after!(frame);
            }
            try
            {
                await next.Task.WaitAsync(deadline.Token);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"no '{request}' frame matched within {Guard}");
            }
        }
    }

    [Fact]
    public void New_ZbxProxyHistoryItem_NotSupported_builds_a_not_supported_row_whose_value_is_the_reason()
    {
        using Shell shell = Shell.Open();

        Run built = shell.Invoke("New-ZbxProxyHistoryItem -ItemId 42 -Value 'no such file' -NotSupported; New-ZbxProxyHistoryItem -ItemId 43 -Value '7'");

        Assert.Empty(built.Errors);
        Assert.Collection(built.Output.Select(row => (ZabbixProxyHistoryItem)row.BaseObject),
            notSupported => Assert.Equal((Community.Zabbix.ZabbixItemState?)Community.Zabbix.ZabbixItemState.NotSupported, notSupported.State),
            supported => Assert.Null(supported.State));
    }

    [Fact]
    public void New_ZbxProxyHistoryItem_takes_NotSupported_from_a_record_s_text()
    {
        // An Import-Csv row carries every column as text: True marks its row not supported, and False and an empty cell
        // leave theirs supported.
        using Shell shell = Shell.Open();

        Run built = shell.Invoke("""
            [pscustomobject]@{ ItemId = 42; Value = 'no such file'; NotSupported = 'True' },
            [pscustomobject]@{ ItemId = 43; Value = '7'; NotSupported = 'False' },
            [pscustomobject]@{ ItemId = 44; Value = '8'; NotSupported = '' } | New-ZbxProxyHistoryItem
            """);

        Assert.Empty(built.Errors);
        Assert.Equal([Community.Zabbix.ZabbixItemState.NotSupported, null, null], built.Output.Select(row => ((ZabbixProxyHistoryItem)row.BaseObject).State));
    }
}
