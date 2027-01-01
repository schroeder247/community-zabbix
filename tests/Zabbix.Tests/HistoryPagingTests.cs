// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests;

/// <summary>The id-cursor paging behind the event and problem enumerations (<c>ZabbixHistoryRead.ByIdAsync</c>).</summary>
public sealed class HistoryPagingTests
{
    [Fact]
    public async Task A_cap_of_whole_pages_asks_for_no_page_of_limit_zero()
    {
        // event.get and problem.get refuse limit 0 ('limit' in 1:ZBX_MAX_INT32): a cap of 5000 is one page, then the end.
        var limits = new List<int>();
        Task<IReadOnlyList<ulong>> Page(ulong? from, int limit, CancellationToken cancellationToken)
        {
            limits.Add(limit);
            ulong first = from ?? 1;
            return Task.FromResult<IReadOnlyList<ulong>>([.. Enumerable.Range(0, limit).Select(i => first + (ulong)i)]);
        }

        int yielded = 0;
        await foreach (ulong _ in ZabbixHistoryRead.ByIdAsync(Page, static id => id, from: null, cap: ZabbixHistoryRead.PageSize, TestContext.Current.CancellationToken)) yielded++;

        Assert.Equal(ZabbixHistoryRead.PageSize, yielded);
        Assert.Equal([ZabbixHistoryRead.PageSize], limits);
    }
}
