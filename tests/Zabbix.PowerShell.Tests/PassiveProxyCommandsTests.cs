// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Community.Zabbix.PowerShell.Commands;
using Community.Zabbix.Protocol;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>The passive-proxy listener: <c>Start-/Get-/Stop-ZbxPassiveProxy</c>, <c>Get-ZbxPassiveProxyLog</c>, <c>Write-ZbxPassiveProxyHistory</c>.</summary>
public sealed class PassiveProxyCommandsTests
{
    [Fact]
    public void Start_ZbxPassiveProxy_listens_and_Get_ZbxPassiveProxy_finds_it_by_name()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -PassThru");
            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
            Assert.Equal("probe", session.Name);
            Assert.NotNull(session.Listener);

            Run found = shell.Invoke("Get-ZbxPassiveProxy probe");
            Assert.Same(session, Assert.Single(found.Output).BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public void A_second_passive_proxy_of_the_same_name_is_refused_the_first_keeps_running()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false");

            Run again = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false");

            Assert.Contains("ZabbixPassiveProxyNameInUse", Assert.Single(again.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Single(shell.Invoke("Get-ZbxPassiveProxy").Output);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public void Stop_ZbxPassiveProxy_removes_the_session_so_Get_ZbxPassiveProxy_no_longer_finds_it()
    {
        using Shell shell = Shell.Open();
        shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false");

        Run stopped = shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        Assert.Empty(stopped.Errors);

        Run after = shell.Invoke("Get-ZbxPassiveProxy probe");
        Assert.Contains("ZabbixPassiveProxyNotFound", Assert.Single(after.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public void Get_ZbxPassiveProxy_of_an_unknown_name_is_one_non_terminating_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Get-ZbxPassiveProxy nope");

        Assert.Empty(run.Output);
        Assert.Contains("ZabbixPassiveProxyNotFound", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_ZbxPassiveProxyHistory_writes_into_the_session_s_store()
    {
        using Shell shell = Shell.Open();
        try
        {
            ZabbixPassiveProxySession session = await StartConfiguredAsync(shell, "agent.ping");

            Run sent = shell.Invoke("Write-ZbxPassiveProxyHistory probe web-01 agent.ping 1 -Confirm:$false");

            Assert.Empty(sent.Errors);
            Assert.True(session.Store!.TryLease(out ZabbixStoreEntry<ZabbixValue> entry));
            Assert.Equal(("web-01", "agent.ping", "1"), (entry.Record.HostName, entry.Record.Key.ToString(), entry.Record.Value));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Write_ZbxPassiveProxyHistory_and_a_Register_command_take_the_session_Get_ZbxPassiveProxy_writes_from_the_pipeline()
    {
        using Shell shell = Shell.Open();
        try
        {
            ZabbixPassiveProxySession session = await StartConfiguredAsync(shell, "agent.ping");

            Run sent = shell.Invoke("Get-ZbxPassiveProxy probe | Write-ZbxPassiveProxyHistory -HostName web-01 -Key agent.ping -Value 1 -Confirm:$false");
            Run registered = shell.Invoke("Get-ZbxPassiveProxy probe | Register-ZbxPassiveProxyConfigHandler -ScriptBlock { 'not today' } -PassThru");

            Assert.Empty(sent.Errors);
            Assert.True(session.Store!.TryLease(out ZabbixStoreEntry<ZabbixValue> entry));
            Assert.Equal(("web-01", "agent.ping", "1"), (entry.Record.HostName, entry.Record.Key.ToString(), entry.Record.Value));
            Assert.Empty(registered.Errors);
            Assert.Same(session, Assert.Single(registered.Output).BaseObject);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Write_ZbxPassiveProxyHistory_stamps_each_write_in_one_second_at_its_own_instant()
    {
        // Stamped at the whole second (ns 0), three writes of one item in one second would meet on history's
        // (itemid, clock, ns) key, where the server keeps one. On a frozen clock each call of the runspace still gets its
        // own instant.
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_790_000_000).AddTicks(1234));
        using Shell shell = Shell.Open();
        shell.Context.Time = clock;
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
            // The store takes values only for an item the server's configuration gives the proxy.
            JsonElement ack = await RequestAsync(((IPEndPoint)session.Listener!.LocalEndPoints[0]!).Port, """{"request":"proxy config"}""",
                """{"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},"items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[[100,2,10,"app.status",0,"",0]]}}}""");
            Assert.Equal("success", ack.GetProperty("response").GetString());

            foreach (string value in (string[])["a", "b", "c"])
                Assert.Empty(shell.Invoke($"Write-ZbxPassiveProxyHistory probe web-01 app.status {value} -Confirm:$false").Errors);

            (long Clock, int Ns)[] stamps = [.. Enumerable.Range(0, 3).Select(_ =>
            {
                Assert.True(session.Store!.TryLease(out ZabbixStoreEntry<ZabbixValue> entry));
                ZabbixClock stamp = ZabbixClock.FromDateTimeOffset(entry.Record.Clock);
                return (stamp.Seconds, stamp.Nanoseconds);
            })];
            Assert.Equal(3, stamps.Distinct().Count());
            Assert.All(stamps, stamp => Assert.Equal(1_790_000_000L, stamp.Clock));
            Assert.Equal((1_790_000_000L, 123_400), stamps[0]);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task One_bad_key_among_a_thousand_rows_is_one_error_and_the_rest_are_written()
    {
        // A key outside the item key's grammar is refused at binding, that row's one error, as on Send-ZbxData; it never
        // ends the pipeline.
        using Shell shell = Shell.Open();
        try
        {
            await StartConfiguredAsync(shell, "app.count");

            Run run = shell.Invoke("""
                1..1000 | ForEach-Object { [pscustomobject]@{ Host = 'web-01'; Key = $(if ($_ -eq 500) { 'bad key[' } else { 'app.count' }); Value = "$_" } } | Write-ZbxPassiveProxyHistory probe -Confirm:$false -Verbose
                """);

            Assert.StartsWith("ParameterArgumentTransformationError,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Equal(999, run.Verbose.Count(line => line.Contains("Write passive-proxy history", StringComparison.Ordinal)));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public void Write_ZbxPassiveProxyHistory_of_an_unknown_session_is_one_binding_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Write-ZbxPassiveProxyHistory nope web-01 agent.ping 1 -Confirm:$false");

        Assert.Contains("ParameterArgumentTransformationError", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public void Get_ZbxPassiveProxyLog_of_an_unknown_session_is_one_non_terminating_error()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("Get-ZbxPassiveProxyLog nope");

        Assert.Empty(run.Output);
        Assert.Contains("ZabbixPassiveProxyNotFound", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    // A passive proxy named probe whose server has pushed it one monitored host, web-01, with one enabled item per key:
    // the store takes values only for an item the server's configuration gives the proxy.
    private static async Task<ZabbixPassiveProxySession> StartConfiguredAsync(Shell shell, params string[] keys)
    {
        Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -PassThru");
        var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
        string items = string.Join(',', keys.Select((key, index) => $"[{100 + index},2,10,{JsonSerializer.Serialize(key)},0,\"\",0]"));
        JsonElement ack = await RequestAsync(((IPEndPoint)session.Listener!.LocalEndPoints[0]!).Port, """{"request":"proxy config"}""",
            """{"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},"items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[""" + items + "]}}}");
        Assert.Equal("success", ack.GetProperty("response").GetString());
        return session;
    }

    // ----- Register-ZbxPassiveProxyConfigHandler / -DataProvider / -StatsProvider ---------------------------------------

    private static async Task<JsonElement> RequestAsync(int port, string request, string? send = null)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
        await using NetworkStream stream = client.GetStream();
        await ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(request), TestContext.Current.CancellationToken);
        JsonElement first = JsonDocument.Parse(await ZabbixHeader.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken)).RootElement.Clone();
        if (send is null) return first;
        await ZabbixHeader.WriteAsync(stream, Encoding.UTF8.GetBytes(send), TestContext.Current.CancellationToken);
        return JsonDocument.Parse(await ZabbixHeader.ReadAsync(stream, cancellationToken: TestContext.Current.CancellationToken)).RootElement.Clone();
    }

    [Fact]
    public async Task Register_ZbxPassiveProxyConfigHandler_can_veto_a_pushed_configuration()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
            int port = ((IPEndPoint)session.Listener!.LocalEndPoints[0]!).Port;

            Run registered = shell.Invoke("""Register-ZbxPassiveProxyConfigHandler probe { 'not today' } -PassThru""");
            Assert.Empty(registered.Errors);

            JsonElement ack = await RequestAsync(port, """{"request":"proxy config"}""",
                """{"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[]},"items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps"],"data":[]}}}""");

            Assert.Equal("failed", ack.GetProperty("response").GetString());
            Assert.Equal("not today", ack.GetProperty("info").GetString());
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Register_ZbxPassiveProxyDataProvider_s_page_is_pulled_by_the_server()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
            int port = ((IPEndPoint)session.Listener!.LocalEndPoints[0]!).Port;

            Run registered = shell.Invoke("""
                Register-ZbxPassiveProxyDataProvider probe { [Community.Zabbix.ZabbixProxyDataPage]::new([Community.Zabbix.ZabbixProxyHistoryItem[]]@([Community.Zabbix.ZabbixProxyHistoryItem]::new(1, 42, [DateTimeOffset]::FromUnixTimeSeconds(1700000000), 'provided'))) } -PassThru
                """);
            Assert.Empty(registered.Errors);

            JsonElement page = await RequestAsync(port, """{"request":"proxy data"}""");

            Assert.Equal("provided", page.GetProperty("history data")[0].GetProperty("value").GetString());
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Register_ZbxPassiveProxyStatsProvider_answers_a_date_as_unix_seconds_and_takes_ArgumentList()
    {
        // A hashtable's values cross the edge in the module's JSON shape: Get-Date's PSObject-wrapped DateTime is Unix
        // seconds, as zabbix[boottime] reads it, not a serialization of the PSObject's members.
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
            int port = ((IPEndPoint)session.Listener!.LocalEndPoints[0]!).Port;
            Run registered = shell.Invoke("""Register-ZbxPassiveProxyStatsProvider probe { param($request, $uptime) @{ now = Get-Date; uptime = $uptime } } -ArgumentList 123""");
            Assert.Empty(registered.Errors);

            JsonElement answer = await RequestAsync(port, """{"request":"zabbix.stats"}""");

            JsonElement data = answer.GetProperty("data");
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Assert.InRange(data.GetProperty("now").GetInt64(), now - 60, now + 60);
            Assert.Equal(123, data.GetProperty("uptime").GetInt32());
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Register_ZbxPassiveProxyStatsProvider_reads_using_values_taken_at_registration()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
            int port = ((IPEndPoint)session.Listener!.LocalEndPoints[0]!).Port;
            Run registered = shell.Invoke("""
                $inventory = @{ hosts = 7 }
                Register-ZbxPassiveProxyStatsProvider probe { @{ hosts = $using:inventory.hosts } }
                $inventory.hosts = 8
                """);
            Assert.Empty(registered.Errors);

            JsonElement answer = await RequestAsync(port, """{"request":"zabbix.stats"}""");

            Assert.Equal(7, answer.GetProperty("data").GetProperty("hosts").GetInt32());
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Register_ZbxPassiveProxyStatsProvider_answers_zabbix_stats()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
            int port = ((IPEndPoint)session.Listener!.LocalEndPoints[0]!).Port;

            Run registered = shell.Invoke("""Register-ZbxPassiveProxyStatsProvider probe { @{ uptime = 123 } } -PassThru""");
            Assert.Empty(registered.Errors);

            JsonElement answer = await RequestAsync(port, """{"request":"zabbix.stats"}""");

            Assert.Equal("success", answer.GetProperty("response").GetString());
            Assert.Equal(123, answer.GetProperty("data").GetProperty("uptime").GetInt32());
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Register_ZbxPassiveProxyStatsProvider_answers_the_queue_with_a_number_and_the_session_binds_its_address()
    {
        using Shell shell = Shell.Open();
        try
        {
            Run started = shell.Invoke("Start-ZbxPassiveProxy probe 127.0.0.1 -Version 7.4 -Address 127.0.0.1 -Port 0 -Confirm:$false -PassThru");
            var session = Assert.IsType<ZabbixPassiveProxySession>(Assert.Single(started.Output).BaseObject);
            var bound = (IPEndPoint)session.Listener!.LocalEndPoints[0]!;
            Run registered = shell.Invoke("""Register-ZbxPassiveProxyStatsProvider probe { param($request) if ($request.Type -eq 'Queue') { 5 } else { @{ hosts = 2 } } }""");
            Assert.Empty(registered.Errors);

            JsonElement queue = await RequestAsync(bound.Port, """{"request":"zabbix.stats","type":"queue","params":{"from":"10m"}}""");
            JsonElement statistics = await RequestAsync(bound.Port, """{"request":"zabbix.stats"}""");

            Assert.Equal(IPAddress.Loopback, bound.Address);
            Assert.Equal(5, queue.GetProperty("queue").GetInt64());
            Assert.Equal(2, statistics.GetProperty("data").GetProperty("hosts").GetInt32());
            Assert.Equal(0, session.Configuration.ConfigurationRevision);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }

    [Fact]
    public async Task Write_ZbxPassiveProxyHistory_reports_each_value_its_configuration_refuses_and_writes_the_rest()
    {
        // The store drops a value for an item its configuration doesn't name and tells no one: the command says so, as
        // that row's error, and the pipeline goes on to the next row.
        using Shell shell = Shell.Open();
        try
        {
            ZabbixPassiveProxySession session = await StartConfiguredAsync(shell, "app.status");

            Run written = shell.Invoke("""
                'app.other', 'app.status', 'app.missing' | ForEach-Object { [pscustomobject]@{ Host = 'web-01'; Key = $_; Value = 'ok' } } | Write-ZbxPassiveProxyHistory probe -Confirm:$false
                """);

            Assert.Equal(2, written.Errors.Count);
            Assert.All(written.Errors, error => Assert.StartsWith("ZabbixProxyValueRefused,", error.FullyQualifiedErrorId, StringComparison.Ordinal));
            Assert.Equal(["app.other", "app.missing"], written.Errors.Select(error => ((ZabbixValue)error.TargetObject).Key.ToString()));
            Assert.True(session.Store!.TryLease(out ZabbixStoreEntry<ZabbixValue> entry));
            Assert.Equal("app.status", entry.Record.Key.ToString());
            Assert.False(session.Store.TryLease(out _));
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveProxy probe -Confirm:$false");
        }
    }
}
