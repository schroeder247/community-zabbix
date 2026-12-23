// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.Generator;

/// <summary>
/// One reviewed fact of <c>idTypes</c> in <c>schema/zabbix-api.json</c> (docs/adr/0034-typed-ids.md): an API object that
/// has an id type (<see cref="Kind"/> <c>object</c>: <c>host</c> is <c>ZabbixHostId</c>), an object whose ids are another
/// object's (<c>alias</c>: a problem's id is its event's), or an id field that names an object where <c>references</c>
/// does not (<c>id</c>: <c>itemid</c> names an item), or one record's id field whose wire name says no object
/// (<c>field</c>: <c>ConfigurationExportOptionRequest.hosts</c> holds host ids).
/// </summary>
/// <param name="Kind"><c>object</c>, <c>alias</c>, <c>id</c> or <c>field</c>.</param>
/// <param name="Key">The object (for <c>object</c> and <c>alias</c>), the id field's wire name, singular (for <c>id</c>), or the record and the field's wire name (<c>field</c>: <c>Type.wire</c>).</param>
/// <param name="Value">The id type's name without <c>Zabbix</c> and <c>Id</c> (<c>object</c>), or the object it names (<c>alias</c>, <c>id</c>, <c>field</c>).</param>
internal sealed record IdTypeFact(string Kind, string Key, string Value)
{
    /// <summary>The description's <c>idTypes</c> section; none when it has none.</summary>
    /// <param name="root">The description.</param>
    /// <param name="problems">Receives what was left out.</param>
    public static EquatableArray<IdTypeFact> ReadAll(JsonElement root, List<EmitProblem> problems)
    {
        if (!root.TryGetProperty("idTypes", out JsonElement section) || section.ValueKind != JsonValueKind.Object) return [];
        var list = new List<IdTypeFact>();
        foreach ((string kind, string property) in (ReadOnlySpan<(string, string)>)[("object", "objects"), ("object", "parts"), ("alias", "aliases"), ("id", "ids"), ("field", "fields")])
        {
            if (!section.TryGetProperty(property, out JsonElement map) || map.ValueKind != JsonValueKind.Object) continue;
            foreach (JsonProperty entry in map.EnumerateObject())
            {
                if (entry.Value.ValueKind == JsonValueKind.String) list.Add(new(kind, entry.Name, entry.Value.GetString()!));
                else problems.Add(new(ZabbixDiagnostics.Malformed, "the id type is not a name and is left out", "idTypes", entry.Name));
            }
        }
        return [.. list];
    }
}
