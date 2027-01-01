// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Community.Zabbix.Tests;

public sealed partial class DocumentationTests
{
    /// <summary>
    /// The page of configuration keys names the keys the packages' <c>ConfigurationSchema.json</c> files have, and no
    /// other. A section of the page lists the paths its table applies to, so a key that several rows share is written once
    /// and checked under each of them.
    /// </summary>
    [Fact]
    public void The_configuration_key_page_names_the_keys_the_schemas_have()
    {
        string root = Repository.Root;
        HashSet<string> keys = [.. Directory.EnumerateDirectories(Path.Combine(root, "src"))
            .Select(project => Path.Combine(project, "ConfigurationSchema.json")).Where(File.Exists)
            .SelectMany(schema => ValueKeys((JsonObject)JsonNode.Parse(File.ReadAllText(schema))!["properties"]!["Zabbix"]!, "Zabbix"))];

        List<string> documented = [];
        List<string> paths = [];
        foreach (string line in File.ReadLines(Path.Combine(root, "docs", "reference", "configuration-keys.md")))
        {
            if (line.StartsWith('#')) paths.Clear();
            else if (KeyPath().Match(line) is { Success: true } path) paths.Add(path.Groups[1].Value);
            else if (KeysOfRow().Match(line) is { Success: true } row)
            {
                documented.AddRange(row.Groups[1].Captures.SelectMany(key => paths.Select(path => $"{path}:{key.Value}"))
                    .Select(key => KeyPlaceholder().Replace(key, "{name}")));
            }
        }

        DesignConformanceTests.AssertNone(
        [
            .. keys.Except(documented, StringComparer.Ordinal).Select(key => $"not on the page: {key}"),
            .. documented.Except(keys, StringComparer.Ordinal).Select(key => $"on the page, and in no schema: {key}"),
            .. documented.GroupBy(key => key, StringComparer.Ordinal).Where(rows => rows.Count() > 1).Select(rows => $"on the page twice: {rows.Key}"),
        ]);
    }

    // The path of each value under a schema's node. A map's entries have names of the reader's own: {name}.
    private static IEnumerable<string> ValueKeys(JsonObject node, string path)
    {
        List<(string Key, JsonObject Value)> children = [.. (node["properties"] as JsonObject ?? []).Select(child => (child.Key, (JsonObject)child.Value!))];
        if (node["additionalProperties"] is JsonObject entry) children.Add(("{name}", entry));
        return children.Count == 0 ? [path] : children.SelectMany(child => ValueKeys(child.Value, $"{path}:{child.Key}"));
    }

    // - `Zabbix:Clients:{name}`
    [GeneratedRegex("^- `(Zabbix:[^`]+)`$")]
    private static partial Regex KeyPath();

    // | `Request:Retry:Delay`, `Config:Retry:Delay` | Duration | …
    [GeneratedRegex(@"^\| (?:`([^`]+)`(?:, )?)+ \|")]
    private static partial Regex KeysOfRow();

    [GeneratedRegex(@"\{\w+\}")]
    private static partial Regex KeyPlaceholder();
}
