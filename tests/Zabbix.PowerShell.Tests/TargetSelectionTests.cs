// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// How a generated <c>Set-</c> or <c>Remove-</c> is told which objects to act on (<see cref="ZabbixTargetCmdlet{TEntity}"/>,
/// <c>Get-</c>'s shape): by <c>-Name</c>, by <c>-Id</c> or from the pipeline, one of the three. A pipeline beside
/// <c>-Name</c> or <c>-Id</c> is one terminating error, and so is a command given none; <c>-Name</c> takes names and
/// refuses an id; a row from <c>Import-Csv</c> names its object by its id or its <c>Name</c>, and renames it by its
/// <c>NewName</c>.
/// </summary>
public sealed class TargetSelectionTests
{
    [Fact]
    public async Task A_pipeline_beside_Name_is_one_terminating_error_that_points_at_NewName()
    {
        // The rename a script wrote before -NewName (Get-ZbxHostGroup ... | Set-ZbxHostGroup -Name 'new') says two things
        // about which host groups to change: refused before anything is read or sent.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"5","name":"Databases"}]""").On("hostgroup.update", """{"groupids":["5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup | Set-ZbxHostGroup -Name 'SQL servers' -Confirm:$false; 'after'");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixTargetConflict,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal(ErrorCategory.InvalidArgument, error.CategoryInfo.Category);
        Assert.Contains("-Name and the pipeline both say which host group to change", error.Exception.Message, StringComparison.Ordinal);
        Assert.Contains("-NewName", error.Exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Calls, call => call.Method.StartsWith("hostgroup.", StringComparison.Ordinal));
        Assert.Equal("after", run.Output[^1].ToString());
    }

    [Theory]
    [InlineData("'5' | Remove-ZbxHost -Id 7 -Force", "-Id and the pipeline both say which host to remove")]
    [InlineData("Remove-ZbxHost -Name web-01 -InputObject web-02 -Force", "-Name and -InputObject both say which host to remove")]
    [InlineData("'web-01' | Remove-ZbxHost -InputObject web-02 -Force", "-InputObject and the pipeline both say which host to remove")]
    [InlineData("'jdoe' | Unblock-ZbxUser -Name jdoe", "-Name and the pipeline both say which user to unblock")]
    [InlineData("'5' | Confirm-ZbxProblem -Id 7 -Message m", "-Id and the pipeline both say which problem to update")]
    public async Task Two_ways_of_saying_which_objects_are_one_terminating_error_and_nothing_is_sent(string script, string message)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixTargetConflict,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains(message, error.Exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("-NewName", error.Exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Calls, call => call.Method.StartsWith("host.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Remove-ZbxHost -Force", "Say which host to remove: give its name to -Name, its id to -Id, or pipe it in.")]
    [InlineData("Set-ZbxHostGroup -NewName 'SQL servers' -Force", "Say which host group to change: give its name to -Name, its id to -Id, or pipe it in.")]
    [InlineData("Set-ZbxHostInterface -Port '10051' -Force", "Say which host interface to change: give its id to -Id or pipe it in.")]
    [InlineData("Disable-ZbxHost -Force", "Say which host to disable: give its name to -Name, its id to -Id, or pipe it in.")]
    [InlineData("Clear-ZbxHistory -Force", "Say which item to clear the history of: give its name to -Name, its id to -Id, or pipe it in.")]
    [InlineData("Confirm-ZbxProblem -Message m", "Say which problem to update: give its id to -Id or pipe it in.")]
    [InlineData("Set-ZbxHttpTest -Retries 2 -Force", "Say which web scenario to change: give its name to -Name, its id to -Id, or pipe it in.")]
    public async Task A_command_given_no_objects_is_one_terminating_error_not_a_prompt_or_nothing(string script, string message)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        int before = server.Calls.Count;

        Run run = shell.Invoke(script);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixTargetMissing,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.StartsWith(message, error.Exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, server.Calls.Count);
    }

    [Fact]
    public async Task An_empty_pipeline_acts_on_nothing_and_says_nothing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        int before = server.Calls.Count;

        Run run = shell.Invoke("@() | Remove-ZbxHost -Force; @() | Set-ZbxHost -Description d -Force");

        Assert.Empty(run.Errors);
        Assert.Equal(before, server.Calls.Count);
    }

    [Fact]
    public async Task A_number_given_to_Name_is_refused_at_binding_and_points_at_Id_and_a_quoted_one_is_a_name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("7", "10084"))).On("host.delete", """{"hostids":["7"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run refused = shell.Invoke("Remove-ZbxHost 10084 -Force");
        Run named = shell.Invoke("Remove-ZbxHost '10084' -Force");

        ErrorRecord error = Assert.Single(refused.Errors);
        Assert.StartsWith("ParameterArgumentTransformationError,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("give an id to -Id", error.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(named.Errors);
        Assert.Contains("10084", Assert.Single(server.ParamsOf("host.get")).GetProperty("filter").GetProperty("host").GetRawText(), StringComparison.Ordinal);
        Assert.Equal("""["7"]""", Assert.Single(server.ParamsOf("host.delete")).GetRawText());
    }

    [Fact]
    public async Task A_row_names_its_host_by_its_Name_column_and_renames_it_by_its_NewName_column()
    {
        // Import-Csv with Name, NewName and Description columns: the hidden InputObject reads the row's Name (the row
        // carries no HostId), and every field parameter, -NewName too, binds its column.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("7", "web-01"))).On("host.update", """{"hostids":["7"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ Name = 'web-01'; NewName = 'web-02'; Description = 'front end' } | Set-ZbxHost -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Contains("web-01", Assert.Single(server.ParamsOf("host.get")).GetProperty("filter").GetProperty("host").GetRawText(), StringComparison.Ordinal);
        JsonElement update = Assert.Single(Assert.Single(server.ParamsOf("host.update")).EnumerateArray());
        Assert.Equal("7", update.GetProperty("hostid").GetString());
        Assert.Equal("web-02", update.GetProperty("host").GetString());
        Assert.Equal("front end", update.GetProperty("description").GetString());
    }

    [Theory]
    [InlineData("[Community.Zabbix.ZabbixItem]@{ ItemId = 5; HostId = 7 } | Remove-ZbxHost -Force", "a ZabbixItem is not a host")]
    [InlineData("0 | Remove-ZbxHost -Force", "0 is Zabbix's id for no host")]
    [InlineData("[pscustomobject]@{ Colour = 'red' } | Remove-ZbxHost -Force", "it carries no hostid or Name")]
    [InlineData("Remove-ZbxHost -InputObject (Get-Date) -Force", "a DateTime is not a host, its id or its name")]
    [InlineData("[Community.Zabbix.ZabbixItem]@{ ItemId = 5; HostId = 7 } | Disable-ZbxHost -Force", "a ZabbixItem is not a host")]
    public async Task An_object_that_names_no_host_is_the_binders_own_refusal_and_nothing_is_removed(string script, string why)
    {
        // An item carries its host's id, but a change never lands on an object the pipeline did not name.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("InputObjectNotBound,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.IsAssignableFrom<ParameterBindingException>(error.Exception);
        Assert.Contains(why, error.Exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Calls, call => call.Method.StartsWith("host.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_name_shared_by_two_host_groups_changes_neither()
    {
        // Exact, as Zabbix stores the name, and one object per name, as a reference resolves: never both, never the first.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"5","name":"web"},{"groupid":"6","name":"web"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHostGroup -Name web -NewName 'Web servers' -Confirm:$false");

        Assert.StartsWith("ZabbixReferenceAmbiguous,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("hostgroup.update"));
    }
}
