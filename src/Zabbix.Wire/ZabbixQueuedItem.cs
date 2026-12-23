// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>One overdue item: its id and when it was due.</summary>
public sealed record ZabbixQueuedItem
{
    /// <summary>Initializes an overdue item.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="nextCheck">When it was due.</param>
    public ZabbixQueuedItem(ZabbixItemId itemId, DateTimeOffset nextCheck)
    {
        ItemId = itemId;
        NextCheck = nextCheck;
    }

    /// <summary>Gets the item's id.</summary>
    [JsonPropertyName("itemid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixItemId>))]
    public ZabbixItemId ItemId { get; init; }

    /// <summary>Gets when the item was due: the wire's <c>nextcheck</c>, Unix seconds.</summary>
    [JsonPropertyName("nextcheck")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset NextCheck { get; init; }
}
