// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Represents what the server answers on its wire when it says <c>success</c>, as
/// <see cref="ZabbixWireClient.SendRequestAsync"/> hands it back: the data, an <c>info</c> line, and a <c>total</c>
/// where the request counts (<c>queue.get</c> details). The shape is <c>zbx_send_response_json</c>'s
/// (<c>src/libs/zbxcommshigh/commshigh.c</c>) and what <c>CZabbixServer::normalizeResponse</c> accepts; a
/// <c>failed</c> reply never becomes one of these — it is a <see cref="ZabbixServerRefusedException"/>. The client's own
/// methods read their replies into model types; this is the low-level path's.
/// </summary>
public sealed record ZabbixServerReply
{
    /// <summary>Initializes a reply.</summary>
    /// <param name="response">Always <c>success</c>.</param>
    /// <param name="data">The data, when the request has any.</param>
    /// <param name="info">The server's info line, when it sent one.</param>
    /// <param name="total">The total, when the request counts.</param>
    public ZabbixServerReply(string? response, JsonElement? data, string? info, long? total)
    {
        Response = response;
        Data = data;
        Info = info;
        Total = total;
    }

    /// <summary>Gets the reply's <c>response</c>: always <c>success</c>.</summary>
    [JsonPropertyName("response")]
    public string? Response { get; init; }

    /// <summary>Gets the data, when the request has any.</summary>
    [JsonPropertyName("data")]
    public JsonElement? Data { get; init; }

    /// <summary>Gets the server's info line, when it sent one.</summary>
    [JsonPropertyName("info")]
    public string? Info { get; init; }

    /// <summary>Gets the total, when the request counts.</summary>
    [JsonPropertyName("total")]
    public long? Total { get; init; }

    /// <summary>Whether <paramref name="other"/> is the same reply, its data by its JSON.</summary>
    /// <param name="other">The other reply.</param>
    /// <returns><see langword="true"/> when every member holds the same value; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixServerReply? other)
        => other is not null && string.Equals(Response, other.Response, StringComparison.Ordinal) && ZabbixValueEquality.JsonEqual(Data, other.Data)
            && string.Equals(Info, other.Info, StringComparison.Ordinal) && Total == other.Total;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Response, StringComparer.Ordinal);
        ZabbixValueEquality.AddJson(ref hash, Data);
        hash.Add(Info, StringComparer.Ordinal);
        hash.Add(Total);
        return hash.ToHashCode();
    }
}
