// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Community.Zabbix.Tests;

/// <summary>
/// Each package that binds rows of the <c>Zabbix</c> document ships the <c>ConfigurationSchema.json</c> checked in beside its
/// project, which the build writes from the options types into <c>obj/</c> (Directory.Build.targets). The checked-in copy
/// is the one packed, so it must be what the build writes, and it must hold every key the configuration guide documents.
/// </summary>
[Trait("Scope", "Repository")]
public sealed partial class ConfigurationSchemaTests
{
    private static readonly string[] s_packages =
        ["Zabbix.Sdk", "Zabbix.Wire", "Zabbix.Agent", "Zabbix.Proxy", "Zabbix.Agent.Plugins", "Zabbix.Agent.DotNet"];

    [Fact]
    public void Each_package_that_binds_rows_of_the_document_has_a_schema_and_no_other_does()
    {
        string[] schemas = [.. Directory.EnumerateDirectories(Path.Combine(Repository.Root, "src"))
            .Where(project => File.Exists(Path.Combine(project, "ConfigurationSchema.json"))).Select(project => Path.GetFileName(project)).Order(StringComparer.Ordinal)];

        Assert.Equal(s_packages.Order(StringComparer.Ordinal), schemas);
    }

    [Fact]
    public void Each_schema_is_the_one_the_build_writes_from_the_options()
    {
        // An option added, renamed or documented anew changes what the build writes into obj/; the checked-in copy, the one
        // packed, must follow. The build of this test project builds every package first, in this configuration.
        string configuration = typeof(ConfigurationSchemaTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        Version version = new FrameworkName(typeof(ConfigurationSchemaTests).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName).Version;
        string framework = $"net{version.Major}.{version.Minor}";
        List<string> stale = [];
        foreach (string package in s_packages)
        {
            string project = Path.Combine(Repository.Root, "src", package);
            string built = Path.Combine(project, "obj", configuration, framework, "ConfigurationSchema.json");
            Assert.True(File.Exists(built), $"{built} is missing: the build writes it after compiling {package}.");
            if (File.ReadAllText(built).ReplaceLineEndings("\n") != File.ReadAllText(Path.Combine(project, "ConfigurationSchema.json")).ReplaceLineEndings("\n"))
                stale.Add(package);
        }

        Assert.True(stale.Count == 0,
            $"The checked-in ConfigurationSchema.json of {string.Join(", ", stale)} is not what the build writes from the options; " +
            "run `dotnet build Zabbix.slnx -p:UpdateConfigurationSchema=true` and commit the files it changes.");
    }

    [Fact]
    public void Every_key_the_configuration_guide_documents_is_in_a_schema()
    {
        JsonObject[] schemas = [.. s_packages.Select(package => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Repository.Root, "src", package, "ConfigurationSchema.json")))!)];
        string guide = File.ReadAllText(Path.Combine(Repository.Root, "docs", "guides", "configuration.md")).ReplaceLineEndings("\n");
        List<string> documented = [];

        // Each JSON sample's keys under Zabbix; a sample that is one row ("prod": { … }) is a row of some section.
        foreach (Match sample in JsonSample().Matches(guide))
        {
            string json = sample.Groups[1].Value.Trim();
            if (json.StartsWith('{'))
            {
                if (JsonNode.Parse(json)!["Zabbix"] is JsonObject document)
                    documented.AddRange(Keys(document, "Zabbix"));
            }
            else
            {
                var row = (JsonObject)JsonNode.Parse("{" + json + "}")!;
                string[] keys = [.. Keys(row, "")];
                string? section = Sections(schemas).FirstOrDefault(section => keys.All(key => Resolves(schemas, section + key)));
                documented.AddRange(keys.Select(key => (section ?? "Zabbix:{section}") + key));
            }
        }

        // The table of sections: each row's path, and each key its last column names.
        foreach (Match row in SectionRow().Matches(Section(guide, "## Choose the sections to bind")))
        {
            string[] paths = [.. Code().Matches(row.Groups[1].Value).Select(path => path.Groups[1].Value).Where(path => path.StartsWith("Zabbix:", StringComparison.Ordinal))];
            string[] keys = [.. Code().Matches(row.Groups[2].Value).Select(key => key.Groups[1].Value).Where(IsKey)];
            documented.AddRange(paths);
            documented.AddRange(paths.SelectMany(path => keys.Select(key => $"{path}:{key}")));
        }

        // The table of a server's keys.
        foreach (Match row in KeyRow().Matches(Section(guide, "## Configure a server")))
            documented.AddRange(Code().Matches(row.Groups[1].Value).Select(key => $"Zabbix:Clients:{{name}}:{key.Groups[1].Value}"));

        // The keys each bullet about agents and listeners leads with, which one of the hosting rows holds.
        string[] hosting = ["Zabbix:PushAgents:{name}", "Zabbix:ActiveAgents:{name}", "Zabbix:PassiveAgents:{name}", "Zabbix:Proxies:{name}"];
        foreach (Match bullet in BulletLead().Matches(Section(guide, "## Configure agents and listeners")))
        {
            foreach (string key in Code().Matches(bullet.Groups[1].Value).Select(key => key.Groups[1].Value).Where(IsKey))
                documented.Add(hosting.Select(row => $"{row}:{key}").FirstOrDefault(path => Resolves(schemas, path)) ?? $"Zabbix:{{hosting row}}:{key}");
        }

        Assert.True(documented.Count > 60, $"The guide's keys were not found ({documented.Count}): the tables or the samples moved.");
        string[] missing = [.. documented.Distinct(StringComparer.Ordinal).Where(path => !Resolves(schemas, path))];
        Assert.Empty(missing);
    }

    // Every key path under a JSON object; an array is a value, so its items are not keys.
    private static IEnumerable<string> Keys(JsonObject node, string path)
    {
        foreach ((string key, JsonNode? value) in node)
        {
            string child = path.Length == 0 ? key : $"{path}:{key}";
            yield return child;
            if (value is JsonObject inner)
            {
                foreach (string deeper in Keys(inner, child))
                    yield return deeper;
            }
        }
    }

    // The prefix of each row of a section, "Zabbix:Clients:{name}:", that a one-row sample's keys may follow.
    private static IEnumerable<string> Sections(JsonObject[] schemas)
        => schemas.SelectMany(schema => (schema["properties"]?["Zabbix"]?["properties"] as JsonObject ?? []).Select(section => section.Key))
            .Distinct(StringComparer.Ordinal).Select(section => $"Zabbix:{section}:");

    // A path resolves when one schema has it: a key of an object's properties, or any key of a map.
    private static bool Resolves(JsonObject[] schemas, string path)
        => schemas.Any(schema => path.Split(':').Aggregate((JsonNode?)schema, (node, key)
            => node?["properties"]?[key] ?? node?["additionalProperties"] as JsonObject) is not null);

    // A key, not a type or a member: a property name, never an options type's.
    private static bool IsKey(string name) => KeyName().IsMatch(name) && !name.StartsWith("Zabbix", StringComparison.Ordinal) && !name.EndsWith("Options", StringComparison.Ordinal);

    private static string Section(string guide, string heading)
    {
        int start = guide.IndexOf(heading + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"The guide has no '{heading}' section.");
        int end = guide.IndexOf("\n## ", start + heading.Length, StringComparison.Ordinal);
        return end < 0 ? guide[start..] : guide[start..end];
    }

    [GeneratedRegex(@"```json\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex JsonSample();

    [GeneratedRegex(@"^\| ([^|]*`Zabbix:[^|]*) \| [^|]* \| ([^|]*) \|$", RegexOptions.Multiline)]
    private static partial Regex SectionRow();

    [GeneratedRegex(@"^\| (`[^|]*) \| [^|]* \| [^|]* \|$", RegexOptions.Multiline)]
    private static partial Regex KeyRow();

    [GeneratedRegex(@"^- \*\*(.*?)\*\*", RegexOptions.Multiline)]
    private static partial Regex BulletLead();

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex Code();

    [GeneratedRegex("^[A-Z][A-Za-z]+$")]
    private static partial Regex KeyName();
}
