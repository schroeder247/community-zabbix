// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>The sender: <c>Send-ZbxData</c>.</summary>
public sealed class SenderCommandsTests
{
    [Fact]
    public async Task Send_ZbxData_sends_one_value_to_the_connections_trapper()
    {
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", FakeTrapper.Success(1, 0));
        using Shell shell = Shell.Open();
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run run = shell.Invoke("Send-ZbxData web-01 agent.ping 1 -Confirm:$false");

        Assert.Empty(run.Errors);
        var response = Assert.IsType<ZabbixSenderResponse>(Assert.Single(run.Output).BaseObject);
        Assert.Equal(1, response.Processed);
        JsonElement sent = Assert.Single(trapper.FramesOf("sender data"));
        JsonElement item = Assert.Single(sent.GetProperty("data").EnumerateArray());
        Assert.Equal("web-01", item.GetProperty("host").GetString());
        Assert.Equal("agent.ping", item.GetProperty("key").GetString());
        Assert.Equal("1", item.GetProperty("value").GetString());
    }

    [Fact]
    public async Task Send_ZbxData_batches_piped_records_into_one_request()
    {
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", FakeTrapper.Success(2, 0));
        using Shell shell = Shell.Open();
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run run = shell.Invoke("""
            @(
                [pscustomobject]@{ Host = 'web-01'; Key = 'agent.ping'; Value = '1' }
                [pscustomobject]@{ Host = 'web-02'; Key = 'agent.ping'; Value = '1' }
            ) | Send-ZbxData -Confirm:$false
            """);

        Assert.Empty(run.Errors);
        var response = Assert.IsType<ZabbixSenderResponse>(Assert.Single(run.Output).BaseObject);
        Assert.Equal(2, response.Processed);
        JsonElement sent = Assert.Single(trapper.FramesOf("sender data"));
        Assert.Equal(2, sent.GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task One_bad_key_among_a_thousand_rows_is_one_error_and_the_rest_are_sent()
    {
        // -Key is the item key's grammar, checked at binding: a row with a key Zabbix would refuse is that row's one
        // error, and the other rows are still sent.
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", request => FakeTrapper.Success(request.GetProperty("data").GetArrayLength(), 0));
        using Shell shell = Shell.Open();
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run run = shell.Invoke("""
            1..1000 | ForEach-Object { [pscustomobject]@{ Host = 'web-01'; Key = $(if ($_ -eq 500) { 'bad key[' } else { 'app.count' }); Value = "$_" } } | Send-ZbxData -Confirm:$false
            """);

        ErrorRecord refused = Assert.Single(run.Errors);
        Assert.StartsWith("ParameterArgumentTransformationError,", refused.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal(999, trapper.FramesOf("sender data").Sum(frame => frame.GetProperty("data").GetArrayLength()));
    }

    [Fact]
    public void Key_takes_the_item_keys_grammar_and_never_completes_item_names()
    {
        // Tab on -Key offered item names ('CPU utilization'), which the trapper refuses as keys.
        string[] commands = ["Send-ZbxData", "Send-ZbxHistory", "Copy-ZbxItem", "Write-ZbxActiveProxyHistory", "Write-ZbxPassiveProxyHistory"];
        using Shell shell = Shell.Open();

        foreach (string command in commands)
        {
            System.Reflection.PropertyInfo key = ((CmdletInfo)shell.Invoke($"Get-Command {command}").Output.Single().BaseObject).ImplementingType.GetProperty("Key")!;
            Assert.True(key.GetCustomAttributes(inherit: true).Any(attribute => attribute.GetType().Name.StartsWith("ZabbixValueAttribute", StringComparison.Ordinal)), command);
            Assert.DoesNotContain(key.GetCustomAttributes(inherit: true), attribute => attribute.GetType().Name.StartsWith("ZabbixCompleterAttribute", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task WhatIf_sends_nothing()
    {
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", FakeTrapper.Success(1, 0));
        using Shell shell = Shell.Open();
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run run = shell.Invoke("Send-ZbxData web-01 agent.ping 1 -WhatIf");

        Assert.Empty(run.Output);
        Assert.Empty(trapper.FramesOf("sender data"));
    }

    [Fact]
    public async Task Values_sent_without_a_clock_never_share_an_instant()
    {
        // Stamped at the whole second (ns 0), a second value for the same item in that second would collide on history's
        // (itemid, clock, ns) key and be skipped while the reply says processed (on 7.0.31).
        // On a frozen clock every value of the pipeline, and the next command's, still gets its own instant.
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_790_000_000).AddTicks(1234));
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", request => FakeTrapper.Success(request.GetProperty("data").GetArrayLength(), 0));
        using Shell shell = Shell.Open();
        shell.Context.Time = clock;
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run run = shell.Invoke("""
            'a', 'b', 'c' | ForEach-Object { [pscustomobject]@{ Host = 'web-01'; Key = 'app.status'; Value = $_ } } | Send-ZbxData -Confirm:$false
            """);
        Run next = shell.Invoke("Send-ZbxData web-01 app.status d -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Empty(next.Errors);
        (long Clock, long Ns)[] stamps = [.. trapper.FramesOf("sender data").SelectMany(frame => frame.GetProperty("data").EnumerateArray())
            .Select(value => (value.GetProperty("clock").GetInt64(), value.GetProperty("ns").GetInt64()))];
        Assert.Equal(4, stamps.Length);
        Assert.Equal(4, stamps.Distinct().Count());
        Assert.Equal((1_790_000_000L, 123_400L), stamps[0]);
    }

    [Fact]
    public async Task A_failed_third_frame_reports_the_first_two_as_taken()
    {
        // The wire client frames the values (250 a frame, zabbix_sender's) and stops at a failed frame, as zabbix_sender
        // does: the command writes the answer for the frames taken, and one error that names, and carries, the values the
        // server did not confirm, so a script sends only those again and nothing twice.
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        int frames = 0;
        trapper.On("sender data", request => Interlocked.Increment(ref frames) <= 2
            ? FakeTrapper.Success(request.GetProperty("data").GetArrayLength(), 0)
            : """{"response":"failed","info":"cannot process the request"}""");
        using Shell shell = Shell.Open();
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run run = shell.Invoke("""
            1..600 | ForEach-Object { [pscustomobject]@{ Host = 'web-01'; Key = 'app.count'; Value = "$_" } } | Send-ZbxData -Confirm:$false
            """);

        var taken = Assert.IsType<ZabbixSenderResponse>(Assert.Single(run.Output).BaseObject);
        Assert.Equal((2, 500, 500), (taken.Frames, taken.Processed, taken.Total));
        var stopped = Assert.IsType<ZabbixSenderIncompleteException>(Assert.Single(run.Errors).Exception);
        Assert.Equal(taken, stopped.Delivered);
        Assert.Equal(100, stopped.Unconfirmed.Count);
        Assert.Equal("501", stopped.Unconfirmed[0].Value);
        Assert.Contains("100 value(s) were not confirmed", stopped.Message, StringComparison.Ordinal);
        Assert.IsType<ZabbixTrapperRefusedException>(stopped.InnerException);
        Assert.Equal(3, trapper.FramesOf("sender data").Count());
    }
}
