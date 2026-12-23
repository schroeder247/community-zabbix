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
/// A field the API marks required (unconditionally) is <c>Mandatory</c> on a generated <c>New-</c>, in its default
/// <c>Fields</c> set, so PowerShell asks for it or refuses the call at binding. <c>-AdditionalProperty</c> is its own set,
/// in which every field parameter is optional: the hashtable may carry a required field (<c>New-ZbxProxy</c> takes
/// <c>operating_mode</c> as <c>-AdditionalProperty @{ operating_mode = '0' }</c>), and <c>CreateAsync</c> validates
/// "required, once -AdditionalProperty is merged", naming the missing field. A generated <c>Set-</c> changes only what
/// it is given, so none of its field parameters is mandatory.
/// </summary>
public sealed class RequiredFieldEscapeHatchTests
{
    private static Type[] Generated(Type baseDefinition) => [.. typeof(ZabbixCmdlet).Assembly.GetExportedTypes()
        .Where(type => !type.IsAbstract && ModuleUnderTest.IsGenerated(type)
            && type.BaseType is { IsGenericType: true } baseType && baseType.GetGenericTypeDefinition() == baseDefinition)];

    // The parameters a command makes mandatory in its Fields set.
    private static string[] MandatoryFields(Type command) => [.. command.GetProperties()
        .Where(property => property.GetCustomAttributes<ParameterAttribute>().Any(use => use.ParameterSetName == ZabbixParameterSets.Fields && use.Mandatory))
        .Select(property => property.Name)
        .Order(StringComparer.Ordinal)];

    [Fact]
    public void A_generated_New_makes_a_required_field_Mandatory_unless_AdditionalProperty_is_given()
    {
        Type[] generatedNew = Generated(typeof(ZabbixNewCmdlet<>));
        Assert.NotEmpty(generatedNew);
        foreach (Type command in generatedNew)
        {
            Assert.Equal(ZabbixParameterSets.Fields, command.GetCustomAttribute<CmdletAttribute>()!.DefaultParameterSetName);
            ParameterAttribute escape = Assert.Single(command.GetProperty("AdditionalProperty")!.GetCustomAttributes<ParameterAttribute>());
            Assert.True(escape is { Mandatory: true, ParameterSetName: ZabbixParameterSets.AdditionalProperty }, command.Name + ": -AdditionalProperty is not mandatory in its own set");
            foreach (PropertyInfo property in command.GetProperties())
            {
                ParameterAttribute[] uses = [.. property.GetCustomAttributes<ParameterAttribute>()];
                if (uses.FirstOrDefault(use => use.ParameterSetName == ZabbixParameterSets.Fields) is not { } fields) continue;
                // A required field is mandatory in Fields and optional where -AdditionalProperty may carry it; nothing else
                // is split into the two sets, but a parameter the command's scope has no field for (New-ZbxUserMacro -Host,
                // which a global macro has none of): it is named in the object's two sets to stay out of the scope's.
                if (CommandScope.SwitchOf(command) is { } scope && uses.All(use => use.ParameterSetName != scope) && !fields.Mandatory)
                {
                    Assert.Equal([ZabbixParameterSets.AdditionalProperty, ZabbixParameterSets.Fields], uses.Select(use => use.ParameterSetName).Order(StringComparer.Ordinal));
                    continue;
                }
                Assert.True(fields.Mandatory, $"{command.Name}.{property.Name} is in the Fields set but not mandatory there");
                ParameterAttribute optional = Assert.Single(uses, use => use.ParameterSetName == ZabbixParameterSets.AdditionalProperty);
                Assert.False(optional.Mandatory, $"{command.Name}.{property.Name} is mandatory beside -AdditionalProperty");
            }
        }

        // The server's unconditional requirements, as the description derives them: item.create's value_type is required on
        // every arm, its master item, URL and SNMP OID only for some types, so those stay optional. Its owner, hostid, is one
        // of -Host and -Template, neither Mandatory: the command requires one after binding (ZabbixRequiredFieldMissing).
        Type item = generatedNew.Single(type => type.Name == "NewZbxItemCommand");
        Assert.Equal(["Key", "Name", "Type", "ValueType"], MandatoryFields(item));
        Assert.Equal(["Name"], MandatoryFields(generatedNew.Single(type => type.Name == "NewZbxHostGroupCommand")));
    }

    [Fact]
    public void No_generated_Set_parameter_is_Mandatory_for_an_API_required_field()
    {
        // A Set- sends only what it is given. Its -Name and -Id (each mandatory in its own set: they say which objects to
        // change) are not request fields.
        Type[] generatedSet = Generated(typeof(ZabbixSetCmdlet<,>));
        Assert.NotEmpty(generatedSet);
        foreach (Type command in generatedSet)
        {
            foreach (PropertyInfo property in command.GetProperties())
            {
                ParameterAttribute[] uses = [.. property.GetCustomAttributes<ParameterAttribute>()];
                if (uses.Length == 0 || uses.All(use => use.ParameterSetName is ZabbixParameterSets.ByName or ZabbixParameterSets.ById) || CommandScope.Selects(command, property)) continue;
                Assert.False(uses.Any(use => use.Mandatory), $"{command.Name}.{property.Name} is Mandatory=true, but a Set- changes only the fields it is given");
            }
        }
    }

    [Fact]
    public async Task New_ZbxProxy_OperatingMode_supplied_only_via_Properties_reaches_the_wire()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("proxy.create", """{"proxyids":["10"]}""");
        server.On("proxy.get", """[{"proxyid":"10","name":"proxy1","operating_mode":"0"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxProxy -Name proxy1 -AdditionalProperty @{ operating_mode = '0' } -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("proxy.create"));
        Assert.Equal("0", request.GetProperty("operating_mode").GetRawText());
    }

    [Fact]
    public async Task New_ZbxProxy_without_OperatingMode_is_refused_at_binding_or_with_a_clear_message()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        // Without -AdditionalProperty the mandatory parameter is missing: the engine's own error, which a console would
        // have prompted for.
        Run unbound = shell.Invoke("New-ZbxProxy -Name proxy1 -Confirm:$false");
        ErrorRecord missing = Assert.Single(unbound.Errors);
        Assert.StartsWith("MissingMandatoryParameter,", missing.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains("OperatingMode", missing.Exception.Message, StringComparison.Ordinal);

        // With a hashtable that does not carry it either, the command names the field and its parameter.
        Run run = shell.Invoke("New-ZbxProxy -Name proxy1 -AdditionalProperty @{ description = 'no mode' } -Confirm:$false");
        ErrorRecord error = Assert.Single(run.Errors);
        Assert.Contains("operating_mode", error.Exception.Message, StringComparison.Ordinal);
        Assert.Contains("OperatingMode", error.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf("proxy.create"));
    }

    [Fact]
    public async Task New_ZbxProxy_OperatingMode_bound_by_name_still_works_without_Properties()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("proxy.create", """{"proxyids":["10"]}""");
        server.On("proxy.get", """[{"proxyid":"10","name":"proxy1","operating_mode":"1"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("New-ZbxProxy -Name proxy1 -OperatingMode Passive -Confirm:$false");

        Assert.Empty(run.Errors);
        JsonElement request = Assert.Single(server.ParamsOf("proxy.create"));
        Assert.Equal("1", request.GetProperty("operating_mode").GetRawText());
    }
}
