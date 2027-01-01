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
/// The shapes every change shares: a <c>Set-</c> or <c>Remove-</c> is one call, else one call per object when the server
/// refuses the batch for one of them; a <c>New-</c> is per record and, when a call after <c>.create</c> fails, names what
/// it created; every command that confirms takes <c>-Force</c>; and secrets are disclosed by switches, never a prompt.
/// </summary>
public sealed class ChangeShapeTests
{
    [Fact]
    public async Task Set_ZbxHost_changes_the_rest_of_a_batch_the_server_refused_for_one_host_and_reads_those_back()
    {
        // A *.update is one transaction: one host the caller can't change refuses the whole batch, as a *.delete does, and
        // the SDK's Bisect policy halves it down to that host.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.update", requests => requests.EnumerateArray().Any(request => request.GetProperty("hostid").GetString() == "999")
            ? FakeZabbix.Error(-32500, "Application error.", "No permissions to referred object or it does not exist!")
            : $$"""{"hostids":[{{string.Join(',', requests.EnumerateArray().Select(request => request.GetProperty("hostid").GetRawText()))}}]}""");
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'10084', '999', '10085' | Set-ZbxHost -Status Disabled -Force -PassThru");

        ErrorRecord failure = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixApi.PermissionOrNotFound,", failure.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal("999", failure.TargetObject?.ToString());
        Assert.Equal(
            ["10084,999,10085", "10084", "999,10085", "999", "10085"],
            server.ParamsOf("host.update").Select(requests => string.Join(',', requests.EnumerateArray().Select(request => request.GetProperty("hostid").GetString()))));
        JsonElement readBack = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("""["10084","10085"]""", readBack.GetProperty("hostids").GetRawText());
        Assert.Equal(2, run.Output.Count);
    }

    [Fact]
    public async Task Set_ZbxHost_does_not_retry_a_batch_the_server_refused_for_the_caller()
    {
        // A refusal that is not about one object (the token, the role) fails every retry the same way: one error, one call.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.update", FakeZabbix.Error(-32500, "Application error.", "No permissions to call \"host.update\"."));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'10084', '10085' | Set-ZbxHost -Status Disabled -Force");

        Assert.Single(run.Errors);
        Assert.Single(server.ParamsOf("host.update"));
    }

    [Fact]
    public async Task New_ZbxHostGroup_names_the_created_object_when_reading_it_back_fails()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.create", """{"groupids":["5"]}""");
        server.On("hostgroup.get", FakeZabbix.Error(-32500, "Application error.", "No permissions to referred object or it does not exist!"));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxHostGroup -Name 'Databases'");

        Assert.Empty(run.Output);
        ErrorRecord failure = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixApi.PermissionOrNotFound,", failure.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal("5", failure.TargetObject?.ToString());
        Assert.StartsWith("hostgroup 'Databases' was created (5)", failure.ErrorDetails?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task New_ZbxToken_Generate_writes_the_created_token_and_names_it_when_generating_its_secret_fails()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("token.create", """{"tokenids":["7"]}""")
            .On("token.get", """[{"tokenid":"7","name":"Inventory reader","userid":"1","status":"0"}]""")
            .On("token.generate", FakeZabbix.Error(-32500, "Application error.", "No permissions to referred object or it does not exist!"));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxToken -Name 'Inventory reader' -Generate");

        ZabbixToken token = Assert.IsType<ZabbixToken>(Assert.Single(run.Output).BaseObject);
        Assert.Equal(7UL, token.TokenId);
        Assert.Null(Assert.Single(run.Output).Properties["Secret"]);
        ErrorRecord failure = Assert.Single(run.Errors);
        Assert.Equal("7", failure.TargetObject?.ToString());
        Assert.StartsWith("token 'Inventory reader' was created (7)", failure.ErrorDetails?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task New_ZbxHttpTest_on_a_host_that_matches_nothing_is_one_error_and_creates_nothing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxHttpTest -Name login -Host typo -Step @{ name = 'Home'; url = 'http://localhost/' } -Force");

        Assert.StartsWith("ZabbixReferenceNotFound,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("httptest.create"));
    }

    [Fact]
    public async Task New_ZbxHttpTest_confirms_the_scenario_by_name_and_Force_skips_the_prompt()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.create", """{"httptestids":["3"]}""").On("httptest.get", """[{"httptestid":"3","name":"login","hostid":"10084"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$ConfirmPreference = 'Low'; New-ZbxHttpTest -Name login -Host 10084 -Step @{ name = 'Home'; url = 'http://localhost/' } -Force -Verbose");

        Assert.Empty(run.Errors);
        Assert.Single(server.ParamsOf("httptest.create"));
        Assert.Contains(run.Verbose, line => line.Contains("\"New httptest\" on target \"httptest 'login'\" (-Force)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unblock_ZbxUser_Force_skips_the_prompt_a_lowered_ConfirmPreference_raises()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("user.unblock", """{"userids":["1"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$ConfirmPreference = 'Low'; Unblock-ZbxUser -Id 1 -Force -Verbose");

        Assert.Empty(run.Errors);
        Assert.Single(server.ParamsOf("user.unblock"));
        Assert.Contains(run.Verbose, line => line.Contains("\"Unblock user\" on target \"user 1\" (-Force)", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_command_that_asks_for_confirmation_takes_Force()
    {
        // Learn, "Required Development Guidelines" (RD05): a command used interactively provides a Force parameter that
        // overrides its prompts; here it skips the ShouldProcess prompt and never -WhatIf or an explicit -Confirm.
        string[] missing = [.. ModuleUnderTest.Zabbix.Cmdlets
            .Where(type => type.GetCustomAttribute<CmdletAttribute>()!.SupportsShouldProcess)
            .Where(type => type.GetProperty("Force") is not { } force || force.PropertyType != typeof(SwitchParameter) || force.GetCustomAttribute<ParameterAttribute>() is null)
            .Select(type => type.GetCustomAttribute<CmdletAttribute>()!)
            .Select(cmdlet => $"{cmdlet.VerbName}-{cmdlet.NounName}")
            .Order(StringComparer.Ordinal)];

        Assert.Empty(missing);
    }

    [Fact]
    public async Task Export_ZbxConfiguration_redacts_its_secrets_with_a_warning_and_asks_nothing()
    {
        // The disclosure is a switch (-Unredacted), never a ShouldContinue: a host that cannot prompt gets the same answer.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"7","name":"Web servers"}]""").On("host.get", "[]");
        server.On("configuration.export", JsonSerializer.Serialize("""{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","name":"web-01","password":"hunter2"}]}}"""));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Export-ZbxConfiguration -HostGroup 'Web servers'");

        Assert.Empty(run.Errors);
        Assert.DoesNotContain("hunter2", Assert.IsType<string>(Assert.Single(run.Output).BaseObject), StringComparison.Ordinal);
        Assert.StartsWith("1 plaintext credential(s)", Assert.Single(run.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void New_ZbxHost_UseIP_is_false_until_given()
    {
        // Learn SD03: a switch not included in a command is false.
        Type newHost = ModuleUnderTest.Zabbix.Cmdlets.Single(type => type.GetCustomAttribute<CmdletAttribute>() is { VerbName: VerbsCommon.New, NounName: "ZbxHost" });

        Assert.False(LanguagePrimitives.IsTrue(newHost.GetProperty("UseIP")!.GetValue(Activator.CreateInstance(newHost))));
    }

    [Fact]
    public async Task Remove_PassThru_writes_the_typed_id_of_each_object_removed_and_without_it_nothing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02"))).On("host.delete", """{"hostids":["10084","10085"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run passed = shell.Invoke("Remove-ZbxHost -Id 10084, 10085 -Confirm:$false -PassThru");
        Run quiet = shell.Invoke("Remove-ZbxHost -Id 10084 -Confirm:$false");
        Run whatIf = shell.Invoke("Remove-ZbxHost -Id 10084 -WhatIf -PassThru");

        Assert.Empty(passed.Errors);
        Assert.Equal(new object[] { (ZabbixHostId)10084UL, (ZabbixHostId)10085UL }, passed.Output.Select(o => o.BaseObject));
        Assert.Empty(quiet.Output);
        Assert.Empty(whatIf.Output);
        Type[] removes = [.. ModuleUnderTest.AllCmdlets.Where(type => type.BaseType is { IsGenericType: true } parent && parent.GetGenericTypeDefinition() == typeof(ZabbixRemoveCmdlet<>))];
        Assert.True(removes.Length > 40, $"only {removes.Length} Remove- commands found");
        Assert.All(removes, type => Assert.NotEmpty(type.GetCustomAttributes<OutputTypeAttribute>()));
    }
}
