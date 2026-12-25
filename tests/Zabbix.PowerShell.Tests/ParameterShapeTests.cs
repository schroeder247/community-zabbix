// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>The small parameter shapes that existing scripts rely on: positions, pipeline binding and name forms.</summary>
public sealed class ParameterShapeTests
{
    [Fact]
    public void Empty_text_is_never_what_refuses_a_row()
    {
        // An Import-Csv row carries every column as text. The binder passes over a cell it can't cast (an enum's name, a
        // port), and the command drops an empty cell it did cast (a 0, a length); a transformation that refuses the empty
        // text refuses the row, whatever the other cells hold.
        string[] offenders = [.. ModuleUnderTest.AllCmdlets.SelectMany(type => type.GetProperties()
            .Where(property => property.GetCustomAttributes<ParameterAttribute>().Any(use => use.ValueFromPipelineByPropertyName)
                // A row that names no object, or misses what the command requires, is refused either way: without its id a
                // Get- would take every object.
                && !(property.Name is "Id" or "TraceId" || property.GetCustomAttributes<ParameterAttribute>().All(use => use.Mandatory)))
            .Select(property => (Name: $"{type.Name}.{property.Name}", Problem: Problem(property)))
            .Where(found => found.Problem is not null).Select(found => $"{found.Name}: {found.Problem}"))];

        Assert.True(offenders.Length == 0, string.Join(Environment.NewLine, offenders));

        static string? Problem(PropertyInfo property)
        {
            try
            {
                object? value = string.Empty;
                foreach (ArgumentTransformationAttribute transformation in property.GetCustomAttributes().OfType<ArgumentTransformationAttribute>()) value = transformation.Transform(null!, value);
                // The binder casts next, and refuses the row when the range doesn't have what an empty text became.
                if (property.GetCustomAttribute<ValidateRangeAttribute>() is { MinRange: int least } && LanguagePrimitives.TryConvertTo(value, property.PropertyType, out object? cast) && cast is int number && number < least)
                    return $"its range starts at {least}, and an empty text is {number}";
                return null;
            }
            catch (ArgumentTransformationMetadataException refused)
            {
                return refused.Message;
            }
        }
    }

    [Fact]
    public void New_ZbxMaintenanceTimePeriod_takes_its_type_by_position()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("New-ZbxMaintenanceTimePeriod OneTime -Period 3600");

        Assert.Empty(run.Errors);
        Assert.Equal(ZabbixTimePeriodType.OneTime, Assert.IsType<ZabbixMaintenanceTimePeriodRequest>(Assert.Single(run.Output).BaseObject).TimePeriodType);
    }

    [Fact]
    public async Task Get_ZbxTrend_without_ItemId_asks_for_every_items_trends()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trend.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxTrend -First 5");

        Assert.Empty(run.Errors);
        Assert.Equal("""{"limit":5}""", Assert.Single(server.ParamsOf("trend.get")).GetRawText());
    }

    [Fact]
    public async Task Get_ZbxTrend_pages_with_Skip_and_First_and_asks_the_server_for_no_more()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trend.get", """[{"itemid":"1","clock":"1","num":"1","value_min":"1","value_avg":"1","value_max":"1"},{"itemid":"1","clock":"2","num":"1","value_min":"2","value_avg":"2","value_max":"2"},{"itemid":"1","clock":"3","num":"1","value_min":"3","value_avg":"3","value_max":"3"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxTrend -Skip 1 -First 1 | ForEach-Object { $_.Clock.ToUnixTimeSeconds() }");

        Assert.Empty(run.Errors);
        Assert.Equal(["2"], run.Output.Select(o => o.ToString()));
        Assert.Equal("""{"limit":2}""", Assert.Single(server.ParamsOf("trend.get")).GetRawText());
    }

    [Fact]
    public async Task Get_ZbxTask_takes_First_and_IncludeTotalCount()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("task.get", """[{"taskid":"1","type":"7","status":"1","clock":"1","ttl":"3600","proxyid":"0"},{"taskid":"2","type":"7","status":"1","clock":"1","ttl":"3600","proxyid":"0"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxTask -IncludeTotalCount -First 1");

        Assert.Empty(run.Errors);
        Assert.Equal(2, run.Output.Count);
        Assert.Equal(2UL, run.Output[0].BaseObject);                                          // the total, first
    }

    [Fact]
    public async Task Include_sends_each_named_select_option_as_extend_in_any_case()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Include interfaces, Tags");

        Assert.Empty(run.Errors);
        System.Text.Json.JsonElement request = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("extend", request.GetProperty("selectInterfaces").GetString());
        Assert.Equal("extend", request.GetProperty("selectTags").GetString());
        Assert.False(request.TryGetProperty("selectMacros", out _));
    }

    [Fact]
    public async Task Include_refuses_a_name_that_is_not_a_select_option_at_binding()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);
        int before = server.Calls.Count;

        Run run = shell.Invoke("Get-ZbxHost -Include Bogus");

        Assert.IsAssignableFrom<System.Management.Automation.ParameterBindingException>(Assert.Single(run.Errors).Exception);
        Assert.Equal(before, server.Calls.Count);
    }

    [Fact]
    public async Task Publish_ZbxDashboard_takes_a_piped_hashtable_through_the_requests_own_contract()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("dashboard.get", "[]");
        server.On("dashboard.create", """{"dashboardids":["4"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("@{ name = 'next-board'; display_period = 30; pages = @(@{ widgets = @() }) } | Publish-ZbxDashboard -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("dashboard.create"));
        Assert.Equal("next-board", request.GetProperty("name").GetString());
        Assert.Equal(30, request.GetProperty("display_period").GetInt32());
    }

    [Theory]
    [InlineData("-ManualClose", "1")]
    [InlineData("-ManualClose:$false", "0")]
    [InlineData("", null)]
    public async Task New_ZbxTrigger_ManualClose_is_a_switch(string argument, string? wire)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trigger.create", """{"triggerids":["8"]}""");
        server.On("trigger.get", """[{"triggerid":"8","description":"t"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke($"New-ZbxTrigger -Name t -Expression 'last(/h/k)=0' {argument} -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("trigger.create"));
        if (wire is null) Assert.False(request.TryGetProperty("manual_close", out _));
        else Assert.Equal(wire, request.GetProperty("manual_close").GetRawText());
    }

    [Fact]
    public async Task New_ZbxTrigger_Name_is_the_trigger_s_name_and_Description_its_comments()
    {
        // The API calls a trigger's name description and its description comments (CTriggerGeneral.php 8.0:1110);
        // the commands use the frontend's words.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trigger.create", """{"triggerids":["8"]}""");
        server.On("trigger.get", """[{"triggerid":"8","description":"CPU high","comments":"Runbook 7"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$t = New-ZbxTrigger -Name 'CPU high' -Expression 'last(/h/k)>90' -Description 'Runbook 7' -Confirm:$false; $t.Name; $t.Description");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("trigger.create"));
        Assert.Equal("CPU high", request.GetProperty("description").GetString());
        Assert.Equal("Runbook 7", request.GetProperty("comments").GetString());
        Assert.Equal(["CPU high", "Runbook 7"], run.Output.Select(o => o.BaseObject));
    }

    [Fact]
    public void New_ZbxServiceStatusRule_takes_severity_names_for_its_statuses()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("New-ZbxServiceStatusRule -Type 0 -LimitValue 1 -LimitStatus Warning -NewStatus High");

        Assert.Empty(run.Errors);
        var rule = Assert.IsType<ZabbixServiceStatusRuleRequest>(Assert.Single(run.Output).BaseObject);
        Assert.Equal(ZabbixServiceStatus.Warning, rule.LimitStatus);
        Assert.Equal((int)ZabbixSeverity.High, (int)rule.NewStatus);
    }

    [Theory]
    [InlineData("NP8MAC", "{$NP8MAC}")]
    [InlineData("$np8mac", "{$NP8MAC}")]
    [InlineData("{$NP8MAC}", "{$NP8MAC}")]
    [InlineData("NAME:\"ctx\"", "{$NAME:\"ctx\"}")]
    [InlineData("{$NAME:\"ctx\"}", "{$NAME:\"ctx\"}")]
    public async Task New_ZbxUserMacro_Macro_turns_a_bare_name_into_a_macro(string written, string wire)
    {
        // usermacro.create answers 'incorrect syntax near "NP8MAC"' for a bare name.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.create", """{"hostmacroids":["6"]}""");
        server.On("usermacro.get", """[{"hostmacroid":"6","macro":"{$NP8MAC}"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxUserMacro -HostId 10084 -Macro $m -Value v -Confirm:$false", new Dictionary<string, object?> { ["m"] = written });

        Assert.Empty(run.Errors);
        Assert.Equal(wire, Assert.Single(server.ParamsOf("usermacro.create")).GetProperty("macro").GetString());
    }

    [Theory]
    [InlineData("backup_dir", "{$BACKUP_DIR}")]
    [InlineData("{$BACKUP_DIR}", "{$BACKUP_DIR}")]
    public async Task Get_ZbxUserMacro_Name_selects_by_the_macro_not_the_description(string written, string wire)
    {
        // A user macro's name is its macro, not its free-text description: -Name filters on macro, normalized from a
        // bare name.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", """[{"hostmacroid":"6","macro":"{$BACKUP_DIR}"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxUserMacro -Name $m", new Dictionary<string, object?> { ["m"] = written });

        Assert.Empty(run.Errors);
        System.Text.Json.JsonElement sent = Assert.Single(server.ParamsOf("usermacro.get"));
        string selected = sent.TryGetProperty("filter", out System.Text.Json.JsonElement filter)
            ? filter.GetProperty("macro").EnumerateArray().Single().GetString()!
            : sent.GetProperty("search").GetProperty("macro").EnumerateArray().Single().GetString()!;
        Assert.Equal(wire, selected);
        Assert.False(sent.TryGetProperty("filter", out System.Text.Json.JsonElement f) && f.TryGetProperty("description", out _));
    }

    [Theory]
    [InlineData("@('10084','10085') | Get-ZbxHost")]
    [InlineData("[pscustomobject]@{ HostId = '10084' }, [pscustomobject]@{ HostId = '10085' } | Get-ZbxHost")]
    public async Task Piped_ids_and_objects_carrying_HostId_select_hosts_by_id(string script)
    {
        // -Id takes pipeline input by value and HostId by property name.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.Empty(run.Errors);
        string[] asked = [.. server.ParamsOf("host.get").SelectMany(p => p.GetProperty("hostids").EnumerateArray()).Select(id => id.GetString()!)];
        Assert.Equal(["10084", "10085"], asked);
    }

    [Fact]
    public async Task Get_ZbxNetworkDiscoveryRule_Id_answers_to_NetworkDiscoveryRuleId()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("(Get-Command Get-ZbxNetworkDiscoveryRule).Parameters['Id'].Aliases -contains 'NetworkDiscoveryRuleId'");

        Assert.Empty(run.Errors);
        Assert.Equal(true, Assert.Single(run.Output).BaseObject);
    }

    [Theory]
    [InlineData("Get-ZbxHost -Id 10084 | New-ZbxItem -Name i -Key k -Type Trapper -ValueType Unsigned -Force", "10084")]
    [InlineData("[pscustomobject]@{ TemplateId = '10001' } | New-ZbxItem -Name i -Key k -Type Trapper -ValueType Unsigned -Force", "10001")]
    // A real template.get record has no hostid (CTemplate.php:270-272 renames it to templateid), so the record's HostId
    // member must not bind $null by property name before the TemplateId alias gets its turn.
    [InlineData("Get-ZbxTemplate -Id 10001 | New-ZbxItem -Name i -Key k -Type Trapper -ValueType Unsigned -Force", "10001")]
    public async Task A_piped_host_or_template_is_what_New_ZbxItem_creates_the_item_on(string script, string hostId)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        server.On("template.get", """[{"templateid":"10001","host":"next-t","name":"next-t"}]""");
        server.On("item.create", """{"itemids":["9"]}""");
        server.On("item.get", """[{"itemid":"9","name":"i"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.Empty(run.Errors);
        Assert.Equal(hostId, Assert.Single(server.ParamsOf("item.create")).GetProperty("hostid").GetString());
    }

    [Fact]
    public async Task A_piped_hosts_zero_TemplateId_and_MaintenanceId_filter_nothing()
    {
        // On 8.0.0 host.get returns templateid/maintenanceid "0" (none); bound by property name onto
        // Get-ZbxTrigger -Template/-Maintenance it would send templateids: [0] and empty the result.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01","templateid":"0","maintenanceid":"0"}]""");
        server.On("trigger.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Id 10084 | Get-ZbxTrigger");

        Assert.Empty(run.Errors);
        JsonElement asked = Assert.Single(server.ParamsOf("trigger.get"));
        Assert.Equal("""["10084"]""", asked.GetProperty("hostids").GetRawText());
        Assert.False(asked.TryGetProperty("templateids", out _));
        Assert.False(asked.TryGetProperty("maintenanceids", out _));
    }

    [Theory]
    [InlineData("Get-ZbxItem -Id 23 | Get-ZbxTrigger", "trigger.get", "itemids", "templateids")]
    [InlineData("Get-ZbxItem -Id 23 | Get-ZbxTrigger", "trigger.get", "itemids", "hostids")]
    [InlineData("Get-ZbxHost -Id 10084 | Get-ZbxItem", "item.get", "hostids", "proxyids")]
    public async Task A_piped_record_binds_a_reference_filter_only_with_its_own_id(string script, string method, string kept, string dropped)
    {
        // The binder matches a property by name: an item's TemplateId (the template item it was inherited from) bound
        // Get-ZbxTrigger -Template, a host's ProxyId Get-ZbxItem -Proxy. A record's property binds a reference filter only
        // when the record is the filter's own object.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", """[{"itemid":"23","hostid":"10084","templateid":"12345","key_":"app.status"}]""");
        server.On("host.get", """[{"hostid":"10084","host":"web-01","proxyid":"5","monitored_by":"1"}]""");
        server.On("trigger.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.Empty(run.Errors);
        JsonElement asked = server.ParamsOf(method).Last();
        Assert.True(asked.TryGetProperty(kept, out _), asked.GetRawText());
        Assert.False(asked.TryGetProperty(dropped, out _), asked.GetRawText());
    }

    [Fact]
    public async Task A_users_own_record_binds_every_reference_it_names()
    {
        // A CSV row or a [pscustomobject] names its references as the user wrote them.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ TemplateId = '10001' } | Get-ZbxItem");

        Assert.Empty(run.Errors);
        Assert.Equal("""["10001"]""", server.ParamsOf("item.get").Last().GetProperty("templateids").GetRawText());
    }

    [Theory]
    [InlineData("New-ZbxHostGroup", "Name", 0)]
    [InlineData("New-ZbxHost", "Name", 0)]
    [InlineData("New-ZbxTemplate", "Name", 0)]
    [InlineData("New-ZbxTrigger", "Name", 0)]
    [InlineData("New-ZbxTrigger", "Expression", 1)]
    [InlineData("New-ZbxAction", "Name", 0)]
    [InlineData("New-ZbxAction", "EventSource", 1)]
    [InlineData("New-ZbxMediaType", "Name", 0)]
    [InlineData("New-ZbxMediaType", "Type", 1)]
    [InlineData("New-ZbxRole", "Type", 1)]
    [InlineData("New-ZbxUser", "UserName", 0)]
    [InlineData("New-ZbxUserMacro", "Macro", 0)]
    [InlineData("New-ZbxUserMacro", "Value", 1)]
    [InlineData("New-ZbxHostInterface", "HostReference", 0)]
    [InlineData("New-ZbxTag", "Tag", 0)]
    [InlineData("New-ZbxTag", "Value", 1)]
    [InlineData("New-ZbxHttpTestStep", "Name", 0)]
    [InlineData("New-ZbxHttpTestStep", "Url", 1)]
    [InlineData("New-ZbxActionCondition", "Conditiontype", 0)]
    [InlineData("New-ZbxLldFilterCondition", "Value", 1)]
    [InlineData("New-ZbxMapLinkTrigger", "TriggerId", 0)]
    [InlineData("New-ZbxDashboardWidget", "Type", 0)]
    [InlineData("Set-ZbxHostGroup", "Name", 0)]
    [InlineData("Remove-ZbxHost", "Name", 0)]
    [InlineData("Set-ZbxModule", "Id", 0)]
    [InlineData("Remove-ZbxHostInterface", "Id", 0)]
    [InlineData("Add-ZbxTag", "Name", 0)]
    [InlineData("Add-ZbxTag", "Value", 1)]
    [InlineData("Remove-ZbxTag", "Name", 0)]
    [InlineData("Invoke-ZbxScript", "HostReference", 1)]
    public void A_parameter_keeps_the_shipped_modules_position(string command, string parameter, int position)
    {
        // Positional parameters are part of the module's contract: without them New-ZbxHostGroup Databases binds
        // nothing, and Get-ZbxHost x | Add-ZbxTag env prod binds env as the host.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"(Get-Command {command}).Parameters['{parameter}'].ParameterSets.Values | ForEach-Object Position | Select-Object -Unique");

        Assert.Empty(run.Errors);
        Assert.Equal(position, (int)Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public async Task A_piped_host_takes_a_tag_by_the_shipped_positional_form()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", parameters => parameters.TryGetProperty("selectTags", out _)
            ? """[{"hostid":"10084","host":"web-01","tags":[]}]"""
            : FakeZabbix.Hosts(("10084", "web-01")));
        server.On("host.update", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost web-01 | Add-ZbxTag env prod -Force");

        Assert.Empty(run.Errors);
        System.Text.Json.JsonElement tag = Assert.Single(Assert.Single(server.ParamsOf("host.update")).EnumerateArray().Single().GetProperty("tags").EnumerateArray());
        Assert.Equal(("env", "prod"), (tag.GetProperty("tag").GetString(), tag.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task An_id_of_zero_piped_by_property_name_selects_nothing_by_id()
    {
        // A host piped to Get-ZbxTemplate binds its HostId to -Host; its TemplateId "0" must not bind to -Id, since
        // templateids: ["0"] empties the result. Zero is Zabbix's "none".
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("template.get", """[{"templateid":"10001","host":"t"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("[pscustomobject]@{ HostId = '10084'; TemplateId = '0' } | Get-ZbxTemplate");

        Assert.Empty(run.Errors);
        System.Text.Json.JsonElement sent = Assert.Single(server.ParamsOf("template.get"));
        Assert.Equal("""["10084"]""", sent.GetProperty("hostids").GetRawText());
        Assert.False(sent.TryGetProperty("templateids", out _));
    }

    [Fact]
    public async Task A_piped_object_selects_itself_not_every_object_of_its_host()
    {
        // PowerShell binds a piped record in the default set first, where -Host could take its HostId and leave its own
        // ItemId unbound: Get-ZbxItem -Id 23 | Get-ZbxItem would read every item of the host. (The pipeline
        // matrix's records carry "0" for every other id, which no filter binds, so it could not see this.)
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", """[{"itemid":"23","hostid":"10084","key_":"app.status"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxItem -Id 23 | Get-ZbxItem");

        Assert.Empty(run.Errors);
        System.Text.Json.JsonElement second = server.ParamsOf("item.get").Last();
        Assert.Equal("""["23"]""", second.GetProperty("itemids").GetRawText());
    }

    // The duration and point-in-time parameters have one shape across the three modules: a TimeSpan for a duration and a
    // DateTimeOffset for a point in time, never seconds as an int or a long clock.
    private static readonly string[] SharedShapes = ["Timeout", "Interval", "RefreshInterval", "HeartbeatInterval", "CheckTimeout", "Clock", "From", "Till", "PeriodFrom", "PeriodTo", "Format"];

    private static IEnumerable<(Type Cmdlet, PropertyInfo Parameter)> Parameters() => ModuleUnderTest.AllCmdlets
        .SelectMany(type => type.GetProperties().Where(p => p.GetCustomAttributes<ParameterAttribute>(true).Any()).Select(p => (type, p)));

    [Fact]
    public void Every_command_that_selects_a_connection_takes_it_as_Connection_by_object_or_name()
    {
        // SD03, "Use Consistent Parameter Types": what Connect-ZbxServer -PassThru writes binds to every command that
        // selects a connection, Disconnect-ZbxServer's included, under one name, as the object or its name.
        (Type Cmdlet, PropertyInfo Parameter)[] connections = [.. Parameters()
            .Where(parameter => (Nullable.GetUnderlyingType(parameter.Parameter.PropertyType) ?? parameter.Parameter.PropertyType) == typeof(ZabbixConnection))];

        Assert.Contains(connections, parameter => parameter.Cmdlet == typeof(Commands.DisconnectZbxServerCommand));
        Assert.Contains(connections, parameter => parameter.Cmdlet == typeof(Commands.SetZbxContextCommand));
        Assert.All(connections, parameter =>
        {
            Assert.Equal("Connection", parameter.Parameter.Name);
            Assert.NotNull(parameter.Parameter.GetCustomAttribute<ZabbixConnectionTransformationAttribute>());
            Assert.NotNull(parameter.Parameter.GetCustomAttribute<ZabbixConnectionCompleterAttribute>());
        });
    }

    [Fact]
    public void A_parameter_name_means_one_type_in_all_three_modules()
    {
        // A generated New-/Set- field of the same name is the API's own value in its grammar ("3s", "{$TIMEOUT}"), the SDK's
        // type bound through ZabbixValueAttribute<T>, never this shape.
        string[] split = [.. Parameters()
            .Where(parameter => SharedShapes.Contains(parameter.Parameter.Name) && parameter.Parameter.PropertyType != typeof(string)
                && Generic(parameter.Parameter, typeof(ZabbixValueAttribute<>)) is null)
            .GroupBy(parameter => parameter.Parameter.Name)
            .Where(group => group.Select(parameter => Nullable.GetUnderlyingType(parameter.Parameter.PropertyType) ?? parameter.Parameter.PropertyType).Distinct().Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(parameter => $"{parameter.Cmdlet.Name} {parameter.Parameter.PropertyType.Name}"))}")];

        Assert.Empty(split);
    }

    [Fact]
    public void A_parameter_name_has_one_type_across_the_modules()
    {
        // SD03, "Use Consistent Parameter Types": a name keeps its type on every cmdlet. Compared by shape: a nullable
        // is its value type, an array its element, a reference a reference whatever it names, each object's own id one id
        // (-Id), each object's own enum one enum (-Status, -Type), each object's own request record or get parameters one record (-Tag, -Filter) and
        // each kind's own running session one session (-Session: an agent's, an active proxy's, a passive proxy's). The
        // reviewed differences are listed: the API's own word for two concepts (a report's -ActiveSince is a date, a
        // maintenance's a clock; an item's -Delay is an update interval, a web scenario's a length of time;
        // -ManualInput is a script's flag and the input Invoke-ZbxScript passes), a wire or agent command naming a host
        // group by the string it creates it under, the API's value beside a shell value of the same word (-Port and
        // -InterfacePort are the API's ZabbixPort, which takes a {$MACRO}, where an agent's or a proxy's listening
        // port, and the port Initialize-ZbxAgentHost reads from it, is a number; -Timeout is the API's ZabbixDuration
        // beside the TimeSpan a command waits; -Address is the API's text, an address or a DNS name, beside the IPAddress
        // a listener binds), and a list parameter's singular
        // beside another object's scalar of the same word (-Macro: a host's macros, a user macro's name; -Highlight: a
        // map link's highlights, a map's highlight flag;
        // -Column: a telemetry query's columns, a condition's column name; -Action: an event-processing rule's actions, the
        // action Get-ZbxAlert is asked for; -ProblemTag: the tags a service has, the filter Get-ZbxService is asked with,
        // and so -ServiceTag; -Retries: a web scenario's count, an SNMP interface's, which takes a {$MACRO}; -Step: a web
        // scenario's steps, a discovery override's place; -Status: a role's access to a page is allowed or not).
        string[] reviewed =
        [
            "Action: Record, Reference",
            "ActiveSince: DateOnly, DateTimeOffset",
            "ActiveTill: DateOnly, DateTimeOffset",
            "Address: IPAddress, String",
            "Agent: DnsEndPoint, String",
            "AuthenticationType: Enum, Int32",
            "Column: Record, String",
            "Configuration: JsonElement, Record",
            "Delay: ZabbixDuration, ZabbixInterval",
            "Details: Boolean, Record, String",
            "EventName: Record, String",
            "Expression: Record, String",
            "Highlight: Boolean, Record",
            "History: ZabbixDuration, ZabbixProxyHistoryItem",
            "HostGroup: Reference, String",
            "Id: Int64, String, ZabbixId",
            "InputObject: PSObject, Session, String",   // Wait-ZbxSession takes the sessions of every kind themselves: a name can be two kinds' at once
            "Interface: Record, Reference",
            "InterfacePort: Int32, ZabbixPort",
            "Key: String, ZabbixItemKey",
            "Kind: Enum, ZabbixSessionKind",
            "Macro: Record, ZabbixLldMacroName, ZabbixMacroName",
            "ManualInput: Boolean, String",
            "NewName: String, ZabbixMacroName",
            "Parameter: Double, Object, Record",
            "Period: Enum, ZabbixDuration, ZabbixTimePeriod",
            "Port: Int32, ZabbixPort",
            "Posts: JsonElement, String",
            "ProblemTag: Record, ZabbixTagFilter",
            "Protocol: Enum, ZabbixOtlpProtocol",
            "Proxy: Reference, Uri",
            "Required: Enum, String",
            "Retries: Int32, String",
            "Script: Reference, String",
            "Server: DnsEndPoint, String",
            "ServiceTag: Record, ZabbixTagFilter",
            "Status: Boolean, Enum",
            "Step: Int32, Record",
            "Stop: Boolean, Enum",
            "Tag: Record, String, ZabbixTagFilter",
            "Threshold: Record, String",
            "TimePeriod: Record, ZabbixTimePeriod",
            "Timeout: TimeSpan, ZabbixDuration",
            "Type: Enum, String",
            "Url: Record, String",
            "UseIP: Boolean, Enum",
            "User: Record, Reference",
            "UserGroup: Record, Reference",
            "Value: Object, String",
            "Version: Enum, Version",
        ];

        static string Shape(Type type)
        {
            Type value = Nullable.GetUnderlyingType(type) ?? (type.IsArray ? type.GetElementType()! : type);
            value = Nullable.GetUnderlyingType(value) ?? value;
            // A New-'s switch is the Set-'s Boolean of the same field: a create sets it with -X, an update names the value.
            if (value == typeof(System.Management.Automation.SwitchParameter)) return "Boolean";
            if (value.IsGenericType && value.GetGenericTypeDefinition() == typeof(ZabbixReference<>)) return "Reference";
            if (value.IsEnum && value.Namespace == "Community.Zabbix") return "Enum";
            if (value.IsValueType && typeof(IZabbixId).IsAssignableFrom(value)) return "ZabbixId";
            if (value == typeof(IZabbixSession) || value.GetInterface("IZabbixSession") is not null) return "Session";
            return value.Namespace == "Community.Zabbix.Requests" && (value.Name.EndsWith("Request", StringComparison.Ordinal) || value.Name.EndsWith("GetParameters", StringComparison.Ordinal)) ? "Record" : value.Name;
        }

        string[] split = [.. Parameters()
            .GroupBy(parameter => parameter.Parameter.Name)
            .Select(group => (group.Key, Shapes: group.Select(parameter => Shape(parameter.Parameter.PropertyType)).Distinct().Order(StringComparer.Ordinal).ToArray()))
            .Where(group => group.Shapes.Length > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Shapes)}")
            .Order(StringComparer.Ordinal)];

        Assert.True(reviewed.SequenceEqual(split), "new:\n" + string.Join('\n', split.Except(reviewed)) + "\ngone:\n" + string.Join('\n', reviewed.Except(split)));
    }

    [Fact]
    public void Every_Boolean_parameter_bound_by_property_name_reads_a_rows_text()
    {
        // docs/design/powershell-binding.md, "Switches and Booleans from text": an Import-Csv row carries True or False as
        // text, which the binder converts to no bool?, so without the transformation the column bound nothing, silently.
        string[] offenders = [.. Parameters()
            .Where(parameter => parameter.Parameter.PropertyType == typeof(bool?)
                && parameter.Parameter.GetCustomAttributes<ParameterAttribute>(true).Any(use => use.ValueFromPipelineByPropertyName)
                && parameter.Parameter.GetCustomAttribute<ZabbixBooleanTextAttribute>() is null)
            .Select(parameter => $"{parameter.Cmdlet.Name} -{parameter.Parameter.Name}")];

        Assert.Empty(offenders);
        Assert.NotNull(typeof(Commands.SetZbxItemCommand).GetProperty("FollowRedirects")!.GetCustomAttribute<ZabbixBooleanTextAttribute>());
    }

    [Fact]
    public void A_duration_is_a_TimeSpan_read_as_seconds_and_a_time_is_a_DateTimeOffset_read_as_a_date()
    {
        // No -FooSeconds int beside a TimeSpan sibling, and every TimeSpan or DateTimeOffset carries the transformation
        // that reads a number as seconds and a date as local time; every TimeOnly and DateOnly the one that reads its text
        // in the invariant culture.
        string[] offenders = [.. Parameters()
            .Where(parameter => parameter.Parameter.Name.EndsWith("Seconds", StringComparison.Ordinal)
                || ((Nullable.GetUnderlyingType(parameter.Parameter.PropertyType) ?? parameter.Parameter.PropertyType) == typeof(TimeSpan) && parameter.Parameter.GetCustomAttribute<ZabbixDurationAttribute>() is null)
                || ((Nullable.GetUnderlyingType(parameter.Parameter.PropertyType) ?? parameter.Parameter.PropertyType) == typeof(DateTimeOffset) && parameter.Parameter.GetCustomAttribute<ZabbixClockAttribute>() is null)
                || ((Nullable.GetUnderlyingType(parameter.Parameter.PropertyType) ?? parameter.Parameter.PropertyType) == typeof(TimeOnly) && parameter.Parameter.GetCustomAttribute<ZabbixTimeOfDayAttribute>() is null)
                || ((Nullable.GetUnderlyingType(parameter.Parameter.PropertyType) ?? parameter.Parameter.PropertyType) == typeof(DateOnly) && parameter.Parameter.GetCustomAttribute<ZabbixDateAttribute>() is null))
            .Select(parameter => $"{parameter.Cmdlet.Name} -{parameter.Parameter.Name}")];

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_parameter_of_a_Zabbix_grammar_is_the_SDK_type_bound_through_ZabbixValue()
    {
        // docs/design/powershell-binding.md, "Text in Zabbix's grammars". A request record's member of one of Zabbix's
        // grammars that a command takes as the parameter of its name is the member's type, T? (the allowed hosts an array of
        // their entries), bound through ZabbixValueAttribute<T>: without it the engine would read an unquoted 90d as the
        // number 90. New-ZbxHost's one-interface shorthand takes the interface's port the same way, and so does every command
        // that names an item by its key (Copy-ZbxItem, Get-ZbxAgentItem, Test-ZbxAgentItem, Initialize-ZbxAgentHost take several), and Invoke-ZbxApi its method. The Get- of an object
        // keyed by an item key selects as -Name does, so its -Key is text: a pattern as written, an exact key read by the
        // grammar at binding (ZabbixItemKeyPatternAttribute).
        (Type Cmdlet, string Name, Type Grammar, Type Declared)[] expected = [.. ModuleUnderTest.AllCmdlets
            .SelectMany(cmdlet => RequestOf(cmdlet) is { } record
                ? record.GetProperties().Select(member => (cmdlet, member.Name, Grammar: GrammarOf(member.PropertyType)))
                    .Where(member => member.Grammar is not null && cmdlet.GetProperty(member.Name)?.GetCustomAttributes<ParameterAttribute>().Any() == true)
                    .Select(member => (cmdlet, member.Name, member.Grammar!, Declared(member.Grammar!)))
                : [])
            .Append((typeof(Commands.NewZbxHostCommand), "InterfacePort", typeof(ZabbixPort), typeof(ZabbixPort?)))
            .Append((typeof(Commands.SendZbxDataCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey?)))
            .Append((typeof(Commands.SendZbxHistoryCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey?)))
            .Append((typeof(Commands.WriteZbxProxyHistoryCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey?)))
            .Append((typeof(Commands.StartZbxWatchCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey?)))
            .Append((typeof(Commands.StartZbxActiveAgentCommand), "HostMetadataItem", typeof(ZabbixItemKey), typeof(ZabbixItemKey?)))
            .Append((typeof(Commands.CopyZbxItemCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey[])))
            .Append((typeof(Commands.GetZbxAgentItemCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey[])))
            .Append((typeof(Commands.TestZbxAgentItemCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey[])))
            .Append((typeof(Commands.InitializeZbxAgentHostCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey[])))
            .Append((typeof(Commands.InvokeZbxApiCommand), "Method", typeof(ZabbixApiMethod), typeof(ZabbixApiMethod?)))
            .Append((typeof(Commands.NewZbxLldOverrideOperationCommand), "Delay", typeof(ZabbixInterval), typeof(ZabbixInterval?)))
            .Append((typeof(Commands.NewZbxLldOverrideOperationCommand), "History", typeof(ZabbixDuration), typeof(ZabbixDuration?)))
            .Append((typeof(Commands.NewZbxLldOverrideOperationCommand), "Trends", typeof(ZabbixDuration), typeof(ZabbixDuration?)))
            .Append((typeof(Commands.SetZbxUserMacroCommand), "NewName", typeof(ZabbixMacroName), typeof(ZabbixMacroName?)))];
        (Type Cmdlet, string Name, Type Grammar)[] carried = [.. Parameters()
            .Select(parameter => (parameter.Cmdlet, parameter.Parameter.Name, Grammar: Generic(parameter.Parameter, typeof(ZabbixValueAttribute<>))))
            .Where(parameter => parameter.Grammar is not null)
            .Select(parameter => (parameter.Cmdlet, parameter.Name, parameter.Grammar!))];

        string[] offenders = [.. expected
            .Where(member => member.Cmdlet.GetProperty(member.Name)!.PropertyType != member.Declared
                // A color is also taken by its name (ZabbixMapColorAttribute), where the frontend offers a palette.
                || (Generic(member.Cmdlet.GetProperty(member.Name)!, typeof(ZabbixValueAttribute<>)) != member.Grammar && !(member.Grammar == typeof(ZabbixColor) && member.Cmdlet.GetProperty(member.Name)!.IsDefined(typeof(ZabbixMapColorAttribute)))))
            .Select(member => $"{member.Cmdlet.Name} -{member.Name} ({member.Grammar.Name}): {member.Cmdlet.GetProperty(member.Name)!.PropertyType.Name}")
            .Concat(carried.Where(parameter => !expected.Any(member => (member.Cmdlet, member.Name, member.Grammar) == parameter))
                .Select(parameter => $"{parameter.Cmdlet.Name} -{parameter.Name} ({parameter.Grammar.Name}): not a grammar member")),
            // Each value is read once, at binding: no command keeps the text and parses it again.
            .. Parameters().Where(parameter => parameter.Parameter.GetCustomAttributes().Any(a => a.GetType().Name.Contains("ZabbixText", StringComparison.Ordinal)))
                .Select(parameter => $"{parameter.Cmdlet.Name} -{parameter.Parameter.Name}: text")];

        Assert.Empty(offenders);
        Assert.All(new[] { typeof(Commands.GetZbxItemCommand), typeof(Commands.GetZbxItemPrototypeCommand), typeof(Commands.GetZbxDiscoveryRuleCommand), typeof(Commands.GetZbxDiscoveryRulePrototypeCommand) },
            cmdlet => Assert.NotNull(cmdlet.GetProperty("Key")!.GetCustomAttribute<ZabbixItemKeyPatternAttribute>()));
        Assert.Contains((typeof(Commands.NewZbxItemCommand), "TrapperHosts", typeof(ZabbixPeer), typeof(ZabbixPeer[])), expected);
        Assert.Contains((typeof(Commands.SetZbxItemCommand), "Key", typeof(ZabbixItemKey), typeof(ZabbixItemKey?)), expected);
        Assert.Contains((typeof(Commands.NewZbxHttpTestStepCommand), "Timeout", typeof(ZabbixDuration), typeof(ZabbixDuration?)), expected);
        Assert.Contains((typeof(Commands.SetZbxHousekeepingCommand), "CompressOlder", typeof(ZabbixDuration), typeof(ZabbixDuration?)), expected);
        Assert.Contains((typeof(Commands.NewZbxHttpTestCommand), "Delay", typeof(ZabbixDuration), typeof(ZabbixDuration?)), expected);
        Assert.Contains((typeof(Commands.SetZbxHostInterfaceCommand), "Port", typeof(ZabbixPort), typeof(ZabbixPort?)), expected);
        Assert.Contains((typeof(Commands.NewZbxItemCommand), "Delay", typeof(ZabbixInterval), typeof(ZabbixInterval?)), expected);

        // The allowed hosts are a list of entries; every other grammar is one value.
        static Type Declared(Type grammar) => grammar == typeof(ZabbixPeer) ? typeof(ZabbixPeer[]) : typeof(Nullable<>).MakeGenericType(grammar);
    }

    // The request record a command's parameters fill: a generated New-'s create request, a generated or singleton Set-'s
    // update request, a nested-record builder's record, and the web scenario commands' requests.
    internal static Type? RequestOf(Type cmdlet)
    {
        if (cmdlet == typeof(Commands.NewZbxHttpTestCommand)) return typeof(ZabbixHttpTestCreateRequest);
        if (cmdlet == typeof(Commands.SetZbxHttpTestCommand)) return typeof(ZabbixHttpTestUpdateRequest);
        if (cmdlet.IsSubclassOf(typeof(ZabbixBuilderCmdlet)) && ModuleUnderTest.IsGenerated(cmdlet)) return Assert.Single(cmdlet.GetCustomAttribute<OutputTypeAttribute>()!.Type).Type;
        for (Type? type = cmdlet.BaseType; type is not null; type = type.BaseType)
        {
            if (!type.IsGenericType) continue;
            Type[] arguments = type.GetGenericArguments();
            switch (type.GetGenericTypeDefinition().Name)
            {
                case "ZabbixSetCmdlet`2": return arguments[1];
                case "ZabbixSingletonSetCmdlet`1": return arguments[0];
                case "ZabbixNewCmdlet`1":
                    // the request is named for the object's stem: a read model may add a word to it (ZabbixTaskRecord, ZabbixMfaMethod)
                    string entity = arguments[0].Name;
                    string name = "Community.Zabbix.Requests." + entity + "CreateRequest";
                    foreach (string word in (string[])["Record", "Method"])
                    {
                        if (arguments[0].Assembly.GetType(name) is not null || !entity.EndsWith(word, StringComparison.Ordinal)) continue;
                        name = "Community.Zabbix.Requests." + entity[..^word.Length] + "CreateRequest";
                    }
                    return arguments[0].Assembly.GetType(name) ?? throw new InvalidOperationException($"{cmdlet.Name}: no {name}");
            }
        }
        return null;
    }

    // The SDK type of one of Zabbix's grammars a record member holds, the allowed hosts' list as its entry type; null for
    // any other member.
    internal static Type? GrammarOf(Type member)
    {
        Type type = Nullable.GetUnderlyingType(member) ?? member;
        if (type == typeof(ZabbixInterval) || type == typeof(ZabbixDuration) || type == typeof(ZabbixPort) || type == typeof(ZabbixItemKey) || type == typeof(ZabbixColor) || type == typeof(ZabbixTimePeriod) || type == typeof(ZabbixMacroName) || type == typeof(ZabbixLldMacroName)) return type;
        Type? element = type.IsArray ? type.GetElementType() : type.IsGenericType ? type.GetGenericArguments()[0] : null;
        return element == typeof(ZabbixPeer) ? element : null;
    }

    // The type argument of the parameter's attribute of the generic attribute type given; null when it carries none.
    private static Type? Generic(PropertyInfo parameter, Type attribute)
        => parameter.GetCustomAttributes().Select(a => a.GetType()).FirstOrDefault(type => type.IsGenericType && type.GetGenericTypeDefinition() == attribute)?.GetGenericArguments()[0];

    [Theory]
    [InlineData("2", "00:00:02")]
    [InlineData("1.5", "00:00:01.5000000")]
    [InlineData("'00:00:03'", "00:00:03")]
    [InlineData("'45'", "00:00:45")]
    [InlineData("([timespan]::FromSeconds(4))", "00:00:04")]
    [InlineData("'2s'", "00:00:02")]
    [InlineData("'5m'", "00:05:00")]
    [InlineData("'1h'", "01:00:00")]
    [InlineData("'1d'", "1.00:00:00")]
    [InlineData("'2w'", "14.00:00:00")]
    [InlineData("' 30s '", "00:00:30")]
    public void A_duration_reads_a_number_as_seconds(string argument, string expected)
    {
        // PowerShell's own [timespan]2 is two ticks; the parameter's transformation reads it as two seconds.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"(Get-Command Wait-ZbxHost).Parameters['Timeout'].Attributes.Where({{ $_ -is [System.Management.Automation.ArgumentTransformationAttribute] }}).Transform($ExecutionContext, {argument}).ToString('c')");

        Assert.Empty(run.Errors);
        Assert.Equal(expected, Assert.Single(run.Output).ToString());
    }

    [Theory]
    [InlineData("7200", "02:00:00")]
    [InlineData("'7200'", "02:00:00")]
    [InlineData("'02:00'", "02:00:00")]
    [InlineData("'22:30'", "22:30:00")]
    [InlineData("([timespan]::FromHours(3))", "03:00:00")]
    [InlineData("([TimeOnly]::new(4, 15))", "04:15:00")]
    public void A_time_of_day_reads_a_number_as_seconds_after_midnight(string argument, string expected)
    {
        // PowerShell's own [TimeOnly]7200 is 7200 ticks; the parameter's transformation reads it as two hours.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"(Get-Command New-ZbxMaintenanceTimePeriod).Parameters['StartTime'].Attributes.Where({{ $_ -is [System.Management.Automation.ArgumentTransformationAttribute] }}, 'Last').Transform($ExecutionContext, {argument}).ToString('HH:mm:ss', [cultureinfo]::InvariantCulture)");

        Assert.Empty(run.Errors);
        Assert.Equal(expected, Assert.Single(run.Output).ToString());
    }

    [Theory]
    [InlineData("86400")]
    [InlineData("-1")]
    [InlineData("'25:00'")]
    [InlineData("'soon'")]
    public void A_time_outside_one_day_is_a_binding_error(string argument)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"New-ZbxMaintenanceTimePeriod -TimePeriodType Daily -Every 1 -StartTime {argument} -Period 900");

        Assert.StartsWith("ParameterArgumentTransformationError,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Test-ZbxAgentItem agent.ping -Timeout 0")]
    [InlineData("Test-ZbxAgentItem agent.ping -Timeout -1")]
    [InlineData("Test-ZbxAgentItem agent.ping -Timeout 'soon'")]
    [InlineData("Wait-ZbxHost web-01 -Timeout 0")]
    [InlineData("Wait-ZbxHost web-01 -Interval '0s'")]
    [InlineData("Wait-ZbxHost web-01 -Interval '5x'")]
    [InlineData("Wait-ZbxHost web-01 -Interval 'm'")]
    [InlineData("Wait-ZbxHost web-01 -Interval '-5m'")]
    [InlineData("Wait-ZbxHost web-01 -Interval '1.5m'")]
    public void A_duration_of_zero_or_less_or_not_a_duration_is_a_binding_error(string command)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke(command);

        Assert.StartsWith("ParameterArgumentTransformationError,", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_duration_parameter_takes_Zabbix_time_suffixes()
    {
        // The suffix form an item's update interval is written in ('30s', '5m') reads the same on every TimeSpan
        // parameter of the three modules, a narrower range included.
        string[] refused = [.. Parameters()
            .Where(parameter => (Nullable.GetUnderlyingType(parameter.Parameter.PropertyType) ?? parameter.Parameter.PropertyType) == typeof(TimeSpan))
            .Where(parameter => parameter.Parameter.GetCustomAttribute<ZabbixDurationAttribute>() is not { } duration
                || !Takes(duration, "2s", TimeSpan.FromSeconds(2)) || !Takes(duration, "1m", TimeSpan.FromMinutes(1)) || !Takes(duration, "2h", TimeSpan.FromHours(2)))
            .Select(parameter => $"{parameter.Cmdlet.Name} -{parameter.Parameter.Name}")];

        Assert.Empty(refused);
        Assert.Contains(Parameters(), parameter => parameter.Cmdlet.Name == "StartZbxWatchCommand" && parameter.Parameter.Name == "Interval");

        // A value outside the parameter's range is refused by design, so only those inside it are tried.
        static bool Takes(ZabbixDurationAttribute duration, string text, TimeSpan expected)
            => expected.TotalSeconds < duration.MinimumSeconds || (duration.MaximumSeconds > 0 && expected.TotalSeconds > duration.MaximumSeconds)
                || Equals(duration.Transform(null!, text), expected);
    }

    [Theory]
    [InlineData("(Get-Date '2026-10-01T08:00:00Z').ToUniversalTime()", 1790841600)]
    [InlineData("[DateTimeOffset]'2026-10-01T08:00:00Z'", 1790841600)]
    [InlineData("'2026-10-01T08:00:00Z'", 1790841600)]
    [InlineData("1790841600", 1790841600)]
    [InlineData("'1790841600.5'", 1790841600)]
    public async Task A_point_in_time_binds_a_date_seconds_or_a_clock(string from, long seconds)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("trend.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke($"Get-ZbxTrend -From ({from}) -First 1");

        Assert.Empty(run.Errors);
        Assert.Equal(seconds, Assert.Single(server.ParamsOf("trend.get")).GetProperty("time_from").GetInt64());
    }

    [Fact]
    public async Task A_date_without_a_kind_is_the_same_instant_on_From_and_in_a_Filter_hashtable()
    {
        // [datetime]'…' has no kind: local time on -From, and so in -Filter's hashtable too, never UTC there.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("problem.get", "[]");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            Get-ZbxProblem -From ([datetime]'2026-12-01 08:00')
            Get-ZbxProblem -Filter @{ time_from = [datetime]'2026-12-01 08:00' }
            """);

        Assert.Empty(run.Errors);
        long[] sent = [.. server.ParamsOf("problem.get").Select(request => request.GetProperty("time_from").GetInt64())];
        long local = new DateTimeOffset(new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Unspecified)).ToUnixTimeSeconds();
        Assert.Equal([local, local], sent);
    }

    [Theory]
    [InlineData("New-ZbxItem", true, true)]
    [InlineData("New-ZbxDiscoveryRule", true, true)]
    [InlineData("New-ZbxItemPrototype", true, true)]
    [InlineData("New-ZbxDiscoveryRulePrototype", true, true)]
    [InlineData("New-ZbxUserMacro", true, true)]
    [InlineData("New-ZbxValueMap", true, true)]
    [InlineData("New-ZbxHostInterface", true, false)]
    [InlineData("New-ZbxTemplateDashboard", false, true)]
    public void A_New_takes_its_owner_by_name_id_or_object_and_keeps_the_ids_name_as_an_alias(string command, bool host, bool template)
    {
        // As New-ZbxHttpTest: -Host is a host, -Template a template, each an id, a name or the object; the id's own name is
        // the alias a piped record or a row binds, so -HostId and -TemplateId still take an id. A host interface has no
        // template, and a template dashboard no host.
        Type type = typeof(Commands.NewZbxItemCommand).Assembly.GetType("Community.Zabbix.PowerShell.Commands." + command.Replace("-", "", StringComparison.Ordinal) + "Command", throwOnError: true)!;

        AssertOwner<ZabbixHost>(type.GetProperty("HostReference"), host, ["Host", "HostId"]);
        AssertOwner<ZabbixTemplate>(type.GetProperty("Template"), template, ["TemplateId"]);
        Assert.Null(type.GetProperty("HostId"));
        Assert.Null(type.GetProperty("TemplateId"));

        static void AssertOwner<TEntity>(PropertyInfo? property, bool expected, string[] aliases)
        {
            if (!expected)
            {
                Assert.Null(property);
                return;
            }
            Assert.NotNull(property);
            Assert.Equal(typeof(ZabbixReference<TEntity>), property.PropertyType);
            Assert.Equal(aliases, property.GetCustomAttributes<AliasAttribute>().SelectMany(alias => alias.AliasNames));
            Assert.NotNull(property.GetCustomAttribute<ZabbixReferenceAttribute<TEntity>>());
            Assert.NotNull(property.GetCustomAttribute<ZabbixCompleterAttribute<TEntity>>());
            Assert.All(property.GetCustomAttributes<ParameterAttribute>(), parameter => Assert.True(parameter.ValueFromPipelineByPropertyName));
        }
    }

    [Fact]
    public async Task New_ZbxItem_resolves_its_host_by_name_in_one_host_get_then_creates_on_its_id()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web-01")));
        server.On("item.create", """{"itemids":["9"]}""");
        server.On("item.get", """[{"itemid":"9","name":"i"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxItem -Host web-01 -Name i -Key k -Type Trapper -ValueType Unsigned -Force");

        Assert.Empty(run.Errors);
        JsonElement lookup = Assert.Single(server.ParamsOf("host.get"));
        Assert.Equal("web-01", Assert.Single(lookup.GetProperty("filter").GetProperty("host").EnumerateArray()).GetString());
        Assert.Equal("10084", Assert.Single(server.ParamsOf("item.create")).GetProperty("hostid").GetString());
        Assert.Equal(["host.get", "item.create", "item.get"], server.Calls.Select(call => call.Method).Where(method => method is not "user.get" and not "apiinfo.version"));
    }

    [Theory]
    [InlineData("New-ZbxUserMacro -Template 'Web App' -Macro '{$PORT}' -Value 8080 -Force", "10001", "template.get")]
    [InlineData("New-ZbxUserMacro -TemplateId 10001 -Macro '{$PORT}' -Value 8080 -Force", "10001", null)]
    [InlineData("New-ZbxUserMacro -HostId 10084 -Macro '{$PORT}' -Value 8080 -Force", "10084", null)]
    public async Task A_New_takes_a_template_by_name_or_either_owner_by_its_ids_alias_with_no_lookup(string script, string hostId, string? lookup)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("template.get", """[{"templateid":"10001","host":"Web App","name":"Web App"}]""");
        server.On("usermacro.create", """{"hostmacroids":["5"]}""");
        server.On("usermacro.get", """[{"hostmacroid":"5","macro":"{$PORT}"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.Empty(run.Errors);
        Assert.Equal(hostId, Assert.Single(server.ParamsOf("usermacro.create")).GetProperty("hostid").GetString());
        Assert.Equal(lookup is null ? 0 : 1, server.Calls.Count(call => call.Method is "host.get" or "template.get"));
    }

    [Theory]
    [InlineData("New-ZbxItem -Name i -Key k -Type Trapper -ValueType Unsigned -Force", "ZabbixRequiredFieldMissing")]
    [InlineData("New-ZbxItem -HostId 10084 -TemplateId 10001 -Name i -Key k -Type Trapper -ValueType Unsigned -Force", "ZabbixOwnerConflict")]
    public async Task A_New_needs_one_owner_a_host_or_a_template_and_sends_nothing_without_it(string script, string error)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.create", """{"itemids":["9"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        Assert.StartsWith(error + ",", Assert.Single(run.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("item.create"));
    }

    [Fact]
    public async Task An_owner_in_AdditionalProperty_is_the_owner()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.create", """{"itemids":["9"]}""");
        server.On("item.get", """[{"itemid":"9","name":"i"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxItem -Name i -Key k -Type Trapper -ValueType Unsigned -AdditionalProperty @{ hostid = '10084' } -Force");

        Assert.Empty(run.Errors);
        Assert.Equal("10084", Assert.Single(server.ParamsOf("item.create")).GetProperty("hostid").GetString());
    }
}
