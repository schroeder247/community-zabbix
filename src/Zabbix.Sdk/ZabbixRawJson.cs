// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix;

/// <summary>
/// A caller's JSON text, written as the request's <c>params</c> as it is: the writer checks it is one JSON value and copies
/// it, so the raw door's text form builds no document (and leaves none undisposed) on the way out.
/// </summary>
/// <param name="Text">The JSON text.</param>
internal readonly record struct ZabbixRawJson(string Text)
{
    /// <summary>The type information the transport writes the text with: a converter, no reflection.</summary>
    public static JsonTypeInfo<ZabbixRawJson> TypeInfo { get; } = JsonMetadataServices.CreateValueInfo<ZabbixRawJson>(ZabbixJson.Options, new Converter());

    private sealed class Converter : JsonConverter<ZabbixRawJson>
    {
        public override ZabbixRawJson Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => throw new NotSupportedException("The raw door's text is written, never read.");

        // Validated as it is copied: text that is not one JSON value throws JsonException before the request is sent.
        public override void Write(Utf8JsonWriter writer, ZabbixRawJson value, JsonSerializerOptions options) => writer.WriteRawValue(value.Text);
    }
}
