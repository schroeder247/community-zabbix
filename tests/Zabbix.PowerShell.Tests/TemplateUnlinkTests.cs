// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Set-ZbxHost and Set-ZbxTemplate unlink templates with -UnlinkTemplate, keeping what they created, and with the
/// dynamic -Clear beside it delete that too: one host.massremove (template.massremove) after the update.
/// </summary>
public sealed class TemplateUnlinkTests
{
    private static async Task<FakeZabbix> ServerAsync()
    {
        FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02")));
        server.On("template.get", """[{"templateid":"10001","host":"Linux by Zabbix agent","name":"Linux by Zabbix agent"}]""");
        server.On("host.update", parameters => "{\"hostids\":[" + string.Join(',', parameters.EnumerateArray().Select(request => request.GetProperty("hostid").GetRawText())) + "]}");
        server.On("host.massremove", """{"hostids":["10084","10085"]}""");
        return server;
    }

    private static JsonElement MassRemove(FakeZabbix server) => Assert.Single(server.ParamsOf("host.massremove"));

    [Fact]
    public async Task UnlinkTemplate_unlinks_and_keeps_what_the_template_created()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHost -Name web-01, web-02 -UnlinkTemplate 'Linux by Zabbix agent'");

        Assert.Empty(run.Errors);
        JsonElement sent = MassRemove(server);
        Assert.Equal(["10084", "10085"], sent.GetProperty("hostids").EnumerateArray().Select(id => id.GetString()));
        Assert.Equal(["10001"], sent.GetProperty("templateids").EnumerateArray().Select(id => id.GetString()));
        Assert.False(sent.TryGetProperty("templateids_clear", out _));
        Assert.All(server.ParamsOf("host.update").SelectMany(update => update.EnumerateArray()), request => Assert.False(request.TryGetProperty("templates_clear", out _)));
    }

    [Fact]
    public async Task Clear_beside_UnlinkTemplate_unlinks_and_deletes_what_the_template_created()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHost -Name web-01 -UnlinkTemplate 10001 -Clear -Force");

        Assert.Empty(run.Errors);
        JsonElement sent = MassRemove(server);
        Assert.Equal(["10001"], sent.GetProperty("templateids_clear").EnumerateArray().Select(id => id.GetString()));
        Assert.False(sent.TryGetProperty("templateids", out _));
    }

    [Fact]
    public async Task Clear_exists_only_beside_UnlinkTemplate()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            (Get-Command Set-ZbxHost).Parameters.ContainsKey('Clear')
            (Get-Command Set-ZbxHost -ArgumentList @('-UnlinkTemplate', 'x')).Parameters.ContainsKey('Clear')
            Set-ZbxHost -Name web-01 -Clear
            """);

        Assert.Equal([false], run.Output.Take(1).Select(o => (bool)o.BaseObject));
        Assert.IsAssignableFrom<ParameterBindingException>(Assert.Single(run.Errors).Exception);
        Assert.Empty(server.ParamsOf("host.update"));
        Assert.Empty(server.ParamsOf("host.massremove"));
    }

    [Fact]
    public async Task Clear_asks_first_and_WhatIf_sends_nothing()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHost -Name web-01 -UnlinkTemplate 10001 -Clear -WhatIf");

        Assert.Empty(run.Errors);
        Assert.Empty(server.ParamsOf("host.update"));
        Assert.Empty(server.ParamsOf("host.massremove"));
    }

    // ShouldContinue's Yes-to-All is the command's for its whole run (Cmdlet.ShouldContinue(string, string, ref bool, ref
    // bool)): rows with different values are different runs of records, and the answer given at the first holds at the next.
    [Fact]
    public async Task Yes_to_All_at_the_first_row_holds_for_the_rows_after_it()
    {
        await using FakeZabbix server = await ServerAsync();
        var host = new PromptingHost("Yes to All");
        using Shell shell = Shell.Open(host);
        shell.Connect(server);

        Run run = shell.Invoke("""
            [pscustomobject]@{ Name = 'web-01'; Description = 'first' }, [pscustomobject]@{ Name = 'web-02'; Description = 'second' } |
                Set-ZbxHost -UnlinkTemplate 10001 -Clear
            """);

        Assert.Empty(run.Errors);
        Assert.Single(host.Asked);
        Assert.Equal(["10084", "10085"], server.ParamsOf("host.update").SelectMany(update => update.EnumerateArray()).Select(request => request.GetProperty("hostid").GetString()).Order());
    }

    [Theory]
    [InlineData("", "templateids_link", "templateids_clear")]
    [InlineData(" -Clear -Force", "templateids_clear", "templateids_link")]
    public async Task Set_ZbxTemplate_unlinks_through_template_massremove(string switches, string field, string omitted)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("template.get", """[{"templateid":"10001","host":"Linux by Zabbix agent","name":"Linux by Zabbix agent"},{"templateid":"10050","host":"Web","name":"Web"}]""");
        server.On("template.update", parameters => "{\"templateids\":[" + string.Join(',', parameters.EnumerateArray().Select(request => request.GetProperty("templateid").GetRawText())) + "]}");
        server.On("template.massremove", """{"templateids":["10050"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxTemplate -Id 10050 -UnlinkTemplate 10001" + switches);

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("template.massremove"));
        Assert.Equal(["10050"], sent.GetProperty("templateids").EnumerateArray().Select(id => id.GetString()));
        Assert.Equal(["10001"], sent.GetProperty(field).EnumerateArray().Select(id => id.GetString()));
        Assert.False(sent.TryGetProperty(omitted, out _));
    }
}
