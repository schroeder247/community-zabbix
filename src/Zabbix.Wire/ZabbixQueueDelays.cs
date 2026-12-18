// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// One row of the queue overview: how many items of one item type (or one proxy) are overdue by more than 5, 10, 30,
/// 60, 300 and 600 seconds (<c>queue_stats_export</c> in <c>trapper.c</c>).
/// </summary>
/// <remarks>
/// <see cref="ItemType"/> is the API's <c>ZabbixItemType</c> as its number: that enum is generated into
/// <c>Community.Zabbix.Api</c>, which this package doesn't reference, and <c>(ZabbixItemType)row.ItemType</c> reads it.
/// </remarks>
public sealed record ZabbixQueueDelays
{
    /// <summary>Initializes a row.</summary>
    /// <param name="itemType">The item type, when grouped by type.</param>
    /// <param name="proxyId">The proxy, when grouped by proxy; 0 is the server itself.</param>
    /// <param name="delay5">How many items are overdue 5 to 10 seconds.</param>
    /// <param name="delay10">How many items are overdue 10 to 30 seconds.</param>
    /// <param name="delay30">How many items are overdue 30 to 60 seconds.</param>
    /// <param name="delay60">How many items are overdue 60 to 300 seconds.</param>
    /// <param name="delay300">How many items are overdue 300 to 600 seconds.</param>
    /// <param name="delay600">How many items are overdue more than 600 seconds.</param>
    public ZabbixQueueDelays(int? itemType, ZabbixProxyId? proxyId, long delay5, long delay10, long delay30, long delay60, long delay300, long delay600)
    {
        ItemType = itemType;
        ProxyId = proxyId;
        Delay5 = delay5;
        Delay10 = delay10;
        Delay30 = delay30;
        Delay60 = delay60;
        Delay300 = delay300;
        Delay600 = delay600;
    }

    /// <summary>Gets the item type, when the rows are grouped by type: the API's <c>ZabbixItemType</c> as its number.</summary>
    [JsonPropertyName("itemtype")]
    public int? ItemType { get; init; }

    /// <summary>Gets the proxy, when the rows are grouped by proxy; 0 is the server itself.</summary>
    [JsonPropertyName("proxyid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixProxyId>))]
    public ZabbixProxyId? ProxyId { get; init; }

    /// <summary>Gets how many items are overdue 5 to 10 seconds.</summary>
    [JsonPropertyName("delay5")]
    public long Delay5 { get; init; }

    /// <summary>Gets how many items are overdue 10 to 30 seconds.</summary>
    [JsonPropertyName("delay10")]
    public long Delay10 { get; init; }

    /// <summary>Gets how many items are overdue 30 to 60 seconds.</summary>
    [JsonPropertyName("delay30")]
    public long Delay30 { get; init; }

    /// <summary>Gets how many items are overdue 60 to 300 seconds.</summary>
    [JsonPropertyName("delay60")]
    public long Delay60 { get; init; }

    /// <summary>Gets how many items are overdue 300 to 600 seconds.</summary>
    [JsonPropertyName("delay300")]
    public long Delay300 { get; init; }

    /// <summary>Gets how many items are overdue more than 600 seconds.</summary>
    [JsonPropertyName("delay600")]
    public long Delay600 { get; init; }
}
