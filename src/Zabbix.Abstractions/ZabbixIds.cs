// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;

namespace Community.Zabbix;

/// <summary>
/// Reading ids: the one grammar every reader of an id written as text shares, and the ids a write returns
/// (<c>{"hostids": ["1", "2"]}</c>).
/// </summary>
internal static class ZabbixIds
{
    /// <summary>
    /// Reads <paramref name="text"/> as an id: decimal digits and nothing else, as the server writes one, whatever the
    /// thread's culture. A sign or white space, which an integer style of the current culture would take, is not an id.
    /// </summary>
    /// <param name="text">The id's text.</param>
    /// <param name="id">The id, when <paramref name="text"/> is one.</param>
    /// <returns>Whether <paramref name="text"/> is an id.</returns>
    public static bool TryParse(ReadOnlySpan<char> text, out ulong id)
    {
        // The BCL accepts trailing NULs even with NumberStyles.None. The wire grammar ends with a digit.
        id = 0;
        return !text.IsEmpty && text[^1] != '\0' && ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }

    /// <summary>Reads UTF-8 <paramref name="text"/> as an id, by the grammar <see cref="TryParse(ReadOnlySpan{char}, out ulong)"/> reads.</summary>
    /// <param name="text">The id's UTF-8 text.</param>
    /// <param name="id">The id, when <paramref name="text"/> is one.</param>
    /// <returns>Whether <paramref name="text"/> is an id.</returns>
    public static bool TryParse(ReadOnlySpan<byte> text, out ulong id)
    {
        id = 0;
        return !text.IsEmpty && text[^1] != 0 && ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }

    /// <summary><c>{}</c>: what a method that takes nothing is sent.</summary>
    public static JsonElement EmptyObject { get; } = JsonElement.Parse("{}");

    /// <summary>The ids under <paramref name="field"/>.</summary>
    /// <param name="result">The API's result.</param>
    /// <param name="field">The array's name, e.g. <c>hostids</c>.</param>
    /// <exception cref="InvalidDataException">The result carries no such array, or an element of it is not an id (a decimal string or an unsigned integer).</exception>
    public static IReadOnlyList<ulong> Read(JsonElement result, string field)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(field, out JsonElement ids) || ids.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"The result carries no '{field}' array.");
        var list = new List<ulong>(ids.GetArrayLength());
        foreach (JsonElement id in ids.EnumerateArray())
        {
            list.Add(id.ValueKind switch
            {
                JsonValueKind.String when TryParse(id.GetString(), out ulong parsed) => parsed,
                JsonValueKind.Number when id.TryGetUInt64(out ulong number) => number,
                _ => throw new InvalidDataException($"The result's '{field}' holds a {id.ValueKind} that is not an id (a decimal string or an unsigned integer)."),
            });
        }
        return list;
    }

    /// <summary>The ids under <paramref name="field"/>, as the id type of the objects they name (docs/adr/0034-typed-ids.md).</summary>
    /// <typeparam name="TId">The id type.</typeparam>
    /// <param name="result">The API's result.</param>
    /// <param name="field">The array's name, e.g. <c>hostids</c>.</param>
    /// <exception cref="InvalidDataException">The result carries no such array, or an element of it is not an id.</exception>
    public static IReadOnlyList<TId> Read<TId>(JsonElement result, string field)
        where TId : struct, IZabbixId<TId>
        => [.. Read(result, field).Select(TId.FromUInt64)];

    /// <summary>The one id under <paramref name="field"/>, as its id type: the answer to a write of one object.</summary>
    /// <typeparam name="TId">The id type.</typeparam>
    /// <param name="result">The API's result.</param>
    /// <param name="field">The array's name, e.g. <c>hostids</c>.</param>
    /// <exception cref="InvalidDataException">The result carries no such array, or not exactly one id in it.</exception>
    public static TId ReadOne<TId>(JsonElement result, string field)
        where TId : struct, IZabbixId<TId>
        => TId.FromUInt64(ReadOne(result, field));

    /// <summary>The one id under <paramref name="field"/>: the answer to a write of one object.</summary>
    /// <param name="result">The API's result.</param>
    /// <param name="field">The array's name, e.g. <c>hostids</c>.</param>
    /// <exception cref="InvalidDataException">The result carries no such array, or not exactly one id in it.</exception>
    public static ulong ReadOne(JsonElement result, string field)
        => Read(result, field) is [var one]
            ? one
            : throw new InvalidDataException($"The result's '{field}' does not hold exactly the one id a write of one object answers.");
}
