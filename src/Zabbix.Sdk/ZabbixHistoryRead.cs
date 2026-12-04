// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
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
    internal static ZabbixHistoryGetParameters Page(ZabbixItemValueType type, IReadOnlyList<ulong> itemIds, long from, long? to, int? limit) => new()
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
    internal static async Task<(ZabbixHistoryRecord Record, ZabbixClock Clock)?> NewestAsync(ZabbixClient client, ILogger logger, ZabbixItemValueType type, ulong itemId, CancellationToken cancellationToken)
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
        IReadOnlyList<ulong> itemIds, long from, long? to, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ZabbixTreeTelemetry telemetry = client.TreeTelemetry;
        // 8.0 cuts a binary or JSON value unless told not to (CHistory.php 8.0:120); 7.x doesn't take the option
        bool uncut = type is ZabbixItemValueType.Binary or ZabbixItemValueType.Json
                     && ZabbixApiMethods.SupportsField(ZabbixApiMethod.HistoryGet, "maxValueSize", await client.GetApiVersionAsync(cancellationToken).ConfigureAwait(false));
        long cursor = from;
        while (to is not { } end || cursor <= end)
        {
            (IReadOnlyList<ZabbixHistoryRecord> page, List<(ZabbixHistoryRecord, ZabbixClock)> rows) = await PageAsync(client, telemetry, logger, type, Page(type, itemIds, cursor, to, PageSize), uncut, cancellationToken).ConfigureAwait(false);
            // A page answered after the caller stopped asking is not yielded: a read that was cancelled is not "nothing
            // more was there", even when the reply arrived (the transport may finish a request its caller gave up on).
            cancellationToken.ThrowIfCancellationRequested();
            if (page.Count < PageSize)
            {
                foreach ((ZabbixHistoryRecord, ZabbixClock) row in rows) yield return row;
                yield break;
            }
            if (rows.Count == 0) yield break;                                                 // a full page with no readable clock: logged by PageAsync

            long second = rows[^1].Item2.Seconds;
            int seen = 0;
            foreach ((ZabbixHistoryRecord, ZabbixClock) row in rows)
            {
                if (row.Item2.Seconds < second) yield return row;
                else seen++;
            }

            (_, List<(ZabbixHistoryRecord, ZabbixClock)> whole) = await PageAsync(client, telemetry, logger, type, Page(type, itemIds, second, second, limit: null), uncut, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            TreeLog.HistorySecondRead(logger, (int)type, second, whole.Count);
            if (whole.Count < seen) TreeLog.HistorySecondShrank(logger, (int)type, second, whole.Count, seen);
            foreach ((ZabbixHistoryRecord, ZabbixClock) row in whole) yield return row;
            cursor = second + 1;
        }
    }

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
            page = await client.History.GetAsync(uncut ? parameters with { MaxValueSize = ZabbixOptional<int>.Null } : parameters, cancellationToken).ConfigureAwait(false);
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
        telemetry.Finish(operation, extra: new System.Diagnostics.TagList { { "zabbix.tree.history.rows", page.Count } });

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
