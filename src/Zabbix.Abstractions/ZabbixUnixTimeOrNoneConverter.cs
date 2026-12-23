// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// A time the API writes as whole Unix seconds and whose <c>0</c> is Zabbix's "none": a token that never expires, a
/// problem not yet resolved, an item with no value so far, a suppression with no end. <c>0</c> reads as
/// <see langword="null"/>, never as 1970-01-01, and any other value as <see cref="ZabbixUnixTimeConverter"/> reads it.
/// </summary>
/// <remarks>
/// A <see langword="null"/> member is written as JSON <c>null</c> or left out, as the serializer's options say: on a
/// request, <c>0</c> is a statement of its own ("never", "indefinitely") that only a field marked for it sends
/// (<c>ZabbixOptional&lt;DateTimeOffset&gt;.Null</c>).
/// </remarks>
internal sealed class ZabbixUnixTimeOrNoneConverter : JsonConverter<DateTimeOffset?>
{
    private static readonly ZabbixUnixTimeConverter s_time = new();

    /// <inheritdoc/>
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        DateTimeOffset time = s_time.Read(ref reader, typeof(DateTimeOffset), options);
        return time == DateTimeOffset.UnixEpoch ? null : time;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is { } time) s_time.Write(writer, time, options);
        else writer.WriteNullValue();
    }
}
