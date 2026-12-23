// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Community.Zabbix.Tests;

/// <summary>
/// The sources that point at docs/design/decisions.md keep pointing at something: a suppression's justification names
/// the decision that allows it by its heading, so a renamed heading fails here instead of leaving the justification
/// citing nothing. The banned pool bridges are the ones the decision lists, and every project builds with the language
/// version the repository pins.
/// </summary>
/// <remarks>
/// Reading every source allocates, and <see cref="ChannelsProbeTests"/> measures the whole process's allocation, so these
/// run in the probes' collection.
/// </remarks>
[Collection(nameof(ChannelsProbeTests))]
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed partial class DecisionCitationTests
{
    [Fact]
    public void Every_cited_decision_heading_exists()
    {
        HashSet<string> headings = [.. File.ReadLines(Path.Combine(Repository.Root, "docs", "design", "decisions.md"))
            .Where(line => line.StartsWith("### ", StringComparison.Ordinal))
            .Select(line => line[4..].Trim())];

        List<string> offenders = [.. SourceFiles("src")
            .SelectMany(file => Citation().Matches(File.ReadAllText(file)).Select(match => (File: file, Heading: match.Groups["heading"].Value)))
            .Where(cited => !headings.Any(heading => heading.StartsWith(cited.Heading, StringComparison.Ordinal)))
            .Select(cited => $"{Path.GetRelativePath(Repository.Root, cited.File)}: \"{cited.Heading}\"")];

        DesignConformanceTests.AssertNone(offenders);
    }

    [Fact]
    public void Only_the_recorded_bridges_start_work_on_the_pool()
    {
        string[] bridges = [.. SourceFiles("src")
            .Where(file => File.ReadAllText(file).Contains("Task.Run(", StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file))
            .Order(StringComparer.Ordinal)];

        Assert.Equal(["ZabbixCmdlet.cs", "ZabbixCompletionFetch.cs", "ZabbixSessionCredential.cs"], bridges);
    }

    [Fact]
    public void Every_StartNew_overload_is_banned_and_only_the_recorded_thread_uses_one()
    {
        HashSet<string> banned = [.. File.ReadLines(Path.Combine(Repository.Root, "BannedSymbols.txt")).Select(line => line.Split(';')[0])];

        List<string> unbanned = [.. typeof(TaskFactory).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => method.Name == nameof(TaskFactory.StartNew))
            .Select(DocumentationId)
            .Where(id => !banned.Contains(id))];
        string[] users = [.. SourceFiles("src")
            .Where(file => File.ReadAllText(file).Contains(".StartNew(", StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file))];

        DesignConformanceTests.AssertNone(unbanned);
        Assert.Equal(["ZabbixDotNetEventPipeSessions.cs"], users);
    }

    // A method's documentation comment id, as BannedSymbols.txt names it: M:Type.Name``arity(Parameter,…).
    private static string DocumentationId(MethodInfo method)
    {
        static string Name(Type type) => type.IsGenericMethodParameter ? "``" + type.GenericParameterPosition.ToString(CultureInfo.InvariantCulture)
            : type.IsGenericType ? $"{type.Namespace}.{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}{{{string.Join(",", type.GetGenericArguments().Select(Name))}}}"
            : type.FullName!;
        string arity = method.IsGenericMethod ? "``" + method.GetGenericArguments().Length.ToString(CultureInfo.InvariantCulture) : string.Empty;
        return $"M:{method.DeclaringType!.FullName}.{method.Name}{arity}({string.Join(",", method.GetParameters().Select(parameter => Name(parameter.ParameterType)))})";
    }

    [Fact]
    public void Every_project_builds_with_the_pinned_language_version()
    {
        string pinned = LangVersions(Path.Combine(Repository.Root, "Directory.Build.props")).Single();

        List<string> offenders = [.. new[] { "src", "tools", "tests" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Repository.Root, folder), "*.csproj", SearchOption.AllDirectories))
            .SelectMany(project => LangVersions(project).Where(version => version != pinned).Select(version => $"{Path.GetRelativePath(Repository.Root, project)}: {version}"))];

        Assert.Equal("14", pinned);
        DesignConformanceTests.AssertNone(offenders);
    }

    private static IEnumerable<string> LangVersions(string project)
        => XDocument.Load(project).Descendants("LangVersion").Select(element => element.Value.Trim());

    private static IEnumerable<string> SourceFiles(string folder)
    {
        string obj = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
        string bin = $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}";
        return Directory.EnumerateFiles(Path.Combine(Repository.Root, folder), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(obj, StringComparison.Ordinal) && !file.Contains(bin, StringComparison.Ordinal));
    }

    /// <summary>A citation as the justifications write it: <c>decisions.md, \"Heading\"</c> inside a C# string.</summary>
    [GeneratedRegex("""decisions\.md, \\"(?<heading>[^\\"]+)\\"\)""")]
    private static partial Regex Citation();
}
