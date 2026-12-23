// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>The administration commands: settings, SLI, user directory test, user provisioning, scripts.</summary>
public sealed class AdministrationCommandsTests
{
    [Fact]
    public async Task Get_ZbxSetting_reads_the_typed_record()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("settings.get", """{"work_period":"1-5,09:00-18:00"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxSetting");

        Assert.Empty(run.Errors);
        Assert.Equal("1-5,09:00-18:00", ((ZabbixSettings)Assert.Single(run.Output).BaseObject).WorkPeriod?.ToString());
    }

    [Fact]
    public async Task Set_ZbxSetting_sends_the_fields_it_is_given()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("settings.update", """["default_theme"]""");                // CSettings::update: the names it updated
        server.On("settings.get", """{"work_period":"1-5,09:00-18:00"}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxSetting -WorkPeriod '1-5,09:00-18:00' -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("settings.update"));
        Assert.Equal("1-5,09:00-18:00", request.GetProperty("work_period").GetString());
    }

    [Fact]
    public async Task Get_ZbxSli_resolves_the_sla_then_asks_for_its_report()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("sla.get", """[{"slaid":"3","name":"Gold"}]""");
        server.On("sla.getsli", """{"periods":[{"period_from":0,"period_to":1}],"serviceids":["5"],"sli":[[{"sli":99.9,"uptime":100,"downtime":0,"error_budget":0,"excluded_downtimes":[]}]]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxSli Gold");

        Assert.Empty(run.Errors);
        var report = Assert.IsType<ZabbixSliReport>(Assert.Single(run.Output).BaseObject);
        Assert.Equal((99.9, 5UL, TimeSpan.FromSeconds(100)), (report.Sli![0][0].Sli!.Value, report.ServiceIds![0], report.Sli[0][0].Uptime!.Value));
        JsonElement asked = Assert.Single(server.ParamsOf("sla.getsli"));
        Assert.Equal("3", asked.GetProperty("slaid").GetString());
    }

    [Fact]
    public async Task Get_ZbxSli_takes_the_window_and_the_services_as_every_command_takes_them()
    {
        // -PeriodFrom, -PeriodTo and -ServiceId <id[]> were this command's own names for -From, -Till and a reference.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("sla.get", """[{"slaid":"3","name":"Gold"}]""").On("service.get", """[{"serviceid":"5","name":"Shop"}]""");
        server.On("sla.getsli", """{"periods":[],"serviceids":[],"sli":[]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxSli Gold -From 1700000000 -Till 1700086400 -Service Shop, 7");

        Assert.Empty(run.Errors);
        JsonElement asked = Assert.Single(server.ParamsOf("sla.getsli"));
        Assert.Equal("1700000000", asked.GetProperty("period_from").ToString());
        Assert.Equal("1700086400", asked.GetProperty("period_to").ToString());
        Assert.Equal("""["5","7"]""", asked.GetProperty("serviceids").GetRawText());
    }

    [Fact]
    public async Task Test_ZbxUserDirectory_sends_the_settings_and_the_test_user_it_is_given()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("userdirectory.test", """{"username":"probe"}""");             // CUserDirectory::test: the test user
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $probe = [pscredential]::new('probe', (ConvertTo-SecureString secret -AsPlainText -Force))
            Test-ZbxUserDirectory -LdapHost ldap.example -Port 389 -BaseDN 'dc=example' -SearchAttribute uid -Credential $probe
            """);

        Assert.Empty(run.Errors);
        Assert.Equal("probe", Assert.IsType<ZabbixUserDirectoryTestResult>(Assert.Single(run.Output).BaseObject).UserName);
        JsonElement asked = Assert.Single(server.ParamsOf("userdirectory.test"));
        Assert.Equal("ldap.example", asked.GetProperty("host").GetString());
        Assert.Equal("probe", asked.GetProperty("test_username").GetString());
        Assert.Equal("secret", asked.GetProperty("test_password").GetString());
    }

    [Fact]
    public async Task Invoke_ZbxUserProvision_resolves_and_provisions()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("user.get", """[{"userid":"5","username":"alice"}]""");
        server.On("user.provision", """{"userids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Invoke-ZbxUserProvision alice -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal("5", Assert.Single(Assert.Single(server.ParamsOf("user.provision")).EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Invoke_ZbxUserProvision_writes_nothing_without_PassThru_and_the_users_with_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("user.get", """[{"userid":"5","username":"alice"}]""");
        server.On("user.provision", """{"userids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run quiet = shell.Invoke("Invoke-ZbxUserProvision alice");
        Run run = shell.Invoke("Invoke-ZbxUserProvision alice -PassThru");

        Assert.Empty(quiet.Errors);
        Assert.Empty(quiet.Output);
        Assert.Empty(run.Errors);
        Assert.Equal("alice", Assert.IsType<ZabbixUser>(Assert.Single(run.Output).BaseObject).UserName);
        Assert.Equal("ZabbixUser", Assert.Single(shell.Invoke("(Get-Command Invoke-ZbxUserProvision).OutputType.Type.Name").Output).BaseObject);
    }

    [Fact]
    public async Task An_instant_the_server_writes_as_0_reads_as_null_not_as_1970()
    {
        // A token that never expires and was never used, and a proxy never heard from: Zabbix writes 0 for "never".
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("token.get", """[{"tokenid":"7","name":"ci","created_at":"1793290980","expires_at":"0","lastaccess":"0"}]""");
        server.On("proxy.get", """[{"proxyid":"5","name":"proxy-1","lastaccess":"0"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$t = Get-ZbxToken; $null -eq $t.ExpiresAt; $null -eq $t.LastAccess; $null -eq (Get-ZbxProxy).LastAccess; $t.CreatedAt.Year");

        Assert.Empty(run.Errors);
        Assert.Equal([true, true, true, 2026], run.Output.Select(o => o.BaseObject));
    }

    [Fact]
    public async Task Set_ZbxToken_ExpiresAt_null_makes_the_token_never_expire_and_left_out_leaves_the_expiry()
    {
        // R-03: the shell's word for "never" is $null, sent as Zabbix's 0; a Set- that does not name the expiry sends none.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("token.update", """{"tokenids":["7"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxToken -Id 7 -ExpiresAt $null -Confirm:$false; Set-ZbxToken -Id 7 -Description ci -Confirm:$false; Set-ZbxToken -Id 7 -ExpiresAt '2027-01-01T00:00:00Z' -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement[] sent = [.. server.ParamsOf("token.update").Select(call => call.EnumerateArray().Single())];
        Assert.Equal(3, sent.Length);
        Assert.Equal("0", sent[0].GetProperty("expires_at").ToString());
        Assert.False(sent[1].TryGetProperty("expires_at", out _));
        Assert.Equal("1798761600", sent[2].GetProperty("expires_at").ToString());
    }

    [Fact]
    public async Task A_token_that_never_expires_piped_to_Set_ZbxToken_keeps_its_expiry_untouched()
    {
        // Only -ExpiresAt $null, written on the command, asks for "never": a piped record whose ExpiresAt is $null binds
        // nothing to the parameter, so an update of another field sends no expiry at all.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("token.get", """[{"tokenid":"7","name":"ci","created_at":"1793290980","expires_at":"0","lastaccess":"0"}]""");
        server.On("token.update", """{"tokenids":["7"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxToken | Set-ZbxToken -Status Disabled -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("token.update")).EnumerateArray().Single();
        Assert.False(sent.TryGetProperty("expires_at", out _));
    }

    [Fact]
    public async Task Set_ZbxReport_ActiveSince_null_removes_the_date()
    {
        // The same rule on the other request field whose null is a request of its own: a report's dates, cleared with the
        // empty text Zabbix takes for "no date".
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("report.update", """{"reportids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxReport -Id 3 -ActiveSince $null -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement sent = Assert.Single(server.ParamsOf("report.update")).EnumerateArray().Single();
        Assert.Equal(string.Empty, sent.GetProperty("active_since").GetString());
        Assert.False(sent.TryGetProperty("active_till", out _));
    }

    [Fact]
    public void No_command_s_help_names_the_SDK_s_ZabbixOptional_and_the_expiry_s_says_null()
    {
        // The help is a shell user's: a request's null is $null there, never the C# type that sends it.
        foreach (ModuleUnderTest module in ModuleUnderTest.All)
            Assert.DoesNotContain("ZabbixOptional", File.ReadAllText(module.HelpFile), StringComparison.Ordinal);
        using Shell shell = Shell.Open();

        Run help = shell.Invoke("(Get-Help Set-ZbxToken -Parameter ExpiresAt).description.Text; (Get-Help Set-ZbxReport -Parameter ActiveTill).description.Text");

        Assert.Equal(["The time the token expires; $null, or the Unix epoch itself, makes the token never expire.", "Last date on which the report is generated; $null removes it, and the report has no end date."],
            help.Output.Select(text => text.BaseObject));
    }

    [Fact]
    public async Task Reset_ZbxUserTotp_resolves_and_resets()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("user.get", """[{"userid":"5","username":"alice"}]""");
        server.On("user.resettotp", """{"userids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Reset-ZbxUserTotp alice -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Single(server.ParamsOf("user.resettotp"));
    }

    [Fact]
    public async Task Unblock_ZbxUser_resolves_and_unblocks()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("user.get", """[{"userid":"5","username":"alice"}]""");
        server.On("user.unblock", """{"userids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Unblock-ZbxUser alice -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Single(server.ParamsOf("user.unblock"));
    }

    [Fact]
    public async Task Invoke_ZbxScript_resolves_the_script_and_the_host_then_executes()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("script.get", """[{"scriptid":"12","name":"restart"}]""");
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        server.On("script.execute", """{"response":"success","value":"restarted","debug":null}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Invoke-ZbxScript restart -Host web-01 -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal("restarted", Assert.IsType<ZabbixScriptExecuteResult>(Assert.Single(run.Output).BaseObject).Value);
        JsonElement asked = Assert.Single(server.ParamsOf("script.execute"));
        Assert.Equal("12", asked.GetProperty("scriptid").GetString());
        Assert.Equal("10084", asked.GetProperty("hostid").GetString());
    }
}
