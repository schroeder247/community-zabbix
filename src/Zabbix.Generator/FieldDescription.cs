// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.Generator;

/// <summary>
/// A record's field: its wire name, its C# name, its kind, and what the source says about it. <see cref="Refused"/>: the
/// version that removed it refuses it (its validator has no <c>API_ALLOW_UNEXPECTED</c>), so the client refuses it first;
/// <see cref="Replacement"/>: the field to send instead; <see cref="Secret"/>: a password, key or token (the audit log's
/// masked paths and their kin), classified and kept out of the record's text form; <see cref="Nullable"/>: its <c>null</c>
/// is a request of its own (sent as <c>ZabbixOptional&lt;T&gt;</c>: absent, null or a value); <see cref="PreviousName"/>:
/// the extractor's mechanical name, when <see cref="ZabbixNames"/> named the field by its words instead (a cmdlet keeps it
/// as a parameter alias); <see cref="Nanoseconds"/>: a clock's nanoseconds field on the wire (<c>ns</c> beside
/// <c>clock</c>), folded into the one member by <see cref="ZabbixClockPairs"/>; <see cref="Presence"/>: a <c>.get</c>
/// option the server reads as there or not (<c>!is_null($options['monitored_hosts'])</c>), so <c>false</c> is never sent;
/// <see cref="OutputFields"/>: the fields a select option takes, the server refusing any other ("value must be one of"),
/// from <see cref="OutputFieldsSince"/> on when an older version takes any field.
/// </summary>
internal sealed record FieldDescription(
    string Name,
    string Wire,
    string Kind,
    bool Required,
    string? Since,
    string? Removed,
    string? Deprecated,
    int? MaxLength,
    string? Summary,
    string? Json,
    bool Refused,
    string? Replacement,
    bool Secret = false,
    bool Nullable = false,
    string? PreviousName = null,
    string? Nanoseconds = null,
    bool Presence = false,
    EquatableArray<OutputField> OutputFields = default,
    string? OutputFieldsSince = null,
    QueryFact? Query = null)
{
    public static FieldDescription Read(JsonElement element) => new(
        element.GetProperty("name").GetString()!,
        element.GetProperty("wire").GetString()!,
        element.GetProperty("kind").GetString()!,
        ApiDescription.Flag(element, "required"),
        ApiDescription.Text(element, "since"),
        ApiDescription.Text(element, "removed"),
        ApiDescription.Text(element, "deprecated"),
        element.TryGetProperty("maxLength", out JsonElement length) && length.ValueKind == JsonValueKind.Number ? length.GetInt32() : null,
        ApiDescription.Text(element, "summary"),
        ApiDescription.Text(element, "json"),
        ApiDescription.Flag(element, "refused"),
        ApiDescription.Text(element, "replacement"),
        // A session id is a credential (the trapper and the API take one as a token) though the audit log masks no field
        // of that name, so the description does not flag it.
        ApiDescription.Flag(element, "secret") || element.GetProperty("wire").GetString() == "sessionid",
        ApiDescription.Flag(element, "nullable"),
        Presence: ApiDescription.Flag(element, "presence"),
        OutputFields: ReadOutputFields(element),
        OutputFieldsSince: ApiDescription.Text(element, "outputFieldsSince"),
        Query: QueryFact.Read(element));

    // a plain name is taken by every version with a list; an object names the versions that take it
    private static EquatableArray<OutputField> ReadOutputFields(JsonElement element)
    {
        if (!element.TryGetProperty("outputFields", out JsonElement list) || list.ValueKind != JsonValueKind.Array) return default;
        var fields = new List<OutputField>();
        foreach (JsonElement entry in list.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String) fields.Add(new(entry.GetString()!, null, null));
            else if (entry.ValueKind == JsonValueKind.Object && ApiDescription.Text(entry, "wire") is { } wire)
                fields.Add(new(wire, ApiDescription.Text(entry, "since"), ApiDescription.Text(entry, "removed")));
        }
        return new([.. fields]);
    }
}
