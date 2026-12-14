// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix.Proxy;

/// <summary>
/// An IP address as the proxy protocol writes it, its text: <c>"10.0.0.2"</c> or <c>"::1"</c>. An empty text is no
/// address, as an agent that connected DNS-only leaves it; anything else that isn't an address is a <see cref="JsonException"/>.
/// </summary>
internal sealed class ZabbixAddressTextConverter : JsonConverter<IPAddress?>
{
    public override IPAddress? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String) throw new JsonException($"An address is text, not a {reader.TokenType}.");
        string? text = reader.GetString();
        if (string.IsNullOrEmpty(text)) return null;
        return IPAddress.TryParse(text, out IPAddress? address) ? address : throw new JsonException("The text is not an IP address.");
    }

    public override void Write(Utf8JsonWriter writer, IPAddress? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value?.ToString() ?? string.Empty);
    }
}
