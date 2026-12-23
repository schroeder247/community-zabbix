// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Numbers and times bound under a culture whose decimal mark is a comma (German). A binary cmdlet's parameter binding
/// converts with the session's culture (about_Type_Conversion), but the engine reads text as a number, and writes a number
/// as text, in the invariant culture: a row's <c>99.9</c> is 99.9 and a <see cref="double"/> given to a text parameter is
/// <c>1.5</c>, on a German workstation as anywhere. The times go through <see cref="ZabbixClockAttribute"/>, which reads
/// invariant text. Each script checks first that the culture is in effect where the command binds.
/// </summary>
public sealed class CultureBindingTests
{
    // The script with the pipeline thread's culture German, as on a German workstation, and the culture restored after.
    // Its first output is 1.5 as that culture writes it.
    private static string German(string script) => $$"""
        $before = [cultureinfo]::CurrentCulture
        [cultureinfo]::CurrentCulture = [cultureinfo]::GetCultureInfo('de-DE')
        try {
            (1.5).ToString()
            {{script}}
        }
        finally {
            [cultureinfo]::CurrentCulture = $before
        }
        """;

    [Fact]
    public async Task A_number_given_as_text_binds_as_the_invariant_number_under_a_German_culture()
    {
        // A CSV row's Slo is the text 99.9: read with the German culture it would be 999 (a dot groups thousands there).
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("sla.update", request => """{"slaids":["7"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(German("""
            Set-ZbxSla -Id 7 -Slo '99.9' -Confirm:$false
            [pscustomobject]@{ SlaId = '8'; Slo = '99.95' } | Set-ZbxSla -Confirm:$false
            """));

        Assert.Empty(run.Errors);
        Assert.Equal("1,5", Assert.Single(run.Output).ToString());
        double[] sent = [.. server.ParamsOf("sla.update").SelectMany(request => request.EnumerateArray()).Select(sla => Number(sla.GetProperty("slo")))];
        Assert.Equal([99.9, 99.95], sent);
    }

    [Fact]
    public async Task A_number_given_to_Send_ZbxData_Value_is_sent_as_invariant_text_under_a_German_culture()
    {
        // -Value is text: the literal keeps the text it was typed as, and a computed double or a row's double is written
        // in the invariant culture, so a numeric item never receives 1,5.
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", request => FakeTrapper.Success(request.GetProperty("data").GetArrayLength(), 0));
        using Shell shell = Shell.Open();
        shell.Connect(api, $"-Trapper 127.0.0.1:{trapper.Port}");

        Run run = shell.Invoke(German("""
            $load = 3 / 2
            Send-ZbxData web-01 app.load 1.5 -Confirm:$false | Out-Null
            Send-ZbxData web-01 app.load $load -Confirm:$false | Out-Null
            [pscustomobject]@{ Host = 'web-01'; Key = 'app.load'; Value = 2.25 } | Send-ZbxData -Confirm:$false | Out-Null
            """));

        Assert.Empty(run.Errors);
        Assert.Equal("1,5", Assert.Single(run.Output).ToString());
        string[] values = [.. trapper.FramesOf("sender data").SelectMany(frame => frame.GetProperty("data").EnumerateArray()).Select(item => item.GetProperty("value").GetString()!)];
        Assert.Equal(["1.5", "1.5", "2.25"], values);
    }

    [Fact]
    public async Task A_time_given_as_text_reads_the_same_under_a_German_culture()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", """[{"itemid":"23","hostid":"10084","key_":"app.load","value_type":"0"}]""").On("history.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(German("Get-ZbxItem -Id 23 | Get-ZbxHistory -From '2026-12-01 10:00' -Till '2026-12-01 11:30'"));

        Assert.Empty(run.Errors);
        Assert.Equal("1,5", Assert.Single(run.Output).ToString());
        JsonElement sent = Assert.Single(server.ParamsOf("history.get"));
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Local)).ToUnixTimeSeconds(), sent.GetProperty("time_from").GetInt64());
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 12, 1, 11, 30, 0, DateTimeKind.Local)).ToUnixTimeSeconds(), sent.GetProperty("time_till").GetInt64());
    }

    [Fact]
    public async Task A_date_given_as_text_reads_the_same_under_a_German_culture()
    {
        // A report's -ActiveSince is a DateOnly, which the binder read with the session's culture: 03/04/2026 was the third
        // of April here and the fourth of March under en-US, where a maintenance's -ActiveSince, a point in time, reads the
        // same text as the fourth of March under both.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("report.update", """{"reportids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(German("Set-ZbxReport -Id 3 -ActiveSince '03/04/2026' -ActiveTill '2026-12-31' -Confirm:$false"));

        Assert.Empty(run.Errors);
        Assert.Equal("1,5", Assert.Single(run.Output).ToString());
        JsonElement sent = Assert.Single(server.ParamsOf("report.update")).EnumerateArray().Single();
        Assert.Equal("2026-03-04", sent.GetProperty("active_since").GetString());
        Assert.Equal("2026-12-31", sent.GetProperty("active_till").GetString());
    }

    // The request's number, whether the API's JSON carries it as a number or as its text.
    private static double Number(JsonElement value)
        => value.ValueKind == JsonValueKind.String ? double.Parse(value.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture) : value.GetDouble();
}
