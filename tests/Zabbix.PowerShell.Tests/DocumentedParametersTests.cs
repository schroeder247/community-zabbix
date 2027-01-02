// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Every PowerShell sample a reader copies from the documentation calls the modules' commands with parameters they have:
/// a parameter's name or one of its aliases, spelled whole, a common parameter, or a dynamic parameter the command adds.
/// The C# samples are compiled (Zabbix.Tests' DocumentationTests); this is the same check for the PowerShell ones, which
/// no compiler reads.
/// </summary>
[Trait("Scope", "Repository")]
public sealed partial class DocumentedParametersTests
{
    // The parameters PowerShell gives every cmdlet, and those ShouldProcess adds.
    private static readonly string[] s_common =
    [
        "Verbose", "Debug", "ErrorAction", "WarningAction", "InformationAction", "ProgressAction", "ErrorVariable", "WarningVariable",
        "InformationVariable", "OutVariable", "OutBuffer", "PipelineVariable",
    ];

    [GeneratedRegex(@"^ *```powershell[^\n]*\n(.*?)^ *```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex PowerShellFence();

    [Fact]
    public void Every_parameter_a_documented_sample_passes_is_one_the_command_has()
    {
        Dictionary<string, HashSet<string>> commands = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, Dictionary<string, Type>> enums = new(StringComparer.OrdinalIgnoreCase);
        foreach (Type cmdlet in ModuleUnderTest.AllCmdlets)
        {
            CmdletAttribute attribute = cmdlet.GetCustomAttribute<CmdletAttribute>()!;
            commands[$"{attribute.VerbName}-{attribute.NounName}"] = Parameters(cmdlet, attribute);
            enums[$"{attribute.VerbName}-{attribute.NounName}"] = EnumParameters(cmdlet);
        }

        string root = ModuleUnderTest.RepositoryRoot;
        string docs = Path.Combine(root, "docs");
        IEnumerable<string> pages = Directory.EnumerateFiles(docs, "*.md", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(docs, file).Replace('\\', '/').StartsWith("adr/", StringComparison.Ordinal)
                && !Path.GetRelativePath(docs, file).Replace('\\', '/').StartsWith("reference/Community.", StringComparison.Ordinal))
            .Concat(Directory.EnumerateDirectories(Path.Combine(root, "src")).Select(project => Path.Combine(project, "README.md")).Where(File.Exists))
            .Append(Path.Combine(root, "README.md"))
            .Append(Path.Combine(root, "index.md"))
            .Append(Path.Combine(root, "samples", "README.md"));

        int checkedCalls = 0;
        List<string> problems = [];
        foreach (string page in pages)
        {
            string text = File.ReadAllText(page);
            foreach (Match fence in PowerShellFence().Matches(text))
            {
                ScriptBlockAst script = Parser.ParseInput(fence.Groups[1].Value, out _, out _);
                foreach (CommandAst call in script.FindAll(node => node is CommandAst, searchNestedScriptBlocks: true).Cast<CommandAst>())
                {
                    if (call.GetCommandName() is not { } name || !commands.TryGetValue(name, out HashSet<string>? known)) continue;
                    checkedCalls++;
                    foreach (CommandParameterAst parameter in call.CommandElements.OfType<CommandParameterAst>())
                    {
                        if (!known.Contains(parameter.ParameterName))
                            problems.Add($"{Path.GetRelativePath(root, page)}: {name} has no -{parameter.ParameterName} ({call.Extent.Text.Split('\n')[0].Trim()})");
                        else if (enums[name].TryGetValue(parameter.ParameterName, out Type? type))
                        {
                            foreach (string value in Words(call, parameter).Where(value => !Enum.TryParse(type, value, ignoreCase: true, out _)))
                                problems.Add($"{Path.GetRelativePath(root, page)}: {name} -{parameter.ParameterName} takes no '{value}' (a {type.Name}: {string.Join(", ", Enum.GetNames(type))})");
                        }
                    }
                }
            }
        }

        Assert.True(checkedCalls > 100, $"checked only {checkedCalls} calls: the fence pattern no longer matches the documents");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // The bare words or quoted constants a parameter is given: -Type Trapper, -Severity High, Disaster.
    private static IEnumerable<string> Words(CommandAst call, CommandParameterAst parameter)
    {
        CommandElementAst? argument = parameter.Argument;
        if (argument is null)
        {
            int at = call.CommandElements.IndexOf(parameter);
            if (at + 1 < call.CommandElements.Count && call.CommandElements[at + 1] is not CommandParameterAst) argument = call.CommandElements[at + 1];
        }

        IEnumerable<ExpressionAst> values = argument switch
        {
            ArrayLiteralAst list => list.Elements,
            ExpressionAst single => [single],
            _ => [],
        };
        return values.OfType<StringConstantExpressionAst>().SelectMany(value => value.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    // Each parameter (and alias) whose type is an enum, or an array or nullable of one.
    private static Dictionary<string, Type> EnumParameters(Type cmdlet)
    {
        Dictionary<string, Type> enums = new(StringComparer.OrdinalIgnoreCase);
        foreach (PropertyInfo property in cmdlet.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.IsDefined(typeof(ParameterAttribute), inherit: true)) continue;
            Type type = property.PropertyType.IsArray ? property.PropertyType.GetElementType()! : property.PropertyType;
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (!type.IsEnum) continue;
            enums[property.Name] = type;
            foreach (AliasAttribute alias in property.GetCustomAttributes<AliasAttribute>(inherit: true))
                foreach (string name in alias.AliasNames) enums[name] = type;
        }

        return enums;
    }

    private static HashSet<string> Parameters(Type cmdlet, CmdletAttribute attribute)
    {
        HashSet<string> names = new(s_common, StringComparer.OrdinalIgnoreCase);
        if (attribute.SupportsShouldProcess) names.UnionWith(["WhatIf", "Confirm"]);
        if (attribute.SupportsPaging) names.UnionWith(["First", "Skip", "IncludeTotalCount"]);
        foreach (PropertyInfo property in cmdlet.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.IsDefined(typeof(ParameterAttribute), inherit: true)) continue;
            names.Add(property.Name);
            foreach (AliasAttribute alias in property.GetCustomAttributes<AliasAttribute>(inherit: true)) names.UnionWith(alias.AliasNames);
        }

        // The dynamic parameters: -ThrottleLimit beside -BatchSize, -Clear beside -UnlinkTemplate, and the buffer's place and
        // limits beside -BufferMode (each cmdlet's AddDynamicParameters).
        if (names.Contains("BatchSize")) names.Add("ThrottleLimit");
        if (names.Contains("UnlinkTemplate")) names.Add("Clear");
        if (names.Contains("BufferMode")) names.UnionWith(["BufferPath", "MemoryBufferSize", "MemoryBufferAge"]);
        return names;
    }
}
