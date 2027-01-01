// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.Generator;

/// <summary>
/// What a typed query's <c>Where</c> view makes of a get's own option (ADR 0032, section 9), from the reviewed
/// <c>queries</c> of <c>schema/overlay.json</c> the extraction copies onto the field as <c>query</c>: one bound of a
/// range (<see cref="Range"/> <c>from</c> or <c>till</c>, the service's comparison, the member that states the range and
/// the other bound), a switch read both ways, or an option that is never a condition.
/// </summary>
internal sealed record QueryFact(string? Range, string? Compare, string? Member, string? Pair, string? Kind, bool Switch, bool Option)
{
    /// <summary>Whether the server's comparison includes the bound's own value (<c>&gt;=</c>, <c>&lt;=</c>).</summary>
    public bool Inclusive => Compare is ">=" or "<=";

    public static QueryFact? Read(JsonElement field)
    {
        if (!field.TryGetProperty("query", out JsonElement query) || query.ValueKind != JsonValueKind.Object) return null;
        return new(
            ApiDescription.Text(query, "range"),
            ApiDescription.Text(query, "compare"),
            ApiDescription.Text(query, "member"),
            ApiDescription.Text(query, "pair"),
            ApiDescription.Text(query, "kind"),
            ApiDescription.Flag(query, "switch"),
            ApiDescription.Flag(query, "option"));
    }
}
