// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Hosting;

/// <summary>A remote command's result, as <c>agent data</c> carries it: its output, or why it did not run.</summary>
/// <param name="Id">The command's id.</param>
/// <param name="Value">The output; <see langword="null"/> when it failed.</param>
/// <param name="Error">Why it failed; <see langword="null"/> when it ran.</param>
internal sealed record ZabbixAgentCommandResult(
    [property: JsonPropertyName("id")] ulong Id,
    [property: JsonPropertyName("value")] string? Value,
    [property: JsonPropertyName("error")] string? Error);
