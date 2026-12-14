// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Community.Zabbix.Tests.Conformance;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// Every entry point is shown working where a reader copies from (the API review guidelines: a new API comes with the code
/// that uses it): each door on the service collection and on the host builder is called by a sample, which builds with the
/// solution, or by a guide or the README, whose C# blocks compile (DocumentationTests).
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void Every_entry_point_is_called_by_a_sample_or_a_compiled_document()
    {
        string root = Repository.Root;
        string shown = string.Join('\n', Directory.EnumerateFiles(Path.Combine(root, "samples"), "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "guides"), "*.md"))
                .Append(Path.Combine(root, "README.md"))
                .Select(File.ReadAllText));
        List<string> offenders = [];
        foreach (MethodInfo door in Libraries.PublicTypes.Where(type => type.Namespace == Libraries.RootNamespace && type.IsAbstract && type.IsSealed)
                     .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                     .Where(method => method.IsDefined(typeof(ExtensionAttribute), false) && method.Name.StartsWith("AddZabbix", StringComparison.Ordinal)))
        {
            Type receiver = door.GetParameters()[0].ParameterType;
            string call = receiver == typeof(IHostApplicationBuilder) ? $@"\bbuilder\.{door.Name}\("
                : receiver == typeof(IServiceCollection) ? $@"\b[Ss]ervices\s*\.{door.Name}\("
                : null!;
            // A registration with nothing to set up, such as the socket transport every listener's door adds, isn't a door.
            if (call is null || (door.GetParameters().Length == 1 && door.ReturnType == typeof(IServiceCollection))) continue;
            if (!Regex.IsMatch(shown, call, RegexOptions.None, TimeSpan.FromSeconds(5)))
                offenders.Add($"{door.DeclaringType!.Name}.{door.Name}({string.Join(", ", door.GetParameters().Skip(1).Select(parameter => parameter.ParameterType.Name))}) on {receiver.Name}");
        }

        AssertNone(offenders.Distinct());
    }
}
