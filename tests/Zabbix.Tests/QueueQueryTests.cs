// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests;

/// <summary>
/// The server's queue as a query: a delay range lowers to <c>zabbix.stats</c>'s <c>from</c> and <c>to</c> in whole seconds,
/// as the server compares them (at least <c>from</c>, less than <c>to</c>; dbconfig.c, <c>zbx_dc_get_item_queue</c>),
/// <c>Take</c> to <c>queue.get</c>'s <c>limit</c>, and <c>CountByAsync</c> to its overview.
/// </summary>
public sealed class QueueQueryTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_delay_range_counts_with_from_and_to_in_whole_seconds()
    {
        using var wire = new RecordingWire();

        await wire.Queue.Where(q => q.Delay >= TimeSpan.FromMinutes(5) && q.Delay < TimeSpan.FromMinutes(10)).CountAsync(Cancel);
        await wire.Queue.Where(q => q.Delay > TimeSpan.FromSeconds(30.5)).Where(q => q.Delay <= TimeSpan.FromMinutes(1)).CountAsync(Cancel);

        Assert.Equal((TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(600)), wire.Counted[0]);
        Assert.Equal((TimeSpan.FromSeconds(31), TimeSpan.FromSeconds(61)), wire.Counted[1]);
    }

    [Fact]
    public async Task An_empty_range_counts_nothing_without_a_call()
    {
        using var wire = new RecordingWire();

        long count = await wire.Queue.Where(q => q.Delay >= TimeSpan.FromMinutes(10) && q.Delay < TimeSpan.FromMinutes(5)).CountAsync(Cancel);

        Assert.Equal(0, count);
        Assert.Empty(wire.Counted);
    }

    [Fact]
    public async Task Take_lists_the_most_overdue_and_count_by_picks_the_overview()
    {
        using var wire = new RecordingWire();

        await wire.Queue.Take(50).Take(20).ToListAsync(Cancel);
        await wire.Queue.CountByAsync(q => q.Proxy, Cancel);

        Assert.Equal(20, wire.Listed);
        Assert.Equal(ZabbixQueueOverview.ByProxy, wire.Overview);
    }

    private sealed class RecordingWire : ZabbixWireClient
    {
        public List<(TimeSpan? From, TimeSpan? To)> Counted { get; } = [];

        public int? Listed { get; private set; }

        public ZabbixQueueOverview? Overview { get; private set; }

        public override Task<long> GetQueueSizeAsync(TimeSpan? fromDelay, TimeSpan? toDelay, CancellationToken cancellationToken = default)
        {
            Counted.Add((fromDelay, toDelay));
            return Task.FromResult(3L);
        }

        public override Task<ZabbixQueueDetails> GetQueueDetailsAsync(int limit, CancellationToken cancellationToken = default)
        {
            Listed = limit;
            return Task.FromResult(new ZabbixQueueDetails([], 0));
        }

        public override Task<IReadOnlyList<ZabbixQueueDelays>> GetQueueAsync(ZabbixQueueOverview overview, CancellationToken cancellationToken = default)
        {
            Overview = overview;
            return Task.FromResult<IReadOnlyList<ZabbixQueueDelays>>([]);
        }
    }
}
