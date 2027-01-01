// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
extern alias ZabbixGenerator;
using System.Collections;
using System.Management.Automation;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The nested-record builders (<c>New-ZbxActionCondition</c>, <c>New-ZbxMapLink</c>, ...) return the SDK's typed request
/// record: its properties are the parameters' names, its values typed, and its owner's parameter and a raw
/// <c>Invoke-ZbxApi</c> body send the same wire form. Also the value forms the builders normalize: LLD macro names, named
/// map colors and widget types.
/// </summary>
public sealed class NestedBuilderWireFormTests
{
    /// <summary>Every generated builder.</summary>
    public static TheoryData<string> Builders() => [.. BuilderTypes().Select(type => type.Name)];

    private static IEnumerable<Type> BuilderTypes()
        => typeof(ZabbixCmdlet).Assembly.GetTypes().Where(type => ModuleUnderTest.IsGenerated(type) && type.IsSubclassOf(typeof(ZabbixBuilderCmdlet))).OrderBy(type => type.Name, StringComparer.Ordinal);

    [Fact]
    public void Every_generated_builder_names_the_record_it_writes()
    {
        Assert.Equal(67, BuilderTypes().Count());
        Assert.All(BuilderTypes(), type => Assert.NotNull(ZabbixApiJson.Default.GetTypeInfo(RecordOf(type))));
    }

    private static Type RecordOf(Type builder) => Assert.Single(builder.GetCustomAttribute<OutputTypeAttribute>()!.Type).Type;

    [Fact]
    public void No_builder_takes_a_secret_so_no_builders_output_holds_one()
    {
        // A builder's output is a plain object a script keeps, prints and pipes, so a secret it took would sit there in
        // clear: a secret of a nested record is its owner's SecureString parameter (cmdlets.objects.<object>.nestedSecrets),
        // decoded only when the owner's request is built. A builder is a New- that needs no connection.
        string[] offenders = [.. typeof(ZabbixCmdlet).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<CmdletAttribute>() is { VerbName: "New" } && !typeof(ZabbixServerCmdlet).IsAssignableFrom(type))
            .SelectMany(type => type.GetProperties()
                .Where(property => property.GetCustomAttribute<ParameterAttribute>() is not null && property.PropertyType == typeof(System.Security.SecureString))
                .Select(property => type.Name + "." + property.Name))];

        Assert.Empty(offenders);
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void A_builder_given_every_parameter_writes_its_typed_record_with_every_one_of_them(string builder)
    {
        Type type = BuilderTypes().Single(t => t.Name == builder);
        JsonTypeInfo contract = ZabbixApiJson.Default.GetTypeInfo(RecordOf(type))!;
        CmdletAttribute cmdlet = type.GetCustomAttribute<CmdletAttribute>()!;
        PropertyInfo[] parameters = [.. type.GetProperties().Where(p => p.DeclaringType == type && p.GetCustomAttribute<ParameterAttribute>() is not null)];
        using Shell shell = Shell.Open();
        using var powershell = System.Management.Automation.PowerShell.Create(shell.Runspace);
        powershell.AddCommand(cmdlet.VerbName + "-" + cmdlet.NounName);
        foreach (PropertyInfo parameter in parameters) powershell.AddParameter(parameter.Name, BuilderSamples.Of(parameter));

        object record = Assert.Single(Shell.Invoke(powershell, builder)).BaseObject;

        Assert.Empty(powershell.Streams.Error);
        Assert.IsType(contract.Type, record);
        // One wire field for each parameter: none is taken and dropped.
        JsonObject wire = JsonSerializer.SerializeToNode(record, contract)!.AsObject();
        Assert.Equal(parameters.Length, wire.Count);
        // The owner's parameter takes it as it is, and a raw API body made from it is the same wire form.
        JsonNode? raw = JsonNode.Parse(ZabbixJsonShape.FromShell(new Hashtable { ["record"] = record }).GetRawText())!["record"];
        Assert.True(JsonNode.DeepEquals(wire, raw), builder + ": " + wire.ToJsonString() + " != " + raw?.ToJsonString());
    }

    [Fact]
    public void An_enum_parameter_is_the_enum_on_the_record_and_its_number_on_the_wire()
    {
        // A stringified "HostGroup" in a raw-API body would make action.create answer "an integer is expected".
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("$c = New-ZbxActionCondition -ConditionType HostGroup -Operator 0 -Value 7; [string]$c.ConditionType; $c.ConditionType -eq 0");

        Assert.Empty(run.Errors);
        Assert.Equal(["HostGroup", "True"], run.Output.Select(o => o.ToString()));
        Assert.Equal("""{"r":{"conditiontype":0,"operator":0,"value":"7"}}""", ZabbixJsonShape.FromShell(new Hashtable { ["r"] = shell.Invoke("$c").Output[0] }).GetRawText());
    }

    [Fact]
    public async Task A_builder_given_an_id_binds_onto_its_owner_record()
    {
        // An id parameter stores the id's string, not a ulong, which the owner's record could not bind ($.triggerid).
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("map.create", """{"sysmapids":["9"]}""");
        server.On("map.get", """[{"sysmapid":"9","name":"next-m"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $link = New-ZbxMapLink -Element1Id 1 -Element2Id 2 -LinkTrigger @(New-ZbxMapLinkTrigger -TriggerId 99 -Color DarkRed)
            $link.LinkTriggers[0].TriggerId
            New-ZbxMap -Name next-m -Width 800 -Height 600 -Link @($link) -Confirm:$false | Out-Null
            """);

        Assert.Empty(run.Errors);
        Assert.Equal("99", Assert.Single(run.Output).ToString());
        JsonElement link = Assert.Single(Assert.Single(server.ParamsOf("map.create")).GetProperty("links").EnumerateArray());
        Assert.Equal("1", link.GetProperty("selementid1").GetString());
        JsonElement trigger = Assert.Single(link.GetProperty("linktriggers").EnumerateArray());
        Assert.Equal("99", trigger.GetProperty("triggerid").GetString());
        Assert.Equal("AA0000", trigger.GetProperty("color").GetString());
    }

    [Fact]
    public void A_builder_refuses_a_reference_given_by_name_since_it_resolves_nothing()
    {
        // A builder talks to no server, so a name it cannot turn into an id is an error, never a silently dropped id.
        using Shell shell = Shell.Open();

        Run byName = shell.Invoke("New-ZbxActionOperation -OperationType GroupAdd -OperationGroup 'Linux servers'");
        Run byId = shell.Invoke("(New-ZbxActionOperation -OperationType GroupAdd -OperationGroup 5).OperationGroup[0].GroupId");

        // Refused at binding, naming the parameter, never thrown out of the command; and no name is offered by Tab.
        ErrorRecord refused = Assert.Single(byName.Errors);
        Assert.StartsWith("ParameterArgumentTransformationError,", refused.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("OperationGroup", refused.Exception.Message, StringComparison.Ordinal);
        Assert.Contains("Linux servers", refused.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(byId.Errors);
        Assert.Equal("5", Assert.Single(byId.Output).ToString());
        string[] completed = [.. ModuleUnderTest.AllCmdlets
            .Where(type => !typeof(ZabbixServerCmdlet).IsAssignableFrom(type))
            .SelectMany(type => type.GetProperties().Select(property => (type, property)))
            .Where(pair => pair.property.GetCustomAttributes(inherit: true).Any(attribute => attribute.GetType().Name.StartsWith("ZabbixCompleterAttribute", StringComparison.Ordinal)))
            .Select(pair => $"{pair.type.Name} -{pair.property.Name}")];
        Assert.Empty(completed);
    }

    [Theory]
    [InlineData("ifname")]
    [InlineData("IFNAME")]
    [InlineData("#IFNAME")]
    [InlineData("{#IFNAME}")]
    [InlineData("{#ifname}")]
    public void An_LLD_macro_name_is_written_in_its_braced_form(string given)
    {
        // An LLD macro name is written in its braced form (NAME -> {#NAME}).
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"(New-ZbxLldFilterCondition -Macro '{given}' -Value x).Macro; (New-ZbxLldMacroPath -LowLevelDiscoveryMacro '{given}' -Path '$.x').LowLevelDiscoveryMacro");

        Assert.Empty(run.Errors);
        Assert.Equal(["{#IFNAME}", "{#IFNAME}"], run.Output.Select(o => o.ToString()));
    }

    [Theory]
    [InlineData("New-ZbxMapShape -Type Rectangle -FontColor DarkGray", "FontColor", "333333")]
    [InlineData("New-ZbxMapShape -Type Rectangle -BackgroundColor lightgray", "BackgroundColor", "CCCCCC")]
    [InlineData("New-ZbxMapShape -Type Rectangle -BorderColor DDEEFF", "BorderColor", "DDEEFF")]
    [InlineData("New-ZbxMapShape -Type Rectangle -FontColor 112233", "FontColor", "112233")]
    [InlineData("New-ZbxMapLine -LineColor Red", "LineColor", "DD0000")]
    [InlineData("New-ZbxMapLine -LineColor AABBCC", "LineColor", "AABBCC")]
    [InlineData("New-ZbxMapLink -Element1Id 0 -Element2Id 1 -Color BrightGreen", "Color", "00CC00")]
    [InlineData("New-ZbxMapLink -Element1Id 0 -Element2Id 1 -Color aabbcc", "Color", "AABBCC")]   // in capitals, as the frontend writes a color
    [InlineData("New-ZbxMapLinkTrigger -TriggerId 456 -Color FF8800", "Color", "FF8800")]
    [InlineData("New-ZbxDashboardWidget -Type ProblemsBySeverity", "Type", "problemsbysv")]
    [InlineData("New-ZbxDashboardWidget -Type TriggerOverview", "Type", "trigover")]
    [InlineData("New-ZbxDashboardWidget -Type ScatterPlot", "Type", "scatterplot")]
    [InlineData("New-ZbxDashboardWidget -Type clock", "Type", "clock")]
    [InlineData("New-ZbxDashboardWidget -Type custom.myplugin", "Type", "custom.myplugin")]
    public void A_named_color_or_widget_type_is_written_as_its_wire_value_and_a_raw_value_passes_through(string build, string member, string wire)
    {
        // A color or widget type is a name or the wire value; one parameter takes both.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("[string](" + build + ")." + member);

        Assert.Empty(run.Errors);
        Assert.Equal(wire, Assert.Single(run.Output).ToString());
    }

    [Theory]
    [InlineData("New-ZbxMapLink -Element1Id 0 -Element2Id 1 -Color ZZZZZZ")]
    [InlineData("New-ZbxMapLink -Element1Id 0 -Element2Id 1 -Color FFF")]
    [InlineData("New-ZbxMapShape -Type Rectangle -FontColor Mauve")]
    public void A_color_that_is_neither_a_name_nor_six_hex_digits_is_refused_at_binding(string build)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke(build);

        Assert.IsType<ParameterBindingException>(Assert.Single(run.Errors).Exception, exactMatch: false);
    }

    [Theory]
    [InlineData("New-ZbxMapShape -Type Rectangle -FontColor Dark", "DarkGray")]
    [InlineData("New-ZbxMapLinkTrigger -TriggerId 1 -Color Bri", "BrightGreen")]
    [InlineData("New-ZbxDashboardWidget -Type ProblemsBy", "ProblemsBySeverity")]
    public void The_named_values_complete(string input, string expected)
    {
        using Shell shell = Shell.Open();

        CommandCompletion completion = shell.Complete(input);

        Assert.Contains(expected, completion.CompletionMatches.Select(match => match.CompletionText));
    }
}
