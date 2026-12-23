// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// <c>New-ZbxHttpTest</c>/<c>Set-ZbxHttpTest</c>/<c>Remove-ZbxHttpTest</c> and
/// <c>New-ZbxTask</c>, hand-written because their entity's <c>get</c> parameters record cannot implement
/// <see cref="IZabbixGetParameters"/> (no <c>searchWildcardsEnabled</c>/<c>filter</c>+<c>search</c> respectively), so
/// the generator skips them.
/// </summary>
public sealed class HttpTestAndTaskCommandsTests
{
    [Fact]
    public async Task New_ZbxHttpTest_creates_and_reads_the_scenario_back_with_a_typed_step()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        server.On("httptest.create", """{"httptestids":["2"]}""");
        server.On("httptest.get", """[{"httptestid":"2","name":"login"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $step = New-ZbxHttpTestStep -Name Homepage -Url 'http://localhost/' -StatusCodes 200 -StepNumber 1
            New-ZbxHttpTest -Name login -Host web-01 -Step @($step) -Confirm:$false
            """);

        Assert.Empty(run.Errors);
        dynamic created = Assert.Single(run.Output);
        Assert.Equal("2", created.HttpTestId.ToString());
        JsonElement request = Assert.Single(server.ParamsOf("httptest.create"));
        Assert.Equal("login", request.GetProperty("name").GetString());
        Assert.Equal("10084", request.GetProperty("hostid").GetString());
        JsonElement step = Assert.Single(request.GetProperty("steps").EnumerateArray());
        Assert.Equal("Homepage", step.GetProperty("name").GetString());
        Assert.Equal("200", step.GetProperty("status_codes").GetString());
    }

    [Theory]
    [InlineData("-VerifyPeer -VerifyHost", "1", "1")]
    [InlineData("-VerifyPeer:$false", "0", null)]
    [InlineData("", null, null)]
    public async Task New_ZbxHttpTest_takes_its_flags_as_switches_and_leaves_an_unwritten_one_to_the_server(string written, string? peer, string? host)
    {
        // -VerifyPeer and -VerifyHost were the only Booleans on a New-.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.create", """{"httptestids":["2"]}""").On("httptest.get", """[{"httptestid":"2","name":"login"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxHttpTest login 10084 @{ name = 'Home'; url = 'http://localhost/' } -Confirm:$false " + written);

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("httptest.create"));
        Assert.Equal(peer, request.TryGetProperty("verify_peer", out JsonElement sentPeer) ? Flag(sentPeer) : null);
        Assert.Equal(host, request.TryGetProperty("verify_host", out JsonElement sentHost) ? Flag(sentHost) : null);
    }

    [Fact]
    public async Task New_ZbxHttpTest_creates_every_piped_row_in_one_call_as_a_generated_New_does()
    {
        // It was the one New- with no -BatchSize and no -FailurePolicy, and it sent one httptest.create per row.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.create", """{"httptestids":["2","3"]}""");
        server.On("httptest.get", """[{"httptestid":"2","name":"a"},{"httptestid":"3","name":"b"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            'a', 'b' | ForEach-Object { [pscustomobject]@{ Name = $_; HostId = 10084; Step = @{ name = 'Home'; url = 'http://localhost/' } } } |
                New-ZbxHttpTest -Confirm:$false | ForEach-Object Name
            """);

        Assert.Empty(run.Errors);
        Assert.Equal(["a", "b"], run.Output.Select(o => (string)o.BaseObject));
        JsonElement sent = Assert.Single(server.ParamsOf("httptest.create"));
        Assert.Equal(["a", "b"], sent.EnumerateArray().Select(one => one.GetProperty("name").GetString()));
        Assert.Contains("BatchSize", (IEnumerable<string>)typeof(Commands.NewZbxHttpTestCommand).GetProperties().Select(p => p.Name));
        Assert.Contains("FailurePolicy", (IEnumerable<string>)typeof(Commands.NewZbxHttpTestCommand).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public async Task Get_ZbxHttpTest_has_the_shape_of_every_generated_Get()
    {
        // It was hand-written with -Id, -Name and -Host only: no -Include, -Filter, -SortField or search parameters.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.get", """[{"httptestid":"2","name":"login","agent":"Zabbix","status":"0","steps":[{"httpstepid":"9","name":"Home","no":"1"}]}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            Get-ZbxHttpTest 'log*' -Include Steps -SortField Name -Agent 'Zabbix*' | ForEach-Object { $_.Steps[0].Name }
            Get-ZbxHttpTest -Filter @{ status = 0 } | Out-Null
            Get-ZbxHttpTest -HttpTestId 2 | Out-Null
            """);

        Assert.Empty(run.Errors);
        Assert.Equal("Home", Assert.Single(run.Output).BaseObject);
        JsonElement[] sent = [.. server.ParamsOf("httptest.get")];
        Assert.Equal("extend", sent[0].GetProperty("selectSteps").GetString());
        Assert.Equal("name", Flag(sent[0].GetProperty("sortfield")));
        Assert.True(sent[0].GetProperty("searchWildcardsEnabled").GetBoolean());
        Assert.Equal("Zabbix*", Flag(sent[0].GetProperty("search").GetProperty("agent")));
        Assert.Equal("0", Flag(sent[1].GetProperty("filter").GetProperty("status")));
        Assert.Equal("""["2"]""", sent[2].GetProperty("httptestids").GetRawText());
    }

    [Fact]
    public async Task Get_ZbxHttpTest_says_which_exact_name_matched_nothing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHttpTest login");

        Assert.StartsWith("ZabbixNameNotFound,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    private static string? Flag(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.True => "1",
        JsonValueKind.False => "0",
        JsonValueKind.Array => string.Join(",", value.EnumerateArray().Select(Flag)),
        _ => value.GetRawText(),
    };

    [Fact]
    public void New_ZbxHttpTestStep_builds_a_step_without_its_number()
    {
        // The step number (-StepNumber) is optional; httptest.create requires "no" (CHttpTest.php
        // 7.0:304, 8.0:394), and New-ZbxHttpTest supplies it from the step's position.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("New-ZbxHttpTestStep -Name 'Homepage' -Url 'http://localhost/' -StatusCodes '200'");

        Assert.Empty(run.Errors);
        dynamic step = Assert.Single(run.Output);
        Assert.Equal("Homepage", step.name);
        Assert.Equal("200", step.status_codes);
        Assert.False(((System.Collections.IDictionary)((System.Management.Automation.PSObject)step).BaseObject).Contains("no"));
    }

    [Fact]
    public async Task Get_ZbxHost_HttpTest_takes_a_web_scenario_by_name_as_every_reference_filter_does()
    {
        // Was -HttpTestId (ids only): a web scenario has a hand-registered shape, so its name resolves in one httptest.get.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.get", """[{"httptestid":"2","name":"login"}]""");
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -HttpTest login; Get-ZbxHost -HttpTestId 2");

        Assert.Empty(run.Errors);
        Assert.Equal(2, run.Output.Count);
        Assert.All(server.ParamsOf("host.get"), request => Assert.Equal("""["2"]""", request.GetProperty("httptestids").GetRawText()));
        Assert.Equal(typeof(ZabbixReference<ZabbixHttpTest>[]), typeof(Commands.GetZbxHostCommand).GetProperty("HttpTest")!.PropertyType);
    }

    [Theory]
    [InlineData("-FollowRedirects", "1")]
    [InlineData("-FollowRedirects:$false", "0")]
    [InlineData("", null)]
    public void A_New_Boolean_is_a_switch_sent_as_written_and_left_to_the_server_when_not_given(string written, string? sent)
    {
        // Az and the cmdlet guidelines: a create takes a switch, not a [bool]; -X:$false still says false, and leaving it
        // out sends nothing, so the server's default (follow_redirects is on) holds.
        Assert.Equal(typeof(System.Management.Automation.SwitchParameter), typeof(Commands.NewZbxHttpTestStepCommand).GetProperty("FollowRedirects")!.PropertyType);
        Assert.Equal(typeof(System.Management.Automation.SwitchParameter), typeof(Commands.NewZbxItemCommand).GetProperty("VerifyPeer")!.PropertyType);
        Assert.Equal(typeof(bool?), typeof(Commands.SetZbxItemCommand).GetProperty("VerifyPeer")!.PropertyType);
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("New-ZbxHttpTestStep -Name 'Homepage' -Url 'http://localhost/' " + written);

        Assert.Empty(run.Errors);
        var step = (System.Collections.IDictionary)Assert.Single(run.Output).BaseObject;
        Assert.Equal(sent, step.Contains("follow_redirects") ? Convert.ToString(step["follow_redirects"], System.Globalization.CultureInfo.InvariantCulture) : null);
    }

    [Fact]
    public async Task New_ZbxHttpTest_numbers_the_steps_that_name_no_number_by_their_position()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        server.On("httptest.create", """{"httptestids":["2"]}""");
        server.On("httptest.get", """[{"httptestid":"2","name":"login"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $steps = (New-ZbxHttpTestStep Home 'http://localhost/'),
                     @{ name = 'Login'; url = 'http://localhost/login' },
                     [pscustomobject]@{ name = 'Out'; url = 'http://localhost/out' },
                     (New-ZbxHttpTestStep Last 'http://localhost/last' -StepNumber 9)
            New-ZbxHttpTest -Name login -Host web-01 -Step $steps -Confirm:$false
            """);

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("httptest.create"));
        Assert.Equal(
            ["Home=1", "Login=2", "Out=3", "Last=9"],
            request.GetProperty("steps").EnumerateArray().Select(step => $"{step.GetProperty("name").GetString()}={step.GetProperty("no").GetInt32()}"));
    }

    [Fact]
    public async Task New_ZbxHttpTest_Steps_accepts_a_hashtable_keyed_by_wire_names()
    {
        // The raw httptest.create calling convention: @{name=...; url=...; status_codes=...; no=...}.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        server.On("httptest.create", """{"httptestids":["2"]}""");
        server.On("httptest.get", """[{"httptestid":"2","name":"login"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            New-ZbxHttpTest -Name login -Host web-01 -Step @(@{name='Check Index'; url='http://localhost/'; status_codes='200'; no=1}) -Confirm:$false
            """);

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("httptest.create"));
        JsonElement step = Assert.Single(request.GetProperty("steps").EnumerateArray());
        Assert.Equal("Check Index", step.GetProperty("name").GetString());
        Assert.Equal(1, step.GetProperty("no").GetInt32());
    }

    [Theory]
    [InlineData("New-ZbxHttpTest", typeof(ZabbixHttpTestStepRequest[]))]
    [InlineData("Set-ZbxHttpTest", typeof(ZabbixHttpTestUpdateStepRequest[]))]
    public void The_Steps_of_a_web_scenario_are_the_requests_own_step_records(string command, Type expected)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"(Get-Command {command}).Parameters['Step'].ParameterType");

        Assert.Empty(run.Errors);
        Assert.Equal(expected, Assert.Single(run.Output).BaseObject);
    }

    [Theory]
    [InlineData("New-ZbxHttpTest -Name login -Host web-01 -Step 'not a step' -Confirm:$false")]
    [InlineData("New-ZbxHttpTest -Name login -Host web-01 -Step @{ name = 'Home'; no = 'first' } -Confirm:$false")]
    [InlineData("Set-ZbxHttpTest -Id 2 -Step @{ httpstepid = @(1, 2) } -Confirm:$false")]
    public async Task A_step_that_does_not_shape_the_request_record_is_a_binding_error(string command)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.StartsWith("ParameterArgumentTransformationError,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Calls, call => call.Method.StartsWith("httptest.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Set_ZbxHttpTest_Steps_takes_the_builders_output_as_update_steps()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.update", """{"httptestids":["2"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHttpTest -Id 2 -Step (New-ZbxHttpTestStep Home 'http://localhost/' -StepNumber 1), @{ httpstepid = '7'; url = 'http://localhost/new' } -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement[] steps = [.. Assert.Single(Assert.Single(server.ParamsOf("httptest.update")).EnumerateArray()).GetProperty("steps").EnumerateArray()];
        Assert.Equal("Home", steps[0].GetProperty("name").GetString());
        Assert.Equal("7", steps[1].GetProperty("httpstepid").GetString());
        Assert.False(steps[1].TryGetProperty("name", out _));
    }

    [Fact]
    public async Task New_ZbxHttpTest_sends_the_ssl_variables_headers_and_tags_fields()
    {
        // Every httptest.create field is a typed parameter; the pair lists take the flat hashtable.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        server.On("httptest.create", """{"httptestids":["2"]}""");
        server.On("httptest.get", """[{"httptestid":"2","name":"login"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            New-ZbxHttpTest -Name login -Host web-01 -Step @(@{ name = 'Home'; url = 'http://localhost/'; no = 1 }) `
                -SslCertificateFile cert.pem -SslKeyFile key.pem -SslKeyPassword (ConvertTo-SecureString 'k3y' -AsPlainText -Force) `
                -Variable @{ '{user}' = 'admin' } -Header ([ordered]@{ Accept = 'text/html'; 'X-Trace' = '1' }) -Tag @{ env = 'lab' } `
                -Confirm:$false | Out-Null
            """);

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("httptest.create"));
        Assert.Equal("cert.pem", request.GetProperty("ssl_cert_file").GetString());
        Assert.Equal("key.pem", request.GetProperty("ssl_key_file").GetString());
        Assert.Equal("k3y", request.GetProperty("ssl_key_password").GetString());
        Assert.Equal("""[{"name":"{user}","value":"admin"}]""", request.GetProperty("variables").GetRawText());
        Assert.Equal("""[{"name":"Accept","value":"text/html"},{"name":"X-Trace","value":"1"}]""", request.GetProperty("headers").GetRawText());
        Assert.Equal("""[{"tag":"env","value":"lab"}]""", request.GetProperty("tags").GetRawText());
    }

    [Fact]
    public async Task Set_ZbxHttpTest_sends_the_proxy_variables_headers_and_tags_fields()
    {
        // Set- carries -HttpProxy, -Variable, -Header and -Tag, as New- does.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.update", """{"httptestids":["2"]}""");
        server.On("httptest.get", """[{"httptestid":"2","name":"login"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            Set-ZbxHttpTest -Id 2 -HttpProxy 'http://proxy:3128' -Variable @{ '{user}' = 'admin' } `
                -Header @{ Accept = 'text/html' } -Tag @{ env = 'lab' } -Confirm:$false | Out-Null
            """);

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(Assert.Single(server.ParamsOf("httptest.update")).EnumerateArray());
        Assert.Equal("http://proxy:3128", request.GetProperty("http_proxy").GetString());
        Assert.Equal("""[{"name":"{user}","value":"admin"}]""", request.GetProperty("variables").GetRawText());
        Assert.Equal("""[{"name":"Accept","value":"text/html"}]""", request.GetProperty("headers").GetRawText());
        Assert.Equal("""[{"tag":"env","value":"lab"}]""", request.GetProperty("tags").GetRawText());
    }

    [Fact]
    public async Task Set_ZbxHttpTest_renames_by_id_and_reads_back()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.update", """{"httptestids":["2"]}""");
        server.On("httptest.get", """[{"httptestid":"2","name":"login-renamed"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Set-ZbxHttpTest -Id 2 -NewName login-renamed -Confirm:$false -PassThru");

        Assert.Empty(run.Errors);
        dynamic updated = Assert.Single(run.Output);
        Assert.Equal("login-renamed", updated.Name);
        JsonElement request = Assert.Single(Assert.Single(server.ParamsOf("httptest.update")).EnumerateArray());
        Assert.Equal("2", request.GetProperty("httptestid").GetString());
        Assert.Equal("login-renamed", request.GetProperty("name").GetString());
        Assert.Equal("2", Assert.Single(Assert.Single(server.ParamsOf("httptest.get")).GetProperty("httptestids").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Set_ZbxHttpTest_takes_a_scenario_by_name_and_changes_every_piped_one_in_one_call()
    {
        // A name resolves exactly, as Zabbix stores it (filter); piped scenarios are changed together.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.get", """[{"httptestid":"2","name":"login"},{"httptestid":"3","name":"login (old)"}]""");
        server.On("httptest.update", """{"httptestids":["2","4"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run byName = shell.Invoke("Set-ZbxHttpTest login -Retries 2 -Confirm:$false");
        Run piped = shell.Invoke("[Community.Zabbix.ZabbixHttpTest]@{ httptestid = '2'; name = 'login' }, '4' | Set-ZbxHttpTest -Retries 3 -Confirm:$false");

        Assert.Empty(byName.Errors);
        Assert.Empty(piped.Errors);
        JsonElement lookup = Assert.Single(server.ParamsOf("httptest.get"));
        Assert.Equal("login", Assert.Single(lookup.GetProperty("filter").GetProperty("name").EnumerateArray()).GetString());
        JsonElement[] updates = [.. server.ParamsOf("httptest.update")];
        Assert.Equal(["2"], updates[0].EnumerateArray().Select(request => request.GetProperty("httptestid").GetString()));
        Assert.Equal(["2", "4"], updates[1].EnumerateArray().Select(request => request.GetProperty("httptestid").GetString()));
    }

    [Fact]
    public async Task Remove_ZbxHttpTest_deletes_by_id()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.delete", """{"httptestids":["2"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxHttpTest -Id 2 -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("httptest.delete"));
        Assert.Equal("2", Assert.Single(request.EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Remove_ZbxHttpTest_refuses_a_name_two_scenarios_share()
    {
        // A scenario's name is unique on its host only: one that names two is ambiguous, and nothing is deleted.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.get", """[{"httptestid":"2","name":"login"},{"httptestid":"5","name":"login"}]""");
        server.On("httptest.delete", """{"httptestids":["2"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxHttpTest login -Confirm:$false");

        Assert.StartsWith("ZabbixReferenceAmbiguous,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("httptest.delete"));
    }

    [Fact]
    public async Task HttpCredential_sets_the_user_and_password_and_refuses_either_beside_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("httptest.update", """{"httptestids":["2"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        const string credential = "([pscredential]::new('web', (ConvertTo-SecureString 's3cret' -AsPlainText -Force)))";

        Run given = shell.Invoke($"Set-ZbxHttpTest -Id 2 -HttpCredential {credential} -Confirm:$false");
        Run both = shell.Invoke($"Set-ZbxHttpTest -Id 2 -HttpCredential {credential} -HttpUser other -Confirm:$false");

        Assert.Empty(given.Errors);
        JsonElement request = Assert.Single(Assert.Single(server.ParamsOf("httptest.update")).EnumerateArray());
        Assert.Equal("web", request.GetProperty("http_user").GetString());
        Assert.Equal("s3cret", request.GetProperty("http_password").GetString());
        Assert.StartsWith("ZabbixCredentialConflict,", Assert.Single(both.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Single(server.ParamsOf("httptest.update"));
    }

    [Fact]
    public async Task New_ZbxTask_creates_a_check_now_task_and_reads_it_back()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("task.create", """{"taskids":["9"]}""");
        server.On("task.get", """[{"taskid":"9","status":"1"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $request = [Community.Zabbix.Requests.ZabbixTaskRequest]::new()
            $itemProp = [Community.Zabbix.Requests.ZabbixTaskRequest].GetProperty('ItemId')
            $itemProp.SetValue($request, [Community.Zabbix.ZabbixItemId]::new(100084))
            New-ZbxTask -Type CheckNow -Request $request -Confirm:$false
            """);

        Assert.Empty(run.Errors);
        dynamic created = Assert.Single(run.Output);
        Assert.Equal("9", created.TaskId.ToString());
        JsonElement request = Assert.Single(server.ParamsOf("task.create"));
        Assert.Equal("100084", request.GetProperty("request").GetProperty("itemid").GetString());
        Assert.Equal("6", request.GetProperty("type").GetRawText());
    }
}
