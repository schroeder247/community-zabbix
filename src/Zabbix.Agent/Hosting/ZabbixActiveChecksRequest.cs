// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Hosting;

/// <summary><c>active checks</c>: the agent asks which items it should collect.</summary>
internal sealed record ZabbixActiveChecksRequest(
    [property: JsonPropertyName("request")] string Request,
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("host_metadata")] string? HostMetadata,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("variant")] int Variant,
    [property: JsonPropertyName("config_revision")] long ConfigurationRevision,
    [property: JsonPropertyName("session")] string Session)
{
    /// <summary>The agent's first <c>ListenIP</c>, sent when it has one: where a proxy registers a host it doesn't know.</summary>
    [JsonPropertyName("ip")]
    public string? IP { get; init; }

    /// <summary>The agent's <c>ListenPort</c>, sent when it isn't 10050.</summary>
    [JsonPropertyName("port")]
    public int? Port { get; init; }

    /// <summary>The agent's <c>HostInterface</c>: the address or the DNS name a server that registers the host is to reach it by.</summary>
    [JsonPropertyName("interface")]
    public string? Interface { get; init; }
}
