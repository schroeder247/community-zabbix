// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Community.Zabbix.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// Reads <c>history.get</c> for the pull plane: one value type per call (the API takes one), sorted
/// <c>clock, ns</c> ascending, paged by a second cursor — and never truncated. <c>time_from</c>/<c>time_till</c> are
/// whole, inclusive seconds and the API has no cursor inside a second (<c>ns</c> filters only by equality,
/// <c>CHistory.php</c>), so when a page saturates the second it ended in is read again whole
/// (<c>time_from = time_till = that second</c>, no limit) before the cursor moves past it. The types are then merged
/// in clock order (a k-way merge over <see cref="PriorityQueue{TElement, TPriority}"/>), so a reader sees one time line
/// across value types, holding at most one page per type.
/// </summary>
internal static class ZabbixHistoryRead
{
    /// <summary>
    /// The rows a cursor asks for at once. A choice, not a protocol limit: <c>history.get</c> takes any <c>limit</c> from 1
    /// to 2^31-1 (<c>CHistory.php</c>). 5,000 keeps one numeric reply to a few hundred kilobytes of JSON; it is not a
    /// bound on what is read, because a page that saturates is followed by its last second read whole.
    /// </summary>
    internal const int PageSize = 5000;

    private static readonly ZabbixOutput<ZabbixHistoryRecord> s_output = [ZabbixHistoryRecordFields.ItemId, ZabbixHistoryRecordFields.Clock, ZabbixHistoryRecordFields.ClockNanoseconds, ZabbixHistoryRecordFields.Value];
    private static readonly IReadOnlyList<ZabbixSort<ZabbixHistoryRecord>> s_sort = [ZabbixHistoryRecordFields.Clock, ZabbixHistoryRecordFields.ClockNanoseconds];

    /// <summary>
    /// The one place a <c>history.get</c> is composed. Version-gated parameters join here and nowhere else: 8.0's
    /// <c>maxValueSize</c> for binary and JSON values is set to <see cref="ZabbixOptional{T}.Null"/> by <c>PageAsync</c>,
    /// where the field table says the server takes it.
    /// </summary>
    internal static ZabbixHistoryGetParameters Page(ZabbixItemValueType type, IReadOnlyList<ZabbixItemId> itemIds, long from, long? to, int? limit) => new()
    {
        ValueType = type,
        ItemIds = itemIds,
        Output = s_output,
        TimeFrom = DateTimeOffset.FromUnixTimeSeconds(from),
        TimeTo = to is long t ? DateTimeOffset.FromUnixTimeSeconds(t) : null,
        Sort = s_sort,
        Limit = limit,
    };

    private static readonly IReadOnlyList<ZabbixSort<ZabbixHistoryRecord>> s_newest = [new(ZabbixHistoryRecordFields.Clock, ListSortDirection.Descending), new(ZabbixHistoryRecordFields.ClockNanoseconds, ListSortDirection.Descending)];

    /// <summary>
    /// One item's newest row with a readable clock, or <see langword="null"/> when its history has none: <c>clock</c>
    /// descending with a limit of one, which the server reads in growing time windows (an hour, a day, a week, a month,
    /// then the rest, <c>CHistory.php</c> 8.0:206-264), so it costs one cheap call however old the value is.
    /// </summary>
    internal static async Task<(ZabbixHistoryRecord Record, ZabbixClock Clock)?> NewestAsync(ZabbixClient client, ILogger logger, ZabbixItemValueType type, ZabbixItemId itemId, CancellationToken cancellationToken)
    {
        bool uncut = type is ZabbixItemValueType.Binary or ZabbixItemValueType.Json
                     && ZabbixApiMethods.SupportsField(ZabbixApiMethod.HistoryGet, "maxValueSize", await client.GetApiVersionAsync(cancellationToken).ConfigureAwait(false));
        ZabbixHistoryGetParameters newest = new() { ValueType = type, ItemIds = [itemId], Output = s_output, Sort = s_newest, Limit = 1 };
        (_, List<(ZabbixHistoryRecord, ZabbixClock)> rows) = await PageAsync(client, client.TreeTelemetry, logger, type, newest, uncut, cancellationToken).ConfigureAwait(false);
        return rows.Count > 0 ? rows[0] : null;
    }

    /// <summary>One value type's rows with a readable clock, oldest first, from second <paramref name="from"/> to <paramref name="to"/> inclusive.</summary>
    internal static async IAsyncEnumerable<(ZabbixHistoryRecord Record, ZabbixClock Clock)> ReadAsync(
        ZabbixClient client, ILogger logger, ZabbixItemValueType type,
        IReadOnlyList<ZabbixItemId> itemIds, long from, long? to, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ZabbixTreeTelemetry telemetry = client.TreeTelemetry;
        // 8.0 cuts a binary or JSON value unless told not to (CHistory.php 8.0:120); 7.x doesn't take the option
        bool uncut = type is ZabbixItemValueType.Binary or ZabbixItemValueType.Json
                     && ZabbixApiMethods.SupportsField(ZabbixApiMethod.HistoryGet, "maxValueSize", await client.GetApiVersionAsync(cancellationToken).ConfigureAwait(false));
        async Task<(int, IReadOnlyList<(ZabbixHistoryRecord, ZabbixClock)>)> PageOfAsync(long? first, long? last, int? limit, CancellationToken token)
        {
            (IReadOnlyList<ZabbixHistoryRecord> page, List<(ZabbixHistoryRecord, ZabbixClock)> rows) = await PageAsync(client, telemetry, logger, type, Page(type, itemIds, first ?? from, last, limit), uncut, token).ConfigureAwait(false);
            return (page.Count, rows);
        }
        void SecondRead(long second, int count, int seen)
        {
            TreeLog.HistorySecondRead(logger, (int)type, second, count);
            if (count < seen) TreeLog.HistorySecondShrank(logger, (int)type, second, count, seen);
        }
        await foreach ((ZabbixHistoryRecord, ZabbixClock) row in BySecondAsync(PageOfAsync, static row => row.Item2.Seconds, from, to, cap: null, SecondRead, cancellationToken).ConfigureAwait(false))
            yield return row;
    }

    /// <summary>
    /// The second cursor, for any record with a clock in whole seconds and a <c>.get</c> that takes a time range and a
    /// limit, sorted by the clock ascending: history here, and the alerts and the audit log through their
    /// <c>EnumerateAsync</c>. A page that saturates has its last second read again whole, without a limit, before the
    /// cursor moves past it, so rows that share a second at a page edge are neither lost nor read twice. A
    /// <paramref name="cap"/> bounds the rows yielded, and the last page asks only for what is left of it.
    /// </summary>
    /// <param name="page">Reads one page: the first and last second, inclusive (the first <see langword="null"/> for none
    /// on the first page, the last <see langword="null"/> for none), and the limit (<see langword="null"/> for a whole
    /// second); answers how many rows the server sent and the ones that can be ordered, oldest first.</param>
    /// <param name="second">The second a row's clock is in.</param>
    /// <param name="from">The first second, inclusive; <see langword="null"/> for none.</param>
    /// <param name="to">The last second, inclusive; <see langword="null"/> for none.</param>
    /// <param name="cap">The most rows to yield; <see langword="null"/> for all of them.</param>
    /// <param name="secondRead">Told the second read again whole, how many rows it had, and how many the page had seen of it.</param>
    /// <param name="cancellationToken">Stops the next request; a page answered after it is not yielded.</param>
    internal static async IAsyncEnumerable<T> BySecondAsync<T>(
        Func<long?, long?, int?, CancellationToken, Task<(int Count, IReadOnlyList<T> Rows)>> page, Func<T, long> second,
        long? from, long? to, int? cap, Action<long, int, int>? secondRead, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        int yielded = 0;
        long? cursor = from;
        while (to is not { } end || cursor is not { } next || next <= end)
        {
            int limit = cap is { } most ? Math.Min(PageSize, most - yielded) : PageSize;
            cancellationToken.ThrowIfCancellationRequested();
            (int count, IReadOnlyList<T> rows) = await page(cursor, to, limit, cancellationToken).ConfigureAwait(false);
            // A page answered after the caller stopped asking is not yielded: a read that was cancelled is not "nothing
            // more was there", even when the reply arrived (the transport may finish a request its caller gave up on).
            cancellationToken.ThrowIfCancellationRequested();
            // the last page, or the one the cap asked for only what is left of
            if (count < limit || limit < PageSize)
            {
                foreach (T row in rows) yield return row;
                yield break;
            }
            if (rows.Count == 0) yield break;                                                 // a full page with no readable clock

            long last = second(rows[^1]);
            int seen = 0;
            foreach (T row in rows)
            {
                if (second(row) >= last) seen++;
                else
                {
                    yield return row;
                    yielded++;
                }
            }

            (_, IReadOnlyList<T> whole) = await page(last, last, null, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            secondRead?.Invoke(last, whole.Count, seen);
            foreach (T row in whole)
            {
                if (yielded == cap) yield break;
                yield return row;
                yielded++;
            }
            if (yielded == cap) yield break;
            cursor = last + 1;
        }
    }

    /// <summary>
    /// The id cursor, for a <c>.get</c> that takes a lower bound on the id (<c>eventid_from</c>, inclusive) and a limit,
    /// sorted by the id ascending: events and problems through their <c>EnumerateAsync</c>. The first page starts at
    /// <paramref name="from"/>, and each page after it continues from the id after the last one read, so no row is read
    /// twice and none before the first bound is read. A <paramref name="cap"/> bounds the rows yielded, and the last
    /// page asks only for what is left of it.
    /// </summary>
    /// <param name="page">Reads one page: the first id, inclusive (<see langword="null"/> for none), and the limit.</param>
    /// <param name="id">A row's id.</param>
    /// <param name="from">The first id, inclusive; <see langword="null"/> for none.</param>
    /// <param name="cap">The most rows to yield; <see langword="null"/> for all of them.</param>
    /// <param name="cancellationToken">Stops the next request; a page answered after it is not yielded.</param>
    internal static async IAsyncEnumerable<T> ByIdAsync<T>(
        Func<ulong?, int, CancellationToken, Task<IReadOnlyList<T>>> page, Func<T, ulong?> id, ulong? from, int? cap, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        int yielded = 0;
        ulong? cursor = from;
        while (true)
        {
            int limit = cap is { } most ? Math.Min(PageSize, most - yielded) : PageSize;
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<T> rows = await page(cursor, limit, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            ulong? last = null;
            foreach (T row in rows)
            {
                if (id(row) is { } rowId && (last is null || rowId > last)) last = rowId;
                yield return row;
                yielded++;
            }
            if (rows.Count < limit || limit < PageSize || last is not { } through || through == ulong.MaxValue) yield break;
            if (cap is { } reached && yielded >= reached) yield break;                // a cap of whole pages: no page of limit 0, which the API refuses
            cursor = through + 1;
        }
    }

    /// <summary>
    /// A caller's output with the field a cursor reads added when it names fields and leaves that one out; an output the
    /// server fills (none, or a keyword) is kept as it is, since it holds every field.
    /// </summary>
    internal static ZabbixOutput<T>? Including<T>(ZabbixOutput<T>? output, ZabbixField<T> field)
        => output is { Keyword: null, Fields: { } fields } && !fields.Any(named => named.Name == field.Name) ? [.. fields, field] : output;

    private static async Task<(IReadOnlyList<ZabbixHistoryRecord> Page, List<(ZabbixHistoryRecord, ZabbixClock)> Rows)> PageAsync(
        ZabbixClient client, ZabbixTreeTelemetry telemetry, ILogger logger, ZabbixItemValueType type, ZabbixHistoryGetParameters parameters, bool uncut,
        CancellationToken cancellationToken)
    {
        ZabbixOperation operation = telemetry.StartHistoryPage(type, parameters.Limit);
        IReadOnlyList<ZabbixHistoryRecord> page;
        try
        {
            // 8.0 cuts a binary or JSON value at 64 KiB by default (the maxValueSize rule's default, CHistory.php); only an
            // explicit null reads it whole, which ZabbixOptional<int>.Null says (sent as "maxValueSize": null).
            page = await client.History.ListAsync(uncut ? parameters with { MaxValueSize = ZabbixOptional<int>.Null } : parameters, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException cancelled) when (cancellationToken.IsCancellationRequested)
        {
            telemetry.Finish(operation, cancelled);                                       // the caller stopped asking: not an error
            throw;
        }
        catch (Exception failure)
        {
            telemetry.Finish(operation, failure, ZabbixApiErrorType.Of(failure));       // the transport's error type for the same failure
            throw;
        }
        // The page's row count is on the span only: on the duration it would make a series per page size.
        telemetry.Finish(operation, spanOnly: new System.Diagnostics.TagList { { ZabbixTelemetryNames.Tags.TreeHistoryRows, page.Count } });

        var rows = new List<(ZabbixHistoryRecord, ZabbixClock)>(page.Count);
        foreach (ZabbixHistoryRecord record in page)
            if (record is { ItemId: not null, ClockExact: { } clock }) rows.Add((record, clock));
        if (rows.Count < page.Count) TreeLog.HistoryRowsUnreadable(logger, (int)type, page.Count - rows.Count);
        return (page, rows);
    }

    /// <summary>
    /// Sources that are each in clock order, merged into one clock order; ties keep the sources' order. Owned, not borrowed:
    /// <c>System.Linq.AsyncEnumerable</c> has <c>Concat</c> and <c>Zip</c> but no ordered merge, and Ix's <c>Merge</c>
    /// interleaves by arrival, not by key; <see cref="PriorityQueue{TElement, TPriority}"/> is the BCL piece that is the
    /// merge, and this is the dozen lines that drive it.
    /// </summary>
    internal static async IAsyncEnumerable<T> MergeAsync<T>(IReadOnlyList<IAsyncEnumerable<T>> sources, Func<T, ZabbixClock> clock, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var readers = new List<IAsyncEnumerator<T>>(sources.Count);
        var queue = new PriorityQueue<int, (ZabbixClock Clock, int Source)>(sources.Count);
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                IAsyncEnumerator<T> reader = sources[i].GetAsyncEnumerator(cancellationToken);
                readers.Add(reader);
                if (await reader.MoveNextAsync().ConfigureAwait(false)) queue.Enqueue(i, (clock(reader.Current), i));
            }
            while (queue.TryDequeue(out int source, out _))
            {
                IAsyncEnumerator<T> reader = readers[source];
                yield return reader.Current;
                if (await reader.MoveNextAsync().ConfigureAwait(false)) queue.Enqueue(source, (clock(reader.Current), source));
            }
        }
        finally
        {
            foreach (IAsyncEnumerator<T> reader in readers) await reader.DisposeAsync().ConfigureAwait(false);
        }
    }
}
