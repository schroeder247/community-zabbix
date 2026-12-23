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
/// Tab completes the values a parameter takes from a known set, not file names: <c>-SortField</c> the fields the
/// <c>.get</c> sorts by (the description's <c>sortable</c>, the SDK's <c>SortableFields</c>), <c>Invoke-ZbxApi -Method</c>
/// the API's methods the connected server's version has.
/// </summary>
public sealed class ValueCompletionTests
{
    /// <summary>Every <c>Get-</c> on <see cref="ZabbixGetCmdlet{TEntity, TParameters}"/>, generated or hand-written.</summary>
    private static readonly string[] s_gets = [.. ModuleUnderTest.Zabbix.Cmdlets
        .Where(type => ParametersOf(type) is not null)
        .Select(type => type.GetCustomAttribute<CmdletAttribute>()!)
        .Select(cmdlet => $"{cmdlet.VerbName}-{cmdlet.NounName}")
        .Order(StringComparer.Ordinal)];

    private static Type? EntityOf(Type type)
    {
        for (Type? t = type.BaseType; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ZabbixGetCmdlet<,>)) return t.GetGenericArguments()[0];
        return null;
    }

    private static Type? ParametersOf(Type type)
    {
        for (Type? t = type.BaseType; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ZabbixGetCmdlet<,>)) return t.GetGenericArguments()[1];
        return null;
    }

    [Fact]
    public void SortField_completes_exactly_the_fields_each_get_sorts_by()
    {
        using Shell shell = Shell.Open();
        List<string> violations = [];
        foreach (string command in s_gets)
        {
            Type type = ModuleUnderTest.Zabbix.Cmdlets.Single(t => t.GetCustomAttribute<CmdletAttribute>() is { } c && $"{c.VerbName}-{c.NounName}" == command);
            var sortable = (IEnumerable<string>)ParametersOf(type)!.GetProperty("SortableFields", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            Run run = shell.Invoke("(TabExpansion2 -inputScript $s -cursorColumn $s.Length).CompletionMatches.CompletionText", new Dictionary<string, object?> { ["s"] = command + " -SortField " });
            string[] offered = [.. run.Output.Where(o => o is not null).Select(o => o.ToString()!).Order(StringComparer.Ordinal)];
            // Named as the objects written name them: the entity's property for a field it reads, else the wire name.
            Type entity = EntityOf(type)!;
            string[] expected = [.. sortable.Select(wire => entity.GetProperties().FirstOrDefault(p => p.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>()?.Name == wire)?.Name
                ?? entity.GetProperties().FirstOrDefault(p => string.Equals(p.Name, wire, StringComparison.OrdinalIgnoreCase))?.Name ?? wire)
                // The visible name sorts under the parameter's name too (-DisplayName), beside the record's member.
                .Concat(type.GetProperty("DisplayName") is not null && sortable.Contains("name") ? ["DisplayName"] : []).Order(StringComparer.Ordinal)];
            if (expected.Length > 0 && !offered.SequenceEqual(expected)) violations.Add($"{command}: offers {string.Join(",", offered)}, sorts by {string.Join(",", expected)}");
        }

        Assert.True(violations.Count == 0, string.Join('\n', violations));
    }

    [Fact]
    public void Tab_after_SortField_offers_the_object_s_fields()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("$s = 'Get-ZbxItem -SortField '; (TabExpansion2 -inputScript $s -cursorColumn $s.Length).CompletionMatches.CompletionText");

        Assert.Empty(run.Errors);
        string[] offered = [.. run.Output.Where(o => o is not null).Select(o => o.ToString())];
        Assert.Contains("Key", offered);
        Assert.Contains("Name", offered);
        Assert.DoesNotContain(offered, text => text.Contains('/', StringComparison.Ordinal) || text.StartsWith("./", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tab_after_Method_offers_the_methods_the_connected_version_has()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("foreach ($s in 'Invoke-ZbxApi -Method host.', 'Invoke-ZbxApi apm', 'Invoke-ZbxApi -Method discoveryrule.c') { (TabExpansion2 -inputScript $s -cursorColumn $s.Length).CompletionMatches.CompletionText; '--' }");

        Assert.Empty(run.Errors);
        string[] offered = [.. run.Output.Where(o => o is not null).Select(o => o.ToString())];
        int first = Array.IndexOf(offered, "--");
        Assert.Contains("host.get", offered[..first]);
        Assert.Contains("host.create", offered[..first]);
        Assert.All(offered[..first], method => Assert.StartsWith("host.", method, StringComparison.Ordinal));
        // The fake server is 7.0: apm*.get arrived in 8.0, discoveryrule.copy is there until 7.4.
        int second = Array.IndexOf(offered, "--", first + 1);
        Assert.Empty(offered[(first + 1)..second]);
        Assert.Contains("discoveryrule.copy", offered[(second + 1)..^1]);
    }

    [Fact]
    public async Task Tab_on_an_id_parameter_lists_the_objects_by_name_and_inserts_their_ids()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01"), ("10085", "web-02"), ("20001", "db-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        CompletionResult[] byName = [.. shell.Complete("Get-ZbxHost -Id web").CompletionMatches];
        CompletionResult[] byId = [.. shell.Complete("Disable-ZbxHost -Id 1008").CompletionMatches];

        Assert.Equal(["10084", "10085"], byName.Select(match => match.CompletionText));
        Assert.Equal(["web-01", "web-02"], byName.Select(match => match.ListItemText));
        Assert.Equal(["10084", "10085"], byId.Select(match => match.CompletionText));
    }

    [Fact]
    public async Task Tab_on_an_item_key_offers_the_keys_of_the_host_the_command_names()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", """[{"itemid":"1","key_":"app.queue[orders]","name":"Orders queue"},{"itemid":"2","key_":"app.health","name":"Health"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        CompletionResult[] keys = [.. shell.Complete("Send-ZbxData -HostName web-01 -Key app.").CompletionMatches];

        Assert.Equal(["app.health", "'app.queue[orders]'"], keys.Select(match => match.CompletionText));
        JsonElement asked = Assert.Single(server.ParamsOf("item.get"));
        Assert.Equal("web-01", asked.GetProperty("host").GetString());
        Assert.Equal("app.", asked.GetProperty("search").GetProperty("key_").GetString());
    }

    [Fact]
    public void Tab_on_an_agent_key_offers_the_keys_the_session_answers()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("Start-ZbxPassiveAgent probe -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false; Register-ZbxAgentHandler probe app.health { 'ok' }");

            string[] tested = [.. shell.Complete("Test-ZbxAgentItem -Session probe -Key app.").CompletionMatches.Select(match => match.CompletionText)];
            string[] registered = [.. shell.Complete("Unregister-ZbxAgentHandler probe -KeyName ").CompletionMatches.Select(match => match.CompletionText)];
            string[] builtIn = [.. shell.Complete("Test-ZbxAgentItem agent.p").CompletionMatches.Select(match => match.CompletionText)];

            Assert.Equal(["app.health"], tested);
            Assert.Equal(["app.health"], registered);
            Assert.Contains("agent.ping", builtIn);
        }
        finally
        {
            shell.Invoke("Stop-ZbxPassiveAgent probe -Confirm:$false");
        }
    }

    [Fact]
    public void Tab_after_a_session_command_offers_the_running_sessions_of_its_kind_and_no_file()
    {
        using Shell shell = Shell.Open();
        try
        {
            shell.Invoke("'web-agent', 'db-agent' | ForEach-Object { Start-ZbxPassiveAgent $_ -HostName web-01 127.0.0.1 -Port 0 -Confirm:$false }");
            shell.Invoke("Start-ZbxPassiveProxy dmz 127.0.0.1 -Version 7.4 -Port 0 -Confirm:$false");

            Run run = shell.Invoke("""
                foreach ($s in 'Stop-ZbxPassiveAgent ', 'Stop-ZbxActiveAgent ', 'Register-ZbxAgentHandler -Session w', 'Write-ZbxPassiveProxyHistory ') {
                    (TabExpansion2 -inputScript $s -cursorColumn $s.Length).CompletionMatches.CompletionText -join ','
                }
                """);

            Assert.Empty(run.Errors);
            Assert.Equal(["db-agent,web-agent", string.Empty, "web-agent", "dmz"], run.Output.Select(o => o.ToString()));
        }
        finally
        {
            shell.Invoke("Get-ZbxPassiveAgent | Stop-ZbxPassiveAgent -Confirm:$false; Stop-ZbxPassiveProxy dmz -Confirm:$false");
        }
    }

    [Fact]
    public void Without_a_connection_Method_completes_every_described_method()
    {
        Assert.Contains("apmlog.get", ZabbixApiMethodCompleterAttribute.Methods("apm", version: null));
        Assert.DoesNotContain("apmlog.get", ZabbixApiMethodCompleterAttribute.Methods("apm", new Version(7, 0)));
        Assert.Equal(ZabbixApiMethods.All.Count, ZabbixApiMethodCompleterAttribute.Methods(string.Empty, version: null).Count());
    }
}
