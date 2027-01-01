// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Global macros in the user macro commands: <c>-Global</c> on <c>New-</c>, <c>Set-</c> and <c>Remove-ZbxUserMacro</c>
/// sends usermacro.createglobal, updateglobal and deleteglobal, what <c>Get-ZbxUserMacro -Global</c> writes pipes into
/// the two, and a parameter a global macro has no field for cannot be given with the switch.
/// </summary>
public sealed class GlobalUserMacroTests
{
    private const string GlobalMacro = """[{"globalmacroid":"3","macro":"{$SNMP_COMMUNITY}","value":"public","type":"0","description":""}]""";

    private const string HostMacro = """[{"hostmacroid":"6","hostid":"10084","macro":"{$APP.PORT}","value":"80","type":"0","description":""}]""";

    [Fact]
    public async Task New_with_Global_creates_a_global_macro_and_writes_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.createglobal", """{"globalmacroids":["3"]}""").On("usermacro.get", GlobalMacro);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxUserMacro -Global -Macro '{$SNMP_COMMUNITY}' -Value public -Type Text");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("usermacro.createglobal"));
        if (request.ValueKind == JsonValueKind.Array) request = Assert.Single(request.EnumerateArray());
        Assert.Equal("{$SNMP_COMMUNITY}", request.GetProperty("macro").GetString());
        Assert.Equal("public", request.GetProperty("value").GetString());
        Assert.False(request.TryGetProperty("hostid", out _));
        Assert.Empty(server.ParamsOf("usermacro.create"));
        JsonElement read = Assert.Single(server.ParamsOf("usermacro.get"));
        Assert.True(read.GetProperty("globalmacro").GetBoolean());
        Assert.Equal("3", read.GetProperty("globalmacroids").EnumerateArray().Single().GetString());
        ZabbixUserMacro created = Assert.IsType<ZabbixUserMacro>(Assert.Single(run.Output).BaseObject);
        Assert.Equal(new ZabbixGlobalMacroId(3), created.GlobalMacroId);
        Assert.Null(created.HostMacroId);
    }

    [Fact]
    public async Task New_with_Global_takes_its_fields_through_AdditionalProperty_and_from_piped_rows()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.createglobal", parameters => parameters.ValueKind == JsonValueKind.Array && parameters.GetArrayLength() == 2 ? """{"globalmacroids":["3","4"]}""" : """{"globalmacroids":["3"]}""")
              .On("usermacro.get", GlobalMacro);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run escape = shell.Invoke("New-ZbxUserMacro -Global -AdditionalProperty @{ macro = '{$A}'; value = '1' }");
        Run rows = shell.Invoke("[pscustomobject]@{ Macro = '{$B}'; Value = '2' }, [pscustomobject]@{ Macro = '{$C}'; Value = '3' } | New-ZbxUserMacro -Global");

        Run mixed = shell.Invoke("[pscustomobject]@{ Description='note' } | New-ZbxUserMacro -Global -Macro '{$D}' -Value sample");

        Assert.Empty(mixed.Errors);
        Assert.Empty(escape.Errors);
        Assert.Empty(rows.Errors);
        JsonElement[] sent = [.. server.ParamsOf("usermacro.createglobal").SelectMany(call => call.ValueKind == JsonValueKind.Array ? call.EnumerateArray().ToArray() : [call])];
        Assert.Equal(["{$A}", "{$B}", "{$C}", "{$D}"], sent.Select(request => request.GetProperty("macro").GetString()));
        Assert.Equal("note", sent[^1].GetProperty("description").GetString());
        Assert.Equal("sample", sent[^1].GetProperty("value").GetString());
        Assert.Empty(server.ParamsOf("usermacro.create"));
    }

    [Fact]
    public async Task A_host_macro_can_mix_a_piped_field_and_an_override_without_selecting_Global()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.create", """{"hostmacroids":["6"]}""").On("usermacro.get", HostMacro);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ Macro = '{$APP.PORT}' } | New-ZbxUserMacro -AdditionalProperty @{ hostid = '10084'; value = '80' }");
        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("usermacro.create"));
        if (request.ValueKind == JsonValueKind.Array) request = Assert.Single(request.EnumerateArray());
        Assert.Equal("{$APP.PORT}", request.GetProperty("macro").GetString());
        Assert.Equal("10084", request.GetProperty("hostid").GetString());
        Assert.Equal("80", request.GetProperty("value").GetString());

        foreach (string owner in new[] { "-Global", "-Host 10084" })
        {
            Run missing = shell.Invoke("New-ZbxUserMacro " + owner + " -Macro '{$INCOMPLETE}'");
            Assert.StartsWith("ZabbixRequiredFieldMissing,", Assert.Single(missing.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        }
        Assert.Empty(server.ParamsOf("usermacro.createglobal"));
        Assert.Single(server.ParamsOf("usermacro.create"));
    }

    [Theory]
    [InlineData("New-ZbxUserMacro -Global -AdditionalProperty @{ macro = '{$A}'; value = '1' } -Host web-01")]
    [InlineData("New-ZbxUserMacro -Global -AdditionalProperty @{ macro = '{$A}'; value = '1' } -Template 'Linux by Zabbix agent'")]
    public async Task New_with_Global_and_AdditionalProperty_refuses_an_owner(string command)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.createglobal", """{"globalmacroids":["3"]}""").On("usermacro.create", """{"hostmacroids":["6"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.IsAssignableFrom<ParameterBindingException>(error.Exception);
        Assert.StartsWith("AmbiguousParameterSet,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Calls, call => call.Method.StartsWith("usermacro.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("New-ZbxUserMacro -Global -Macro '{$A}' -Value 1 -Host web-01")]
    [InlineData("New-ZbxUserMacro -Global -Macro '{$A}' -Value 1 -Template 'Linux by Zabbix agent'")]
    [InlineData("New-ZbxUserMacro -Global -Macro '{$A}' -Value 1 -Configuration ([Community.Zabbix.Requests.ZabbixUserMacroConfigurationRequest]::new())")]
    [InlineData("Set-ZbxUserMacro -Global -Name '{$A}' -Origin Manual")]
    [InlineData("Set-ZbxUserMacro -GlobalMacroId 3 -Origin Manual")]
    [InlineData("Set-ZbxUserMacro -Global -Name '{$A}' -Configuration ([Community.Zabbix.Requests.ZabbixUserMacroConfigurationRequest]::new())")]
    [InlineData("Set-ZbxUserMacro -Global -Name '{$A}' -Id 6")]
    [InlineData("Set-ZbxUserMacro -Id 6 -GlobalMacroId 3 -Value 1")]
    [InlineData("Remove-ZbxUserMacro -Global -Id 6 -Confirm:$false")]
    [InlineData("3 | Set-ZbxUserMacro -GlobalMacroId 3 -Description x")]
    public async Task A_parameter_a_global_macro_has_no_field_for_does_not_bind_with_the_switch(string command)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.IsAssignableFrom<ParameterBindingException>(Assert.Single(run.Errors).Exception);
        Assert.DoesNotContain(server.Calls, call => call.Method.StartsWith("usermacro.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_Get_Global_writes_pipes_into_Set_and_changes_the_global_macro()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", GlobalMacro).On("usermacro.updateglobal", """{"globalmacroids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxUserMacro -Global | Set-ZbxUserMacro -Value private -PassThru");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(Assert.Single(server.ParamsOf("usermacro.updateglobal")).EnumerateArray());
        Assert.Equal("3", request.GetProperty("globalmacroid").GetString());
        Assert.Equal("private", request.GetProperty("value").GetString());
        Assert.False(request.TryGetProperty("hostmacroid", out _));
        Assert.Empty(server.ParamsOf("usermacro.update"));
        // -PassThru reads the global macro back: by its id, among the global ones.
        JsonElement read = server.ParamsOf("usermacro.get").Last();
        Assert.True(read.GetProperty("globalmacro").GetBoolean());
        Assert.Equal("3", read.GetProperty("globalmacroids").EnumerateArray().Single().GetString());
        Assert.Equal(new ZabbixGlobalMacroId(3), Assert.IsType<ZabbixUserMacro>(Assert.Single(run.Output).BaseObject).GlobalMacroId);
    }

    [Theory]
    [InlineData("Get-ZbxUserMacro -Global | Set-ZbxUserMacro -Global -Description x")]
    [InlineData("Set-ZbxUserMacro -Global -Name '{$SNMP_COMMUNITY}' -Description x")]
    [InlineData("Set-ZbxUserMacro -Global '{$SNMP_COMMUNITY}' -Description x")]
    [InlineData("'{$SNMP_COMMUNITY}' | Set-ZbxUserMacro -Global -Description x")]
    [InlineData("3 | Set-ZbxUserMacro -Global -Description x")]
    [InlineData("Set-ZbxUserMacro -GlobalMacroId 3 -Description x")]
    [InlineData("Set-ZbxUserMacro -Global -GlobalMacroId 3 -Description x")]
    [InlineData("[pscustomobject]@{ GlobalMacroId = 3 } | Set-ZbxUserMacro -Global -Description x")]
    public async Task Set_reaches_a_global_macro_by_every_way_of_naming_one(string command)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", GlobalMacro).On("usermacro.updateglobal", """{"globalmacroids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(Assert.Single(server.ParamsOf("usermacro.updateglobal")).EnumerateArray());
        Assert.Equal("3", request.GetProperty("globalmacroid").GetString());
        Assert.Equal("x", request.GetProperty("description").GetString());
        Assert.Empty(server.ParamsOf("usermacro.update"));
        // A name is looked up among the global macros only.
        Assert.All(server.ParamsOf("usermacro.get"), read => Assert.True(read.GetProperty("globalmacro").GetBoolean()));
    }

    [Theory]
    [InlineData("Set-ZbxUserMacro -Global -Name '{$SNMP_COMMUNITY}' -GlobalMacroId 3 -Description x")]
    [InlineData("Remove-ZbxUserMacro -Global '{$SNMP_COMMUNITY}' -GlobalMacroId 3 -Confirm:$false")]
    [InlineData("3 | Set-ZbxUserMacro -Global -GlobalMacroId 3 -Description x")]
    [InlineData("3 | Set-ZbxUserMacro -Global -Name '{$SNMP_COMMUNITY}' -Description x")]
    public async Task Two_ways_of_naming_a_global_macro_at_once_are_refused(string command)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", GlobalMacro).On("usermacro.updateglobal", """{"globalmacroids":["3"]}""").On("usermacro.deleteglobal", """{"globalmacroids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.StartsWith("ZabbixTargetConflict,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Calls, call => call.Method is "usermacro.updateglobal" or "usermacro.deleteglobal");
    }

    [Fact]
    public async Task Global_with_nothing_named_says_what_is_missing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxUserMacro -Global -Description x");

        Assert.StartsWith("ZabbixTargetMissing,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Set_without_the_switch_still_changes_a_host_macro()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", HostMacro).On("usermacro.update", """{"hostmacroids":["6"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxUserMacro | Set-ZbxUserMacro -Value 8080 -Origin Manual");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(Assert.Single(server.ParamsOf("usermacro.update")).EnumerateArray());
        Assert.Equal("6", request.GetProperty("hostmacroid").GetString());
        Assert.Empty(server.ParamsOf("usermacro.updateglobal"));
    }

    [Fact]
    public async Task A_host_only_parameter_with_a_piped_global_macro_is_refused_before_any_change()
    {
        // The parameter sets cannot see what the pipeline brings, so the command says it: -Origin has no field in updateglobal.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", GlobalMacro).On("usermacro.updateglobal", """{"globalmacroids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxUserMacro -Global | Set-ZbxUserMacro -Origin Manual");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixParameterOutOfScope,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("-Origin", error.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("usermacro.updateglobal"));
        Assert.Empty(server.ParamsOf("usermacro.update"));
    }

    [Theory]
    [InlineData("$global + $own | Set-ZbxUserMacro -Description x", "usermacro.updateglobal", "it is a host or template macro")]
    [InlineData("$own + $global | Set-ZbxUserMacro -Description x", "usermacro.update", "it is a global macro")]
    [InlineData("$own | Set-ZbxUserMacro -Global -Description x", null, "it is a host or template macro")]
    [InlineData("$global + $own | Remove-ZbxUserMacro -Confirm:$false", "usermacro.deleteglobal", "it is a host or template macro")]
    public async Task The_two_kinds_in_one_pipeline_change_the_first_kind_and_say_why_not_the_other(string command, string? sent, string reason)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", parameters => parameters.TryGetProperty("globalmacro", out JsonElement global) && global.GetBoolean() ? GlobalMacro : HostMacro)
              .On("usermacro.updateglobal", """{"globalmacroids":["3"]}""").On("usermacro.update", """{"hostmacroids":["6"]}""")
              .On("usermacro.deleteglobal", """{"globalmacroids":["3"]}""").On("usermacro.delete", """{"hostmacroids":["6"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$global = @(Get-ZbxUserMacro -Global); $own = @(Get-ZbxUserMacro); " + command);

        Assert.Contains(reason, Assert.Single(run.Errors).Exception.Message, StringComparison.Ordinal);
        string[] changes = [.. server.Calls.Select(call => call.Method).Where(method => method.StartsWith("usermacro.", StringComparison.Ordinal) && method != "usermacro.get")];
        Assert.Equal(sent is null ? [] : [sent], changes);
    }

    [Theory]
    [InlineData("Get-ZbxUserMacro -Global | Remove-ZbxUserMacro -Confirm:$false -PassThru")]
    [InlineData("Remove-ZbxUserMacro -Global -Name '{$SNMP_COMMUNITY}' -Confirm:$false -PassThru")]
    [InlineData("Remove-ZbxUserMacro -GlobalMacroId 3 -Confirm:$false -PassThru")]
    [InlineData("3 | Remove-ZbxUserMacro -Global -Confirm:$false -PassThru")]
    public async Task Remove_deletes_a_global_macro_and_PassThru_writes_its_typed_id(string command)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", GlobalMacro).On("usermacro.deleteglobal", """{"globalmacroids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.Empty(run.Errors);
        Assert.Equal("""["3"]""", Assert.Single(server.ParamsOf("usermacro.deleteglobal")).GetRawText());
        Assert.Empty(server.ParamsOf("usermacro.delete"));
        Assert.Equal(new ZabbixGlobalMacroId(3), Assert.IsType<ZabbixGlobalMacroId>(Assert.Single(run.Output).BaseObject));
    }

    [Fact]
    public async Task Remove_without_the_switch_writes_the_host_macros_id()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", HostMacro).On("usermacro.delete", """{"hostmacroids":["6"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxUserMacro | Remove-ZbxUserMacro -Confirm:$false -PassThru");

        Assert.Empty(run.Errors);
        Assert.Equal(new ZabbixUserMacroId(6), Assert.IsType<ZabbixUserMacroId>(Assert.Single(run.Output).BaseObject));
    }

    [Fact]
    public async Task Get_by_GlobalMacroId_reads_among_the_global_macros()
    {
        // usermacro.get reads globalmacroids only with globalmacro: without the flag the server answers host macros.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", GlobalMacro);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxUserMacro -GlobalMacroId 3");

        Assert.Empty(run.Errors);
        JsonElement read = Assert.Single(server.ParamsOf("usermacro.get"));
        Assert.True(read.GetProperty("globalmacro").GetBoolean());
        Assert.Equal("3", read.GetProperty("globalmacroids").EnumerateArray().Single().GetString());
    }

    [Fact]
    public async Task WhatIf_names_the_global_macro_and_changes_nothing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", GlobalMacro).On("usermacro.deleteglobal", """{"globalmacroids":["3"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxUserMacro -Global -Name '{$SNMP_COMMUNITY}' -WhatIf");

        Assert.Empty(run.Errors);
        Assert.Empty(server.ParamsOf("usermacro.deleteglobal"));
    }
}
