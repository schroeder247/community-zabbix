// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// Reads and writes OpenTelemetry trace and span ids as the APM API writes them: lower-case hex text, 32 digits for a
/// trace and 16 for a span, empty where a record belongs to none.
/// </summary>
internal static class ZabbixActivityIds
{
    private static readonly SearchValues<char> s_hex = SearchValues.Create("0123456789abcdef");

    /// <summary>The hex texts of the list the reader is on, an array of strings.</summary>
    /// <param name="reader">The reader, on the list's start.</param>
    /// <returns>The texts.</returns>
    /// <exception cref="JsonException">The token isn't a list of text.</exception>
    public static List<string> Texts(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException($"A {reader.TokenType} is not a list of ids.");
        List<string> texts = [];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.String) throw new JsonException($"A list of ids holds a {reader.TokenType}.");
            texts.Add(reader.GetString() ?? string.Empty);
        }
        return texts;
    }

    /// <summary>The trace id <paramref name="text"/> spells; <see langword="null"/> for empty text or all zeros.</summary>
    /// <param name="text">The hex text.</param>
    /// <returns>The trace id, or <see langword="null"/>.</returns>
    /// <exception cref="JsonException">The text isn't 32 hex digits.</exception>
    public static ActivityTraceId? Trace(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.AsSpan().IndexOfAnyExcept('0') < 0) return null;
        if (text.Length != 32 || text.AsSpan().ContainsAnyExcept(s_hex))
            throw new JsonException($"'{text}' isn't a trace id: Zabbix writes one as 32 lower-case hex digits.");
        return ActivityTraceId.CreateFromString(text);
    }

    /// <summary>The span id <paramref name="text"/> spells; <see langword="null"/> for empty text or all zeros.</summary>
    /// <param name="text">The hex text.</param>
    /// <returns>The span id, or <see langword="null"/>.</returns>
    /// <exception cref="JsonException">The text isn't 16 hex digits.</exception>
    public static ActivitySpanId? Span(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.AsSpan().IndexOfAnyExcept('0') < 0) return null;
        if (text.Length != 16 || text.AsSpan().ContainsAnyExcept(s_hex))
            throw new JsonException($"'{text}' isn't a span id: Zabbix writes one as 16 lower-case hex digits.");
        return ActivitySpanId.CreateFromString(text);
    }
}

/// <summary>A trace id as the APM API writes it: hex text, empty for none.</summary>
internal sealed class ZabbixTraceIdConverter : JsonConverter<ActivityTraceId?>
{
    /// <inheritdoc/>
    public override bool HandleNull => true;

    /// <inheritdoc/>
    public override ActivityTraceId? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String => ZabbixActivityIds.Trace(reader.GetString()),
        _ => throw new JsonException($"A trace id is hex text, not a {reader.TokenType}."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ActivityTraceId? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is { } id) writer.WriteStringValue(id.ToHexString());
        else writer.WriteNullValue();
    }
}

/// <summary>A span id as the APM API writes it: hex text, empty for none.</summary>
internal sealed class ZabbixSpanIdConverter : JsonConverter<ActivitySpanId?>
{
    /// <inheritdoc/>
    public override bool HandleNull => true;

    /// <inheritdoc/>
    public override ActivitySpanId? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String => ZabbixActivityIds.Span(reader.GetString()),
        _ => throw new JsonException($"A span id is hex text, not a {reader.TokenType}."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ActivitySpanId? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is { } id) writer.WriteStringValue(id.ToHexString());
        else writer.WriteNullValue();
    }
}

/// <summary>Trace ids as a get takes them: a list of hex texts.</summary>
internal sealed class ZabbixTraceIdListConverter : JsonConverter<IReadOnlyList<ActivityTraceId>>
{
    /// <inheritdoc/>
    public override IReadOnlyList<ActivityTraceId> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        List<ActivityTraceId> ids = [];
        foreach (string text in ZabbixActivityIds.Texts(ref reader))
            if (ZabbixActivityIds.Trace(text) is { } id) ids.Add(id);
        return ids;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, IReadOnlyList<ActivityTraceId> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartArray();
        foreach (ActivityTraceId id in value) writer.WriteStringValue(id.ToHexString());
        writer.WriteEndArray();
    }
}

/// <summary>Span ids as a get takes them: a list of hex texts.</summary>
internal sealed class ZabbixSpanIdListConverter : JsonConverter<IReadOnlyList<ActivitySpanId>>
{
    /// <inheritdoc/>
    public override IReadOnlyList<ActivitySpanId> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        List<ActivitySpanId> ids = [];
        foreach (string text in ZabbixActivityIds.Texts(ref reader))
            if (ZabbixActivityIds.Span(text) is { } id) ids.Add(id);
        return ids;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, IReadOnlyList<ActivitySpanId> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartArray();
        foreach (ActivitySpanId id in value) writer.WriteStringValue(id.ToHexString());
        writer.WriteEndArray();
    }
}
