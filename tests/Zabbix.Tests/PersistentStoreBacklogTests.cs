// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Community.Zabbix.Tests;

/// <summary>A durable store with more records than it keeps in memory: read on without waiting for a signal, and shed in few calls.</summary>
public sealed class PersistentStoreBacklogTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class CountingStore(ZabbixStorePolicy<int>? policy = null, SortedList<long, (DateTimeOffset Stored, int Record)>? rows = null) : ListBackedStore<int>(policy, rows: rows)
    {
        public ConcurrentQueue<(long First, long Last)> Removals { get; } = new();

        protected override ValueTask<int> RemoveAsync(long first, long last, CancellationToken cancellationToken)
        {
            Removals.Enqueue((first, last));
            return base.RemoveAsync(first, last, cancellationToken);
        }
    }

    private static SortedList<long, (DateTimeOffset, int)> Kept(int count)
    {
        var rows = new SortedList<long, (DateTimeOffset, int)>(count);
        for (int i = 1; i <= count; i++) rows.Add(i, (DateTimeOffset.UnixEpoch, i));
        return rows;
    }

    [Fact]
    public async Task A_backlog_that_only_the_backend_holds_is_loaded_on_demand_until_it_ends()
    {
        const int held = (3 * ZabbixPersistentStore<int>.ReadAhead) + 7;
        await using var store = new CountingStore(rows: Kept(held));
        await store.WaitToLeaseAsync(Ct).AsTask().WaitAsync(Guard, Ct);

        var leased = new List<int>(held);
        do
        {
            while (store.TryLease(out ZabbixStoreEntry<int> entry)) leased.Add(entry.Record);
        }
        while (await store.TryLoadAsync(Ct).AsTask().WaitAsync(Guard, Ct));                 // false only once everything held is leased

        Assert.Equal(Enumerable.Range(1, held), leased);
    }

    [Fact]
    public async Task Asking_an_empty_store_for_more_answers_no_at_once()
    {
        await using var store = new CountingStore();
        await store.WriteAsync(1, Ct);
        Assert.True(store.TryLease(out _));

        Assert.False(await store.TryLoadAsync(Ct).AsTask().WaitAsync(Guard, Ct));
    }

    [Fact]
    public async Task A_store_just_made_opens_its_backend_when_it_is_asked_for_more()
    {
        await using var store = new CountingStore(rows: Kept(3));

        Assert.False(store.TryLease(out _));
        Assert.True(await store.TryLoadAsync(Ct).AsTask().WaitAsync(Guard, Ct));
        Assert.True(store.TryLease(out ZabbixStoreEntry<int> first));
        Assert.Equal(1, first.Record);
    }

    [Fact]
    public async Task A_backend_that_fails_a_load_answers_no_and_is_asked_again_the_next_time()
    {
        // A passive proxy never waits on the store, so nothing takes the fault out of it: it must not end the loads for good.
        // Many times over: a turn left from the first ask may still fail while the second waits, and its fault is not the second's.
        for (int i = 0; i < 200; i++)
        {
            await using var each = new CountingStore(rows: Kept(3)) { FailLoads = true };
            bool down = await each.TryLoadAsync(Ct).AsTask().WaitAsync(Guard, Ct);
            each.FailLoads = false;
            bool back = await each.TryLoadAsync(Ct).AsTask().WaitAsync(Guard, Ct);

            Assert.Equal((false, true), (down, back));
        }
    }

    [Fact]
    public async Task A_full_store_removes_the_records_it_sheds_in_runs_not_one_by_one()
    {
        // One backend call for each record shed held up the commits of a full store, and with them its writers.
        await using var store = new CountingStore(new ZabbixStorePolicy<int> { MaxItems = 500, FullMode = BoundedChannelFullMode.DropOldest }, Kept(500));
        await store.WaitToLeaseAsync(Ct).AsTask().WaitAsync(Guard, Ct);

        for (int i = 501; i <= 1000; i++) Assert.True(store.TryWrite(i));
        await store.FlushAsync().WaitAsync(Guard, Ct);
        await store.FlushAsync().WaitAsync(Guard, Ct);

        Assert.Equal(Enumerable.Range(501, 500), store.Rows.Values.Select(row => row.Record));
        Assert.InRange(store.Removals.Count, 1, 50);
    }
}
