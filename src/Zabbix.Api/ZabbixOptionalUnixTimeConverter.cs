// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// A request's instant whose "none" is a statement of its own, which Zabbix writes as <c>0</c>: a token that never
/// expires (<c>token.create</c> and <c>token.update</c>'s <c>expires_at</c>), a suppression with no end
/// (<c>event.acknowledge</c>'s <c>suppress_until</c>, <c>CEvent.php</c> 8.0:1644-1650).
/// <see cref="ZabbixOptional{T}.Null"/> is sent as <c>0</c>, a value as its Unix seconds; <c>0</c> and JSON
/// <c>null</c> read back as <see cref="ZabbixOptional{T}.Null"/>.
/// </summary>
internal sealed class ZabbixOptionalUnixTimeConverter : JsonConverter<ZabbixOptional<DateTimeOffset>>
{
    private static readonly ZabbixUnixTimeOrNoneConverter s_time = new();

    /// <inheritdoc/>
    public override bool HandleNull => true;

    /// <inheritdoc/>
    public override ZabbixOptional<DateTimeOffset> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => s_time.Read(ref reader, typeof(DateTimeOffset?), options) is { } time ? time : ZabbixOptional<DateTimeOffset>.Null;

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixOptional<DateTimeOffset> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value.TryGetValue(out DateTimeOffset time)) writer.WriteNumberValue(time.ToUnixTimeSeconds());
        else writer.WriteNumberValue(0);
    }
}
