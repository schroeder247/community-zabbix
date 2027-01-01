// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Connector;

/// <summary>An item value the server streamed.</summary>
public sealed record ZabbixConnectorValue : ZabbixConnectorRecord
{
    /// <summary>The item.</summary>
    [JsonPropertyName("itemid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixItemId>))]
    public ZabbixItemId ItemId { get; init; }

    /// <summary>The item's name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>The value type, as the API's items carry it.</summary>
    [JsonPropertyName("type")]
    public ZabbixItemValueType Type { get; init; }

    /// <summary>
    /// The value as history keeps it, the text the API's <c>history.get</c> answers: a number as the server wrote it, a
    /// string as it is, and a JSON item's value as its JSON. <see cref="Type"/> says how to read it.
    /// </summary>
    [JsonPropertyName("value")]
    [JsonConverter(typeof(ZabbixConnectorValueTextConverter))]
    public string? Value { get; init; }

    /// <summary>The host.</summary>
    [JsonPropertyName("host")]
    public ZabbixConnectorHost? Host { get; init; }

    /// <summary>The host's groups.</summary>
    [JsonPropertyName("groups")]
    public IReadOnlyList<string>? Groups { get; init; }

    /// <summary>The item's tags.</summary>
    [JsonPropertyName("item_tags")]
    public IReadOnlyList<ZabbixTag>? ItemTags { get; init; }

    /// <summary>A log value's own time (value type 2), to the second, as the log line gave it; <see langword="null"/> for other types.</summary>
    [JsonPropertyName("timestamp")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset? Timestamp { get; init; }

    /// <summary>A log value's source (value type 2).</summary>
    [JsonPropertyName("source")]
    public string? Source { get; init; }

    /// <summary>
    /// A log value's severity (value type 2), as the API's history records carry it: for a Windows event log item, the
    /// entry's level as Zabbix numbers it (<c>ITEM_LOGTYPE_*</c>: 1 information, 2 warning, 4 error, 7 failure audit,
    /// 8 success audit, 9 critical, 10 verbose). It isn't a trigger's <see cref="ZabbixSeverity"/>.
    /// </summary>
    [JsonPropertyName("severity")]
    public int? Severity { get; init; }

    /// <summary>A log value's event id (value type 2; <c>eventid</c> beside <c>itemid</c>, so the line is still a value).</summary>
    [JsonPropertyName("eventid")]
    public long? LogEventId { get; init; }

    /// <summary>Whether <paramref name="other"/> is the same value: its groups and tags in order.</summary>
    /// <param name="other">The other value.</param>
    /// <returns><see langword="true"/> when the two values are equal.</returns>
    public bool Equals(ZabbixConnectorValue? other)
        => base.Equals(other) && ItemId == other.ItemId && string.Equals(Name, other.Name, StringComparison.Ordinal) && Type == other.Type
            && string.Equals(Value, other.Value, StringComparison.Ordinal) && Equals(Host, other.Host)
            && ZabbixValueEquality.ListEqual(Groups, other.Groups) && ZabbixValueEquality.ListEqual(ItemTags, other.ItemTags)
            && Timestamp == other.Timestamp && string.Equals(Source, other.Source, StringComparison.Ordinal) && Severity == other.Severity
            && LogEventId == other.LogEventId;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(base.GetHashCode());
        hash.Add(ItemId);
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(Value, StringComparer.Ordinal);
        ZabbixValueEquality.AddList(ref hash, Groups);
        ZabbixValueEquality.AddList(ref hash, ItemTags);
        return hash.ToHashCode();
    }
}
