// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Hosting;

/// <summary>The server's answer: the items, under a revision, whether it takes history now (<c>upload</c>), and the remote commands waiting for the host.</summary>
internal sealed record ZabbixActiveChecksResponse(
    [property: JsonPropertyName("response")] string? Response,
    [property: JsonPropertyName("data")] IReadOnlyList<ZabbixItemAssignment>? Data,
    [property: JsonPropertyName("config_revision")] long? ConfigurationRevision,
    [property: JsonPropertyName("info")] string? Info,
    [property: JsonPropertyName("upload")] string? Upload = null,
    [property: JsonPropertyName("regexp")] IReadOnlyList<ZabbixGlobalRegularExpressionRow>? RegularExpressions = null,
    [property: JsonPropertyName("commands")] IReadOnlyList<ZabbixAgentCommand>? Commands = null);
