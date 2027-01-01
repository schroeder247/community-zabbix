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
/// Reads and writes an id type as the API does: a number or a decimal string in, the string out. Each id type names it
/// in its <see cref="JsonConverterAttribute"/>, which the JSON source generator honours, so it works under Native AOT.
/// </summary>
/// <typeparam name="TId">The id type.</typeparam>
public sealed class ZabbixIdJsonConverter<TId> : JsonConverter<TId>
    where TId : struct, IZabbixId<TId>
{
    /// <inheritdoc/>
    public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => TId.FromUInt64(ZabbixIdConverter.ReadId(ref reader));

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Span<byte> digits = stackalloc byte[20];
        value.Value.TryFormat(digits, out int written, default, CultureInfo.InvariantCulture);
        writer.WriteStringValue(digits[..written]);
    }

    /// <inheritdoc/>
    public override TId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => ZabbixIds.TryParse(reader.GetString(), out ulong id) ? TId.FromUInt64(id) : throw new JsonException("A property name is not a Zabbix id: an id is a decimal number such as 10084.");

    /// <inheritdoc/>
    public override void WriteAsPropertyName(Utf8JsonWriter writer, TId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WritePropertyName(value.Value.ToString(CultureInfo.InvariantCulture));
    }
}
