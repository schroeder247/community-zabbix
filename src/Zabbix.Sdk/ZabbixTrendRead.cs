// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Reads <c>trend.get</c> in clock order. The method has a limit but neither a sort nor a cursor, so the read goes over the
/// time line a stretch at a time and sorts each stretch; a stretch that holds more than a page is read again in halves.
/// </summary>
internal static class ZabbixTrendRead
{
    /// <summary>The most rows one call answers, except for a single hour, which can't be split.</summary>
    internal const int PageSize = 5000;

    private const long Hour = 3600;

    /// <summary>The trends of <paramref name="items"/> whose hour starts from <paramref name="from"/> to <paramref name="to"/>, by hour and then by item.</summary>
    internal static async IAsyncEnumerable<ZabbixTrendRecord> ReadAsync(ZabbixClient client, List<ZabbixItemId> items, DateTimeOffset from, DateTimeOffset to, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The first hour that starts at or after the instant; no trend is older than the epoch.
        long next = from.ToUnixTimeMilliseconds() <= 0 ? 0 : (((from.ToUnixTimeMilliseconds() - 1) / 1000 / Hour) + 1) * Hour;
        long last = to.ToUnixTimeSeconds();
        long usual = Math.Max(1, PageSize / items.Count);                   // the hours a page holds when every item has each of them
        long hours = usual;
        while (next <= last)
        {
            long end = Math.Min(last, next + (hours * Hour) - 1);
            DateTimeOffset first = DateTimeOffset.FromUnixTimeSeconds(next), till = DateTimeOffset.FromUnixTimeSeconds(end);
            ZabbixQuery<ZabbixTrendRecord, ZabbixTrendWhere, ZabbixTrendSort, ZabbixTrendGetParameters> trends = client.Trends.Where(t => t.ItemId.In(items) && t.Clock >= first && t.Clock <= till);
            IReadOnlyList<ZabbixTrendRecord> page = await (hours == 1 ? trends : trends.Take(PageSize + 1)).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (hours > 1 && page.Count > PageSize)
            {
                hours /= 2;
                continue;
            }
            foreach (ZabbixTrendRecord row in page.OrderBy(static row => row.Clock).ThenBy(static row => row.ItemId)) yield return row;
            next = end + 1;
            // An empty stretch (before the item existed, or after its trends were deleted) is crossed in growing steps.
            hours = page.Count == 0 ? hours * 2 : usual;
        }
    }
}
