// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix.Protocol;

/// <summary>
/// An id as the framed protocol writes one: a JSON number (<c>zbx_json_adduint64</c>), where the API writes the decimal
/// string <see cref="ulong"/>'s own converter writes. A protocol context registers it in its options, which take
/// precedence over the type's converter. Reads either form, as the API's converter reads it (one id grammar). Owned because
/// the platform has no converter for a value type of the SDK's own.
/// </summary>
internal sealed class ZabbixIdNumberConverter : JsonConverter<ulong>
{
    /// <inheritdoc/>
    public override ulong Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => ZabbixIdConverter.ReadId(ref reader);

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ulong value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value);
    }
}
