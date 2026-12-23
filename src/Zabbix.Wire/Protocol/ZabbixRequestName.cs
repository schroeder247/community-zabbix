// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Text.Json;

namespace Community.Zabbix.Protocol;

/// <summary>The protocol request a frame carries, as the wire's telemetry names an exchange (<c>rpc.method</c>).</summary>
internal static class ZabbixRequestName
{
    /// <summary>The name of any payload that is not one of the protocol's requests.</summary>
    public const string OtherRequest = "_OTHER";

    // Every request the exchange's table holds, the ones the SDK sends and answers, and the active agent's heartbeat, which
    // has no reply to retry and so no row there.
    private static readonly FrozenSet<string> s_requests = ZabbixRequestTable.Requests.Append("active check heartbeat").ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The request <paramref name="request"/> names, when it is one of the protocol's requests; <c>_OTHER</c> for any other
    /// text (a request a caller made up, a typo), so a caller's text never becomes a series.
    /// </summary>
    /// <param name="request">The request's name, as a caller wrote it.</param>
    /// <returns>The request's name, or <c>_OTHER</c>.</returns>
    public static string Of(string? request)
        => request is not null && s_requests.TryGetValue(request, out string? known) ? known : OtherRequest;

    /// <summary>
    /// The request a frame's payload names (its top-level <c>request</c>), when it is one of the protocol's requests;
    /// <c>_OTHER</c> for any other payload (a plain-text passive check, an unknown request), so the tag's values stay the
    /// protocol's few and never carry a payload's own text.
    /// </summary>
    /// <param name="payload">The frame's payload.</param>
    /// <returns>The request's name, or <c>_OTHER</c>.</returns>
    public static string Of(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty || payload[0] != (byte)'{') return OtherRequest;
        var reader = new Utf8JsonReader(payload, new JsonReaderOptions { MaxDepth = 64 });
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return OtherRequest;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool isRequest = reader.ValueTextEquals("request"u8);
                if (!reader.Read()) return OtherRequest;
                if (isRequest)
                    return reader.TokenType == JsonTokenType.String && reader.GetString() is { } name && s_requests.TryGetValue(name, out string? known) ? known : OtherRequest;
                if (!reader.TrySkip()) return OtherRequest;
            }
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            // a payload cut short by the reader's view (a partial frame), not JSON after all, or a name that isn't valid
            // text (half a surrogate pair, a byte that isn't UTF-8) names no request
        }
        return OtherRequest;
    }
}
