// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Text by name, as the APM API returns a span's, a log record's or a metric's attributes. The frontend decodes and encodes
/// them as a PHP array (<c>ApmDbClickHouse.php</c> 8.0, <c>json_decode($row, true)</c>), which has one type for a list and a
/// map: no attributes are <c>[]</c>, and names that count from 0 (<c>"0"</c>, <c>"1"</c>) are an array of their values. An
/// array reads as the map it was, each value under its position. Owned because the platform reads an array into a
/// dictionary only as an error.
/// </summary>
internal sealed class ZabbixTextMapConverter : JsonConverter<IReadOnlyDictionary<string, string>>
{
    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray)) throw new JsonException($"A {reader.TokenType} is not a map of text.");
        bool named = reader.TokenType == JsonTokenType.StartObject;
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray))
        {
            string? name = named ? reader.GetString() : texts.Count.ToString(CultureInfo.InvariantCulture);
            if (named) reader.Read();
            string? text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            texts[name ?? string.Empty] = text ?? throw new JsonException($"A map of text holds a {reader.TokenType}.");
        }
        return texts.AsReadOnly();
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, string> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        foreach ((string name, string text) in value) writer.WriteString(name, text);
        writer.WriteEndObject();
    }
}
