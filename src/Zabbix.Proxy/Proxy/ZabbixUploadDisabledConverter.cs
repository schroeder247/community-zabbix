// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix.Proxy;

/// <summary>
/// Reads and writes a server's <c>upload</c> as whether it has disabled history uploads: <c>disabled</c> is
/// <see langword="true"/>; <c>enabled</c>, any other text, or a value of another kind is <see langword="false"/>.
/// </summary>
internal sealed class ZabbixUploadDisabledConverter : JsonConverter<bool>
{
    /// <inheritdoc/>
    public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.ValueTextEquals("disabled"u8);
        reader.Skip();
        return false;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value ? "disabled"u8 : "enabled"u8);
    }
}
