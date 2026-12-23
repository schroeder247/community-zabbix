// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Represents what a log item's value says beside its text: the entry's own time, source, severity and event id, and how far
/// into the log the agent had read when it sent it. An agent's <c>log</c>, <c>logrt</c> and <c>eventlog</c> items report
/// them, and Zabbix stores them with an item whose type of information is Log.
/// </summary>
public sealed record ZabbixLogDetails
{
    /// <summary>Initializes details that say nothing; an object initializer names what is known.</summary>
    public ZabbixLogDetails()
    {
    }

    /// <summary>Gets the entry's own time, to the second, as the log gave it; <see langword="null"/> when it gave none.</summary>
    [JsonPropertyName("timestamp")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset? Timestamp { get; init; }

    /// <summary>Gets the entry's source, such as the application a Windows event names.</summary>
    [JsonPropertyName("source")]
    public string? Source { get; init; }

    /// <summary>
    /// Gets the entry's severity as Zabbix numbers a Windows event's level: 1 information, 2 warning, 4 error, 7 failure
    /// audit, 8 success audit, 9 critical, 10 verbose. It isn't a trigger's severity.
    /// </summary>
    [JsonPropertyName("severity")]
    public int? Severity { get; init; }

    /// <summary>Gets the entry's event id.</summary>
    [JsonPropertyName("eventid")]
    public long? EventId { get; init; }

    /// <summary>
    /// Gets how far into its log the agent had read: the byte after the entry in a file, or an event log's record number.
    /// The server gives it back to an agent that starts again, which reads on from there.
    /// </summary>
    [JsonPropertyName("lastlogsize")]
    public long? LastLogSize { get; init; }

    /// <summary>Gets when the log file was last modified, to the second, as the agent saw it with <see cref="LastLogSize"/>.</summary>
    [JsonPropertyName("mtime")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset? ModifiedTime { get; init; }

    /// <summary>The details, or <see langword="null"/> when they say nothing, as most values' do.</summary>
    internal static ZabbixLogDetails? OrNone(ZabbixLogDetails details) => details == s_none ? null : details;

    private static readonly ZabbixLogDetails s_none = new();
}

/// <summary>The JSON a durable store keeps a value's log details as, in one column.</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ZabbixLogDetails))]
internal sealed partial class ZabbixLogDetailsJson : JsonSerializerContext
{
}
