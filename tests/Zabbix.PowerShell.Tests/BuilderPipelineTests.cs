// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Reflection;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Every helper that builds a part of a Zabbix object (<see cref="ZabbixBuilderCmdlet"/>: <c>New-ZbxTag</c>,
/// <c>New-ZbxPreprocessingStep</c>, …) in a pipeline: one typed object out for each row in, as the row arrives, each made
/// of its own row alone, and a row that can't be one is that row's error.
/// </summary>
public sealed class BuilderPipelineTests
{
    /// <summary>Every helper.</summary>
    public static TheoryData<string> Builders => [.. BuilderTypes.Select(NameOf)];

    private static IEnumerable<Type> BuilderTypes => ModuleUnderTest.AllCmdlets.Where(type => type.IsSubclassOf(typeof(ZabbixBuilderCmdlet))).OrderBy(type => type.Name, StringComparer.Ordinal);

    private static string NameOf(Type type) => type.GetCustomAttribute<CmdletAttribute>() is { } cmdlet ? $"{cmdlet.VerbName}-{cmdlet.NounName}" : string.Empty;

    private static PropertyInfo[] ParametersOf(string command) => [.. BuilderTypes.Single(type => NameOf(type) == command).GetProperties()
        .Where(property => property.Name != nameof(ZabbixBuilderCmdlet.InputObject) && property.GetCustomAttributes<ParameterAttribute>().Any())];

    private static bool Required(PropertyInfo parameter) => parameter.GetCustomAttributes<ParameterAttribute>().Any(use => use.Mandatory);

    private static PSObject Row(IEnumerable<PropertyInfo> parameters)
    {
        var row = new PSObject();
        foreach (PropertyInfo parameter in parameters) row.Properties.Add(new PSNoteProperty(parameter.Name, BuilderSamples.Of(parameter)));
        return row;
    }

    // What an object holds, as its wire form: the comparison is of the whole object.
    private static string Text(PSObject built) => ZabbixJsonShape.FromShell(new Hashtable { ["built"] = built }).GetRawText();

    [Fact]
    public void Every_parameter_of_a_helper_takes_a_column()
    {
        string[] offenders = [.. BuilderTypes.SelectMany(type => ParametersOf(NameOf(type)).Where(parameter => !parameter.GetCustomAttributes<ParameterAttribute>().Any(use => use.ValueFromPipelineByPropertyName))
            .Select(parameter => $"{NameOf(type)} -{parameter.Name}"))];

        Assert.True(BuilderTypes.Count() >= 69, $"{BuilderTypes.Count()} helpers");
        Assert.Empty(offenders);
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void Each_row_is_one_object_of_its_own_columns(string command)
    {
        PropertyInfo[] parameters = ParametersOf(command);
        PSObject full = Row(parameters);
        // One column at least: a helper that requires none is given its first.
        PropertyInfo[] few = parameters.Any(Required) ? [.. parameters.Where(Required)] : [parameters[0]];
        PSObject little = Row(few);
        using Shell shell = Shell.Open();
        var given = new Dictionary<string, object?> { ["full"] = full, ["little"] = little, ["fullArguments"] = Arguments(parameters), ["littleArguments"] = Arguments(few) };

        // Each alone, from the command line: what the rows must come out as.
        Run alone = shell.Invoke($"{command} @fullArguments; {command} @littleArguments", given);
        Run piped = shell.Invoke($"$full, $little, $null, $full, $little | {command}", given);

        Assert.Empty(alone.Errors);
        // A $null is no object: a helper that requires something says so, and the rows after it go on.
        Assert.Equal(parameters.Any(Required) ? 1 : 0, piped.Errors.Count);
        Assert.All(piped.Errors, error => Assert.StartsWith("InputObjectMissingMandatory", error.FullyQualifiedErrorId, StringComparison.Ordinal));
        Assert.Equal(2, alone.Output.Count);
        // Nothing of the full row is left in the little one after it.
        Assert.Equal([Text(alone.Output[0]), Text(alone.Output[1]), Text(alone.Output[0]), Text(alone.Output[1])], piped.Output.Select(Text));

        static Hashtable Arguments(IEnumerable<PropertyInfo> parameters)
        {
            var arguments = new Hashtable();
            foreach (PropertyInfo parameter in parameters) arguments[parameter.Name] = BuilderSamples.Of(parameter);
            return arguments;
        }
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void An_object_leaves_as_its_row_arrives_and_a_bad_row_is_its_own_error(string command)
    {
        PSObject row = Row(ParametersOf(command));
        using Shell shell = Shell.Open();
        var given = new Dictionary<string, object?> { ["row"] = row };

        // An early stop downstream ends the source after the first row: nothing waits for the end of the input.
        Run first = shell.Invoke($"$script:sent = 0; $built = 1..5 | ForEach-Object {{ $script:sent++; $row }} | {command} | Select-Object -First 1; @($built).Count; $script:sent", given);
        // In the middle and last: a row with no column of the command's and a hashtable are refused, and the rest go on.
        Run mixed = shell.Invoke($"@($row, [pscustomobject]@{{ NoSuchColumn = 1 }}, @{{ NoSuchKey = 1 }}, $row | {command} | ForEach-Object {{ $_ }}).Count", given);
        Run none = shell.Invoke($"@() | {command}", given);

        Assert.Empty(first.Errors);
        Assert.Equal([1, 1], first.Output.Select(value => value.BaseObject));
        Assert.Equal(2, Assert.Single(mixed.Output).BaseObject);
        Assert.Equal(2, mixed.Errors.Count);
        Assert.All(mixed.Errors, error => Assert.StartsWith("InputObject", error.FullyQualifiedErrorId, StringComparison.Ordinal));
        Assert.Empty(none.Errors);
        Assert.Empty(none.Output);
    }

    [Fact]
    public void Rows_of_a_csv_file_are_typed_objects_and_an_empty_cell_is_not_given()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            @'
            Macro,Value,Type,Description
            SNMP_COMMUNITY,public,,
            {$LIMIT},90,Text,a limit
            '@ | ConvertFrom-Csv | New-ZbxMacro | ForEach-Object { "$($_.Macro)=$($_.Value) $($_.Description)".Trim() }
            @'
            Tag,Value
            env,prod
            team,
            '@ | ConvertFrom-Csv | New-ZbxTag | ForEach-Object { "$($_.Tag)=$($_.Value)" }
            """);

        Assert.Empty(run.Errors);
        Assert.Equal(["{$SNMP_COMMUNITY}=public", "{$LIMIT}=90 a limit", "env=prod", "team="], run.Output.Select(line => line.ToString()));
    }

    [Fact]
    public async Task What_a_helper_builds_from_rows_reaches_the_server_in_the_order_of_the_rows()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.create", """{"hostids":["10084"]}""").On("host.get", """[{"hostid":"10084","host":"web-01"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            $tags = [pscustomobject]@{ Tag = 'env'; Value = 'prod' }, [pscustomobject]@{ Tag = 'team'; Value = 'web' } | New-ZbxTag
            New-ZbxHost web-01 -Group 2 -Tag $tags -Confirm:$false | Out-Null
            """);

        Assert.Empty(run.Errors);
        Assert.Equal("""[{"tag":"env","value":"prod"},{"tag":"team","value":"web"}]""", Assert.Single(server.ParamsOf("host.create")).GetProperty("tags").GetRawText());
    }
}
