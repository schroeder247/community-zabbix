// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
extern alias ZabbixGenerator;

using System.Text.Json;
using ZabbixGenerator::Community.Zabbix.Generator;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The names that stand where an id would (docs/adr/0031-human-centred-views.md): a record that belongs to another object
/// shows that object's name in its table, asked for with the read where the API has a select option for it and looked up
/// after it where the API has none.
/// </summary>
public sealed class ZabbixViewNamesTests
{
    private const string Host = """{"hostid":"10084","host":"web-01","name":"Web One"}""";

    private static string[] Lines(Run run) => [.. Assert.Single(run.Output).ToString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    [Fact]
    public void Every_column_a_reviewed_view_lists_is_in_the_table()
    {
        // A wire name that is neither a field nor a looked-up name, and an id or a secret, is left out without a word.
        ApiDescription description = ApiDescription.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "zabbix-api.json")));
        Dictionary<string, ServiceDescription> services = description.Services.GroupBy(s => s.Object).ToDictionary(g => g.Key, g => g.First());

        foreach (CmdletObject reviewed in description.CmdletShape.Objects.Where(o => o.View.Length > 0))
        {
            TypeDescription read = description.Types.First(t => t.Role == "read" && t.Object == reviewed.Object);
            Assert.Equal(reviewed.View, ZabbixTypesEmitter.TableColumns(read, services, reviewed.View).Select(f => f.Wire));
            Assert.InRange(reviewed.View.Length, 1, ZabbixTypesEmitter.MaxColumns);
        }
    }

    [Fact]
    public async Task An_item_table_names_its_host_and_writes_its_value_with_its_units()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[{\"itemid\":\"23\",\"hostid\":\"10084\",\"name\":\"CPU\",\"key_\":\"cpu\",\"status\":\"0\",\"lastvalue\":\"0.42\",\"units\":\"!%\",\"hosts\":[" + Host + "]}]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxItem | Out-String -Width 200");

        Assert.Empty(run.Errors);
        string[] lines = Lines(run);
        Assert.Matches(@"^Name\s+Hosts\s+Key\s+LastValue\s+LastClock\s+Status$", lines[0]);
        Assert.Matches(@"^CPU\s+Web One\s+cpu\s+0\.42 %\s+Active$", lines[2]);
        Assert.Equal("""["hostid","host","status","name"]""", server.ParamsOf("item.get").Single().GetProperty("selectHosts").GetRawText());
    }

    [Fact]
    public async Task A_read_asks_for_the_names_only_when_the_caller_has_not_said_what_to_return()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", parameters => parameters.TryGetProperty("countOutput", out _) ? "\"0\"" : "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            Get-ZbxItem -Include Hosts
            Get-ZbxItem -Filter @{ Output = @('itemid', 'name') }
            Get-ZbxItem -Filter @{ SelectHosts = @('hostid') }
            Get-ZbxItem -First 0 -IncludeTotalCount | Out-Null
            """);

        Assert.Empty(run.Errors);
        JsonElement[] sent = [.. server.ParamsOf("item.get")];
        Assert.Equal(4, sent.Length);
        Assert.Equal("\"extend\"", sent[0].GetProperty("selectHosts").GetRawText());
        Assert.False(sent[1].TryGetProperty("selectHosts", out _));
        Assert.Equal("""["hostid"]""", sent[2].GetProperty("selectHosts").GetRawText());
        Assert.False(sent[3].TryGetProperty("selectHosts", out _));
    }

    [Fact]
    public async Task A_problem_table_names_the_hosts_of_its_trigger_or_item_from_one_call_for_each()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("problem.get", """
            [{"eventid":"1","source":"0","object":"0","objectid":"50","name":"High CPU","severity":"4","clock":"1793290980"},
             {"eventid":"2","source":"0","object":"0","objectid":"50","name":"High CPU again","severity":"4","clock":"1793290980"},
             {"eventid":"3","source":"3","object":"4","objectid":"23","name":"Not supported","severity":"0","clock":"1793290980"},
             {"eventid":"4","source":"4","object":"6","objectid":"9","name":"Service down","severity":"4","clock":"1793290980"}]
            """);
        server.On("trigger.get", "[{\"triggerid\":\"50\",\"hosts\":[" + Host + """,{"hostid":"10085","host":"db-01","name":"DB One"}]}]""");
        server.On("item.get", """[{"itemid":"23","name":"CPU","hosts":[{"hostid":"10086","host":"app-01","name":"App One"}]}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxProblem | Out-String -Width 200");
        Run piped = shell.Invoke("$p = Get-ZbxProblem; $p[0].Hosts[0].HostId.ToString(); ($p[0] | Select-Object *).ObjectId; $null -eq $p[3].Hosts");

        Assert.Empty(run.Errors);
        string[] lines = Lines(run);
        Assert.Matches(@"^Name\s+Hosts\s+Severity\s+Clock\s+Acknowledged$", lines[0]);
        Assert.Matches(@"^High CPU\s+Web One, DB One\s+High", lines[2]);
        Assert.Matches(@"^Not supported\s+App One\s+NotClassified", lines[4]);
        Assert.Matches(@"^Service down\s+High", lines[5]);
        Assert.Empty(piped.Errors);
        Assert.Equal(["10084", "50", "True"], piped.Output.Select(o => o.ToString()));
        // One call a command, for the distinct ids.
        Assert.Equal("""["50"]""", server.ParamsOf("trigger.get").First().GetProperty("triggerids").GetRawText());
        Assert.Equal(2, server.ParamsOf("trigger.get").Count());
    }

    [Theory]
    [InlineData("Get-ZbxHistory -Item 990023", "history.get", """[{"itemid":"990023","clock":"1793290980","ns":"0","value":"0.42"}]""")]
    [InlineData("Get-ZbxTrend -Item 990023", "trend.get", """[{"itemid":"990023","clock":"1793290980","num":"1","value_min":"0.42","value_avg":"0.42","value_max":"0.42"}]""")]
    [InlineData("Get-ZbxGraphItem -Graph 7", "graphitem.get", """[{"gitemid":"1","graphid":"7","itemid":"990023","drawtype":"0","color":"FF0000"}]""")]
    public async Task A_record_of_an_item_names_the_item_and_its_host(string command, string method, string answer)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On(method, answer);
        server.On("item.get", "[{\"itemid\":\"990023\",\"name\":\"CPU load\",\"hosts\":[" + Host + "]}]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command + " | Out-String -Width 200");
        Run id = shell.Invoke("(" + command + " | Select-Object *).ItemId.ToString()");

        Assert.Empty(run.Errors);
        string text = string.Join('\n', Lines(run));
        Assert.Contains("CPU load", text, StringComparison.Ordinal);
        Assert.Contains("Web One", text, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"990023", text);
        Assert.Equal("990023", Assert.Single(id.Output).ToString());
    }

    [Fact]
    public async Task A_history_read_is_written_without_names_when_the_API_refuses_them()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("history.get", """[{"itemid":"23","clock":"1793290980","ns":"0","value":"0.42"}]""");
        server.On("item.get", FakeZabbix.Error(-32500, "Application error.", "No permissions."));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("(Get-ZbxHistory -Item 23).Value");

        Assert.Empty(run.Errors);
        Assert.Equal("0.42", Assert.Single(run.Output).ToString());
    }

    [Fact]
    public async Task A_token_names_its_user_a_user_its_role_and_a_value_map_its_host_or_template()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("token.get", """[{"tokenid":"7","name":"ci","userid":"3","status":"0"}]""");
        server.On("user.get", """[{"userid":"3","username":"deploy","roleid":"2","role":{"roleid":"2","name":"Admin role"}}]""");
        server.On("valuemap.get", """[{"valuemapid":"1","hostid":"10084","name":"Up or down"},{"valuemapid":"2","hostid":"10001","name":"Up or down"}]""");
        server.On("host.get", "[" + Host + "]");
        server.On("template.get", """[{"templateid":"10001","host":"linux","name":"Linux by agent"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxToken | Out-String -Width 200; Get-ZbxUser | Out-String -Width 200; Get-ZbxValueMap | Out-String -Width 200");

        Assert.Empty(run.Errors);
        Assert.Matches(@"ci\s+deploy\s+Enabled", run.Output[0].ToString()!);
        Assert.Matches(@"deploy\s+Admin role", run.Output[1].ToString()!);
        Assert.Matches(@"Up or down\s+Web One\s+Up or down\s+Linux by agent", run.Output[2].ToString()!);
    }

    [Fact]
    public void No_looked_up_name_binds_a_parameter_from_the_pipeline()
    {
        // A record piped on carries its note properties: one that named a parameter would bind there beside the record's id.
        // UserName is on a token alone, and no command that binds it takes a token.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("$names = '" + string.Join("', '", ZabbixTypesEmitter.LookedUp.Values.Select(f => f.Name).Where(n => n != "UserName")) + "'\n" + """
            foreach ($command in Get-Command -Module Community.Zabbix) {
                foreach ($parameter in $command.Parameters.Values) {
                    if (-not ($parameter.Attributes | Where-Object { $_.ValueFromPipelineByPropertyName })) { continue }
                    foreach ($name in @($parameter.Name) + $parameter.Aliases) { if ($name -in $names) { "$($command.Name) -$name" } }
                }
            }
            """);

        Assert.Empty(run.Errors);
        Assert.Empty(run.Output);
    }
}
