// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Every method of the API is reached by a command of the module, or is listed in <c>schema/cmdlet-unmapped.json</c> with
/// the reason it has none: a method the schema gains shows here until it has a command or a reviewed reason.
/// </summary>
/// <remarks>
/// The cmdlet generator emits commands for the objects whose shape it knows and says nothing of the rest, so a method
/// with no command was found by reading the reference, never by a build. Reached means called: the module's own code,
/// generated and hand-written, is read for calls of the SDK client method the schema names for the API method.
/// </remarks>
[Trait("Scope", "Repository")]
public sealed class ApiMethodCoverageTests
{
    [Fact]
    public void Every_API_method_has_a_command_or_a_recorded_reason_for_having_none()
    {
        (string Api, string Client, string Name)[] methods = [.. SchemaMethods()];
        HashSet<(string Client, string Name)> called = [.. ModuleUnderTest.Zabbix.Assembly.GetTypes().SelectMany(Calls)
            .Where(call => call.DeclaringType is not null)
            .Select(call => (DeclaringType: Started(call) ?? call.DeclaringType, Name: Started(call) is null ? call.Name : "ListAsync"))
            // The schema spells a client as its object is spelled (ZabbixHaNodeClient), the SDK as its type is (ZabbixHANodeClient).
            .Select(call => (call.DeclaringType!.Name.ToUpperInvariant(), call.Name))];
        Dictionary<string, string> listed = Unmapped();

        string[] unreached = [.. methods.Where(method => !Reached(called, method.Client, method.Name)).Select(method => method.Api).Order(StringComparer.Ordinal)];
        string[] unexplained = [.. unreached.Except(listed.Keys, StringComparer.Ordinal)];
        string[] stale = [.. listed.Keys.Except(unreached, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        string[] unreasoned = [.. listed.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => entry.Key)];

        Assert.True(unexplained.Length == 0, "No command calls these API methods and schema/cmdlet-unmapped.json gives no reason: " + string.Join(", ", unexplained));
        Assert.True(stale.Length == 0, "schema/cmdlet-unmapped.json lists methods a command calls, or the schema no longer has: " + string.Join(", ", stale));
        Assert.Empty(unreasoned);
    }

    [Fact]
    public void The_scan_sees_a_call_made_inside_an_async_lambda()
    {
        // The read is only as good as what it finds: Invoke-ZbxCheckNow calls task.create from an awaited lambda.
        HashSet<(string?, string)> called = [.. ModuleUnderTest.Zabbix.Assembly.GetTypes().SelectMany(Calls).Select(call => ((Started(call) ?? call.DeclaringType)?.Name, Started(call) is null ? call.Name : "ListAsync"))];

        Assert.Contains(("ZabbixTaskClient", "CreateAsync"), called);
        Assert.Contains(("ZabbixHostClient", "ListAsync"), called);
        Assert.Contains(("ZabbixHANodeClient", "ListAsync"), called);                       // a query alone: client.HANodes.Where(...)
    }

    // The client a query starts from (ADR 0032): client.Hosts.Where(...) and AsQuery() are extension methods, and read by
    // the client's get, whatever runs the query.
    private static Type? Started(MethodBase call) => call.DeclaringType?.Name == "ZabbixQueryExtensions" && call.GetParameters() is [var client, ..] ? client.ParameterType : null;

    // A get is reached by any of the forms the SDK gives it: the list, the pages, the count.
    private static bool Reached(HashSet<(string Client, string Name)> called, string client, string name)
        => new[] { name }.Concat(name == "ListAsync" ? ["EnumerateAsync", "CountAsync"] : []).Any(form => called.Contains((client.ToUpperInvariant(), form)));

    private static IEnumerable<(string Api, string Client, string Name)> SchemaMethods()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "schema", "zabbix-api.json")));
        foreach (JsonElement service in schema.RootElement.GetProperty("services").EnumerateArray())
        {
            foreach (JsonElement method in service.GetProperty("methods").EnumerateArray())
                yield return (method.GetProperty("api").GetString()!, service.GetProperty("client").GetString()!, method.GetProperty("shape").GetString() == "get-list" ? "ListAsync" : method.GetProperty("name").GetString()!);
        }
    }

    private static Dictionary<string, string> Unmapped()
    {
        using JsonDocument list = JsonDocument.Parse(File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "schema", "cmdlet-unmapped.json")));
        return list.RootElement.GetProperty("methods").EnumerateObject().ToDictionary(entry => entry.Name, entry => entry.Value.GetString() ?? string.Empty, StringComparer.Ordinal);
    }

    private static readonly Dictionary<short, OpCode> s_opCodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!).ToDictionary(code => code.Value);

    // The methods a type's own methods call or take the address of, read from their IL.
    private static IEnumerable<MethodBase> Calls(Type type)
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (MethodBase method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
        {
            if (method.GetMethodBody()?.GetILAsByteArray() is not { } il) continue;
            Type[]? typeArguments = type.IsGenericType ? type.GetGenericArguments() : null;
            Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
            for (int at = 0; at < il.Length;)
            {
                short value = il[at] == 0xFE ? (short)(0xFE00 | il[at + 1]) : il[at];
                at += il[at] == 0xFE ? 2 : 1;
                OpCode code = s_opCodes[value];
                if (code.OperandType is OperandType.InlineMethod or OperandType.InlineTok)
                {
                    MethodBase? called = null;
                    try
                    {
                        called = method.Module.ResolveMember(BitConverter.ToInt32(il, at), typeArguments, methodArguments) as MethodBase;
                    }
                    catch (ArgumentException)
                    {
                        // A token of a field or a type (ldtoken), which is no call.
                    }
                    if (called is not null) yield return called;
                }
                at += code.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, at)),
                    _ => 4,
                };
            }
        }
    }
}
