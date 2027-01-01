// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Hosting;

/// <summary>
/// One remote command an <c>active checks</c> answer carries, from Zabbix 7.0 (<c>zbx_remote_commands_prepare_to_send</c>,
/// <c>src/libs/zbxscripts/scripts.c</c>). The server repeats it in each answer until it has the result.
/// </summary>
/// <param name="Id">The command's id, which its result names.</param>
/// <param name="Command">What to run.</param>
/// <param name="Wait">0 to start it and not wait for its output.</param>
/// <param name="Timeout">How long it may take.</param>
internal sealed record ZabbixAgentCommand(
    [property: JsonPropertyName("id")] ulong? Id,
    [property: JsonPropertyName("command")] string? Command,
    [property: JsonPropertyName("wait")] int? Wait,
    [property: JsonPropertyName("timeout")] ZabbixDuration? Timeout);
