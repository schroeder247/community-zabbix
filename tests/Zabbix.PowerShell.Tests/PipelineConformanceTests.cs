// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The pipeline rules every command of the three modules keeps, read off the compiled commands, so a new command can't
/// leave one out: what comes from the pipeline is handled in <c>ProcessRecord</c>, record by record; an override runs its
/// base's; <c>BeginProcessing</c> reads nothing the pipeline has yet to give; and each command that waits for the end of
/// its input, or takes none, is named here with the reason.
/// </summary>
public sealed class PipelineConformanceTests
{
    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly string[] Lifecycle = ["BeginProcessing", "ProcessRecord", "EndProcessing", "ProcessInput", "FinishInput", "StopProcessing"];

    // A command that takes nothing from the pipeline: it reads or changes the one thing its connection, session or machine
    // has, or starts something under a name of its own.
    private static readonly string[] TakeNoInput =
    [
        "Connect-ZbxServer", "Disable-ZbxTelemetry", "Enable-ZbxTelemetry", "Get-ZbxApiInfo", "Get-ZbxApmMetric", "Get-ZbxAuthentication", "Get-ZbxAutoregistration",
        "Get-ZbxContext", "Get-ZbxError", "Get-ZbxHANode", "Get-ZbxHousekeeping", "Get-ZbxQueue", "Get-ZbxServerStatus", "Get-ZbxSetting", "Get-ZbxTelemetry",
        "New-ZbxImportRule", "Set-ZbxAuthentication", "Set-ZbxAutoregistration", "Set-ZbxContext", "Set-ZbxHousekeeping", "Set-ZbxSetting",
        "Start-ZbxActiveAgent", "Start-ZbxActiveProxy", "Start-ZbxPassiveAgent", "Start-ZbxPassiveProxy", "Start-ZbxWatch",
    ];

    // A command that does its work, or what is left of it, once the input has ended. A generated Get-, New-, Set- and
    // Remove- does too (one call for every object, or a round of -BatchSize as it fills), as BatchedPipelineTests holds.
    private static readonly string[] FinishAtTheEnd =
    [
        // One call for every object, or a round of -BatchSize as it fills.
        "Add-ZbxHostGroupMember", "Add-ZbxHostTemplate", "Add-ZbxTag", "Clear-ZbxHistory", "Confirm-ZbxProblem", "Disable-ZbxHost", "Enable-ZbxHost", "Invoke-ZbxCheckNow",
        "Invoke-ZbxUserProvision", "Remove-ZbxHostGroupMember", "Remove-ZbxHostTemplate", "Remove-ZbxTag", "Reset-ZbxUserTotp", "Unblock-ZbxUser",
        // One call whose request names every object.
        "Copy-ZbxItem", "Invoke-ZbxHostGroupPropagation", "Invoke-ZbxTemplateGroupPropagation", "Resolve-ZbxTrapperEndpoint", "Sync-ZbxProxyConfig", "Test-ZbxExpression",
        // One document, page or upload made of every object.
        "Export-ZbxConfiguration", "New-ZbxProxyData", "Send-ZbxData", "Send-ZbxHistory", "Send-ZbxProxyData",
        // The file of -Path, after what was piped; and one wait for every session.
        "Read-ZbxConnectorStream", "Wait-ZbxSession",
    ];

    /// <summary>Every generated New- and Set- that takes a text field as a column.</summary>
    public static TheoryData<string> Writers => [.. ModuleUnderTest.AllCmdlets.Where(type => Family(type) is "New" or "Set" && Texts(type).Length >= (Family(type) == "Set" ? 2 : 1)).Select(NameOf).Order(StringComparer.Ordinal)];

    private static string NameOf(Type type) => type.GetCustomAttribute<CmdletAttribute>() is { } cmdlet ? $"{cmdlet.VerbName}-{cmdlet.NounName}" : type.Name;

    private static bool FromPipeline(PropertyInfo property) => property.GetCustomAttributes<ParameterAttribute>(true).Any(use => use.ValueFromPipeline || use.ValueFromPipelineByPropertyName);

    // The type and its bases down to the module's own, nearest first.
    private static IEnumerable<Type> Chain(Type type)
    {
        for (Type? at = type; at is not null && ModuleUnderTest.All.Any(module => module.Assembly == at.Assembly); at = at.BaseType) yield return at;
    }

    // Which of the generated families a command is of, by its base.
    private static string? Family(Type type) => Chain(type).Where(at => at.IsGenericType).Select(at => at.GetGenericTypeDefinition()).Select(definition =>
        definition == typeof(ZabbixGetCmdlet<,>) ? "Get" : definition == typeof(ZabbixNewCmdlet<>) ? "New" : definition == typeof(ZabbixSetCmdlet<,>) ? "Set" : definition == typeof(ZabbixRemoveCmdlet<>) ? "Remove" : null).FirstOrDefault(family => family is not null);

    [Fact]
    public void A_command_with_pipeline_input_handles_it_in_ProcessRecord_and_one_without_is_named_with_the_reason()
    {
        Type[] all = [.. ModuleUnderTest.AllCmdlets];
        string[] silent = [.. all.Where(type => !type.GetProperties().Any(FromPipeline)).Select(NameOf).Order(StringComparer.Ordinal)];
        string[] unhandled = [.. all.Where(type => type.GetProperties().Any(FromPipeline) && !Chain(type).Any(at => at != typeof(ZabbixCmdlet) && at.GetMethod("ProcessInput", Declared) is { IsAbstract: false })).Select(NameOf)];

        Assert.Equal(TakeNoInput.Order(StringComparer.Ordinal), silent);
        Assert.Empty(unhandled);
    }

    [Fact]
    public void A_command_that_waits_for_the_end_of_its_input_is_named_with_the_reason()
    {
        string[] waiting = [.. ModuleUnderTest.AllCmdlets.Where(type => Family(type) is null && type.GetProperties().Any(FromPipeline) && Chain(type).Any(at => at != typeof(ZabbixCmdlet) && at.GetMethod("FinishInput", Declared) is not null))
            .Select(NameOf).Order(StringComparer.Ordinal)];

        Assert.Equal(FinishAtTheEnd.Order(StringComparer.Ordinal), waiting);
    }

    [Fact]
    public void An_override_of_a_pipeline_method_runs_the_one_it_overrides()
    {
        // A BeginProcessing that leaves out its base's never opens the command's span, reads its connection or notes which
        // parameters were written; an EndProcessing that does never sends the last round.
        string[] offenders = [.. ModuleUnderTest.AllCmdlets.SelectMany(type => Chain(type).SelectMany(at => Lifecycle.Select(name => (Type: at, Method: at.GetMethod(name, Declared)))))
            .Where(found => found.Method is { IsAbstract: false } method && Chain(found.Type.BaseType!).Any(parent =>
                (parent != typeof(ZabbixCmdlet) || method.Name is not ("ProcessInput" or "FinishInput")) && parent.GetMethod(method.Name, Declared) is { IsAbstract: false })
                && !Calls(method).Any(called => called.Name == method.Name && called.DeclaringType != found.Type))
            .Select(found => found.Type.Name + "." + found.Method!.Name).Distinct(StringComparer.Ordinal)];

        Assert.Empty(offenders);
    }

    [Fact]
    public void BeginProcessing_reads_no_parameter_the_pipeline_gives()
    {
        // The pipeline binds after BeginProcessing: a value read there is the command line's, or the default.
        string[] offenders = [.. ModuleUnderTest.AllCmdlets.SelectMany(type => Chain(type).Select(at => at.GetMethod("BeginProcessing", Declared)).OfType<MethodInfo>()
            .SelectMany(Calls)
            .Where(called => called.Name.StartsWith("get_", StringComparison.Ordinal) && type.GetProperty(called.Name[4..]) is { } property && FromPipeline(property) && property.DeclaringType == called.DeclaringType)
            .Select(called => $"{NameOf(type)} -{called.Name[4..]}"))];

        Assert.Empty(offenders);
    }

    [Theory]
    [MemberData(nameof(Writers))]
    public async Task A_row_s_text_field_is_sent_for_that_row_alone(string command)
    {
        // Two rows, each with a column the other lacks (a New-'s second lacks the first's): neither value may be sent for
        // the other's object, and both objects are sent.
        Type type = ModuleUnderTest.AllCmdlets.Single(candidate => NameOf(candidate) == command);
        bool changes = Family(type) == "Set";
        PropertyInfo[] texts = Texts(type);
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("apiinfo.version", type.Name.Contains("HostInterface", StringComparison.Ordinal) ? "\"7.4.16\"" : "\"8.0.0\"").OnAny(PipelineMatrixTests.Matrix.Answer);
        using Shell shell = Shell.Open();
        shell.Connect(server);
        PSObject first = Row("4711"), second = Row("4712");
        first.Properties.Add(new PSNoteProperty(texts[0].Name, "zz-first"));
        if (changes) second.Properties.Add(new PSNoteProperty(texts[1].Name, "zz-second"));

        Run run = shell.Invoke($"$first, $second | {command} -Confirm:$false", new Dictionary<string, object?> { ["first"] = first, ["second"] = second });

        Assert.Empty(run.Errors.Select(error => error.FullyQualifiedErrorId + ": " + error.Exception.Message));
        JsonElement[] sent = [.. server.Calls.Where(call => call.Method.EndsWith(changes ? ".update" : ".create", StringComparison.Ordinal))
            .SelectMany(call => call.Params.ValueKind == JsonValueKind.Array ? call.Params.EnumerateArray().ToArray() : [call.Params])];
        Assert.Equal(2, sent.Length);
        Assert.Contains("zz-first", sent[0].GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("zz-first", sent[1].GetRawText(), StringComparison.Ordinal);
        if (changes) Assert.Contains("zz-second", sent[1].GetRawText(), StringComparison.Ordinal);

        PSObject Row(string id)
        {
            var row = new PSObject();
            if (changes) row.Properties.Add(new PSNoteProperty(PipelineMatrixTests.Matrix.Shape(PipelineMatrixTests.Matrix.TargetOf(type)!)!.Value.IdMember, id));
            else foreach (PropertyInfo required in type.GetProperties().Where(property => FromPipeline(property) && IsRequired(property))) row.Properties.Add(new PSNoteProperty(required.Name, BuilderSamples.Of(required)));
            // Fields the server requires that no parameter can be mandatory for: a host or a template is one of them, a rule another.
            if (!changes && type.GetProperty("HostReference") is { } owner && !IsRequired(owner)) row.Properties.Add(new PSNoteProperty("HostReference", "5"));
            if (!changes && type.GetProperty("RuleId") is { } rule && !IsRequired(rule)) row.Properties.Add(new PSNoteProperty("RuleId", BuilderSamples.Of(rule)));
            return row;
        }
    }

    // The optional plain-text fields a row may give.
    private static PropertyInfo[] Texts(Type type) => [.. type.GetProperties().Where(property => property.PropertyType == typeof(string) && FromPipeline(property) && !IsRequired(property)
        && property.GetCustomAttributes().All(attribute => attribute is not ValidateArgumentsAttribute and not ArgumentTransformationAttribute))];

    // The two scopes of a macro both accept fields through -AdditionalProperty. A row without
    // that hashtable must still supply the macro and its value.
    private static bool IsRequired(PropertyInfo property) =>
        (property.DeclaringType?.Name == "NewZbxUserMacroCommand" && property.Name is "Macro" or "Value")
        || property.GetCustomAttributes<ParameterAttribute>(true).Any(use => use.Mandatory);

    // The methods a method calls, read off its IL.
    private static IEnumerable<MethodBase> Calls(MethodInfo method)
    {
        byte[] code = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        Type[]? arguments = method.DeclaringType!.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
        for (int at = 0; at + 4 < code.Length; at++)
        {
            if (code[at] != OpCodes.Call.Value && code[at] != OpCodes.Callvirt.Value) continue;
            MethodBase? called = null;
            try
            {
                called = method.Module.ResolveMethod(BitConverter.ToInt32(code, at + 1), arguments, null);
            }
            catch (Exception unresolved) when (unresolved is ArgumentException or BadImageFormatException)
            {
                // An operand that happens to hold the opcode's byte.
            }
            if (called is not null) yield return called;
        }
    }
}
