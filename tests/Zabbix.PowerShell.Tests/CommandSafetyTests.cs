// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// What a command does with a value that names nothing: a connection that is <c>$null</c>, a reference filter given
/// <c>$null</c>, an empty name or 0, a piped row whose id cell is empty, and a reference a <c>Set-</c> clears with 0. A value
/// that names nothing must never widen a read to every object, nor send a command to another server.
/// </summary>
public sealed class CommandSafetyTests
{
    [Fact]
    public async Task A_null_connection_is_refused_and_never_taken_as_the_current_server()
    {
        // A Connect-ZbxServer -PassThru that failed leaves $null in its variable: the delete must not reach the current server.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        server.On("host.delete", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxHost -Name web-01 -Connection $null -Confirm:$false");

        Assert.StartsWith("ParameterArgumentValidationError", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("host.get"));
        Assert.Empty(server.ParamsOf("host.delete"));
    }

    [Theory]
    [InlineData("$null")]
    [InlineData("''")]
    [InlineData("0")]
    public async Task A_reference_filter_written_with_nothing_is_refused_rather_than_read_as_every_object(string nothing)
    {
        // Get-ZbxItem -Host $h.HostId, $h a host that was not found, piped on to Remove-ZbxItem, would remove every item.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke($"Get-ZbxItem -Host {nothing}");

        Assert.StartsWith("ZabbixReferenceEmpty", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("item.get"));
    }

    [Theory]
    [InlineData("Get-ZbxTrend -Item 0", "trend.get")]
    [InlineData("[pscustomobject]@{ ItemId = '' } | Get-ZbxTrend", "trend.get")]
    [InlineData("[pscustomobject]@{ HostId = 0 } | Get-ZbxHttpTest", "httptest.get")]
    public async Task A_hand_written_get_given_an_id_that_names_nothing_reads_nothing(string script, string method)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On(method, "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.Single(run.Errors);
        Assert.Empty(server.ParamsOf(method));
    }

    [Fact]
    public async Task A_web_scenario_name_given_by_position_is_its_name_and_never_ambiguous()
    {
        // -Id and -Name both took position 0, so Get-ZbxHttpTest 42 was refused as an ambiguous parameter set. A name
        // that is a number is quoted, as on every generated Get-.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.get", """[{"httptestid":"7","name":"42"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHttpTest '42' | ForEach-Object Name; Get-ZbxHttpTest -Id 7 | ForEach-Object Name");

        Assert.Empty(run.Errors);
        Assert.Equal(["42", "42"], run.Output.Select(o => o.ToString()));
    }

    [Fact]
    public async Task A_set_sends_a_scalar_reference_given_0_so_it_clears_the_field()
    {
        // 0 is Zabbix's "none": -ProxyGroup 0 takes the proxy out of its group, as the parameter's help says.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("proxy.get", """[{"proxyid":"5","name":"p1"}]""");
        server.On("proxy.update", """{"proxyids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxProxy -Name p1 -ProxyGroup 0");

        Assert.Empty(run.Errors);
        JsonElement update = Assert.Single(Assert.Single(server.ParamsOf("proxy.update")).EnumerateArray());
        Assert.Equal("0", update.GetProperty("proxy_groupid").ToString());
    }

    [Fact]
    public async Task A_row_whose_clock_cell_is_empty_is_sent_stamped_now()
    {
        // Import-Csv gives "" for a row that leaves Clock blank: as an omitted -Clock, the value goes with the time of sending.
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", FakeTrapper.Success(2, 0));
        using Shell shell = Shell.Open();
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run run = shell.Invoke("""
            @([pscustomobject]@{ Host = 'h'; Key = 'k'; Value = '1'; Clock = '' }, [pscustomobject]@{ Host = 'h'; Key = 'k'; Value = '2'; Clock = '1700000000' }) |
                Send-ZbxData -Confirm:$false
            """);

        Assert.Empty(run.Errors);
        JsonElement[] items = [.. trapper.FramesOf("sender data").SelectMany(frame => frame.GetProperty("data").EnumerateArray())];
        Assert.Equal(["1", "2"], items.Select(item => item.GetProperty("value").GetString()));
        Assert.Equal(1700000000, items[1].GetProperty("clock").GetInt64());
    }
}
