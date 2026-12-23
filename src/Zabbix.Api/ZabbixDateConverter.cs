// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// A date the API reads and writes as <c>YYYY-MM-DD</c> (<c>API_DATE</c>, a report's <c>active_since</c>): a
/// <see cref="DateOnly"/>. An empty text is no date (the API's own "not set"); any other text that is not a date is a
/// <see cref="JsonException"/>. Owned because the platform's <see cref="DateOnly"/> converter reads ISO 8601 only and
/// refuses the empty text.
/// </summary>
internal sealed class ZabbixDateConverter : JsonConverter<DateOnly?>
{
    private const string Format = "yyyy-MM-dd";

    /// <inheritdoc/>
    public override bool HandleNull => true;

    /// <inheritdoc/>
    public override DateOnly? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String when reader.GetString() is "" => null,
        JsonTokenType.String when DateOnly.TryParseExact(reader.GetString(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date) => date,
        _ => throw new JsonException($"A {reader.TokenType} is not a date: a date is written YYYY-MM-DD."),
    };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, DateOnly? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is { } date) writer.WriteStringValue(date.ToString(Format, CultureInfo.InvariantCulture));
        else writer.WriteNullValue();
    }
}

/// <summary>
/// A request's date that can be cleared (a report's <c>active_since</c> and <c>active_till</c>): a
/// <see cref="ZabbixOptional{T}"/> of <see cref="DateOnly"/>, whose <see cref="ZabbixOptional{T}.Null"/> is written as the
/// empty text, which <c>API_DATE</c> takes as no date (<c>CApiInputValidator::validateDate</c>; it refuses <c>null</c>).
/// The member is left out when it is <see cref="ZabbixOptional{T}.Absent"/> (<c>JsonIgnoreCondition.WhenWritingDefault</c>).
/// Reads the empty text, and <c>null</c>, as <see cref="ZabbixOptional{T}.Null"/>.
/// </summary>
internal sealed class ZabbixOptionalDateConverter : JsonConverter<ZabbixOptional<DateOnly>>
{
    private static readonly ZabbixDateConverter s_date = new();

    /// <inheritdoc/>
    public override bool HandleNull => true;

    /// <inheritdoc/>
    public override ZabbixOptional<DateOnly> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => s_date.Read(ref reader, typeof(DateOnly?), options) is { } date ? date : ZabbixOptional<DateOnly>.Null;

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ZabbixOptional<DateOnly> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value.TryGetValue(out DateOnly date)) s_date.Write(writer, date, options);
        else writer.WriteStringValue(string.Empty);
    }
}
