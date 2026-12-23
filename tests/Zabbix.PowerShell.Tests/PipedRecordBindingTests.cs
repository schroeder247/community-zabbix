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
/// A generated <c>New-</c> or <c>Set-</c> takes every field by property name, so <c>Import-Csv hosts.csv | New-ZbxHost</c>
/// creates one host per row, while a piped Zabbix record binds only what is its own (its own object's references and its
/// own id): <c>Get-ZbxHost | New-ZbxItem</c> takes the host's id and never its description, <c>Get-ZbxEvent |
/// New-ZbxHost</c> binds nothing and is refused (<see cref="ZabbixPipedRecord"/>).
/// </summary>
public sealed class PipedRecordBindingTests
{
    /// <summary>Every generated <c>New-</c> and <c>Set-</c>.</summary>
    public static TheoryData<string> ChangeCommands { get; } = [.. ModuleUnderTest.Zabbix.Cmdlets
        .Where(type => ModuleUnderTest.IsGenerated(type) && IsChange(type))
        .Select(type => type.GetCustomAttribute<CmdletAttribute>()!)
        .Select(cmdlet => $"{cmdlet.VerbName}-{cmdlet.NounName}")
        .Order(StringComparer.Ordinal)];

    private static bool IsChange(Type type)
    {
        for (Type? t = type.BaseType; t is not null; t = t.BaseType)
            if (t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(ZabbixNewCmdlet<>) || t.GetGenericTypeDefinition() == typeof(ZabbixSetCmdlet<,>))) return true;
        return false;
    }

    [Theory]
    [MemberData(nameof(ChangeCommands))]
    public void Every_field_parameter_of_a_generated_New_or_Set_binds_by_property_name_and_no_secret_does(string command)
    {
        Type type = ModuleUnderTest.Zabbix.Cmdlets.Single(t => t.GetCustomAttribute<CmdletAttribute>() is { } c && $"{c.VerbName}-{c.NounName}" == command);
        // A switch that says what the command does (New-ZbxToken -Generate asks for the secret too) is not a field: a
        // column of that name must not turn it on.
        // -UnlinkTemplate is not a field either: it adds the dynamic -Clear, and PowerShell asks for dynamic parameters
        // before pipeline input binds, so a parameter that adds one must come from the command line.
        string[] notFields = ["AdditionalProperty", "Force", "PassThru", "Generate", "InputObject", "Connection", "BatchSize", "ThrottleLimit", "FailurePolicy", "UnlinkTemplate"];
        List<string> violations = [];
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            ParameterAttribute[] uses = [.. property.GetCustomAttributes<ParameterAttribute>(true)];
            if (uses.Length == 0 || Array.IndexOf(notFields, property.Name) >= 0) continue;
            // A Set-'s -Name and -Id say which objects to change, each in its own set; the pipeline says it through
            // InputObject, which reads a row's id or Name itself (ZabbixTargetCmdlet).
            if (uses.All(use => use.ParameterSetName is ZabbixParameterSets.ByName or ZabbixParameterSets.ById)) continue;
            // So do a scope's switch and ids (Set-ZbxUserMacro -Global, -GlobalMacroId), and a column named Global must not
            // turn a New- into the scope's.
            if (CommandScope.Selects(type, property)) continue;
            bool byName = uses.Any(use => use.ValueFromPipelineByPropertyName);
            // A credential (-Credential, -IpmiCredential) holds a password, so it is a secret too.
            bool secret = property.PropertyType == typeof(System.Security.SecureString) || property.PropertyType == typeof(PSCredential);
            if (byName == secret) violations.Add(property.Name + (secret ? " is a secret bound by property name" : " does not bind by property name"));
        }

        Assert.True(violations.Count == 0, command + ": " + string.Join(", ", violations));
    }

    [Fact]
    public async Task A_piped_object_s_properties_create_the_host_it_names()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.create", """{"hostids":["9"]}""").On("host.get", """[{"hostid":"9","host":"h1"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ Name = 'h1'; InterfaceIP = '10.0.0.1'; Description = 'from a row' } | New-ZbxHost -Group 2 -Confirm:$false -Verbose");

        Assert.Empty(run.Errors);
        Assert.Contains(run.Verbose, line => line.Contains("\"New host\" on target \"host 'h1'\"", StringComparison.Ordinal));
        JsonElement created = Assert.Single(server.ParamsOf("host.create"));
        Assert.Equal("h1", created.GetProperty("host").GetString());
        Assert.Equal("from a row", created.GetProperty("description").GetString());
        Assert.Equal("10.0.0.1", created.GetProperty("interfaces")[0].GetProperty("ip").GetString());
        Assert.Equal("2", created.GetProperty("groups")[0].GetProperty("groupid").GetString());
    }

    [Fact]
    public async Task WhatIf_names_the_piped_host_and_creates_nothing()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        // The prompt's text (what -WhatIf prints) is the verbose line -Confirm:$false -Verbose writes: target 'h1'.
        Run run = shell.Invoke("[pscustomobject]@{ Name = 'h1'; InterfaceIP = '10.0.0.1' } | New-ZbxHost -Group g -WhatIf");

        Assert.Empty(run.Errors);
        Assert.Empty(server.ParamsOf("host.create"));
        Assert.Empty(server.ParamsOf("hostgroup.get"));
    }

    [Fact]
    public async Task Each_row_of_a_csv_file_creates_its_own_host()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.create", """{"hostids":["9"]}""").On("host.get", """[{"hostid":"9","host":"h"}]""");
        server.On("hostgroup.get", """[{"groupid":"2","name":"Linux servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        string csv = Path.Combine(Path.GetTempPath(), $"hosts-{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(csv, "Name,InterfaceIP,Group\nweb-01,10.0.0.1,Linux servers\nweb-02,10.0.0.2,Linux servers\n", TestContext.Current.CancellationToken);
        try
        {
            Run run = shell.Invoke("Import-Csv -LiteralPath $csv | New-ZbxHost -Confirm:$false", new Dictionary<string, object?> { ["csv"] = csv });

            Assert.Empty(run.Errors);
            // The rows go together, in one host.create of both requests (New- batches as Set- and Remove- do).
            JsonElement[] created = [.. Requests(server, "host.create")];
            Assert.Equal(["web-01", "web-02"], created.Select(c => c.GetProperty("host").GetString()));
            Assert.Equal(["10.0.0.1", "10.0.0.2"], created.Select(c => c.GetProperty("interfaces")[0].GetProperty("ip").GetString()));
            Assert.All(created, c => Assert.Equal("2", c.GetProperty("groups")[0].GetProperty("groupid").GetString()));
        }
        finally
        {
            File.Delete(csv);
        }
    }

    [Theory]
    [InlineData("New-ZbxHost", "host.create", "hostids")]
    [InlineData("New-ZbxTemplate", "template.create", "templateids")]
    public async Task A_row_that_names_the_object_as_its_read_record_does_creates_it_under_those_names(string command, string method, string ids)
    {
        // The read records call the technical name HostName and the visible one VisibleName: a row exported from
        // Get-ZbxHost or Get-ZbxTemplate binds both.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On(method, $$"""{"{{ids}}":["9"]}""").On("host.get", """[{"hostid":"9","host":"a"}]""").On("template.get", """[{"templateid":"9","host":"a"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke($"[pscustomobject]@{{ HostName = 'a'; VisibleName = 'A'; Group = 2 }} | {command} -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement created = Assert.Single(server.ParamsOf(method));
        Assert.Equal("a", created.GetProperty("host").GetString());
        Assert.Equal("A", created.GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_row_s_visible_name_changes_nothing_on_Set_ZbxHost()
    {
        // A row of read records piped to Set- names the host by its id; its VisibleName is what the host already has.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("9", "a"))).On("host.update", """{"hostids":["9"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ HostId = 9; VisibleName = 'A'; Description = 'd' } | Set-ZbxHost -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement updated = Assert.Single(Assert.Single(server.ParamsOf("host.update")).EnumerateArray());
        Assert.False(updated.TryGetProperty("name", out _), updated.GetRawText());
        Assert.Equal("d", updated.GetProperty("description").GetString());
    }

    [Fact]
    public async Task A_piped_host_gives_a_new_item_its_id_and_nothing_else()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"7","host":"web-07","name":"Web seven","description":"the host's own","status":"1"}]""");
        server.On("item.create", """{"itemids":["70"]}""").On("item.get", """[{"itemid":"70","name":"n"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Id 7 | New-ZbxItem -Name n -Key k -Type Trapper -ValueType Float -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement created = Assert.Single(server.ParamsOf("item.create"));
        Assert.Equal("7", created.GetProperty("hostid").GetString());
        Assert.Equal("n", created.GetProperty("name").GetString());
        Assert.False(created.TryGetProperty("description", out _), created.GetRawText());
        Assert.False(created.TryGetProperty("status", out _), created.GetRawText());
    }

    [Fact]
    public async Task A_piped_record_of_another_object_binds_nothing_and_is_refused()
    {
        // An event's Name is not a host's name: Get-ZbxEvent | New-ZbxHost would have created a host named after it.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("event.get", """[{"eventid":"5","name":"CPU high","severity":"4"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxEvent -Id 5 | New-ZbxHost -Group 2 -Confirm:$false; 'after'");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("InputObjectNotBound,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("host.create"));
        Assert.Equal("after", run.Output[^1].ToString());
    }

    [Fact]
    public async Task A_piped_hashtable_is_refused_naming_the_cast_that_binds_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("@{ Description = 'from a table' } | New-ZbxHost -Name 'h1' -Group 2 -Confirm:$false");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("InputObjectNotBound,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("[pscustomobject]", error.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("host.create"));
    }

    [Fact]
    public async Task A_row_without_a_required_column_is_refused_by_the_binder()
    {
        // The fields the server requires are mandatory in New-'s default set, so a row that leaves one out (here the
        // host's name) is the engine's own refusal of that row, and the next row goes on.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.create", """{"hostids":["9"]}""").On("host.get", """[{"hostid":"9","host":"h2"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ Description = 'no name' }, [pscustomobject]@{ Name = 'h2' } | New-ZbxHost -Group 2 -Confirm:$false");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("InputObjectMissingMandatory,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal("h2", Assert.Single(server.ParamsOf("host.create")).GetProperty("host").GetString());
    }

    [Fact]
    public async Task A_csv_row_with_an_id_changes_the_fields_it_names()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("7", "web-07"), ("8", "web-08"))).On("host.update", """{"hostids":["7","8"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ HostId = '7'; Description = 'seven' }, [pscustomobject]@{ HostId = '8'; Description = 'eight' } | Set-ZbxHost -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement[] updates = [.. Assert.Single(server.ParamsOf("host.update")).EnumerateArray()];
        Assert.Equal(["7:seven", "8:eight"], updates.Select(u => u.GetProperty("hostid").GetString() + ":" + u.GetProperty("description").GetString()));
    }

    [Theory]
    [InlineData("[pscustomobject]@{ TriggerId = '1'; Severity = 'High' }, [pscustomobject]@{ TriggerId = '2'; ManualClose = $true }", "1:-:4 2:1:-")]
    [InlineData("[pscustomobject]@{ TriggerId = '1'; ManualClose = $false }, [pscustomobject]@{ TriggerId = '2'; Severity = 'High' }", "1:0:- 2:-:4")]
    public async Task A_switch_field_is_sent_only_for_the_record_that_gave_it(string records, string expected)
    {
        // -ManualClose is a switch, so "not given" is told from -ManualClose:$false by whether the record bound it. The
        // requests are built when the pipeline ends, and the engine leaves a key a record bound in BoundParameters: every
        // other trigger was sent manual_close 0, which no record asked for.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trigger.update", """{"triggerids":["1","2"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(records + " | Set-ZbxTrigger -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement[] updates = [.. Assert.Single(server.ParamsOf("trigger.update")).EnumerateArray()];
        Assert.Equal(expected, string.Join(' ', updates.Select(update => update.GetProperty("triggerid").GetString()
            + ":" + (update.TryGetProperty("manual_close", out JsonElement manualClose) ? manualClose.ToString() : "-")
            + ":" + (update.TryGetProperty("priority", out JsonElement priority) ? priority.ToString() : "-"))));
    }

    [Fact]
    public async Task A_switch_field_from_csv_text_binds_True_and_False_as_given_and_an_empty_cell_as_not_given()
    {
        // Import-Csv gives text. 'True'/'False' bound nothing (a switch takes no text), so the row changed nothing, and an
        // empty cell bound as present.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trigger.update", """{"triggerids":["1","2","3","4","5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            "TriggerId,ManualClose`n1,True`n2,False`n3,`n4,1`n5,0" | ConvertFrom-Csv | Set-ZbxTrigger -Confirm:$false
            """);

        Assert.Empty(run.Errors);
        JsonElement[] updates = [.. Assert.Single(server.ParamsOf("trigger.update")).EnumerateArray()];
        Assert.Equal("1:1 2:0 3:- 4:1 5:0", string.Join(' ', updates.Select(update => update.GetProperty("triggerid").GetString()
            + ":" + (update.TryGetProperty("manual_close", out JsonElement manualClose) ? manualClose.ToString() : "-"))));
    }

    [Fact]
    public async Task A_Boolean_field_from_csv_text_binds_as_given_an_empty_cell_as_not_given_and_other_text_as_that_rows_error()
    {
        // Import-Csv gives text, and the binder converts no text to a bool?: a row's False bound nothing, silently, so the
        // item kept the server's value whatever the column said.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.update", """{"itemids":["1","2","3","4","5"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            "ItemId,FollowRedirects,Description`n1,True`n2,False`n3,,x`n4,0`n5,1`n6,maybe,y" | ConvertFrom-Csv | Set-ZbxItem -Confirm:$false
            """);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.Contains("maybe", error.ToString(), StringComparison.Ordinal);
        JsonElement[] updates = [.. Assert.Single(server.ParamsOf("item.update")).EnumerateArray()];
        Assert.Equal("1:1 2:0 3:- 4:0 5:1", string.Join(' ', updates.Select(update => update.GetProperty("itemid").GetString()
            + ":" + (update.TryGetProperty("follow_redirects", out JsonElement follow) ? follow.ToString() : "-"))));
    }

    [Fact]
    public async Task New_from_csv_text_binds_a_switch_column_as_given()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trigger.create", """{"triggerids":["8"]}""").On("trigger.get", """[{"triggerid":"8","description":"t"}]""");
        server.On("host.create", """{"hostids":["9"]}""").On("host.get", """[{"hostid":"9","host":"h"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run triggers = shell.Invoke("""
            "Name,Expression,ManualClose`na,last(/h/k)=0,True`nb,last(/h/k)=0,False`nc,last(/h/k)=0," | ConvertFrom-Csv | New-ZbxTrigger -Confirm:$false
            """);
        // -UseIP's default is DNS when only a DNS name is given: an empty cell keeps that default.
        Run hosts = shell.Invoke("""
            [pscustomobject]@{ Host = 'h1'; InterfaceIP = '10.0.0.1'; UseIP = 'False' },
            [pscustomobject]@{ Host = 'h2'; InterfaceDns = 'h2.example'; UseIP = 'True' },
            [pscustomobject]@{ Host = 'h3'; InterfaceDns = 'h3.example'; UseIP = '' } | New-ZbxHost -Group @('7') -Confirm:$false
            """);

        Assert.Empty(triggers.Errors);
        Assert.Equal(["1", "0", "-"], Requests(server, "trigger.create").Select(request => request.TryGetProperty("manual_close", out JsonElement value) ? value.ToString() : "-"));
        Assert.Empty(hosts.Errors);
        Assert.Equal(["0", "1", "0"], Requests(server, "host.create").Select(request => Assert.Single(request.GetProperty("interfaces").EnumerateArray()).GetProperty("useip").ToString()));
    }

    [Fact]
    public async Task A_piped_host_never_sends_its_own_fields_back_as_changes()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"7","host":"web-07","name":"Web seven","description":"the host's own","status":"0","tls_connect":"1"}]""");
        server.On("host.update", """{"hostids":["7"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Id 7 | Set-ZbxHost -Status Disabled -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement update = Assert.Single(Assert.Single(server.ParamsOf("host.update")).EnumerateArray());
        Assert.Equal(["hostid", "status"], update.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Every hand-written command that changes or exports what the pipeline brings, with what it needs besides, and the
    /// records that are its own objects: the object it acts on (an event is its problem), the host a relationship command
    /// changes, the objects an export exports.
    /// </summary>
    public static TheoryData<string, string, string> HandWrittenConsumers { get; } = new()
    {
        { "Enable-ZbxHost", "", "ZabbixHost" },
        { "Disable-ZbxHost", "", "ZabbixHost" },
        { "Copy-ZbxHost", "-NewName zbx-copy", "ZabbixHost" },
        { "Copy-ZbxTemplate", "-NewName zbx-copy", "ZabbixTemplate" },
        { "Clear-ZbxHistory", "-Force", "ZabbixItem" },
        { "Confirm-ZbxProblem", "", "ZabbixProblem ZabbixEvent" },
        { "Invoke-ZbxCheckNow", "", "ZabbixItem" },
        { "Invoke-ZbxHostGroupPropagation", "-Permissions", "ZabbixHostGroup" },
        { "Invoke-ZbxTemplateGroupPropagation", "-Permissions", "ZabbixTemplateGroup" },
        { "Invoke-ZbxUserProvision", "", "ZabbixUser" },
        { "Reset-ZbxUserTotp", "", "ZabbixUser" },
        { "Unblock-ZbxUser", "", "ZabbixUser" },
        { "Sync-ZbxProxyConfig", "", "ZabbixProxy" },
        { "Set-ZbxHttpTest", "-Retries 2", "ZabbixHttpTest" },
        { "Remove-ZbxHttpTest", "-Force", "ZabbixHttpTest" },
        { "Add-ZbxHostGroupMember", "-Group zbx-matrix", "ZabbixHost" },
        { "Remove-ZbxHostGroupMember", "-Group zbx-matrix", "ZabbixHost" },
        { "Add-ZbxHostTemplate", "-Template zbx-matrix", "ZabbixHost" },
        { "Remove-ZbxHostTemplate", "-Template zbx-matrix", "ZabbixHost" },
        { "Add-ZbxTag", "-Name zbx-tag", "ZabbixHost ZabbixTemplate ZabbixItem ZabbixTrigger ZabbixHttpTest ZabbixService ZabbixHostPrototype ZabbixItemPrototype ZabbixTriggerPrototype" },
        { "Remove-ZbxTag", "-Name zbx-tag", "ZabbixHost ZabbixTemplate ZabbixItem ZabbixTrigger ZabbixHttpTest ZabbixService ZabbixHostPrototype ZabbixItemPrototype ZabbixTriggerPrototype" },
        { "Export-ZbxConfiguration", "", "ZabbixHostGroup ZabbixTemplateGroup ZabbixHost ZabbixTemplate ZabbixMap ZabbixMediaType ZabbixDashboard ZabbixImage ZabbixRegExp" },
    };

    [Theory]
    [MemberData(nameof(HandWrittenConsumers))]
    public async Task Every_record_a_Get_writes_changes_through_a_hand_written_command_only_the_object_it_is(string command, string arguments, string own)
    {
        // Each read record the module knows, with its own id (4711) and a name, piped in: a record of the command's own
        // object reaches the wire by that id; any other is refused (the binder's InputObjectNotBound, or the parameter's
        // refusal) and nothing is written. Before, a hand-written command bound any piped property its parameters
        // answered to: an event's Name was a tag, an item's HostId the host to export.
        const string id = "4711";
        HashSet<string> owned = [.. own.Split(' ')];
        Type[] producers = [.. typeof(ZabbixHost).Assembly.GetTypes().Where(ZabbixEntities.IsEntity).OrderBy(type => type.Name, StringComparer.Ordinal)];
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("apiinfo.version", "\"8.0.0\"").OnAny(PipelineMatrixTests.Matrix.Answer);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        var violations = new List<string>();
        foreach (Type producer in producers)
        {
            object shape = typeof(ZabbixEntities).GetMethod(nameof(ZabbixEntities.Of))!.MakeGenericMethod(producer).Invoke(null, null)!;
            string idField = (string)shape.GetType().GetProperty("IdField")!.GetValue(shape)!;
            string nameField = (string)shape.GetType().GetProperty("NameField")!.GetValue(shape)!;
            string json = idField == nameField ? $$"""{"{{idField}}":"{{id}}"}""" : $$"""{"{{idField}}":"{{id}}","{{nameField}}":"zbx-piped"}""";
            object record = JsonSerializer.Deserialize(json, Community.Zabbix.ZabbixApiJson.Default.GetTypeInfo(producer)!)!;
            int before = server.Calls.Count;

            Run run = shell.Invoke($"$piped | {command} {arguments} -Confirm:$false", new Dictionary<string, object?> { ["piped"] = record });

            (string Method, JsonElement Params, string? Authorization)[] calls = [.. server.Calls.Skip(before)];
            string[] writes = [.. calls.Where(call => !call.Method.EndsWith(".get", StringComparison.Ordinal) && call.Method != "apiinfo.version").Select(call => call.Method + " " + call.Params.GetRawText())];
            if (owned.Contains(producer.Name))
            {
                // The id reaches the wire in the change, or in the read the change starts from (Add-ZbxTag reads the host's
                // tags first, and the generic server answers its own host).
                if (run.Errors.Count > 0) violations.Add($"{producer.Name}: {run.Errors[0].FullyQualifiedErrorId}: {run.Errors[0].Exception.Message}");
                else if (writes.Length == 0 || !calls.Any(call => call.Params.GetRawText().Contains(id, StringComparison.Ordinal)))
                    violations.Add($"{producer.Name}: its id never reached the wire: {string.Join("; ", calls.Select(call => call.Method))}");
            }
            else
            {
                if (run.Errors.Count == 0) violations.Add($"{producer.Name}: not refused");
                if (writes.Length > 0) violations.Add($"{producer.Name}: wrote {string.Join("; ", writes)}");
            }
        }

        Assert.True(producers.Length >= 50, $"{producers.Length} records");
        Assert.True(violations.Count == 0, command + "\n" + string.Join('\n', violations));
    }

    // The requests a create sent: one object, or every element of a batch's array.
    private static IEnumerable<JsonElement> Requests(FakeZabbix server, string method)
        => server.ParamsOf(method).SelectMany(sent => sent.ValueKind == JsonValueKind.Array ? [.. sent.EnumerateArray()] : new[] { sent });
}
