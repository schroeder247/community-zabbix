// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Zabbix 8.0's trapper copies the adapter's public key object into <c>device.init</c> as raw JSON.
/// Keep the SDK's string property and accept a key already supplied as text, too.
/// </summary>
internal sealed class ZabbixBridgeKeyConverter : JsonConverter<string>
{
    /// <inheritdoc/>
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.GetString();
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("The bridge adapter key must be an object or text.");
        using JsonDocument key = JsonDocument.ParseValue(ref reader);
        return key.RootElement.GetRawText();
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (value.AsSpan().TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            using JsonDocument key = JsonDocument.Parse(value);
            key.RootElement.WriteTo(writer);
        }
        else writer.WriteStringValue(value);
    }
}
