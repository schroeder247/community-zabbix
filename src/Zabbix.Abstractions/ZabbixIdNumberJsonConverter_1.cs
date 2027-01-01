// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Reads and writes an id type as the server's own protocols do (proxy data, active checks, the trapper): a JSON number
/// out, a number or a decimal string in. The API writes ids as strings (<see cref="ZabbixIdJsonConverter{TId}"/>); the
/// framed protocols' records name this one on each id property, which the JSON source generator honours.
/// </summary>
/// <typeparam name="TId">The id type.</typeparam>
internal sealed class ZabbixIdNumberJsonConverter<TId> : JsonConverter<TId>
    where TId : struct, IZabbixId<TId>
{
    /// <inheritdoc/>
    public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => TId.FromUInt64(ZabbixIdConverter.ReadId(ref reader));

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Value);
    }
}
