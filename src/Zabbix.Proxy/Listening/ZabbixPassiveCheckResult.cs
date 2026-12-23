// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix.Listening;

/// <summary>
/// One answered key, as Zabbix's agent writes it (listener.c <c>process_passive_checks_json</c>): an unsupported key's
/// <c>error</c>, else its <c>value</c>, JSON <c>null</c> when it had none this time. Never a row with neither: a server
/// reads that as a network error, which deactivates the host's agent interface (agent_get.c
/// <c>zbx_agent_handle_response</c>, async_worker.c).
/// </summary>
[JsonConverter(typeof(ZabbixPassiveCheckResultConverter))]
internal sealed record ZabbixPassiveCheckResult(string? Value, string? Error);

/// <summary>
/// Writes a <see cref="ZabbixPassiveCheckResult"/> in its two shapes. Owned: no ignore condition writes one member only
/// when another is <see langword="null"/>. The agent only writes results, so it reads none.
/// </summary>
internal sealed class ZabbixPassiveCheckResultConverter : JsonConverter<ZabbixPassiveCheckResult>
{
    /// <inheritdoc/>
    public override ZabbixPassiveCheckResult Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => throw new NotSupportedException("The passive agent writes check results; it reads none.");

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixPassiveCheckResult value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        if (value.Error is { } error) writer.WriteString("error"u8, error);
        else if (value.Value is { } text) writer.WriteString("value"u8, text);
        else writer.WriteNull("value"u8);
        writer.WriteEndObject();
    }
}
