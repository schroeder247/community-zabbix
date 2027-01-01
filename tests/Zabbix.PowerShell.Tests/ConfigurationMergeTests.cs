// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Nodes;
using Community.Zabbix.PowerShell.Commands;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The SDK merges a JSON export and the module merges YAML and XML at its edge: the two merges are one rule, so the same
/// two exports merged in JSON and in YAML are the same document; and the module's batch is the SDK's.
/// </summary>
public sealed class ConfigurationMergeTests
{
    // Two batches of one export, each as configuration.export writes it in JSON and in YAML (Symfony's dumper, as
    // CYamlExportWriter.php 7.0-8.0 calls it): the group in both, a host in each, and a section only the second has.
    private const string FirstJson = """{"zabbix_export":{"version":"7.0","host_groups":[{"uuid":"g7","name":"Web servers"}],"hosts":[{"host":"h1","name":"Host one","groups":[{"name":"Web servers"}],"tags":[{"tag":"a","value":"1"}]}]}}""";
    private const string SecondJson = """{"zabbix_export":{"version":"7.0","host_groups":[{"uuid":"g7","name":"Web servers"}],"hosts":[{"host":"h2","name":"Host two","groups":[{"name":"Web servers"}]}],"triggers":[{"expression":"last(/h1/k)=0 and last(/h2/k)=0","name":"Both down"}]}}""";

    private const string FirstYaml = """
        zabbix_export:
          version: '7.0'
          host_groups:
            - uuid: g7
              name: 'Web servers'
          hosts:
            - host: h1
              name: 'Host one'
              groups:
                - name: 'Web servers'
              tags:
                - tag: a
                  value: '1'

        """;

    private const string SecondYaml = """
        zabbix_export:
          version: '7.0'
          host_groups:
            - uuid: g7
              name: 'Web servers'
          hosts:
            - host: h2
              name: 'Host two'
              groups:
                - name: 'Web servers'
          triggers:
            - expression: 'last(/h1/k)=0 and last(/h2/k)=0'
              name: 'Both down'

        """;

    [Fact]
    public void A_json_merge_is_the_yaml_merge_of_the_same_exports_written_as_json()
    {
        ZabbixConfigurationDocument json = ZabbixConfigurationDocument.Merge([ZabbixConfigurationDocument.Parse(FirstJson), ZabbixConfigurationDocument.Parse(SecondJson)]);
        string yaml = ZabbixConfigurationText.Merge([FirstYaml, SecondYaml], ZabbixConfigurationFormat.Yaml).ToText();

        Assert.True(JsonNode.DeepEquals(Yaml(FirstYaml), JsonNode.Parse(FirstJson)), "the reader below reads the YAML export as the JSON one");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json.ToString()), Yaml(yaml)), json + "\n" + yaml);
    }

    [Fact]
    public void A_literal_block_s_empty_line_stays_in_its_element()
    {
        // Symfony writes an empty row of a | block as a bare newline: the merge must keep it, or every multi-paragraph
        // description and script in a batched export loses its paragraph breaks.
        const string withBlock = """
            zabbix_export:
              version: '7.0'
              templates:
                - template: t1
                  description: |
                    First paragraph.

                    Second paragraph.
                  name: T1

            """;
        const string other = """
            zabbix_export:
              version: '7.0'
              templates:
                - template: t2
                  name: T2

            """;

        string merged = ZabbixConfigurationText.Merge([withBlock, other], ZabbixConfigurationFormat.Yaml).ToText();

        Assert.Contains("        First paragraph.\n\n        Second paragraph.\n", merged.Replace("\r", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("- template: t2", merged, StringComparison.Ordinal);
    }

    [Fact]
    public void The_modules_batch_is_the_sdks()
        => Assert.Equal(ZabbixConfigurationClient.DefaultExportBatchSize, ExportZbxConfigurationCommand.DefaultBatchSize);

    [Fact]
    public void The_module_merges_only_the_formats_the_sdk_does_not()
        => Assert.Throws<ArgumentOutOfRangeException>(() => ZabbixConfigurationText.Merge([FirstJson], ZabbixConfigurationFormat.Json));

    // The block YAML an export is written in, read as JSON: a mapping of keys, a sequence of "- " entries, and a scalar
    // plain or single-quoted, every scalar a string as the export writes them. Enough for the documents above; the module
    // itself reads no YAML.
    private static JsonNode Yaml(string text)
    {
        List<string> lines = [.. text.Split('\n').Where(line => line.Trim().Length > 0)];
        int index = 0;
        return Block(lines, ref index);
    }

    private static JsonNode Block(List<string> lines, ref int index)
    {
        int column = Indent(lines[index]);
        if (lines[index][column..].StartsWith("- ", StringComparison.Ordinal))
        {
            var sequence = new JsonArray();
            while (index < lines.Count && Indent(lines[index]) == column && lines[index][column..].StartsWith("- ", StringComparison.Ordinal))
            {
                // The entry's first key is written after its dash: read the dash as indentation, and the entry is a mapping.
                lines[index] = new string(' ', column + 2) + lines[index][(column + 2)..];
                sequence.Add(Block(lines, ref index));
            }
            return sequence;
        }
        var mapping = new JsonObject();
        while (index < lines.Count && Indent(lines[index]) == column && !lines[index][column..].StartsWith("- ", StringComparison.Ordinal))
        {
            string content = lines[index][column..];
            int colon = content.IndexOf(':', StringComparison.Ordinal);
            string value = content[(colon + 1)..].Trim();
            index++;
            mapping[content[..colon]] = value.Length > 0 ? JsonValue.Create(Scalar(value)) : Block(lines, ref index);
        }
        return mapping;
    }

    private static string Scalar(string value)
        => value.StartsWith('\'') ? value[1..^1].Replace("''", "'", StringComparison.Ordinal) : value;

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;
}
