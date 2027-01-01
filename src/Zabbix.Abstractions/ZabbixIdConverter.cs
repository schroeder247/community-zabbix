// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>A Zabbix id is a number on the server and a string in the API's JSON: this reads both and writes the string the API sends.</summary>
internal sealed class ZabbixIdConverter : JsonConverter<ulong>
{
    public override ulong Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => ReadId(ref reader);

    /// <summary>An id in either JSON form, by the one grammar (<see cref="ZabbixIds.TryParse(ReadOnlySpan{char}, out ulong)"/>): every id converter reads here, the framed protocol's too.</summary>
    /// <param name="reader">The reader, on the id's token.</param>
    /// <returns>The id.</returns>
    /// <exception cref="JsonException">The token is not an id.</exception>
    internal static ulong ReadId(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.Number when reader.TryGetUInt64(out ulong id) => id,
        JsonTokenType.String when !reader.HasValueSequence && !reader.ValueIsEscaped && ZabbixIds.TryParse(reader.ValueSpan, out ulong id) => id,
        JsonTokenType.String when ZabbixIds.TryParse(reader.GetString(), out ulong id) => id,
        _ => throw new JsonException($"A {reader.TokenType} is not a Zabbix id: an id is a decimal number such as 10084."),
    };

    public override void Write(Utf8JsonWriter writer, ulong value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Span<byte> digits = stackalloc byte[20];
        value.TryFormat(digits, out int written, default, CultureInfo.InvariantCulture);
        writer.WriteStringValue(digits[..written]);
    }

    public override ulong ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => ZabbixIds.TryParse(reader.GetString(), out ulong id) ? id : throw new JsonException("A property name is not a Zabbix id: an id is a decimal number such as 10084.");

    public override void WriteAsPropertyName(Utf8JsonWriter writer, ulong value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WritePropertyName(value.ToString(CultureInfo.InvariantCulture));
    }
}
