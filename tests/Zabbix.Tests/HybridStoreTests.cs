// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

#pragma warning disable CA2000 // the hybrid store owns the durable store it's given, and disposes it
namespace Community.Zabbix.Tests;

/// <summary>The hybrid store: memory while the consumer keeps up, the durable store while it doesn't, one order throughout.</summary>
public sealed class HybridStoreTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // One byte a record, so a policy's MemoryBufferSize reads as records: it spills at three quarters of it.
    private static ZabbixStorePolicy<int> Policy(long memory = 100) => new() { Name = "hybrid", MaxItems = null, MemoryBufferSize = memory, SizeOf = static _ => 1 };

    private sealed class Backend(ZabbixStorePolicy<int> policy, SortedList<long, (DateTimeOffset Stored, int Record)>? rows = null, TimeProvider? time = null) : ListBackedStore<int>(policy, time: time, rows: rows)
    {
        private int _appended;
        private int _appending;

        /// <summary>How many records were ever committed to it.</summary>
        public int Appended => Volatile.Read(ref _appended);

        /// <summary>How many appends have begun.</summary>
        public int Appending => Volatile.Read(ref _appending);

        public bool FailOpen { get; set; }

        /// <summary>How many rows the disk has room for.</summary>
        public int Room { get; set; } = int.MaxValue;

        /// <summary>Every append waits for it.</summary>
        public Task Gate { get; set; } = Task.CompletedTask;

        protected override ValueTask<int> OpenAsync(CancellationToken cancellationToken) => FailOpen ? throw new IOException("the disk is away") : base.OpenAsync(cancellationToken);

        protected override async ValueTask<IReadOnlyList<long>> AppendAsync(IReadOnlyList<ZabbixStoreEntry<int>> records, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _appending);
            await Gate;
            if (Rows.Count + records.Count > Room) throw new IOException("No space left on device");
            IReadOnlyList<long> sequences = await base.AppendAsync(records, cancellationToken);
            Interlocked.Add(ref _appended, records.Count);
            return sequences;
        }
    }

    private static async Task<List<ZabbixStoreEntry<int>>> LeaseAsync(ZabbixStore<int> store, int count)
    {
        var leased = new List<ZabbixStoreEntry<int>>();
        while (leased.Count < count && await store.WaitToLeaseAsync(Ct).AsTask().WaitAsync(Guard, Ct))
        {
            while (leased.Count < count && store.TryLease(out ZabbixStoreEntry<int> entry)) leased.Add(entry);
        }
        return leased;
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (!condition())
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < Guard, "the condition was not met in time");
            await Task.Yield();
        }
    }

    // The store starts spilled and goes to memory once the backend is open and empty, which the consumer and the mover both
    // find out. What the consumer leases right then is older than what spills next, and reaches the backend in front of it.
    // The two meet in a window of a few instructions, so it takes many starts to hit it.
    [Fact]
    public async Task What_was_leased_as_the_store_came_back_to_memory_is_stored_in_front_of_what_spills_next()
    {
        for (int round = 0; round < 2_000; round++)
        {
            var rows = new SortedList<long, (DateTimeOffset Stored, int Record)>();
            var backend = new Backend(Policy(memory: 8), rows);
            await using (var store = new ZabbixHybridStore<int>(backend))
            {
                Assert.True(store.TryWrite(1));
                Assert.True(store.TryWrite(2));
                Assert.Equal([1, 2], (await LeaseAsync(store, 2)).Select(entry => entry.Record));
                for (int i = 3; i <= 8; i++) Assert.True(store.TryWrite(i));            // six waiting: it spills
                await UntilAsync(() => backend.Appended > 0);
            }

            Assert.Equal(Enumerable.Range(1, 8), rows.Values.Select(row => row.Record));
        }
    }

    [Fact]
    public async Task While_the_consumer_keeps_up_nothing_reaches_the_durable_store()
    {
        var backend = new Backend(Policy());
        await using var store = new ZabbixHybridStore<int>(backend);
        for (int i = 0; i < 1000; i++)
        {
            await store.WriteAsync(i, Ct);
            ZabbixStoreEntry<int> entry = Assert.Single(await LeaseAsync(store, 1));
            Assert.Equal((i, i + 1L), (entry.Record, entry.Sequence));
            store.Acknowledge(entry.Sequence);
        }

        Assert.Equal(0, backend.Appended);
        Assert.False(store.IsSpilled);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task An_outage_spills_and_the_order_holds_through_it_and_back()
    {
        var logs = new FakeLogCollector();
        using ILoggerFactory loggers = LoggerFactory.Create(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
        var backend = new Backend(Policy());
        await using var store = new ZabbixHybridStore<int>(backend, loggers, time: null, meters: null);
        for (int i = 0; i < 10; i++) await store.WriteAsync(i, Ct);
        List<ZabbixStoreEntry<int>> page = await LeaseAsync(store, 5);                       // in flight when the server goes away

        for (int i = 10; i < 5000; i++) await store.WriteAsync(i, Ct);

        Assert.True(store.IsSpilled);
        Assert.True(backend.Appended > 4000);
        Assert.Equal(5000, store.Count);
        Assert.Equal(0, store.DroppedCount);
        store.Release(0);                                                                    // the page is sent again, with its sequences
        List<ZabbixStoreEntry<int>> all = await LeaseAsync(store, 5000);
        Assert.Equal(Enumerable.Range(0, 5000), all.Select(entry => entry.Record));
        Assert.Equal(Enumerable.Range(1, 5000).Select(i => (long)i), all.Select(entry => entry.Sequence));
        Assert.Equal(page, all.Take(5));
        store.Acknowledge(all[^1].Sequence);
        await UntilAsync(() => !store.TryPeek(out _) && !store.IsSpilled && logs.Count == 2);   // it returns to memory as its consumer finds it empty

        await store.WriteAsync(5000, Ct);
        Assert.Equal(5000, Assert.Single(await LeaseAsync(store, 1)).Record);
        Assert.False(store.IsSpilled);
        await backend.FlushAsync();
        Assert.Empty(backend.Rows);
        Assert.Equal([2002, 2003], logs.GetSnapshot().Select(record => record.Id.Id));
    }

    [Fact]
    public async Task A_stop_saves_what_memory_held_and_the_next_start_sends_it_first()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new Backend(Policy(), time: clock);
        await using (var store = new ZabbixHybridStore<int>(backend))
        {
            for (int i = 0; i < 10; i++) await store.WriteAsync(i, Ct);
            Assert.Equal(4, (await LeaseAsync(store, 4)).Count);
            store.Acknowledge(2);
            Assert.Equal(0, backend.Appended);
            clock.Advance(TimeSpan.FromMinutes(5));
        }
        Assert.Equal(Enumerable.Range(2, 8), backend.Rows.Values.Select(row => row.Record));
        Assert.All(backend.Rows.Values, row => Assert.Equal(DateTimeOffset.UnixEpoch.AddDays(1), row.Stored));   // its age runs on from when it was written

        await using var next = new ZabbixHybridStore<int>(new Backend(Policy(), backend.Rows, clock) { HighWater = backend.HighWater });
        await next.WriteAsync(10, Ct);

        Assert.Equal(Enumerable.Range(2, 9), (await LeaseAsync(next, 9)).Select(entry => entry.Record));
    }

    // What the consumer has in flight when the server goes away is the oldest of all, so it goes to the disk before the rest.
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task What_was_leased_from_memory_comes_first_after_a_restart_that_follows_a_spill(int acknowledged)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new Backend(Policy());
        await using (var store = new ZabbixHybridStore<int>(backend))
        {
            for (int i = 0; i < 5; i++) await store.WriteAsync(i, Ct);
            List<ZabbixStoreEntry<int>> leased = await LeaseAsync(store, 5);
            backend.Gate = gate.Task;
            for (int i = 5; i < 85; i++) await store.WriteAsync(i, Ct);                 // spills
            await UntilAsync(() => backend.Appending == 1);
            Assert.Equal(85, store.Count);

            if (acknowledged > 0) store.Acknowledge(leased[acknowledged - 1].Sequence);  // while the five are being committed
            gate.SetResult();
            await UntilAsync(() => backend.Appended == 85);
            Assert.Equal(85 - acknowledged, store.Count);

            store.Release(leased[acknowledged == 0 ? 0 : acknowledged - 1].Sequence - (acknowledged == 0 ? 1 : 0));
            Assert.Equal(leased.Skip(acknowledged).Select(entry => entry.Sequence), (await LeaseAsync(store, 5 - acknowledged)).Select(entry => entry.Sequence));
            await backend.FlushAsync();
        }
        Assert.Equal(Enumerable.Range(acknowledged, 85 - acknowledged), backend.Rows.Values.Select(row => row.Record));

        await using var next = new ZabbixHybridStore<int>(new Backend(Policy(), backend.Rows) { HighWater = backend.HighWater });
        Assert.Equal(Enumerable.Range(acknowledged, 85 - acknowledged), (await LeaseAsync(next, 85 - acknowledged)).Select(entry => entry.Record));
    }

    [Fact]
    public async Task A_leased_record_the_disk_has_no_room_for_is_kept_in_memory_and_tried_again()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new Backend(Policy(), time: clock) { FailAppends = true };
        await using var store = new ZabbixHybridStore<int>(backend);
        for (int i = 0; i < 5; i++) await store.WriteAsync(i, Ct);
        List<ZabbixStoreEntry<int>> leased = await LeaseAsync(store, 5);
        for (int i = 5; i < 85; i++) await store.WriteAsync(i, Ct);
        await UntilAsync(() => store.IsFailing);
        Assert.Equal((85, 0L), (store.Count, store.DroppedCount));

        backend.FailAppends = false;
        while (backend.Appended < 85)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            await Task.Yield();
        }
        store.Acknowledge(leased[^1].Sequence);

        Assert.Equal(Enumerable.Range(5, 80), (await LeaseAsync(store, 80)).Select(entry => entry.Record));
        Assert.Equal((80, 0L), (store.Count, store.DroppedCount));
    }

    [Fact]
    public async Task A_record_too_old_for_memory_spills_what_memory_holds()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new Backend(Policy() with { MemoryBufferAge = TimeSpan.FromMinutes(10) }, time: clock);
        await using var store = new ZabbixHybridStore<int>(backend);
        await store.WriteAsync(1, Ct);
        await store.TryLoadAsync(Ct);
        clock.Advance(TimeSpan.FromMinutes(10));
        await store.WriteAsync(2, Ct);
        Assert.False(store.IsSpilled);

        clock.Advance(TimeSpan.FromSeconds(1));
        await store.WriteAsync(3, Ct);

        await UntilAsync(() => backend.Appended == 3);
        Assert.Equal([1, 2, 3], (await LeaseAsync(store, 3)).Select(entry => entry.Record));
    }

    [Fact]
    public async Task A_durable_store_that_fails_costs_nothing_until_memory_is_full()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new Backend(Policy(), time: clock) { FailAppends = true };
        await using var store = new ZabbixHybridStore<int>(backend);
        await store.TryLoadAsync(Ct);
        for (int i = 0; i < 90; i++) Assert.True(store.TryWrite(i));
        await UntilAsync(() => store.IsFailing);
        Assert.Equal((90, 0L), (store.Count, store.DroppedCount));

        for (int i = 90; i < 110; i++) await store.WriteAsync(i, Ct).AsTask().WaitAsync(Guard, Ct);   // doesn't wait for a store that is down
        Assert.Equal((100, 10L), (store.Count, store.DroppedCount));

        backend.FailAppends = false;
        while (backend.Appended < 100)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            await Task.Yield();
        }
        Assert.Equal(Enumerable.Range(10, 100), (await LeaseAsync(store, 100)).Select(entry => entry.Record));
    }

    [Fact]
    public async Task A_disk_that_fills_up_in_the_middle_of_a_move_costs_nothing_until_memory_is_full()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new Backend(Policy(), time: clock) { Room = 30 };
        await using var store = new ZabbixHybridStore<int>(backend);
        await store.TryLoadAsync(Ct);
        for (int i = 0; i < 80; i++) Assert.True(store.TryWrite(i));

        await UntilAsync(() => store.IsFailing);
        Assert.Equal((30, 80, 0L), (backend.Appended, store.Count, store.DroppedCount));

        backend.Room = int.MaxValue;
        while (backend.Appended < 80)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            await Task.Yield();
        }
        Assert.Equal(Enumerable.Range(0, 80), (await LeaseAsync(store, 80)).Select(entry => entry.Record));
    }

    [Fact]
    public async Task What_a_stop_cannot_save_is_counted_and_logged()
    {
        var logs = new FakeLogCollector();
        using ILoggerFactory loggers = LoggerFactory.Create(logging => logging.AddProvider(new FakeLoggerProvider(logs)));
        var store = new ZabbixHybridStore<int>(new Backend(Policy()) { FailAppends = true }, loggers, time: null, meters: null);
        for (int i = 0; i < 5; i++) Assert.True(store.TryWrite(i));

        await store.DisposeAsync();

        Assert.Equal(5, store.DroppedCount);
        Assert.Equal("5", Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 2004).GetStructuredStateValue("Records"));
    }

    [Fact]
    public async Task Records_the_durable_store_cannot_hold_are_dropped_and_the_rest_kept()
    {
        var backend = new Backend(Policy()) { Unholdable = static record => record is 3 or 4 or 5 };
        await using var store = new ZabbixHybridStore<int>(backend);
        for (int i = 0; i < 80; i++) Assert.True(store.TryWrite(i));

        await UntilAsync(() => backend.Appended == 77 && store.DroppedCount >= 3);

        Assert.Equal(3, store.DroppedCount);
        Assert.Equal(Enumerable.Range(0, 80).Except([3, 4, 5]), (await LeaseAsync(store, 77)).Select(entry => entry.Record));
    }

    [Fact]
    public async Task A_writer_waits_while_a_full_memory_is_moved_and_nothing_is_shed()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new Backend(Policy()) { Gate = gate.Task };
        await using var store = new ZabbixHybridStore<int>(backend);
        Task writing = Task.Run(async () => { for (int i = 0; i < 5000; i++) await store.WriteAsync(i, Ct); }, Ct);
        try
        {
            await UntilAsync(() => store.Count >= 175);                                     // one batch on its way, and a memory full again
            Assert.False(writing.IsCompleted);
        }
        finally
        {
            gate.SetResult();                                                               // or a failure above hangs on the disposal
        }
        await writing.WaitAsync(Guard, Ct);

        Assert.Equal((5000, 0L), (store.Count, store.DroppedCount));
        Assert.Equal(Enumerable.Range(0, 5000), (await LeaseAsync(store, 5000)).Select(entry => entry.Record));
    }

    [Fact]
    public async Task A_durable_store_that_does_not_open_faults_the_reader_and_keeps_the_records()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new Backend(Policy(), time: clock) { FailOpen = true };
        await using var store = new ZabbixHybridStore<int>(backend);
        await store.WriteAsync(1, Ct);
        await Assert.ThrowsAsync<IOException>(() => store.WaitToLeaseAsync(Ct).AsTask().WaitAsync(Guard, Ct));

        backend.FailOpen = false;
        // Each attempt to open that failed is told once, and the store may have made another before the disk was back.
        Task<List<ZabbixStoreEntry<int>>> leasing = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    return await LeaseAsync(store, 1);
                }
                catch (IOException)
                {
                }
            }
        }, Ct);
        while (!leasing.IsCompleted)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            await Task.Yield();
        }

        Assert.Equal(1, Assert.Single(await leasing).Record);
    }

    [Theory]
    [InlineData(BoundedChannelFullMode.DropOldest)]
    [InlineData(BoundedChannelFullMode.DropWrite)]
    public async Task The_cap_counts_memory_and_the_durable_store_together(BoundedChannelFullMode mode)
    {
        var backend = new Backend(Policy() with { MaxItems = 500, FullMode = mode });
        await using var store = new ZabbixHybridStore<int>(backend);
        for (int i = 0; i < 1000; i++) await store.WriteAsync(i, Ct);
        await UntilAsync(() => store.DroppedCount >= 425);

        store.Complete();
        List<int> kept = [];
        await foreach (int record in store.WithCancellation(Ct)) kept.Add(record);

        Assert.InRange(kept.Count, 500, 575);                                                // what memory held on top, at most what doesn't spill yet
        Assert.Equal(1000, kept.Count + store.DroppedCount);
        Assert.Equal(kept.Order(), kept);
        if (mode == BoundedChannelFullMode.DropOldest) Assert.Equal(999, kept[^1]);
        else Assert.Equal(Enumerable.Range(0, 500), kept);
    }

    [Fact]
    public async Task Expired_records_leave_a_spilled_store_that_nobody_reads()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new Backend(Policy() with { MaxAge = TimeSpan.FromHours(1) }, time: clock);
        await using var store = new ZabbixHybridStore<int>(backend);
        for (int i = 0; i < 3000; i++) await store.WriteAsync(i, Ct);
        await UntilAsync(() => backend.Appended > 2900);
        clock.Advance(TimeSpan.FromHours(2));

        while (backend.Rows.Count > 0)
        {
            clock.Advance(TimeSpan.FromMinutes(1));
            await Task.Yield();
        }

        await UntilAsync(() => store.DroppedCount >= backend.Appended);
    }

    [Fact]
    public async Task A_released_record_that_expired_is_dropped_once_wherever_it_is_held()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddDays(1));
        var backend = new Backend(Policy() with { MaxAge = TimeSpan.FromHours(1) }, time: clock);
        await using var store = new ZabbixHybridStore<int>(backend);
        for (int i = 0; i < 80; i++) await store.WriteAsync(i, Ct);
        await UntilAsync(() => backend.Appended == 80);
        Assert.Equal(3, (await LeaseAsync(store, 3)).Count);
        clock.Advance(TimeSpan.FromHours(2));
        await store.WriteAsync(80, Ct);
        store.Release(1);                                                                    // 1 stays leased, before the two that go back

        ZabbixStoreEntry<int> next = Assert.Single(await LeaseAsync(store, 1));

        Assert.Equal(80, next.Record);
        store.Acknowledge(next.Sequence);
        await UntilAsync(() => store.Count == 0);
        await backend.FlushAsync();
        Assert.Empty(backend.Rows);
        // ReportShed publishes after releasing the backend lock. The next lease can win that race.
        await UntilAsync(() => store.DroppedCount >= 79);
        Assert.Equal(79L, store.DroppedCount);
    }

    [Fact]
    public async Task A_completed_store_ends_once_both_halves_are_drained()
    {
        await using var store = new ZabbixHybridStore<int>(new Backend(Policy()));
        for (int i = 0; i < 1000; i++) await store.WriteAsync(i, Ct);
        store.Complete(new InvalidOperationException("the source broke"));

        var read = new List<int>();
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (int record in store.WithCancellation(Ct)) read.Add(record);
        }).WaitAsync(Guard, Ct);

        Assert.Equal("the source broke", error.Message);
        Assert.Equal(Enumerable.Range(0, 1000), read);
    }

    [Fact]
    public async Task The_two_stores_count_as_one()
    {
        await using ServiceProvider services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        IMeterFactory meters = services.GetRequiredService<IMeterFactory>();
        using var pending = new MetricCollector<long>(meters, ZabbixTelemetryNames.Store, ZabbixTelemetryNames.Instruments.StorePending);
        using var acknowledged = new MetricCollector<long>(meters, ZabbixTelemetryNames.Store, ZabbixTelemetryNames.Instruments.StoreAcknowledged);
        var backend = new ListBackedStore<int>(Policy(), meters: meters);
        await using var store = new ZabbixHybridStore<int>(backend, loggers: null, time: null, meters);
        for (int i = 0; i < 500; i++) await store.WriteAsync(i, Ct);

        pending.RecordObservableInstruments();
        Assert.Equal(500, Assert.Single(pending.GetMeasurementSnapshot()).Value);

        store.Acknowledge((await LeaseAsync(store, 500))[^1].Sequence);
        Assert.Equal(500, acknowledged.GetMeasurementSnapshot().Sum(measurement => measurement.Value));
    }

    /// <summary>A consumer that fails, gives pages back and stops, over a durable store that fails now and then, with restarts: every record is acknowledged.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Whatever_happens_every_record_is_delivered_and_in_order_within_a_process(int seed)
    {
        const int total = 20_000;
#pragma warning disable CA5394 // a repeatable sequence, not a secret
        var random = new Random(seed);
        var delivered = new HashSet<int>();
        var rows = new SortedList<long, (DateTimeOffset, int)>();
        long high = 0;
        int written = 0;
        for (int process = 0; delivered.Count < total; process++)
        {
            Assert.True(process < 50, "the records never drained");
            var backend = new Backend(Policy(memory: 1000), rows) { HighWater = high };
            await using (var store = new ZabbixHybridStore<int>(backend))
            {
                int until = process == 4 ? total : Math.Min(total, written + random.Next(6000));
                int from = written;
                Task writing = Task.Run(async () => { for (int i = from; i < until; i++) await store.WriteAsync(i, Ct); }, Ct);
                written = until;
                long last = 0;
                int inFlight = 0;
                for (int turn = random.Next(200); turn > 0 || process > 4; turn--)
                {
                    int size = random.Next(1, 400);
                    var page = new List<ZabbixStoreEntry<int>>();
                    while (page.Count < size && (store.TryLease(out ZabbixStoreEntry<int> entry) || await store.TryLoadAsync(Ct)))
                    {
                        if (entry.Sequence != 0) page.Add(entry);
                    }
                    if (page.Count == 0)
                    {
                        if (writing.IsCompleted && store.Count == 0) break;
                        await Task.Yield();
                        continue;
                    }
                    Assert.Equal(Enumerable.Range(0, page.Count).Select(i => last + 1 + i), page.Select(entry => entry.Sequence));
                    inFlight = page.Count;
                    if (random.Next(4) == 0)
                    {
                        store.Release(last);
                    }
                    else
                    {
                        last = page[^1].Sequence;
                        store.Acknowledge(last);
                        delivered.UnionWith(page.Select(entry => entry.Record));
                    }
                }
                await writing.WaitAsync(Guard, Ct);
                Assert.Equal(0, store.DroppedCount);
            }
            rows = backend.Rows;
            high = backend.HighWater;
        }
#pragma warning restore CA5394

        Assert.Equal(total, delivered.Count);
        Assert.Empty(rows);
    }

    [Fact]
    public async Task A_record_the_SDK_cannot_measure_needs_a_SizeOf()
    {
        await using var durable = new ListBackedStore<int>();

        Assert.Equal("SizeOf", Assert.Throws<ArgumentException>(() => new ZabbixHybridStore<int>(durable)).ParamName);
    }

    [Theory]
    [InlineData(BoundedChannelFullMode.DropOldest)]
    [InlineData(BoundedChannelFullMode.DropWrite)]
    public async Task A_memory_store_full_by_bytes_sheds_as_its_mode_says(BoundedChannelFullMode mode)
    {
        await using var store = new ZabbixMemoryStore<int>(new ZabbixStorePolicy<int> { MemoryBufferSize = 100, SizeOf = static record => record, FullMode = mode });
        foreach (int record in new[] { 60, 60, 10, 20 }) Assert.True(store.TryWrite(record));    // the second reaches the limit and is taken
        store.Complete();

        Assert.Equal(mode == BoundedChannelFullMode.DropOldest ? 1 : 2, store.DroppedCount);
        Assert.Equal(mode == BoundedChannelFullMode.DropOldest ? [60, 10, 20] : [60, 60], await store.ToListAsync(Ct));
    }

    [Fact]
    public async Task A_memory_store_full_by_bytes_under_Wait_holds_every_writer_until_there_is_room()
    {
        await using var store = new ZabbixMemoryStore<int>(new ZabbixStorePolicy<int> { MemoryBufferSize = 100, SizeOf = static _ => 50, FullMode = BoundedChannelFullMode.Wait });
        await store.WriteAsync(1, Ct);
        await store.WriteAsync(2, Ct);
        Assert.False(store.TryWrite(3));
        Task[] writers = [store.WriteAsync(3, Ct).AsTask(), store.WriteAsync(4, Ct).AsTask()];
        Assert.All(writers, writer => Assert.False(writer.IsCompleted));

        Assert.True(store.TryLease(out _));
        Assert.True(store.TryLease(out _));

        await Task.WhenAll(writers).WaitAsync(Guard, Ct);
        Assert.Equal((2, 0L), (store.Count, store.DroppedCount));
    }

    [Fact]
    public void A_memory_store_cannot_drop_the_newest_by_bytes()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new ZabbixMemoryStore<ZabbixValue>(new ZabbixStorePolicy<ZabbixValue> { MemoryBufferSize = 1 << 20, FullMode = BoundedChannelFullMode.DropNewest }));

    [Fact]
    public void A_hybrid_proxy_is_capped_by_age_alone_unless_it_says_otherwise()
    {
        var options = new ZabbixProxyOptions { StorageKind = ZabbixStoreKind.Hybrid, MemoryBufferSize = 1 << 20, MemoryBufferAge = TimeSpan.FromMinutes(20) };

        ZabbixStorePolicy<ZabbixValue> policy = options.StoragePolicy(static _ => true);

        Assert.Equal((null, TimeSpan.FromHours(1), 1L << 20, TimeSpan.FromMinutes(20)), (policy.MaxItems, policy.MaxAge, policy.MemoryBufferSize, policy.MemoryBufferAge));
        options.MaxItems = 7;
        Assert.Equal(7, options.StoragePolicy(static _ => true).MaxItems);
        Assert.Equal(100_000, new ZabbixProxyOptions { StorageKind = ZabbixStoreKind.Durable }.StoragePolicy(static _ => true).MaxItems);
    }

    [Fact]
    public void A_proxy_refuses_a_buffer_age_past_its_offline_buffer_and_a_size_below_Zabbix_s_least()
    {
        static ZabbixActiveProxy Build(Action<ZabbixProxyOptions> configure) => ZabbixActiveProxy.CreateBuilder("proxy-01").WithServer("zbx.example").UseHybridStore("buffer").Configure(configure).Build();

        static ZabbixPushAgent BuildAgent(TimeSpan age) => ZabbixPushAgent.CreateBuilder("web-01").AddServerActive("zbx.example").UseHybridStore("buffer").Configure(options => options.MemoryBufferAge = age).Build();

        Assert.Contains("MemoryBufferAge", Assert.Throws<InvalidOperationException>(() => BuildAgent(TimeSpan.FromMinutes(1))).Message, StringComparison.Ordinal);
        Assert.Contains("MemoryBufferAge", Assert.Throws<InvalidOperationException>(() => Build(options => options.MemoryBufferAge = TimeSpan.FromHours(2))).Message, StringComparison.Ordinal);
        Assert.Contains("MemoryBufferSize", Assert.Throws<InvalidOperationException>(() => Build(options => options.MemoryBufferSize = 1000)).Message, StringComparison.Ordinal);
        Assert.Contains("DropNewest", Assert.Throws<InvalidOperationException>(() => Build(options => options.FullMode = BoundedChannelFullMode.DropNewest)).Message, StringComparison.Ordinal);
    }

    /// <summary>The verbs, on both builders and with both durable stores: values an agent couldn't send are on the disk after its stop.</summary>
    [Theory]
    [InlineData("files")]
    [InlineData("database")]
    [InlineData("file store alone")]
    public async Task An_agent_that_never_reached_its_server_leaves_its_values_for_the_next(string kind)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"zbx-hybrid-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            ZabbixPushAgentBuilder Build() => kind switch
            {
                "files" => Agent().UseHybridStore(directory),
                "database" => Agent().UseHybridStore(db => db.UseSqlite($"Data Source={Path.Combine(directory, "agent.db")};Pooling=False")),
                _ => Agent().UseFileStore(directory),
            };
            await using (ZabbixPushAgent agent = Build().AddPoll(new ZabbixItemKey<long>("lab.tick"), TimeSpan.FromMilliseconds(20), () => 1L).Build())
            {
                await agent.StartAsync(Ct);
                await UntilAsync(() => agent.Status!.Stored >= 3);
                await agent.StopAsync(Ct);
            }

            await using ZabbixPushAgent next = Build().Build();
            await next.StartAsync(Ct);
            await UntilAsync(() => next.Status!.Stored >= 3);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        static ZabbixPushAgentBuilder Agent() => ZabbixPushAgent.CreateBuilder("web-01").AddServerActive("127.0.0.1:1").Configure(options => options.Send.DrainTimeout = TimeSpan.Zero);
    }

    /// <summary>A directory that can't be used is known at the start, not when the first value of an outage has nowhere to go.</summary>
    [Theory]
    [InlineData("active agent", false)]
    [InlineData("active agent", true)]
    [InlineData("push agent", false)]
    [InlineData("push agent", true)]
    [InlineData("active proxy", false)]
    [InlineData("active proxy", true)]
    [InlineData("passive proxy", false)]
    [InlineData("passive proxy", true)]
    public async Task A_store_directory_that_can_t_be_used_ends_the_start(string kind, bool hybrid)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"zbx-start-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string file = Path.Combine(directory, "a-file");
            await File.WriteAllTextAsync(file, "", Ct);
            await using (ZabbixComponent misplaced = Build(file)) await Assert.ThrowsAnyAsync<IOException>(() => misplaced.StartAsync(Ct));

            await using ZabbixComponent first = Build(directory);
            await first.StartAsync(Ct);
            await using ZabbixComponent second = Build(directory);                       // the same name, so the same store
            await Assert.ThrowsAnyAsync<IOException>(() => second.StartAsync(Ct));
            await first.StopAsync(Ct);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        ZabbixComponent Build(string location)
        {
            switch (kind)
            {
                case "active agent":
                    ZabbixActiveAgentBuilder active = ZabbixActiveAgent.CreateBuilder("web-01").AddServerActive("127.0.0.1:1").Configure(options => options.Send.DrainTimeout = TimeSpan.Zero);
                    return (hybrid ? active.UseHybridStore(location) : active.UseFileStore(location)).Build();
                case "push agent":
                    ZabbixPushAgentBuilder push = ZabbixPushAgent.CreateBuilder("web-01").AddServerActive("127.0.0.1:1").Configure(options => options.Send.DrainTimeout = TimeSpan.Zero);
                    return (hybrid ? push.UseHybridStore(location) : push.UseFileStore(location)).Build();
                case "active proxy":
                    ZabbixActiveProxyBuilder uplink = ZabbixActiveProxy.CreateBuilder("proxy-01").WithServer("127.0.0.1:1").Configure(options => { options.UseTrapper = false; options.DrainTimeout = TimeSpan.Zero; });
                    return (hybrid ? uplink.UseHybridStore(location) : uplink.UseFileStore(location)).Build();
                default:
                    ZabbixPassiveProxyBuilder listener = ZabbixPassiveProxy.CreateBuilder("proxy-01").WithVersion("8.0").AllowServer(System.Net.IPAddress.Loopback).Listen(System.Net.IPAddress.Loopback, 0);
                    return (hybrid ? listener.UseHybridStore(location) : listener.UseFileStore(location)).Build();
            }
        }
    }
}
