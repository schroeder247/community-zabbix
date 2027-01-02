// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WmiQueries;

/// <summary>
/// What <c>queries.json</c> holds: the machine to ask, how long a query may take, and the queries
/// by name. A key names a query and never carries WQL, as a database item's key never carries SQL,
/// so a key can't make the agent run a query of its own.
/// </summary>
internal sealed record WmiSettings
{
    // set, not init: the JSON source generator gives an init property the file leaves out its
    // type's default, not the one here.

    /// <summary>The machine: <c>.</c> for this one, or another's name, reached over DCOM.</summary>
    public string Machine { get; set; } = ".";

    /// <summary>
    /// How long a query may run. System.Management blocks a thread and takes no cancellation token,
    /// so keep it under the item's timeout: the check's deadline ends only the wait for the answer.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The queries, by the name a key gives.</summary>
    public IReadOnlyDictionary<string, WmiQuery> Queries { get; set; } =
        new Dictionary<string, WmiQuery>();

    /// <summary>Reads the settings from a JSON file such as <c>queries.json</c>.</summary>
    /// <exception cref="JsonException">The file isn't the settings' JSON.</exception>
    public static WmiSettings Load(string path)
        => JsonSerializer.Deserialize(File.ReadAllText(path), WmiJson.Default.WmiSettings)
            ?? throw new JsonException($"{path} holds no settings.");
}

/// <summary>One named query.</summary>
/// <param name="Namespace">The WMI namespace: <c>root\cimv2</c>, <c>root\MicrosoftDNS</c>.</param>
/// <param name="Query">The WQL, which only reads.</param>
internal sealed record WmiQuery(string Namespace, string Query);

/// <summary>A row a query returned: its properties, in the order WMI gave them.</summary>
internal sealed record WmiRow(IReadOnlyList<WmiProperty> Properties);

/// <summary>
/// A property of a row, as WMI typed it: a string, a number, a Boolean, an array of them, or null.
/// </summary>
internal sealed record WmiProperty(string Name, object? Value);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(WmiSettings))]
internal sealed partial class WmiJson : JsonSerializerContext;
