// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// ADR 0033: a generated <c>Get-</c> writes through the client's <c>EnumerateAsync</c>, so a large read reaches the
/// pipeline page by page, and a downstream command that has enough stops the next page.
/// </summary>
public sealed class StreamingGetTests
{
    private static List<ulong> Ids(JsonElement parameters, string name)
        => parameters.TryGetProperty(name, out JsonElement ids) ? [.. ids.EnumerateArray().Select(id => ulong.Parse(id.GetString()!, CultureInfo.InvariantCulture))] : [];

    // host.get over hosts 1 to count: the first page by the limit, the ids alone, or the hosts of some ids
    private static string Hosts(JsonElement parameters, int count)
    {
        List<ulong> asked = Ids(parameters, "hostids");
        long limit = parameters.TryGetProperty("limit", out JsonElement l) ? l.GetInt64() : long.MaxValue;
        bool idsOnly = parameters.TryGetProperty("output", out JsonElement output) && output.ValueKind == JsonValueKind.Array && output.GetArrayLength() == 1;
        IEnumerable<ulong> ids = asked.Count > 0 ? asked : Enumerable.Range(1, count).Select(id => (ulong)id).Take((int)Math.Min(limit, count));
        var rows = new StringBuilder("[");
        foreach (ulong id in ids)
        {
            if (rows.Length > 1) rows.Append(',');
            if (idsOnly) rows.Append(CultureInfo.InvariantCulture, $$"""{"hostid":"{{id}}"}""");
            else rows.Append(CultureInfo.InvariantCulture, $$"""{"hostid":"{{id}}","host":"h{{id}}","name":"h{{id}}","status":"0"}""");
        }
        return rows.Append(']').ToString();
    }

    [Fact]
    public async Task Twelve_thousand_hosts_reach_the_pipeline_in_pages_and_each_once()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => Hosts(parameters, 12_000));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost | ForEach-Object HostId");

        Assert.Empty(run.Errors);
        Assert.Equal(Enumerable.Range(1, 12_000).Select(id => (ulong)id), run.Output.Select(o => ((IZabbixId)o.BaseObject).Value));
        // the first page, the ids, then the 7,000 the first page didn't read, 5,000 a page
        Assert.Equal(4, server.ParamsOf("host.get").Count());
    }

    [Fact]
    public async Task Select_Object_First_stops_the_read_within_a_page_of_what_it_took()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => Hosts(parameters, 30_000));
        using Shell shell = Shell.Open();
        shell.Connect(server);
        ZabbixConnection connection = shell.Context.Current!;

        Run run = shell.Invoke("Get-ZbxHost | Select-Object -First 10");
        shell.Invoke("Disconnect-ZbxServer");

        Assert.Empty(run.Errors);
        Assert.Equal(10, run.Output.Count);
        // the pipeline paces the read a page ahead at most: the first page, the ids, and perhaps the next page, never the
        // five pages after it
        JsonElement[] calls = [.. server.ParamsOf("host.get")];
        Assert.InRange(calls.Length, 1, 3);
        Assert.Equal(5_000, calls[0].GetProperty("limit").GetInt32());
        Assert.True(connection.IsReleased, "the abandoned read still holds the connection's lease");
    }

    [Fact]
    public async Task A_slow_pipeline_holds_the_read_a_page_ahead()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => Hosts(parameters, 30_000));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        // the first object's consumer waits until the read has had every chance to run ahead
        Run run = shell.Invoke("Get-ZbxHost | ForEach-Object -Begin { $n = 0 } -Process { if ($n++ -eq 0) { Start-Sleep -Milliseconds 500 }; $_ } | Select-Object -First 1");

        Assert.Single(run.Output);
        Assert.InRange(server.ParamsOf("host.get").Count(), 1, 3);
    }
}
