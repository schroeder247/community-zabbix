// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix;

/// <summary>
/// Reads a <c>.get</c> that has no moving filter page by page, by its ids (ADR 0033). The grammar has no offset and no
/// <c>id &gt; last</c>, but every such get takes its own ids as an IN list. So the first call reads only the ids the
/// parameters select, in their order, and each page after it reads the whole objects of the next
/// <see cref="PageSize"/> of them. The ids' reply is a few bytes an object and is read into a <c>ulong</c> list, never into
/// the records; each page is put back in the ids' order, and an object gone between the two calls is skipped.
/// </summary>
internal static class ZabbixIdRead
{
    /// <summary>
    /// The objects a page asks for. A choice, not a protocol limit, as <see cref="ZabbixHistoryRead.PageSize"/> is: an IN
    /// list of 5,000 ids is about 50 KB of request, well under PHP's <c>post_max_size</c>, and keeps one page's records,
    /// with their selects, to a few megabytes.
    /// </summary>
    internal const int PageSize = 5000;

    /// <summary>
    /// The type information that reads a <c>.get</c> reply of <c>[{"hostid":"10084"}, …]</c> into its ids, by the id
    /// field's wire name, with no record per object. Native-AOT-clean: a converter, no reflection. One is made for each
    /// enumeration, which costs far less than its request.
    /// </summary>
    /// <param name="wire">The id field's wire name: <c>hostid</c>.</param>
    /// <returns>The type information.</returns>
    internal static JsonTypeInfo<IReadOnlyList<ulong>> Ids(string wire)
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = JsonTypeInfoResolver.Combine() };
        JsonTypeInfo<IReadOnlyList<ulong>> info = JsonMetadataServices.CreateValueInfo<IReadOnlyList<ulong>>(options, new IdListConverter(wire));
        info.MakeReadOnly();
        return info;
    }

    /// <summary>The ids of records a test double's <c>GetAsync</c> answered, for a client built for mocking.</summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="read">The double's answer to the ids' parameters.</param>
    /// <param name="id">Reads a record's id; a record without one is left out.</param>
    /// <returns>The ids, in the records' order.</returns>
    internal static async Task<IReadOnlyList<ulong>> IdsOfAsync<T>(Task<IReadOnlyList<T>> read, Func<T, ulong?> id)
    {
        IReadOnlyList<T> found = await read.ConfigureAwait(false);
        var ids = new List<ulong>(found.Count);
        foreach (T record in found)
            if (id(record) is ulong value) ids.Add(value);
        return ids;
    }

    /// <summary>
    /// The objects, page by page. The first page is the get itself, sorted and capped at <see cref="PageSize"/>, so a read
    /// that fits in one page costs one call, as <c>GetAsync</c> does. Only when it comes back full are the ids read, and
    /// the objects not yet yielded then read <see cref="PageSize"/> ids at a time, each page when the enumeration reaches it.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="first">Reads the first page whole, given its limit; <see langword="null"/> for a get that takes no limit, which reads the ids first.</param>
    /// <param name="limit">The caller's limit on the total, if any.</param>
    /// <param name="ids">Reads the ids the parameters select, in their order.</param>
    /// <param name="page">Reads the whole objects of up to <see cref="PageSize"/> of those ids.</param>
    /// <param name="id">Reads a record's id, to put it back in the ids' order.</param>
    /// <param name="cancellationToken">Stops the next request.</param>
    /// <returns>The objects, in the parameters' order.</returns>
    internal static async IAsyncEnumerable<T> ByIdsAsync<T>(
        Func<int, CancellationToken, Task<IReadOnlyList<T>>>? first,
        int? limit,
        Func<CancellationToken, Task<IReadOnlyList<ulong>>> ids,
        Func<IReadOnlyList<ulong>, CancellationToken, Task<IReadOnlyList<T>>> page,
        Func<T, ulong?> id,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        HashSet<ulong> seen = [];
        if (first is not null)
        {
            int ask = limit is int cap && cap < PageSize ? cap : PageSize;
            IReadOnlyList<T> head = await first(ask, cancellationToken).ConfigureAwait(false);
            foreach (T record in head)
            {
                // an object the first page names twice (a join) is yielded once
                if (id(record) is ulong key && !seen.Add(key)) continue;
                yield return record;
            }
            // a page short of its limit is the whole read, and so is one that reached the caller's
            if (head.Count < ask || limit is int total && total <= ask) yield break;
            cancellationToken.ThrowIfCancellationRequested();
        }
        IReadOnlyList<ulong> all = await ids(cancellationToken).ConfigureAwait(false);
        // a get that joins (host.get by tag, item.get by host group) can name an object twice; it is read once, at its first place
        // and an object the first page yielded isn't read again
        List<ulong> order = [.. all.Distinct().Where(key => !seen.Contains(key))];
        var place = new Dictionary<ulong, int>(PageSize);
        var slots = new T[PageSize];
        var filled = new bool[PageSize];
        for (int start = 0; start < order.Count; start += PageSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(PageSize, order.Count - start);
            ulong[] chunk = new ulong[count];
            order.CopyTo(start, chunk, 0, count);
            place.Clear();
            for (int i = 0; i < count; i++) place[chunk[i]] = i;
            Array.Clear(slots);
            Array.Clear(filled);
            foreach (T record in await page(chunk, cancellationToken).ConfigureAwait(false))
            {
                // a record the ids didn't name, or named and is already placed, isn't the page's: the server answered more than it was asked
                if (id(record) is not ulong key || !place.TryGetValue(key, out int at) || filled[at]) continue;
                slots[at] = record;
                filled[at] = true;
            }
            for (int i = 0; i < count; i++)
                if (filled[i]) yield return slots[i];
        }
    }

    /// <summary>Reads <c>[{"hostid":"10084", …}, …]</c> into the ids, skipping every other field; the API writes ids as strings, and a number is taken too.</summary>
    private sealed class IdListConverter(string wire) : JsonConverter<IReadOnlyList<ulong>>
    {
        public override IReadOnlyList<ulong> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException($"An ids reply is an array, not {reader.TokenType}.");
            var ids = new List<ulong>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException($"An ids reply holds objects, not {reader.TokenType}.");
                ulong? found = null;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    bool named = reader.ValueTextEquals(wire);
                    reader.Read();
                    if (named) found = Id(ref reader, wire);
                    else reader.Skip();
                }
                ids.Add(found ?? throw new JsonException($"An object of the ids reply has no {wire}."));
            }
            return ids;
        }

        // the id as the API writes it, a string of digits, or a number; anything else is the reply's fault, so a JsonException
        private static ulong Id(ref Utf8JsonReader reader, string wire)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetUInt64(out ulong number)) return number;
            if (reader.TokenType == JsonTokenType.String)
            {
                ulong id;
                bool parsed = !reader.ValueIsEscaped && !reader.HasValueSequence
                    ? ulong.TryParse(reader.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out id)
                    : ulong.TryParse(reader.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out id);
                if (parsed) return id;
            }
            throw new JsonException($"The {wire} of an ids reply is an unsigned integer, as a string or a number, not {reader.TokenType}.");
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<ulong> value, JsonSerializerOptions options) => throw new NotSupportedException("An ids reply is only read.");
    }
}
