// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Hosting;

/// <summary><c>agent data</c>: a batch of values, or the result of a remote command.</summary>
internal sealed record ZabbixAgentDataRequest(
    [property: JsonPropertyName("request")] string Request,
    [property: JsonPropertyName("data")] IReadOnlyList<ZabbixAgentDataItem>? Data,
    [property: JsonPropertyName("session")] string Session,
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("variant")] int Variant,
    [property: JsonPropertyName("commands")] IReadOnlyList<ZabbixAgentCommandResult>? Commands = null);
