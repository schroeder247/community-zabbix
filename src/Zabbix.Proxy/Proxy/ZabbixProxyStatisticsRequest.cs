// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text.Json;

namespace Community.Zabbix.Proxy;

/// <summary>
/// A <c>zabbix.stats</c> request a passive proxy received, which its <c>OnStatistics</c> handler answers: the internal
/// statistics, or with <see cref="Type"/> <c>queue</c> the queue's, of the items overdue between <see cref="From"/> and
/// <see cref="To"/> (<c>zbxtrapper/trapper.c</c>'s stats family).
/// </summary>
public sealed record ZabbixProxyStatisticsRequest
{
    /// <summary>Initializes a request.</summary>
    /// <param name="type">What the request asks for: <c>queue</c> for the queue; <see langword="null"/> for the internal statistics.</param>
    /// <param name="from">For the queue, how long an item has been overdue at least; <see langword="null"/> when the request doesn't say.</param>
    /// <param name="to">For the queue, how long an item has been overdue at most; <see langword="null"/> when the request doesn't say.</param>
    /// <param name="peer">Who asked.</param>
    public ZabbixProxyStatisticsRequest(string? type, ZabbixDuration? from, ZabbixDuration? to, EndPoint? peer)
    {
        Type = type;
        From = from;
        To = to;
        Peer = peer;
    }

    /// <summary>Gets what the request asks for: <c>queue</c> for the queue; <see langword="null"/> for the internal statistics.</summary>
    public string? Type { get; init; }

    /// <summary>Gets whether the request asks for the queue's statistics.</summary>
    public bool IsQueue => string.Equals(Type, "queue", StringComparison.Ordinal);

    /// <summary>Gets, for the queue, how long an item has been overdue at least; <see langword="null"/> when the request doesn't say.</summary>
    public ZabbixDuration? From { get; init; }

    /// <summary>Gets, for the queue, how long an item has been overdue at most; <see langword="null"/> when the request doesn't say.</summary>
    public ZabbixDuration? To { get; init; }

    /// <summary>Gets who asked.</summary>
    public EndPoint? Peer { get; init; }

    /// <summary>
    /// Reads a request's frame: its <c>type</c>, and the <c>from</c> and <c>to</c> of its <c>params</c>, each kept as the
    /// server wrote it. A member of another kind than text, or a frame that isn't an object, reads as absent.
    /// </summary>
    /// <param name="payload">The frame's payload.</param>
    /// <param name="peer">Who sent it.</param>
    /// <returns>The request.</returns>
    internal static ZabbixProxyStatisticsRequest Read(ReadOnlySpan<byte> payload, EndPoint? peer)
    {
        string? type = null;
        string? from = null, to = null;
        var reader = new Utf8JsonReader(payload);
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return new(null, null, null, peer);
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("type"u8)) type = Text(ref reader);
                else if (reader.ValueTextEquals("params"u8) && reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                {
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        if (reader.ValueTextEquals("from"u8)) from = Text(ref reader);
                        else if (reader.ValueTextEquals("to"u8)) to = Text(ref reader);
                        else Skip(ref reader);
                    }
                }
                else Skip(ref reader);
            }
        }
        catch (JsonException)
        {
            // What was read before the frame broke off stands: the request was dispatched on its "request", so it is one.
        }
        return new(type, Duration(from), Duration(to), peer);
    }

    private static string? Text(ref Utf8JsonReader reader) => reader.Read() && reader.TokenType == JsonTokenType.String ? reader.GetString() : SkipValue(ref reader);

    private static string? SkipValue(ref Utf8JsonReader reader)
    {
        reader.Skip();
        return null;
    }

    private static void Skip(ref Utf8JsonReader reader)
    {
        reader.Read();
        reader.Skip();
    }

    private static ZabbixDuration? Duration(string? text) => string.IsNullOrEmpty(text) ? null : ZabbixDuration.FromReply(text);
}
